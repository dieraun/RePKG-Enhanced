// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 「设置」页：语言、主题、配置文件、错误文件夹、检查更新。
// 语言与主题一改就落盘并立即生效；配置文件打不开时有可见提示（Windows 上 .json 常常没有关联）。

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RePKG.Gui.Services;
using RePKG.Shared;
using RePKG.Shared.Diagnostics;
using RePKG.Shared.Localization;
using RePKG.Shared.Settings;
using RePKG.Shared.Updates;

namespace RePKG.Gui.ViewModels
{
    /// <summary>语言选项：对象引用从创建到销毁保持不变，切语言只刷新显示名，避免 ComboBox 丢失选中项。</summary>
    public sealed class LanguageOption : ObservableObject
    {
        private string _name;
        public LanguageOption(string name, string value) { _name = name; Value = value; }
        public string Name { get => _name; private set => SetProperty(ref _name, value); }
        public string Value { get; }
        public void RefreshName(string name) => Name = name;
    }

    /// <summary>主题选项：仅石墨深廊(dark)与纸素画廊(light)两项，显示名同样原位刷新。</summary>
    public sealed class ThemeOption : ObservableObject
    {
        private string _name;
        public ThemeOption(string name, string value) { _name = name; Value = value; }
        public string Name { get => _name; private set => SetProperty(ref _name, value); }
        public string Value { get; }
        public void RefreshName(string name) => Name = name;
    }

    public sealed partial class SettingsViewModel : ObservableObject, IDisposable
    {
        private readonly ILocalizer _localizer;
        private readonly SettingsStore _settings;
        private readonly Func<string, Task<bool>> _openTextFile;
        private readonly Action<string>? _revealInFolder;
        private readonly Action<string> _applyTheme;
        private readonly Func<string, Task> _openExternal;
        private readonly Func<UpdateChecker> _checkerFactory;
        private UpdateChecker? _checker;
        private bool _suspendSave;
        private bool _autoCheckAttempted;

        public SettingsViewModel(
            ILocalizer localizer,
            SettingsStore settings,
            Func<string, Task<bool>>? openTextFile = null,
            Action<string>? revealInFolder = null,
            Action<string>? applyTheme = null,
            Func<string, Task>? openExternal = null,
            Func<UpdateChecker>? checkerFactory = null)
        {
            _localizer = localizer ?? throw new ArgumentNullException(nameof(localizer));
            _settings = settings ?? SettingsStore.InMemory();
            _openTextFile = openTextFile ?? (_ => Task.FromResult(false));
            _revealInFolder = revealInFolder;
            _openExternal = openExternal ?? (_ => Task.CompletedTask);
            _applyTheme = applyTheme ?? GuiTheme.Apply;
            _checkerFactory = checkerFactory ?? (() => new UpdateChecker());

            var saved = _settings.Load();

            _suspendSave = true;
            BuildOptions();

            _selectedLanguage = LanguageOptions.FirstOrDefault(option => option.Value == AppLanguages.ToSettingValue(saved.Language))
                                ?? LanguageOptions[0];
            _selectedTheme = ThemeOptions.FirstOrDefault(option => option.Value == AppSettings.NormalizeTheme(saved.Theme))
                             ?? ThemeOptions[0];
            _autoCheckUpdate = saved.AutoCheckUpdate;
            _suspendSave = false;

            _localizer.LanguageChanged += OnLanguageChanged;
        }

        public string Title => _localizer.Get("settings.title");
        public string LanguageLabel => _localizer.Get("settings.language");
        public string ThemeLabel => _localizer.Get("settings.theme");
        public string FilesLabel => _localizer.Get("settings.files");
        public string FilesHint => _localizer.Get("settings.files.hint");
        public string ErrorsHint => _localizer.Get("settings.errors.hint");
        public string UpdateLabel => _localizer.Get("settings.update");
        public string AutoCheckLabel => _localizer.Get("about.autoCheck");
        public string AutoCheckHint => _localizer.Get("about.autoCheck.hint");
        public string CheckUpdateText => _localizer.Get("update.check");
        public string OpenReleaseText => _localizer.Get("update.openRelease");
        public string OpenConfigText => _localizer.Get("about.config.open");
        public string RevealConfigText => _localizer.Get("about.config.reveal");
        public string OpenErrorsText => _localizer.Get("settings.errors.open");

        public System.Collections.ObjectModel.ObservableCollection<LanguageOption> LanguageOptions { get; } = new();

        public System.Collections.ObjectModel.ObservableCollection<ThemeOption> ThemeOptions { get; } = new();

        public bool IsDarkThemeSelected => SelectedTheme?.Value == "dark";
        public bool IsLightThemeSelected => SelectedTheme?.Value == "light";

        [RelayCommand]
        private void SelectDarkTheme()
        {
            SelectedTheme = ThemeOptions.First(option => option.Value == "dark");
        }

        [RelayCommand]
        private void SelectLightTheme()
        {
            SelectedTheme = ThemeOptions.First(option => option.Value == "light");
        }

        public string ConfigPath => _settings.FilePath;

        public string ErrorsDirectory => ErrorReportWriter.EnsureDirectory();

        [ObservableProperty]
        private LanguageOption _selectedLanguage = null!;

        [ObservableProperty]
        private ThemeOption _selectedTheme = null!;

        [ObservableProperty]
        private bool _autoCheckUpdate;

        [ObservableProperty]
        private string _status = string.Empty;

        [ObservableProperty]
        private string _updateStatus = string.Empty;

        [ObservableProperty]
        private bool _isChecking;

        [ObservableProperty]
        private bool _hasUpdate;

        public bool HasStatus => !string.IsNullOrEmpty(Status);

        private string? _releaseUrl;

        partial void OnStatusChanged(string value) => OnPropertyChanged(nameof(HasStatus));

        partial void OnIsCheckingChanged(bool value) => CheckUpdateCommand.NotifyCanExecuteChanged();

        partial void OnHasUpdateChanged(bool value) => OpenReleaseCommand.NotifyCanExecuteChanged();

        partial void OnSelectedLanguageChanged(LanguageOption value)
        {
            if (_suspendSave || value == null)
                return;

            _localizer.SetLanguage(AppLanguages.FromSettingValue(value.Value));
            Persist(settings => settings.Language = AppLanguages.FromSettingValue(value.Value));
        }

        partial void OnSelectedThemeChanged(ThemeOption value)
        {
            OnPropertyChanged(nameof(IsDarkThemeSelected));
            OnPropertyChanged(nameof(IsLightThemeSelected));

            if (_suspendSave || value == null)
                return;

            _applyTheme(value.Value);
            Persist(settings => settings.Theme = AppSettings.NormalizeTheme(value.Value));
        }

        partial void OnAutoCheckUpdateChanged(bool value)
        {
            if (_suspendSave)
                return;

            Persist(settings => settings.AutoCheckUpdate = value);
        }

        /// <summary>用记事本打开 settings.json；文件不存在就先按当前值写一份。</summary>
        [RelayCommand]
        private async Task OpenConfigAsync()
        {
            try
            {
                if (!System.IO.File.Exists(_settings.FilePath))
                    _settings.Save(_settings.Load());

                if (!System.IO.File.Exists(_settings.FilePath))
                {
                    Status = _localizer.Format("about.config.missing", _settings.FilePath);
                    return;
                }

                var opened = await _openTextFile(_settings.FilePath).ConfigureAwait(true);

                Status = opened
                    ? _localizer.Get("about.config.opened")
                    : _localizer.Get("about.config.openFailed");
            }
            catch (Exception ex)
            {
                Status = _localizer.Format("about.config.openFailedDetail", ex.Message);
            }
        }

        [RelayCommand]
        private void RevealConfig()
        {
            try
            {
                if (!System.IO.File.Exists(_settings.FilePath))
                    _settings.Save(_settings.Load());

                if (_revealInFolder != null)
                {
                    _revealInFolder(_settings.FilePath);
                    Status = _localizer.Get("about.config.revealed");
                    return;
                }

                Status = _localizer.Get("about.config.openFailed");
            }
            catch (Exception ex)
            {
                Status = _localizer.Format("about.config.openFailedDetail", ex.Message);
            }
        }

        /// <summary>打开错误文件夹：目录不存在就先建出来，再交给资源管理器。</summary>
        [RelayCommand]
        private void OpenErrorsFolder()
        {
            var directory = ErrorsDirectory;

            try
            {
                System.IO.Directory.CreateDirectory(directory);

                if (_revealInFolder != null)
                {
                    _revealInFolder(directory);
                    Status = _localizer.Format("settings.errors.opened", directory);
                    return;
                }

                Status = _localizer.Format("settings.errors.opened", directory);
            }
            catch (Exception ex)
            {
                Status = _localizer.Format("gui.error.exportFailed", ex.Message);
            }
        }

        /// <summary>
        /// 首启自动检查：只在 autoCheckUpdate 开启且从未尝试过时执行一次。
        /// 先落盘 done 标记再联网，避免同一版本反复请求；失败也只停在状态文字。
        /// </summary>
        public async Task AutoCheckOnStartupAsync(CancellationToken cancellationToken = default)
        {
            if (_autoCheckAttempted)
                return;

            _autoCheckAttempted = true;

            try
            {
                var saved = _settings.Load().Clone();

                if (!saved.AutoCheckUpdate || saved.AutoCheckUpdateDone)
                    return;

                saved.AutoCheckUpdateDone = true;
                _settings.Save(saved);

                await RunCheckAsync(cancellationToken).ConfigureAwait(true);
            }
            catch (Exception)
            {
                // 自动检查绝不能影响启动。
            }
        }

        public bool CanCheckUpdate => !IsChecking;

        private bool CanOpenRelease() => HasUpdate && !string.IsNullOrEmpty(_releaseUrl);

        [RelayCommand(CanExecute = nameof(CanCheckUpdate))]
        private Task CheckUpdateAsync() => RunCheckAsync(CancellationToken.None);

        private async Task RunCheckAsync(CancellationToken cancellationToken)
        {
            if (IsChecking)
                return;

            IsChecking = true;
            HasUpdate = false;
            UpdateStatus = _localizer.Get("update.checking");

            try
            {
                _checker ??= _checkerFactory();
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
                OpenReleaseCommand.NotifyCanExecuteChanged();
            }
        }

        [RelayCommand(CanExecute = nameof(CanOpenRelease))]
        private async Task OpenReleaseAsync()
        {
            if (string.IsNullOrEmpty(_releaseUrl))
                return;

            try
            {
                await _openExternal(_releaseUrl).ConfigureAwait(true);
            }
            catch (Exception)
            {
                // 打不开浏览器不影响设置页
            }
        }

        private void BuildOptions()
        {
            // 只在构造时建一次；切语言仅刷新 Name，SelectedItem 引用保持不变（修复下拉空白）。
            LanguageOptions.Add(new LanguageOption(_localizer.Get("lang.system"), "system"));
            LanguageOptions.Add(new LanguageOption(_localizer.Get("lang.zh"), "zh"));
            LanguageOptions.Add(new LanguageOption(_localizer.Get("lang.en"), "en"));

            ThemeOptions.Add(new ThemeOption(_localizer.Get("settings.theme.dark"), "dark"));
            ThemeOptions.Add(new ThemeOption(_localizer.Get("settings.theme.light"), "light"));
        }

        private void RefreshOptionNames()
        {
            if (LanguageOptions.Count >= 3)
            {
                LanguageOptions[0].RefreshName(_localizer.Get("lang.system"));
                LanguageOptions[1].RefreshName(_localizer.Get("lang.zh"));
                LanguageOptions[2].RefreshName(_localizer.Get("lang.en"));
            }
            if (ThemeOptions.Count >= 2)
            {
                ThemeOptions[0].RefreshName(_localizer.Get("settings.theme.dark"));
                ThemeOptions[1].RefreshName(_localizer.Get("settings.theme.light"));
            }
        }

        private void Persist(Action<AppSettings> mutate)
        {
            try
            {
                var settings = _settings.Load().Clone();
                mutate(settings);
                _settings.Save(settings);
            }
            catch (Exception)
            {
                // 写不进去也不能让设置页崩掉；下次启动会回到默认值。
            }
        }

        private void OnLanguageChanged(object? sender, EventArgs e)
        {
            // 不重建集合、不替换选中对象：只原位刷新显示名，ComboBox 的 SelectedItem/SelectedIndex 始终有效。
            RefreshOptionNames();

            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(LanguageLabel));
            OnPropertyChanged(nameof(ThemeLabel));
            OnPropertyChanged(nameof(FilesLabel));
            OnPropertyChanged(nameof(FilesHint));
            OnPropertyChanged(nameof(ErrorsHint));
            OnPropertyChanged(nameof(UpdateLabel));
            OnPropertyChanged(nameof(AutoCheckLabel));
            OnPropertyChanged(nameof(AutoCheckHint));
            OnPropertyChanged(nameof(CheckUpdateText));
            OnPropertyChanged(nameof(OpenReleaseText));
            OnPropertyChanged(nameof(OpenConfigText));
            OnPropertyChanged(nameof(RevealConfigText));
            OnPropertyChanged(nameof(OpenErrorsText));
        }

        public void Dispose()
        {
            _localizer.LanguageChanged -= OnLanguageChanged;

            // B14：UpdateChecker 持有 HttpClient（以及可选的 handler）；设置页销毁时一并释放，不能泄漏到进程结束。
            _checker?.Dispose();
            _checker = null;
        }
    }
}
