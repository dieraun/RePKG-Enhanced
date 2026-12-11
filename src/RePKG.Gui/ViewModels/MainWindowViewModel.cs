// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 主视图模型：批量加载清单 → 勾选/筛选 → 交给 RePKG.Shared 的 ExportQueue 导出。
// 这里**没有**任何条目复制循环，导出完全走阶段 2–4 的同一套内核。
//
// 2.0.0：界面文案全部走 ILocalizer；换语言时先改资源字典（XAML 那侧），
// 再由本类刷新状态栏、筛选档、条目类型这些 C# 侧派生文案。

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RePKG.Application.Package;
using RePKG.Gui.Services;
using RePKG.Muxing;
using RePKG.Shared.Catalog;
using RePKG.Shared.Export;
using RePKG.Shared.Localization;
using RePKG.Shared.Logging;
using RePKG.Shared.Native;
using RePKG.Shared.Paths;
using RePKG.Shared.Settings;

namespace RePKG.Gui.ViewModels
{
    public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
    {
        private readonly IDialogService _dialogs;
        private readonly ILocalizer _localizer;
        private readonly SettingsStore _settings;
        private readonly Action<Action> _post;
        private readonly Mp4Capabilities _mp4Capabilities;
        private CancellationTokenSource? _exportCancellation;
        private ExportQueue? _queue;
        private Bitmap? _previewImage;
        private string _statusKey = "gui.status.ready";
        private object?[] _statusArgs = Array.Empty<object?>();
        private readonly DispatcherTimer _toastTimer;
        private readonly DispatcherTimer _settingsSaveTimer;
        private bool _suspendSettingsSave;
        private int _toastPhase;
        private int _toastTicksInPhase;
        private const int ToastFadeTicks = 5;    // 5 × 25ms = 125ms 淡入/淡出
        private const int ToastHoldTicks = 120;  // 停留 3s

        /// <summary>最小构造（测试/无设置场景）：内部使用内存设置，不写用户目录。</summary>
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
            _post = post ?? (action => Dispatcher.UIThread.Post(action));

            // 原生 FFmpeg 能力快照：启动时探测一次，供置灰与启动自检使用（幂等、不抛）。
            _mp4Capabilities = Mp4Capabilities.Probe();

            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
            _toastTimer.Tick += (_, _) => AdvanceToast();

            _settingsSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _settingsSaveTimer.Tick += (_, _) =>
            {
                _settingsSaveTimer.Stop();
                PersistSettings();
            };

            ConcurrencyMax = Math.Max(1, Environment.ProcessorCount / 2);
            PngCompressionLevels = new[] { 1, 6, 9 };

            var saved = _settings.Load();

            // 载入设置期间不写盘，避免构造过程把默认值反复落盘
            _suspendSettingsSave = true;

            DefaultSelectionOptions = new ObservableCollection<DefaultSelectionOption>();
            BuildDefaultSelectionOptions(saved.DefaultSelection);

            IncludeMaterialJson = saved.IncludeMaterialJson;
            TexMaxMegabytes = TexLimits.NormalizeMegabytes(saved.TexMaxEntryMegabytes, TexLimits.GuiMaximumMegabytes);
            PngCompressionLevel = saved.PngCompressionLevel;
            FastMode = saved.FastMode;
            ComposeMp4 = saved.ComposeMp4;
            Concurrency = Math.Clamp(saved.Concurrency, 1, ConcurrencyMax);
            PackagePaneWidth = Math.Clamp(saved.PackagePaneWidth, 160, 2000);
            PreviewPaneWidth = Math.Clamp(saved.PreviewPaneWidth, 200, 2000);

            FilterOptions = new ObservableCollection<EntryKindFilter>();
            BuildFilterOptions();

            OutputDirectory = saved.RecentDirectories.Count > 0
                ? saved.RecentDirectories[0]
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "RePKG-Enhanced");

            _suspendSettingsSave = false;

            _localizer.LanguageChanged += OnLanguageChanged;
            RenderStatus();
        }

        public ObservableCollection<PackageViewModel> Packages { get; } = new();
        public ObservableCollection<EntryViewModel> VisibleEntries { get; } = new();
        public ObservableCollection<EntryKindFilter> FilterOptions { get; }

        public ILocalizer Localizer => _localizer;

        [ObservableProperty]
        private PackageViewModel? _selectedPackage;

        [ObservableProperty]
        private EntryViewModel? _selectedEntry;

        [ObservableProperty]
        private EntryKindFilter _selectedFilter = null!;

        [ObservableProperty]
        private string _outputDirectory;

        [ObservableProperty]
        private bool _recursive = true;

        [ObservableProperty]
        private bool _overwrite;

        [ObservableProperty]
        private bool _convertTex = true;

        [ObservableProperty]
        private bool _writeTexInfo = true;

        [ObservableProperty]
        private bool _writeManifest = true;

        [ObservableProperty]
        private int _concurrency = 1;

        [ObservableProperty]
        private string _statusText = string.Empty;

        [ObservableProperty]
        private bool _isBusy;

        [ObservableProperty]
        private bool _isExporting;

        [ObservableProperty]
        private double _progressValue;

        [ObservableProperty]
        private string _progressText = string.Empty;

        [ObservableProperty]
        private string? _previewText;

        [ObservableProperty]
        private string? _previewNote;

        [ObservableProperty]
        private bool _isPaused;

        /// <summary>并发上限：CPU 核数的一半，至少 1。</summary>
        public int ConcurrencyMax { get; }

        /// <summary>PNG 压缩等级可选项（1 快 / 6 / 9 小）。</summary>
        public IReadOnlyList<int> PngCompressionLevels { get; }

        /// <summary>默认勾选模式的三项（文案随语言重建）。</summary>
        public ObservableCollection<DefaultSelectionOption> DefaultSelectionOptions { get; }

        [ObservableProperty]
        private DefaultSelectionOption _selectedDefaultSelection = null!;

        [ObservableProperty]
        private bool _includeMaterialJson;

        [ObservableProperty]
        private int _texMaxMegabytes = TexLimits.DefaultMegabytes;

        [ObservableProperty]
        private int _pngCompressionLevel = 1;

        [ObservableProperty]
        private bool _fastMode;

        /// <summary>导出后把成品视频与 sounds 下的 ogg 混成 MP4（需要本机 av*.dll）。</summary>
        [ObservableProperty]
        private bool _composeMp4;

        /// <summary>本次导出超过单条 TEX 上限、原样导出 .tex 的条目数（不算失败）。</summary>
        [ObservableProperty]
        private int _skippedTexLimit;

        public bool HasSkippedTexLimit => SkippedTexLimit > 0;

        public string SkippedTexLimitText => _localizer.Format("gui.export.skippedTexLimit", SkippedTexLimit);

        /// <summary>上限是否超过物理内存的 1/4（只提示，不阻断保存）。</summary>
        [ObservableProperty]
        private bool _hasTexMaxWarning;

        [ObservableProperty]
        private string _texMaxWarningText = string.Empty;

        [ObservableProperty]
        private bool _isToastVisible;

        [ObservableProperty]
        private string _toastMessage = string.Empty;

        [ObservableProperty]
        private double _toastOpacity;

        [ObservableProperty]
        private double _packagePaneWidth = 280;

        [ObservableProperty]
        private double _previewPaneWidth = 340;

        public Bitmap? PreviewImage
        {
            get => _previewImage;
            private set
            {
                var old = _previewImage;

                if (SetProperty(ref _previewImage, value))
                    old?.Dispose();
            }
        }

        public string PackageCountText => _localizer.Format("gui.packageCount", Packages.Count);

        public bool HasPackages => Packages.Count > 0;

        public Mp4Capabilities Mp4Capabilities => _mp4Capabilities;

        /// <summary>原生库就绪且带 AAC 编码器时才能合成 MP4（视频轨按 H.264 直通）。</summary>
        public bool CanComposeMp4 => _mp4Capabilities.CanComposeMp4;

        /// <summary>合成不可用时界面显示原因。</summary>
        public bool HasComposeMp4Warning => !CanComposeMp4;

        /// <summary>合成不可用的原因；可用时为空串（换语言后需刷新）。</summary>
        public string ComposeMp4Hint
        {
            get
            {
                if (CanComposeMp4)
                    return string.Empty;

                if (!_mp4Capabilities.NativeReady)
                    return _localizer.Format("gui.compose.unavailable.native", _mp4Capabilities.Error ?? string.Empty);

                return _localizer.Get("gui.compose.unavailable.aac");
            }
        }

        /// <summary>原生库就绪且带 MPEG-4 编码器时才能做非 H.264 视频重编码（T8 使用）。</summary>
        public bool CanEncodeMpeg4 => _mp4Capabilities.CanEncodeMpeg4;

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
                : string.Join(Environment.NewLine + Environment.NewLine, lines);
        }

        /// <summary>语言菜单当前选中项（"system"/"zh"/"en"），用于单选菜单打勾。</summary>
        public string LanguageSettingValue => AppLanguages.ToSettingValue(_localizer.Setting);

        public void Initialize()
        {
            if (!Directory.Exists(OutputDirectory))
            {
                try
                {
                    Directory.CreateDirectory(OutputDirectory);
                }
                catch (Exception ex)
                {
                    SetStatus("gui.status.outputMissing", ex.Message);
                }
            }
        }

        // ───────────────────────────── 设置 ─────────────────────────────

        /// <summary>把界面上的选项写回 settings.json（先读当前设置再 Clone，避免覆盖其它字段）。</summary>
        private void PersistSettings()
        {
            if (_suspendSettingsSave)
                return;

            var settings = _settings.Load().Clone();

            settings.Language = _localizer.Setting;
            settings.DefaultSelection = SelectedDefaultSelection?.Mode ?? DefaultSelectionMode.All;
            settings.IncludeMaterialJson = IncludeMaterialJson;
            settings.TexMaxEntryMegabytes = TexLimits.NormalizeMegabytes(TexMaxMegabytes, TexLimits.GuiMaximumMegabytes);
            settings.Concurrency = Math.Clamp(Concurrency, 1, ConcurrencyMax);
            settings.PngCompressionLevel = PngCompressionLevel is 1 or 6 or 9 ? PngCompressionLevel : 1;
            settings.FastMode = FastMode;
            settings.ComposeMp4 = ComposeMp4;
            settings.PackagePaneWidth = Math.Clamp(PackagePaneWidth, 160, 2000);
            settings.PreviewPaneWidth = Math.Clamp(PreviewPaneWidth, 200, 2000);

            _settings.Save(settings);
        }

        /// <summary>拖动分隔条时高频触发，合并成 400ms 后再落盘。</summary>
        private void ScheduleSettingsSave()
        {
            if (_suspendSettingsSave)
                return;

            _settingsSaveTimer.Stop();
            _settingsSaveTimer.Start();
        }

        private void BuildDefaultSelectionOptions(DefaultSelectionMode selected)
        {
            DefaultSelectionOptions.Clear();
            DefaultSelectionOptions.Add(new DefaultSelectionOption(_localizer.Get("gui.defaultSelection.media"), DefaultSelectionMode.Media));
            DefaultSelectionOptions.Add(new DefaultSelectionOption(_localizer.Get("gui.defaultSelection.all"), DefaultSelectionMode.All));
            DefaultSelectionOptions.Add(new DefaultSelectionOption(_localizer.Get("gui.defaultSelection.none"), DefaultSelectionMode.None));

            SelectedDefaultSelection = DefaultSelectionOptions.FirstOrDefault(option => option.Mode == selected)
                                       ?? DefaultSelectionOptions[0];
        }

        partial void OnSelectedDefaultSelectionChanged(DefaultSelectionOption value) => PersistSettings();

        partial void OnIncludeMaterialJsonChanged(bool value)
        {
            if (value)
                SelectMaterialJsonEntries();

            PersistSettings();
        }

        partial void OnTexMaxMegabytesChanged(int value)
        {
            RefreshTexMaxWarning();
            PersistSettings();
        }

        partial void OnPngCompressionLevelChanged(int value) => PersistSettings();

        partial void OnConcurrencyChanged(int value) => PersistSettings();

        partial void OnPackagePaneWidthChanged(double value) => ScheduleSettingsSave();

        partial void OnPreviewPaneWidthChanged(double value) => ScheduleSettingsSave();

        partial void OnFastModeChanged(bool value)
        {
            if (value)
            {
                ConvertTex = false;
                PreviewImage = null;
                PreviewText = null;
                PreviewNote = _localizer.Get("gui.preview.fastModeSuspended");
            }
            else if (SelectedEntry != null)
            {
                _ = LoadPreviewAsync(SelectedEntry);
            }

            PersistSettings();
        }

        partial void OnComposeMp4Changed(bool value) => PersistSettings();

        partial void OnSkippedTexLimitChanged(int value)
        {
            OnPropertyChanged(nameof(HasSkippedTexLimit));
            OnPropertyChanged(nameof(SkippedTexLimitText));
        }

        /// <summary>打开「随贴图导出材质 JSON」时把已加载包里的材质 JSON 一并勾上，不回改其它条目。</summary>
        private void SelectMaterialJsonEntries()
        {
            foreach (var package in Packages)
            {
                foreach (var entry in package.Entries)
                {
                    if (EntrySelectionRules.IsMaterialJson(entry.FullPath))
                        entry.IsSelected = true;
                }

                package.RefreshSelectionState();
            }
        }

        private void RefreshTexMaxWarning()
        {
            var budget = MemoryBudgetMegabytes();

            HasTexMaxWarning = TexMaxMegabytes > budget;
            TexMaxWarningText = _localizer.Format("gui.texLimit.memoryWarning", TexMaxMegabytes, budget);
        }

        /// <summary>物理内存的 1/4（MB）；用 GC 的可用内存近似，容器里也成立。</summary>
        private static int MemoryBudgetMegabytes()
        {
            var available = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

            if (available <= 0)
                return TexLimits.GuiMaximumMegabytes;

            return (int) Math.Clamp(available / 4 / (1024L * 1024L), 1, TexLimits.GuiMaximumMegabytes);
        }

        // ───────────────────────────── 轻提示 ─────────────────────────────

        /// <summary>主窗口内非模态提示条：125ms 淡入、停留 3s、125ms 淡出。</summary>
        public void ShowToast(string message)
        {
            ToastMessage = message;
            ToastOpacity = 0;
            IsToastVisible = true;

            _toastPhase = 0;
            _toastTicksInPhase = 0;

            _toastTimer.Stop();
            _toastTimer.Start();
        }

        private void AdvanceToast()
        {
            _toastTicksInPhase++;

            switch (_toastPhase)
            {
                case 0:
                    ToastOpacity = Math.Min(1, (double) _toastTicksInPhase / ToastFadeTicks);

                    if (_toastTicksInPhase >= ToastFadeTicks)
                    {
                        _toastPhase = 1;
                        _toastTicksInPhase = 0;
                    }

                    break;

                case 1:
                    if (_toastTicksInPhase >= ToastHoldTicks)
                    {
                        _toastPhase = 2;
                        _toastTicksInPhase = 0;
                    }

                    break;

                default:
                    ToastOpacity = Math.Max(0, 1 - (double) _toastTicksInPhase / ToastFadeTicks);

                    if (_toastTicksInPhase >= ToastFadeTicks)
                    {
                        _toastTimer.Stop();
                        IsToastVisible = false;
                    }

                    break;
            }
        }

        // ───────────────────────────── 语言 ─────────────────────────────

        [RelayCommand]
        private void SetLanguage(string? value)
        {
            var language = AppLanguages.FromSettingValue(value);

            _localizer.SetLanguage(language);

            // 只改语言：读当前设置再 Clone 后保存，别把并发/上限等其它字段冲成默认值
            PersistSettings();
            OnPropertyChanged(nameof(LanguageSettingValue));
        }

        private void OnLanguageChanged(object? sender, EventArgs e) => _post(RefreshLanguage);

        /// <summary>换语言后刷新所有 C# 侧派生文案（XAML 侧由资源字典负责）。</summary>
        public void RefreshLanguage()
        {
            var previousKind = SelectedFilter?.Kind;

            BuildFilterOptions(previousKind);

            BuildDefaultSelectionOptions(SelectedDefaultSelection?.Mode ?? DefaultSelectionMode.All);

            foreach (var package in Packages)
                package.RefreshLanguage();

            RenderStatus();
            RefreshTexMaxWarning();

            OnPropertyChanged(nameof(PackageCountText));
            OnPropertyChanged(nameof(LanguageSettingValue));
            OnPropertyChanged(nameof(SkippedTexLimitText));
            OnPropertyChanged(nameof(ComposeMp4Hint));
        }

        private void BuildFilterOptions(EntryKind? selected = null)
        {
            FilterOptions.Clear();
            FilterOptions.Add(new EntryKindFilter(_localizer.Get("gui.filter.all"), null));
            FilterOptions.Add(new EntryKindFilter(_localizer.Get("gui.filter.image"), EntryKind.Image));
            FilterOptions.Add(new EntryKindFilter(_localizer.Get("gui.filter.text"), EntryKind.Text));
            FilterOptions.Add(new EntryKindFilter(_localizer.Get("gui.filter.video"), EntryKind.Video));
            FilterOptions.Add(new EntryKindFilter(_localizer.Get("gui.filter.other"), EntryKind.Other));

            SelectedFilter = FilterOptions.FirstOrDefault(option => option.Kind == selected) ?? FilterOptions[0];
        }

        private void SetStatus(string key, params object?[] args)
        {
            _statusKey = key;
            _statusArgs = args;
            RenderStatus();
        }

        private void RenderStatus() => StatusText = _localizer.Format(_statusKey, _statusArgs);

        // ───────────────────────────── 加载 ─────────────────────────────

        public async Task HandleDroppedAsync(IReadOnlyList<string> paths)
        {
            var packages = new List<string>();

            foreach (var path in paths)
            {
                if (Directory.Exists(path))
                {
                    packages.AddRange(CollectPackages(path, Recursive));
                }
                else if (File.Exists(path) &&
                         string.Equals(Path.GetExtension(path), ".pkg", StringComparison.OrdinalIgnoreCase))
                {
                    packages.Add(path);
                }
            }

            await LoadAsync(packages);
        }

        public static IEnumerable<string> CollectPackages(string directory, bool recursive)
        {
            var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;

            return Directory.EnumerateFiles(directory, "*.pkg", option)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase);
        }

        public async Task LoadAsync(IEnumerable<string> paths)
        {
            var pending = paths
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(Path.GetFullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(path => Packages.All(existing => !string.Equals(existing.Path, path, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            if (pending.Count == 0)
            {
                SetStatus("gui.status.noNewPackages");

                return;
            }

            IsBusy = true;

            try
            {
                var loaded = 0;
                var failed = 0;

                foreach (var path in pending)
                {
                    SetStatus("gui.status.readingManifests", Path.GetFileName(path));

                    var package = await Task.Run(() => LoadPackage(path)).ConfigureAwait(true);

                    if (package == null)
                    {
                        failed++;
                        continue;
                    }

                    Packages.Add(package);
                    loaded++;
                }

                OnPropertyChanged(nameof(PackageCountText));
                OnPropertyChanged(nameof(HasPackages));

                if (SelectedPackage == null && Packages.Count > 0)
                    SelectedPackage = Packages[0];

                if (failed == 0)
                    SetStatus("gui.status.loaded", loaded);
                else
                    SetStatus("gui.status.loadedWithFailures", loaded, failed);

                ExportCommand.NotifyCanExecuteChanged();
            }
            finally
            {
                IsBusy = false;
            }
        }

        private PackageViewModel? LoadPackage(string path)
        {
            try
            {
                using var source = PackageFileSource.Open(path);

                var entries = new List<EntryViewModel>(source.Entries.Count);
                var selectionMode = SelectedDefaultSelection?.Mode ?? DefaultSelectionMode.All;
                var includeMaterialJson = IncludeMaterialJson;

                // 默认勾选只在这里注入一次；判定完全交给 Shared 规则（与 CLI 同一份实现），界面层不另写。
                foreach (var entry in source.Entries)
                {
                    entries.Add(new EntryViewModel(entry.FullPath, entry.Length, _localizer)
                    {
                        IsSelected = EntrySelectionRules.IsSelectedByDefault(entry.FullPath, selectionMode, includeMaterialJson)
                    });
                }

                string? title = null;

                try
                {
                    var projectEntry = source.FindEntry("project.json");

                    if (projectEntry != null && projectEntry.Length is > 0 and <= 4 * 1024 * 1024)
                    {
                        using var stream = source.OpenEntry(projectEntry);
                        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
                        using var document = System.Text.Json.JsonDocument.Parse(reader.ReadToEnd());

                        if (document.RootElement.TryGetProperty("title", out var titleElement) &&
                            titleElement.ValueKind == System.Text.Json.JsonValueKind.String)
                        {
                            title = titleElement.GetString();
                        }
                    }
                }
                catch
                {
                    // project.json 缺失/损坏不影响清单加载
                }

                return new PackageViewModel(path, title, entries, source.FileLength, _localizer);
            }
            catch (Exception ex)
            {
                var name = Path.GetFileName(path);

                _post(() => SetStatus("gui.status.readFailed", $"{name} — {ex.Message}"));

                return null;
            }
        }

        [RelayCommand]
        private async Task AddPackagesAsync()
        {
            var files = await _dialogs.PickPackagesAsync();
            await LoadAsync(files);
        }

        [RelayCommand]
        private async Task AddFolderAsync()
        {
            var folder = await _dialogs.PickFolderAsync(_localizer.Get("gui.dialog.pickPackageFolder"));

            if (folder == null)
                return;

            await LoadAsync(CollectPackages(folder, Recursive));
        }

        [RelayCommand]
        private void RemovePackage()
        {
            if (SelectedPackage == null)
                return;

            var removed = SelectedPackage;
            var index = Packages.IndexOf(removed);

            Packages.Remove(removed);
            removed.Detach();

            SelectedPackage = Packages.Count == 0
                ? null
                : Packages[Math.Min(index, Packages.Count - 1)];

            OnPropertyChanged(nameof(PackageCountText));
            OnPropertyChanged(nameof(HasPackages));
            ExportCommand.NotifyCanExecuteChanged();
        }

        [RelayCommand]
        private void ClearPackages()
        {
            Packages.Clear();
            VisibleEntries.Clear();
            SelectedPackage = null;
            OnPropertyChanged(nameof(PackageCountText));
            OnPropertyChanged(nameof(HasPackages));
            SetStatus("gui.status.cleared");
            ExportCommand.NotifyCanExecuteChanged();
        }

        // ───────────────────────────── 勾选与筛选 ─────────────────────────────

        // 全选/全不选/反选只作用于「当前筛选后可见条目」，不碰其它包，也不碰被筛掉的条目。
        [RelayCommand]
        private void SelectAll() => SetVisibleEntriesSelected(true);

        [RelayCommand]
        private void SelectNone() => SetVisibleEntriesSelected(false);

        [RelayCommand]
        private void InvertSelection()
        {
            if (SelectedPackage == null)
                return;

            foreach (var entry in VisibleEntries)
                entry.IsSelected = entry.IsSelected != true;

            SelectedPackage.RefreshSelectionState();
        }

        private void SetVisibleEntriesSelected(bool selected)
        {
            if (SelectedPackage == null)
                return;

            foreach (var entry in VisibleEntries)
                entry.IsSelected = selected;

            SelectedPackage.RefreshSelectionState();
        }

        partial void OnSelectedPackageChanged(PackageViewModel? value)
        {
            RefreshVisibleEntries();

            if (value == null)
                SelectedEntry = null;
        }

        partial void OnSelectedFilterChanged(EntryKindFilter value) => RefreshVisibleEntries();

        partial void OnSelectedEntryChanged(EntryViewModel? value) => _ = LoadPreviewAsync(value);

        public void RefreshVisibleEntries()
        {
            VisibleEntries.Clear();

            if (SelectedPackage == null)
                return;

            var kind = SelectedFilter.Kind;

            foreach (var entry in SelectedPackage.Entries)
            {
                if (kind == null || entry.Kind == kind)
                    VisibleEntries.Add(entry);
            }
        }

        private async Task LoadPreviewAsync(EntryViewModel? entry)
        {
            PreviewImage = null;
            PreviewText = null;
            PreviewNote = null;

            // 快速模式挂起预览：不读字节、不建 Bitmap，也不在导出中反复刷新
            if (FastMode)
            {
                PreviewNote = _localizer.Get("gui.preview.fastModeSuspended");
                return;
            }

            if (entry == null || SelectedPackage == null)
                return;

            var packagePath = SelectedPackage.Path;

            try
            {
                var data = await Task.Run(() => PreviewService.Load(packagePath, entry.FullPath, entry.Kind, _localizer))
                    .ConfigureAwait(true);

                PreviewText = data.Text;
                PreviewNote = data.Note;

                if (data.ImageBytes is {Length: > 0})
                {
                    using var stream = new MemoryStream(data.ImageBytes);
                    PreviewImage = new Bitmap(stream);
                }
            }
            catch (Exception ex)
            {
                PreviewNote = _localizer.Format("gui.preview.failed", ex.Message);
            }
        }

        // ───────────────────────────── 导出 ─────────────────────────────

        private bool CanExport() => !IsExporting && Packages.Any(package => package.SelectedCount > 0);

        partial void OnIsExportingChanged(bool value)
        {
            ExportCommand.NotifyCanExecuteChanged();
            PauseCommand.NotifyCanExecuteChanged();
            ResumeCommand.NotifyCanExecuteChanged();
            CancelCommand.NotifyCanExecuteChanged();
        }

        [RelayCommand(CanExecute = nameof(CanExport))]
        private async Task ExportAsync()
        {
            if (string.IsNullOrWhiteSpace(OutputDirectory))
            {
                SetStatus("gui.status.selectOutput");

                return;
            }

            var targets = Packages.Where(package => package.SelectedCount > 0).ToList();

            if (targets.Count == 0)
                return;

            IsExporting = true;
            IsBusy = true;
            IsPaused = false;
            ProgressValue = 0;
            ProgressText = string.Empty;
            SkippedTexLimit = 0;
            SetStatus("gui.status.exporting", targets.Count);

            _exportCancellation = new CancellationTokenSource();

            var options = new ExportOptions
            {
                OutputDirectory = OutputDirectory,
                Overwrite = Overwrite,
                Concurrency = Math.Clamp(Concurrency, 1, ConcurrencyMax),
                QueueCapacity = 16,
                WriteLog = true,
                WriteTexInfo = WriteTexInfo,
                WriteManifest = WriteManifest,
                RollbackOnCancel = false,
                PngCompressionLevel = PngCompressionLevel,
                CollectStats = true,
                FastMode = FastMode
            };

            options.SetTexMaxMegabytes(TexMaxMegabytes, TexLimits.GuiMaximumMegabytes);

            // 快速模式一定不转换 TEX（否则「快速」名不副实，也与「不逐条汇报」冲突）
            IEntryConverter? converter = ConvertTex && !FastMode ? new TexEntryConverter() : null;

            try
            {
                var queue = new ExportQueue(options, NullExportLog.Instance, converter);
                _queue = queue;

                queue.ProgressChanged += progress => _post(() => ApplyProgress(progress));
                queue.JobCompleted += result => _post(() => ApplyJobResult(result));

                ExportCommand.NotifyCanExecuteChanged();

                foreach (var package in targets)
                {
                    var selected = new HashSet<string>(
                        package.SelectedEntries().Select(entry => entry.FullPath),
                        StringComparer.Ordinal);

                    var directoryName = SafeDirectoryName(package);
                    var packageOutput = Path.Combine(OutputDirectory, directoryName);

                    // 逐条目勾选通过 selector 传入队列 —— GUI 不复制导出循环
                    await queue.EnqueueAsync(
                        package.Path,
                        packageOutput,
                        jobLogPath: null,
                        entrySelector: entry => selected.Contains(entry.FullPath),
                        cancellationToken: _exportCancellation.Token);
                }

                var summary = await queue.CompleteAsync();

                // 取消也算「没成功」：先说取消，否则「导出完成 0 个文件」会误导
                if (summary.Canceled > 0)
                    SetStatus("gui.status.canceled", summary.Succeeded, summary.Skipped, summary.Failed, summary.Canceled);
                else if (summary.IsSuccess)
                    SetStatus("gui.status.exportDone", summary.Succeeded, ByteSize.Format(summary.BytesWritten), summary.Duration.TotalSeconds);
                else
                    SetStatus("gui.status.exportDoneWithFailures", summary.Succeeded, summary.Skipped, summary.Failed, ByteSize.Format(summary.BytesWritten), summary.Duration.TotalSeconds);

                SkippedTexLimit = summary.SkippedTexLimit;

                // 导出后置：把包内的成品视频与 sounds/*.ogg 混成 MP4。失败只提示，不改导出结论。
                if (ComposeMp4 && summary.Canceled == 0)
                {
                    SetStatus("gui.status.composing");
                    ProgressText = _localizer.Get("gui.status.composing");

                    var composed = 0;
                    var composeSkipped = 0;
                    var composeFailed = 0;
                    string? firstFailure = null;

                    foreach (var package in targets)
                    {
                        var result = Mp4Composition.TryCompose(
                            package.Path,
                            Path.Combine(OutputDirectory, SafeDirectoryName(package)),
                            _exportCancellation?.Token ?? CancellationToken.None);

                        if (result.Success)
                            composed++;
                        else if (result.Skipped)
                            composeSkipped++;
                        else
                        {
                            composeFailed++;
                            firstFailure ??= result.Reason;
                        }
                    }

                    ProgressText = _localizer.Format("gui.status.composeDone", composed, composeSkipped, composeFailed);

                    if (composeFailed > 0)
                        ShowToast(_localizer.Format("gui.toast.composeFailed", composeFailed, firstFailure ?? string.Empty));
                }

                if (summary.Failed > 0)
                {
                    ProgressText = _localizer.Format("gui.status.exportFailedHint", summary.Failed);
                    ShowToast(_localizer.Format("gui.toast.exportFailed", summary.Failed));
                }

                ProgressValue = 100;
            }
            catch (OperationCanceledException)
            {
                SetStatus("gui.status.canceledPlain");
            }
            catch (Exception ex)
            {
                SetStatus("gui.status.exportFailed", ex.Message);
                ShowToast(_localizer.Format("gui.toast.exportError", ex.Message));
            }
            finally
            {
                if (_queue != null)
                {
                    await _queue.DisposeAsync();
                    _queue = null;
                }

                _exportCancellation?.Dispose();
                _exportCancellation = null;

                IsExporting = false;
                IsBusy = false;
                IsPaused = false;
                ExportCommand.NotifyCanExecuteChanged();
            }
        }

        private static string SafeDirectoryName(PackageViewModel package)
        {
            var candidate = package.Title ?? package.Name;

            if (SafePath.TryResolve(Path.GetTempPath(), candidate, out _, out _))
                return candidate;

            return FileNameSanitizer.Flatten(candidate);
        }

        private void ApplyProgress(ExportProgress progress)
        {
            if (progress.PackagesTotal <= 0)
            {
                ProgressText = _localizer.Get("gui.progress.preparing");
                ProgressValue = 0;

                return;
            }

            // 快速模式不推逐条进度，只保留包级进度
            if (FastMode)
            {
                ProgressText = _localizer.Format("gui.progress.fastMode",
                    Math.Min(progress.PackagesDone + 1, progress.PackagesTotal),
                    progress.PackagesTotal);

                ProgressValue = progress.PackagesDone * 100.0 / progress.PackagesTotal;

                return;
            }

            var current = progress.CurrentEntry ?? _localizer.Get("gui.progress.preparing");

            ProgressText = _localizer.Format("gui.progress.package",
                Math.Min(progress.PackagesDone + 1, progress.PackagesTotal),
                progress.PackagesTotal,
                current);

            ProgressValue = (progress.PackagesDone + progress.EntryFraction) * 100.0 / progress.PackagesTotal;
        }

        private void ApplyJobResult(ExportJobResult result)
        {
            var name = Path.GetFileName(result.PackagePath);

            ProgressText = _localizer.Format("gui.progress.job", name, result.Succeeded, result.Skipped, result.Failed);
        }

        [RelayCommand(CanExecute = nameof(IsExporting))]
        private void Pause()
        {
            _queue?.Control.Pause();
            IsPaused = true;
            SetStatus("gui.status.paused");
        }

        [RelayCommand(CanExecute = nameof(IsExporting))]
        private void Resume()
        {
            _queue?.Control.Resume();
            IsPaused = false;
            SetStatus("gui.status.resumed");
        }

        [RelayCommand(CanExecute = nameof(IsExporting))]
        private void Cancel()
        {
            _queue?.Control.Cancel();
            SetStatus("gui.status.canceling");
        }

        [RelayCommand]
        private async Task ChooseOutputAsync()
        {
            var folder = await _dialogs.PickFolderAsync(_localizer.Get("gui.dialog.pickOutputFolder"));

            if (folder != null)
            {
                OutputDirectory = folder;
                SetStatus("gui.status.outputSet", folder);
            }
        }

        [RelayCommand]
        private void RevealOutput()
        {
            if (Directory.Exists(OutputDirectory))
                _dialogs.RevealInFileManager(OutputDirectory);
            else
                SetStatus("gui.status.outputNotCreated");
        }

        [RelayCommand]
        private Task ShowAboutAsync() => _dialogs.ShowAboutAsync();

        public void Dispose()
        {
            PersistSettings();

            _toastTimer.Stop();
            _settingsSaveTimer.Stop();

            _localizer.LanguageChanged -= OnLanguageChanged;

            _exportCancellation?.Cancel();
            _exportCancellation?.Dispose();
            _exportCancellation = null;

            PreviewImage = null;
        }
    }

    public sealed class EntryKindFilter
    {
        public EntryKindFilter(string name, EntryKind? kind)
        {
            Name = name;
            Kind = kind;
        }

        public string Name { get; }
        public EntryKind? Kind { get; }

        public override string ToString() => Name;
    }

    /// <summary>默认勾选模式的下拉项（文案随语言重建，Mode 是唯一语义）。</summary>
    public sealed class DefaultSelectionOption
    {
        public DefaultSelectionOption(string name, DefaultSelectionMode mode)
        {
            Name = name;
            Mode = mode;
        }

        public string Name { get; }
        public DefaultSelectionMode Mode { get; }

        public override string ToString() => Name;
    }
}
