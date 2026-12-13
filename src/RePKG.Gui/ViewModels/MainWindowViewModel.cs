// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 主窗口壳：四栏导航 + 语言 + 启动自检 + 全局状态。各模式的列表/选择/导出状态
// 分别由 PreviewModeViewModel / UnpackModeViewModel / ConvertModeViewModel 持有，
// 切换标签页不共享、也不清空彼此的进行中任务（T7）。

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RePKG.Gui.Services;
using RePKG.Muxing;
using RePKG.Shared.Localization;
using RePKG.Shared.Native;
using RePKG.Shared.Settings;

namespace RePKG.Gui.ViewModels
{
    public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
    {
        private readonly IDialogService _dialogs;
        private readonly ILocalizer _localizer;
        private readonly SettingsStore _settings;
        private readonly Mp4Capabilities _mp4Capabilities;

        public MainWindowViewModel(IDialogService dialogs, Action<Action>? post = null)
            : this(dialogs, new Localizer(), SettingsStore.InMemory(), post)
        {
        }

        public MainWindowViewModel(
            IDialogService dialogs,
            ILocalizer localizer,
            SettingsStore settings,
            Action<Action>? post = null)
        {
            _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
            _localizer = localizer ?? throw new ArgumentNullException(nameof(localizer));
            _settings = settings ?? SettingsStore.InMemory();
            var dispatcher = post ?? (action => Dispatcher.UIThread.Post(action));

            // 原生 FFmpeg 能力快照：启动时探测一次，供置灰与启动自检使用（幂等、不抛）。
            _mp4Capabilities = Mp4Capabilities.Probe();
            IsNewUser = !_settings.Exists;

            PreviewMode = new PreviewModeViewModel(dialogs, localizer, _settings, dispatcher);
            UnpackMode = new UnpackModeViewModel(dialogs, localizer, _settings, IsNewUser, dispatcher);
            ConvertMode = new ConvertModeViewModel(dialogs, localizer, _settings, dispatcher);
            About = new AboutWindowViewModel(localizer, _dialogs.OpenExternalAsync, settings: _settings);
            Environment = new EnvironmentCheckViewModel(localizer, _dialogs.OpenExternalAsync);

            _localizer.LanguageChanged += OnLanguageChanged;
        }

        public ILocalizer Localizer => _localizer;

        public PreviewModeViewModel PreviewMode { get; }

        public UnpackModeViewModel UnpackMode { get; }

        public ConvertModeViewModel ConvertMode { get; }

        public AboutWindowViewModel About { get; }

        /// <summary>「环境检测」页（原「关于」标签页的位置；关于改为菜单里的模态窗口）。</summary>
        public EnvironmentCheckViewModel Environment { get; }

        /// <summary>没有 settings.json 的新用户：只有界面首启显示「推荐」，不写回设置。</summary>
        public bool IsNewUser { get; }

        public Mp4Capabilities Mp4Capabilities => _mp4Capabilities;

        public bool CanEncodeMpeg4 => _mp4Capabilities.CanEncodeMpeg4;

        public bool CanComposeMp4 => _mp4Capabilities.CanComposeMp4;

        [ObservableProperty]
        private int _selectedTabIndex;

        /// <summary>语言菜单当前选中项（"system"/"zh"/"en"），用于单选菜单打勾。</summary>
        public string LanguageSettingValue => AppLanguages.ToSettingValue(_localizer.Setting);

        public void Initialize()
        {
            UnpackMode.Initialize();

            // 首启更新检查：不阻塞窗口显示；内部吞掉一切异常，失败只写关于页状态。
            _ = About.AutoCheckOnStartupAsync();
        }

        /// <summary>拖放按当前标签页交给对应模式；转换模式直接收下 PNG/MP4/OGG/MP3。</summary>
        public Task HandleDroppedAsync(IReadOnlyList<string> paths) => SelectedTabIndex switch
        {
            0 => PreviewMode.HandleDroppedAsync(paths),
            1 => UnpackMode.HandleDroppedAsync(paths),
            2 => ConvertMode.HandleDroppedAsync(paths),
            _ => Task.CompletedTask
        };

        /// <summary>启动自检要显示的提示；一切正常时返回 null。按当前语言即时生成。</summary>
        public string? BuildStartupNotice()
        {
            var lines = new List<string>();

            if (NativeBootstrap.LastError != null)
            {
                lines.Add(_localizer.Format(
                    "gui.native.missing",
                    NativeBootstrap.LastError,
                    NativeBootstrap.CacheDirectory ?? string.Empty));
            }

            if (!_mp4Capabilities.NativeReady)
            {
                lines.Add(_localizer.Format(
                    "gui.ffmpeg.missing",
                    _mp4Capabilities.Error ?? string.Empty,
                    AppContext.BaseDirectory));
            }
            else
            {
                if (!_mp4Capabilities.CanEncodeMpeg4)
                    lines.Add(_localizer.Get("gui.codec.mpeg4Missing"));

                if (!_mp4Capabilities.CanEncodeAac)
                    lines.Add(_localizer.Get("gui.codec.aacMissing"));
            }

            return lines.Count == 0
                ? null
                : string.Join(System.Environment.NewLine + System.Environment.NewLine, lines);
        }

        private void OnLanguageChanged(object? sender, EventArgs e)
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                ApplyLanguage();
            }
            else
            {
                Dispatcher.UIThread.Post(ApplyLanguage);
            }
        }

        private void ApplyLanguage()
        {
            PreviewMode.RefreshLanguage();
            UnpackMode.RefreshLanguage();
            ConvertMode.RefreshLanguage();

            OnPropertyChanged(nameof(LanguageSettingValue));
        }

        [RelayCommand]
        private void SetLanguage(string? value)
        {
            _localizer.SetLanguage(AppLanguages.FromSettingValue(value));
            OnPropertyChanged(nameof(LanguageSettingValue));
        }

        [RelayCommand]
        private Task ShowAboutAsync() => _dialogs.ShowAboutAsync();

        public void Dispose()
        {
            _localizer.LanguageChanged -= OnLanguageChanged;

            PreviewMode.Dispose();
            UnpackMode.Dispose();
            ConvertMode.Dispose();
            About.Dispose();
            Environment.Dispose();
        }
    }
}
