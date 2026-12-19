// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 主窗口壳：预览 / 解包 / 转换 / 设置 / 关于 五个标签页 + 启动自检 + 全局状态。
// 各模式的列表/选择/导出状态分别由各自的 ViewModel 持有，切换标签页不共享、也不清空进行中的任务。

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Styling;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RePKG.Gui.Services;
using RePKG.Muxing;
using RePKG.Shared;
using RePKG.Shared.Localization;
using RePKG.Shared.Native;
using RePKG.Shared.Settings;

namespace RePKG.Gui.ViewModels
{
    /// <summary>状态栏圆点语义：就绪 / 进行中 / 成功 / 失败。</summary>
    public enum ShellStatusKind
    {
        Ready,
        Busy,
        Success,
        Error
    }

    public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
    {
        private readonly IDialogService _dialogs;
        private readonly ILocalizer _localizer;
        private readonly SettingsStore _settings;
        private readonly Mp4Capabilities _mp4Capabilities;
        private readonly List<PackageViewModel> _trackedPreviewPackages = new();
        private string? _summaryText;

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

            Environment = new EnvironmentCheckViewModel(localizer, _dialogs.OpenExternalAsync);

            AboutPage = new AboutPageViewModel(localizer, _dialogs.OpenExternalAsync, Environment);

            Settings = new SettingsViewModel(
                localizer,
                _settings,
                openTextFile: _dialogs.OpenTextFileAsync,
                revealInFolder: _dialogs.RevealInFileManager,
                applyTheme: mode =>
                {
                    GuiTheme.Apply(mode);
                    OnPropertyChanged(nameof(ThemeDisplayName));
                    InvalidateSummary();
                },
                openExternal: _dialogs.OpenExternalAsync);

            PreviewMode.PropertyChanged += OnModePropertyChanged;
            UnpackMode.PropertyChanged += OnModePropertyChanged;
            ConvertMode.PropertyChanged += OnModePropertyChanged;
            Settings.PropertyChanged += OnModePropertyChanged;

            _localizer.LanguageChanged += OnLanguageChanged;

            // O4：SummaryText 只在包集合/选中计数/主题/语言变化时失效重算，不再被每次进度或预览刷新连带重算。
            PreviewMode.Packages.CollectionChanged += OnPreviewPackagesChanged;
            ResyncPreviewPackageSubscriptions();
        }

        public ILocalizer Localizer => _localizer;

        public PreviewModeViewModel PreviewMode { get; }

        public UnpackModeViewModel UnpackMode { get; }

        public ConvertModeViewModel ConvertMode { get; }

        /// <summary>「设置」页：语言、主题、配置文件、错误文件夹、检查更新。</summary>
        public SettingsViewModel Settings { get; }

        /// <summary>「关于」页：版本、作者、仓库、第三方组件，以及原「环境检测」表格。</summary>
        public AboutPageViewModel AboutPage { get; }

        /// <summary>环境检测表格（关于页里嵌入的那一份）。</summary>
        public EnvironmentCheckViewModel Environment { get; }

        /// <summary>没有 settings.json 的新用户：只有界面首启显示「推荐」，不写回设置。</summary>
        public bool IsNewUser { get; }

        public Mp4Capabilities Mp4Capabilities => _mp4Capabilities;

        public bool CanEncodeMpeg4 => _mp4Capabilities.CanEncodeMpeg4;

        public bool CanComposeMp4 => _mp4Capabilities.CanComposeMp4;

        [ObservableProperty]
        private int _selectedTabIndex;

        public bool IsPreviewActive => SelectedTabIndex == 0;
        public bool IsUnpackActive => SelectedTabIndex == 1;
        public bool IsConvertActive => SelectedTabIndex == 2;
        public bool IsSettingsActive => SelectedTabIndex == 3;
        public bool IsAboutActive => SelectedTabIndex == 4;

        /// <summary>当前主题的正式名称（随界面语言取中文/English）：仅石墨深廊 / 纸素画廊两套。</summary>
        public string ThemeDisplayName => (global::Avalonia.Application.Current?.ActualThemeVariant ?? ThemeVariant.Dark) == ThemeVariant.Light
            ? _localizer.Get("settings.theme.light")
            : _localizer.Get("settings.theme.dark");

        public string VersionText => "v" + AppInfo.Version;

        /// <summary>底部状态栏的唯一状态源：取当前工作页的实时状态；设置/关于空闲时保持就绪。</summary>
        public ShellStatusKind StatusKind
        {
            get
            {
                var busy = SelectedTabIndex switch
                {
                    0 => PreviewMode.IsPreviewLoading,
                    1 => UnpackMode.IsExporting,
                    2 => ConvertMode.IsBusy,
                    3 => Settings.IsChecking,
                    _ => false
                };

                if (busy)
                    return ShellStatusKind.Busy;

                var error = SelectedTabIndex switch
                {
                    1 => UnpackMode.HasFailedEntries || UnpackMode.ShowErrorSection,
                    2 => ConvertMode.HasIssues,
                    _ => false
                };

                if (error)
                    return ShellStatusKind.Error;

                return SelectedTabIndex == 2 && ConvertMode.HasResult
                    ? ShellStatusKind.Success
                    : ShellStatusKind.Ready;
            }
        }

        // XAML 的 Classes.* 绑定需要布尔值；它们只读投影同一个 StatusKind，不保存第二份状态。
        public bool StatusIsBusy => StatusKind == ShellStatusKind.Busy;

        public bool StatusIsError => StatusKind == ShellStatusKind.Error;

        public bool StatusIsSuccess => StatusKind == ShellStatusKind.Success;

        public bool StatusIsReady => StatusKind == ShellStatusKind.Ready;

        private void NotifyStatusChanged()
        {
            OnPropertyChanged(nameof(StatusKind));
            OnPropertyChanged(nameof(StatusIsBusy));
            OnPropertyChanged(nameof(StatusIsError));
            OnPropertyChanged(nameof(StatusIsSuccess));
            OnPropertyChanged(nameof(StatusIsReady));
        }

        private void OnModePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            var property = e.PropertyName;

            // O4：按属性白名单过滤。预览内容、转换进度、导出进度文本等高频通知不再触发状态栏颜色/摘要重算。
            var affectsStatusKind = sender switch
            {
                PreviewModeViewModel when property == nameof(PreviewModeViewModel.IsPreviewLoading) => true,
                UnpackModeViewModel when property is nameof(UnpackModeViewModel.IsExporting)
                    or nameof(UnpackModeViewModel.HasFailedEntries) or nameof(UnpackModeViewModel.ShowErrorSection) => true,
                ConvertModeViewModel when property is nameof(ConvertModeViewModel.IsBusy)
                    or nameof(ConvertModeViewModel.HasIssues) or nameof(ConvertModeViewModel.HasResult) => true,
                SettingsViewModel when property == nameof(SettingsViewModel.IsChecking) => true,
                _ => false
            };

            if (affectsStatusKind && IsActiveMode(sender))
                NotifyStatusChanged();

            if (property == nameof(UnpackModeViewModel.StatusText) && IsActiveMode(sender))
                OnPropertyChanged(nameof(ActiveStatusText));
        }

        private bool IsActiveMode(object? sender)
            => (sender is PreviewModeViewModel && SelectedTabIndex == 0)
               || (sender is UnpackModeViewModel && SelectedTabIndex == 1)
               || (sender is ConvertModeViewModel && SelectedTabIndex == 2)
               || (sender is SettingsViewModel && SelectedTabIndex == 3);

        private void OnPreviewPackagesChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            ResyncPreviewPackageSubscriptions();
            InvalidateSummary();
        }

        private void ResyncPreviewPackageSubscriptions()
        {
            var current = PreviewMode.Packages;

            for (var i = _trackedPreviewPackages.Count - 1; i >= 0; i--)
            {
                var tracked = _trackedPreviewPackages[i];

                if (!current.Contains(tracked))
                {
                    tracked.PropertyChanged -= OnPreviewPackagePropertyChanged;
                    _trackedPreviewPackages.RemoveAt(i);
                }
            }

            foreach (var package in current)
            {
                if (_trackedPreviewPackages.Contains(package))
                    continue;

                package.PropertyChanged += OnPreviewPackagePropertyChanged;
                _trackedPreviewPackages.Add(package);
            }
        }

        private void OnPreviewPackagePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(PackageViewModel.SelectedCount))
                InvalidateSummary();
        }

        private void InvalidateSummary()
        {
            _summaryText = null;
            OnPropertyChanged(nameof(SummaryText));
        }

        public string ActiveStatusText => SelectedTabIndex switch
        {
            0 => string.IsNullOrWhiteSpace(PreviewMode.StatusText) ? _localizer.Get("gui.status.ready") : PreviewMode.StatusText,
            1 => string.IsNullOrWhiteSpace(UnpackMode.StatusText) ? _localizer.Get("gui.status.ready") : UnpackMode.StatusText,
            2 => string.IsNullOrWhiteSpace(ConvertMode.StatusText) ? _localizer.Get("gui.status.ready") : ConvertMode.StatusText,
            _ => _localizer.Get("gui.status.ready")
        };

        /// <summary>底部右侧等宽摘要：包数 / 选中数 / 版本 / 主题名（按当前语言模板生成并缓存）。</summary>
        public string SummaryText => _summaryText ??= BuildSummaryText();

        private string BuildSummaryText()
        {
            var loaded = PreviewMode.Packages.Count;
            var selected = 0;

            foreach (var package in PreviewMode.Packages)
                selected += package.SelectedCount;

            return _localizer.Format("gui.shell.summary", loaded, selected, VersionText, ThemeDisplayName);
        }

        partial void OnSelectedTabIndexChanged(int value)
        {
            OnPropertyChanged(nameof(IsPreviewActive));
            OnPropertyChanged(nameof(IsUnpackActive));
            OnPropertyChanged(nameof(IsConvertActive));
            OnPropertyChanged(nameof(IsSettingsActive));
            OnPropertyChanged(nameof(IsAboutActive));
            NotifyStatusChanged();
            OnPropertyChanged(nameof(ActiveStatusText));
        }

        [RelayCommand] private void SelectPreview() => SelectedTabIndex = 0;
        [RelayCommand] private void SelectUnpack() => SelectedTabIndex = 1;
        [RelayCommand] private void SelectConvert() => SelectedTabIndex = 2;
        [RelayCommand] private void SelectSettings() => SelectedTabIndex = 3;
        [RelayCommand] private void SelectAbout() => SelectedTabIndex = 4;

        public void Initialize()
        {
            UnpackMode.Initialize();

            // 首启更新检查：不阻塞窗口显示；内部吞掉一切异常，失败只写设置页的状态文字。
            _ = Settings.AutoCheckOnStartupAsync();
        }

        /// <summary>拖放按当前标签页交给对应模式；转换模式直接收下 PNG/MP4/OGG/MP3。</summary>
        public Task HandleDroppedAsync(IReadOnlyList<string> paths) => SelectedTabIndex switch
        {
            0 => PreviewMode.HandleDroppedAsync(paths),
            1 => UnpackMode.HandleDroppedAsync(paths),
            2 => ConvertMode.HandleDroppedAsync(paths),
            _ => Task.CompletedTask
        };

        /// <summary>B13：拖放命令边界失败时把可读原因写进当前工作页状态栏，不再静默吞掉。</summary>
        public void ReportDropFailure(Exception ex)
        {
            var detail = ex.Message;

            switch (SelectedTabIndex)
            {
                case 0:
                    PreviewMode.ReportReadFailure(detail);
                    break;
                case 1:
                    UnpackMode.ReportReadFailure(detail);
                    break;
                case 2:
                    ConvertMode.ReportReadFailure(detail);
                    break;
            }
        }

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
            OnPropertyChanged(nameof(ThemeDisplayName));
            OnPropertyChanged(nameof(ActiveStatusText));
            InvalidateSummary();
        }

        public void Dispose()
        {
            _localizer.LanguageChanged -= OnLanguageChanged;

            PreviewMode.Packages.CollectionChanged -= OnPreviewPackagesChanged;

            foreach (var package in _trackedPreviewPackages)
                package.PropertyChanged -= OnPreviewPackagePropertyChanged;

            _trackedPreviewPackages.Clear();

            PreviewMode.PropertyChanged -= OnModePropertyChanged;
            UnpackMode.PropertyChanged -= OnModePropertyChanged;
            ConvertMode.PropertyChanged -= OnModePropertyChanged;
            Settings.PropertyChanged -= OnModePropertyChanged;

            PreviewMode.Dispose();
            UnpackMode.Dispose();
            ConvertMode.Dispose();
            Settings.Dispose();
            AboutPage.Dispose();
        }
    }
}
