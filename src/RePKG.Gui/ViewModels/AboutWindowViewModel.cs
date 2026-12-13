// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 「关于」窗口视图模型：版本/作者/仓库/许可/构建信息 + 第三方组件 + 更新检查。
//
// 联网策略（T9，取代 ADR-024）：首次启动自动检查一次（autoCheckUpdate 默认开启，可关），
// 之后只有用户点「检查更新」才联网。断网只写状态文字，绝不阻塞启动。

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RePKG.Shared;
using RePKG.Shared.Localization;
using RePKG.Shared.Settings;
using RePKG.Shared.Updates;

namespace RePKG.Gui.ViewModels
{
    public sealed partial class AboutWindowViewModel : ObservableObject, IDisposable
    {
        private readonly ILocalizer _localizer;
        private readonly Func<string, Task> _openExternal;
        private readonly SettingsStore _settings;
        private UpdateChecker? _checker;
        private bool _suppressAutoCheckSave;
        private bool _autoCheckAttempted;

        public AboutWindowViewModel(
            ILocalizer localizer,
            Func<string, Task>? openExternal = null,
            UpdateChecker? checker = null,
            SettingsStore? settings = null)
        {
            _localizer = localizer ?? throw new ArgumentNullException(nameof(localizer));
            _openExternal = openExternal ?? (url => Task.CompletedTask);
            _checker = checker;
            _settings = settings ?? SettingsStore.InMemory();

            var saved = _settings.Load();
            _suppressAutoCheckSave = true;
            _autoCheckUpdate = saved.AutoCheckUpdate;
            _suppressAutoCheckSave = false;

            ThirdPartyComponents = new[]
            {
                new ThirdPartyComponentViewModel("Avalonia", "MIT", "https://github.com/AvaloniaUI/Avalonia"),
                new ThirdPartyComponentViewModel("CommunityToolkit.Mvvm", "MIT", "https://github.com/CommunityToolkit/dotnet"),
                new ThirdPartyComponentViewModel("SkiaSharp", "MIT", "https://github.com/mono/SkiaSharp"),
                new ThirdPartyComponentViewModel("K4os.Compression.LZ4", "MIT", "https://github.com/MiloszKrajewski/K4os.Compression.LZ4"),
                new ThirdPartyComponentViewModel("FFmpeg.AutoGen", "LGPL-3.0", "https://github.com/Ruslan-B/FFmpeg.AutoGen"),
                new ThirdPartyComponentViewModel("FFmpeg shared libraries (av*.dll)", "LGPL-3.0-or-later", AppInfo.FfmpegSourceUrl),
                new ThirdPartyComponentViewModel("Inter", "OFL-1.1", "https://github.com/rsms/inter"),
                new ThirdPartyComponentViewModel("Source Han Sans / Noto Sans CJK", "OFL-1.1", "https://github.com/adobe-fonts/source-han-sans"),
                new ThirdPartyComponentViewModel("Maple Mono CN", "OFL-1.1", "https://github.com/subframe7536/maple-font")
            };

            _localizer.LanguageChanged += OnLanguageChanged;
        }

        public string Title => _localizer.Get("about.title");
        public string ProductName => AppInfo.ProductName;
        public string Tagline => _localizer.Get("app.tagline");
        public string Description => _localizer.Get("about.description");

        public string VersionLabel => _localizer.Get("about.version");
        public string VersionValue => AppInfo.Version;
        public string InformationalLabel => _localizer.Get("about.informational");
        public string InformationalValue => AppInfo.InformationalVersion;
        public string AuthorLabel => _localizer.Get("about.author");
        public string AuthorValue => AppInfo.Author;
        public string RepositoryLabel => _localizer.Get("about.repository");
        public string RepositoryValue => AppInfo.RepositoryUrl;
        public string LicenseLabel => _localizer.Get("about.license");
        public string LicenseValue => _localizer.Get("about.license.value");
        public string BuildLabel => _localizer.Get("about.build");
        public string BuildValue => _localizer.Format("about.build.value", AppInfo.OperatingSystem, AppInfo.Architecture);
        public string RuntimeLabel => _localizer.Get("about.runtime");
        public string RuntimeValue => AppInfo.RuntimeDescription;
        public string ConfigLabel => _localizer.Get("about.config");
        public string ConfigOpenText => _localizer.Get("about.config.open");
        public string ConfigHint => _localizer.Get("about.config.hint");

        /// <summary>设置文件真实路径；内存模式（测试）下也照常显示。</summary>
        public string ConfigPath => _settings.FilePath;

        /// <summary>用系统默认程序打开设置文件：不存在就先按当前内存值写一份带注释的。</summary>
        [RelayCommand]
        private async Task OpenConfigAsync()
        {
            try
            {
                if (!File.Exists(_settings.FilePath))
                    _settings.Save(_settings.Load());

                if (!File.Exists(_settings.FilePath))
                {
                    // 内存模式或磁盘不可写：不要假装打开成功。
                    UpdateStatus = _localizer.Format("gui.error.exportFailed", _settings.FilePath);
                    return;
                }

                await _openExternal(_settings.FilePath).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                UpdateStatus = _localizer.Format("gui.error.exportFailed", ex.Message);
            }
        }

        public string NetworkLabel => _localizer.Get("about.offline");
        public string NetworkValue => _localizer.Get("about.offline.value");
        public string CompatibilityLabel => _localizer.Get("about.compatMode");
        public string CompatibilityValue => _settings.Load().ConversionCompatibilityMode
            ? _localizer.Get("about.compatMode.on")
            : _localizer.Get("about.compatMode.off");

        public IReadOnlyList<ThirdPartyComponentViewModel> ThirdPartyComponents { get; }

        public string ThirdPartyLabel => _localizer.Get("about.thirdParty");
        public string ThirdPartyNote => _localizer.Get("about.thirdParty.note");
        public string FfmpegSourceText => _localizer.Get("about.thirdParty.ffmpegSource");
        public string AutoCheckLabel => _localizer.Get("about.autoCheck");
        public string AutoCheckHint => _localizer.Get("about.autoCheck.hint");

        public string CheckUpdateText => _localizer.Get("update.check");
        public string OpenRepositoryText => _localizer.Get("about.repository");
        public string OpenReleaseText => _localizer.Get("update.openRelease");
        public string CloseText => _localizer.Get("common.close");

        [ObservableProperty]
        private string _updateStatus = string.Empty;

        [ObservableProperty]
        private bool _isChecking;

        [ObservableProperty]
        private bool _hasUpdate;

        [ObservableProperty]
        private bool _autoCheckUpdate;

        private string? _releaseUrl;

        public bool CanCheckUpdate => !IsChecking;

        private bool CanOpenRelease() => HasUpdate && !string.IsNullOrEmpty(_releaseUrl);

        partial void OnHasUpdateChanged(bool value) => OpenReleaseCommand.NotifyCanExecuteChanged();

        partial void OnIsCheckingChanged(bool value) => CheckUpdateCommand.NotifyCanExecuteChanged();

        partial void OnAutoCheckUpdateChanged(bool value)
        {
            if (_suppressAutoCheckSave)
                return;

            try
            {
                var settings = _settings.Load().Clone();
                settings.AutoCheckUpdate = value;
                _settings.Save(settings);
            }
            catch (Exception)
            {
                // 设置写不进去也不能影响关于页。
            }
        }

        /// <summary>
        /// 首启自动检查：只在 autoCheckUpdate 开启且从未尝试过时执行一次。
        /// 先落盘 done 标记再联网，避免同一版本反复提示/反复请求；失败也只停在状态文字。
        /// </summary>
        public async Task AutoCheckOnStartupAsync(CancellationToken cancellationToken = default)
        {
            if (_autoCheckAttempted)
                return;

            _autoCheckAttempted = true;

            try
            {
                var settings = _settings.Load().Clone();

                if (!settings.AutoCheckUpdate || settings.AutoCheckUpdateDone)
                    return;

                settings.AutoCheckUpdateDone = true;
                _settings.Save(settings);

                await CheckForUpdatesAsync(cancellationToken).ConfigureAwait(true);
            }
            catch (Exception)
            {
                // 自动检查绝不能影响启动。
            }
        }

        [RelayCommand(CanExecute = nameof(CanCheckUpdate))]
        private Task CheckUpdateAsync() => CheckForUpdatesAsync(CancellationToken.None);

        private async Task CheckForUpdatesAsync(CancellationToken cancellationToken)
        {
            if (IsChecking)
                return;

            IsChecking = true;
            HasUpdate = false;
            UpdateStatus = _localizer.Get("update.checking");

            try
            {
                _checker ??= new UpdateChecker();
                var result = await _checker.CheckAsync(AppInfo.Version, cancellationToken).ConfigureAwait(true);

                if (!result.Succeeded)
                {
                    UpdateStatus = _localizer.Format("update.failed", result.Error ?? string.Empty);
                    return;
                }

                if (result.IsNewer)
                {
                    _releaseUrl = result.ReleaseUrl;
                    HasUpdate = true;
                    UpdateStatus = _localizer.Format("update.available", result.LatestVersion, AppInfo.Version);
                }
                else
                {
                    _releaseUrl = null;
                    UpdateStatus = _localizer.Format("update.upToDate", AppInfo.Version);
                }
            }
            catch (Exception ex)
            {
                UpdateStatus = _localizer.Format("update.failed", ex.Message);
            }
            finally
            {
                IsChecking = false;
            }
        }

        [RelayCommand]
        private Task OpenRepositoryAsync() => _openExternal(AppInfo.RepositoryUrl);

        [RelayCommand(CanExecute = nameof(CanOpenRelease))]
        private Task OpenReleaseAsync() => _openExternal(_releaseUrl ?? AppInfo.LatestReleaseUrl);

        [RelayCommand]
        private Task OpenFfmpegSourceAsync() => _openExternal(AppInfo.FfmpegSourceUrl);

        private void OnLanguageChanged(object? sender, EventArgs e)
        {
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(Tagline));
            OnPropertyChanged(nameof(Description));
            OnPropertyChanged(nameof(VersionLabel));
            OnPropertyChanged(nameof(InformationalLabel));
            OnPropertyChanged(nameof(AuthorLabel));
            OnPropertyChanged(nameof(RepositoryLabel));
            OnPropertyChanged(nameof(LicenseLabel));
            OnPropertyChanged(nameof(LicenseValue));
            OnPropertyChanged(nameof(BuildLabel));
            OnPropertyChanged(nameof(CheckUpdateText));
            OnPropertyChanged(nameof(OpenRepositoryText));
            OnPropertyChanged(nameof(OpenReleaseText));
            OnPropertyChanged(nameof(CloseText));
            OnPropertyChanged(nameof(NetworkLabel));
            OnPropertyChanged(nameof(NetworkValue));
            OnPropertyChanged(nameof(ThirdPartyLabel));
            OnPropertyChanged(nameof(ThirdPartyNote));
            OnPropertyChanged(nameof(FfmpegSourceText));
            OnPropertyChanged(nameof(AutoCheckLabel));
            OnPropertyChanged(nameof(AutoCheckHint));
        }

        public void Dispose()
        {
            _localizer.LanguageChanged -= OnLanguageChanged;
            _checker?.Dispose();
            _checker = null;
        }
    }
}
