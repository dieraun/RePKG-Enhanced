// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 包浏览工作区：包列表、条目列表、筛选与勾选、pkg 清单加载。
// 预览模式与解包模式各持有一份实例，互不共享选择与筛选状态（T7 四栏导航）。
// 这里没有导出循环：导出仍由解包模式交给 RePKG.Shared 的 ExportQueue。

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RePKG.Application.Package;
using RePKG.Application.Texture;
using RePKG.Core.Package;
using RePKG.Gui.Services;
using RePKG.Shared.Catalog;
using RePKG.Shared.Localization;

namespace RePKG.Gui.ViewModels
{
    public abstract partial class PackageModeViewModel : ObservableObject, IDisposable
    {
        private readonly IDialogService _dialogs;
        private readonly Action<Action> _post;
        private string _statusKey = "gui.status.ready";
        private object?[] _statusArgs = Array.Empty<object?>();
        private CancellationTokenSource? _searchDebounceCts;
        private int _searchDebounceVersion;

        /// <summary>O3：搜索框防抖窗口（毫秒）；连续击键只在停顿后全量过滤一次。</summary>
        internal const int SearchDebounceMilliseconds = 140;

        protected PackageModeViewModel(IDialogService dialogs, ILocalizer localizer, Action<Action> post)
        {
            _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
            Localizer = localizer ?? throw new ArgumentNullException(nameof(localizer));
            _post = post ?? (action => Avalonia.Threading.Dispatcher.UIThread.Post(action));

            FilterOptions = new ObservableCollection<EntryKindFilter>();
            BuildFilterOptions();
        }

        public ILocalizer Localizer { get; }

        public ObservableCollection<PackageViewModel> Packages { get; } = new();

        public RangeObservableCollection<EntryViewModel> VisibleEntries { get; } = new();

        public ObservableCollection<EntryKindFilter> FilterOptions { get; }

        [ObservableProperty]
        private PackageViewModel? _selectedPackage;

        [ObservableProperty]
        private EntryViewModel? _selectedEntry;

        [ObservableProperty]
        private EntryKindFilter _selectedFilter = null!;

        [ObservableProperty]
        private bool _recursive = true;

        [ObservableProperty]
        private string _statusText = string.Empty;

        [ObservableProperty]
        private bool _isBusy;

        /// <summary>当前侧栏搜索关键字（按完整条目路径、不区分大小写过滤）。</summary>
        [ObservableProperty]
        private string _searchText = string.Empty;

        partial void OnSearchTextChanged(string value) => ScheduleSearchRefresh();

        private void ScheduleSearchRefresh()
        {
            var version = Interlocked.Increment(ref _searchDebounceVersion);
            _searchDebounceCts?.Cancel();
            _searchDebounceCts?.Dispose();

            var cts = new CancellationTokenSource();
            _searchDebounceCts = cts;
            _ = DebounceSearchRefreshAsync(version, cts.Token);
        }

        private async Task DebounceSearchRefreshAsync(int version, CancellationToken token)
        {
            try
            {
                await Task.Delay(SearchDebounceMilliseconds, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            _post(() =>
            {
                if (token.IsCancellationRequested || version != Volatile.Read(ref _searchDebounceVersion))
                    return;

                RefreshVisibleEntries();
            });
        }

        private void CancelPendingSearchRefresh()
        {
            Interlocked.Increment(ref _searchDebounceVersion);
            var pending = _searchDebounceCts;
            _searchDebounceCts = null;
            pending?.Cancel();
            pending?.Dispose();
        }

        protected IDialogService Dialogs => _dialogs;

        protected Action<Action> Post => _post;

        public string PackageCountText => Localizer.Format("gui.packageCount", Packages.Count);

        public bool HasPackages => Packages.Count > 0;

        /// <summary>加载 pkg 时使用的默认勾选模式（预览模式固定全选，只关心文件树）。</summary>
        protected virtual DefaultSelectionMode SelectionMode => DefaultSelectionMode.All;

        protected virtual bool IncludeMaterialJsonForSelection => false;

        /// <summary>条目选中变化后的扩展点（预览模式用它按需加载预览）。</summary>
        protected virtual void OnEntrySelected(EntryViewModel? entry)
        {
        }

        /// <summary>包集合变化后的扩展点（解包模式用它刷新导出按钮可用性）。</summary>
        protected virtual void OnPackagesChanged()
        {
        }

        /// <summary>B4：某个包内部的选中数变化后的扩展点（解包模式用它刷新摘要与导出按钮）。</summary>
        protected virtual void OnSelectionChanged(PackageViewModel package)
        {
        }

        private void AttachPackage(PackageViewModel package)
        {
            package.SelectionChanged += OnContainedPackageSelectionChanged;
        }

        private void DetachPackage(PackageViewModel package)
        {
            package.SelectionChanged -= OnContainedPackageSelectionChanged;
            package.Detach();
        }

        private void OnContainedPackageSelectionChanged(object? sender, EventArgs e)
        {
            if (sender is PackageViewModel package)
                OnSelectionChanged(package);
        }

        public async Task HandleDroppedAsync(IReadOnlyList<string> paths)
        {
            var packages = new List<string>();
            var files = new List<string>();

            foreach (var path in paths)
            {
                if (Directory.Exists(path))
                {
                    packages.AddRange(CollectPackages(path, Recursive));
                }
                else if (File.Exists(path))
                {
                    if (string.Equals(Path.GetExtension(path), ".pkg", StringComparison.OrdinalIgnoreCase))
                        packages.Add(path);
                    else
                        files.Add(path);
                }
            }

            if (packages.Count > 0 || files.Count == 0)
                await LoadAsync(packages);

            if (files.Count > 0)
                await OnDroppedFilesAsync(files);
        }

        /// <summary>
        /// 拖入的非 pkg 文件（P0-3）：预览模式把它们当独立文件打开；其它模式默认提示不支持，
        /// 不再静默忽略。
        /// </summary>
        protected virtual Task OnDroppedFilesAsync(IReadOnlyList<string> files)
        {
            foreach (var file in files)
                SetStatus("gui.status.unsupportedFile", Path.GetFileName(file));

            return Task.CompletedTask;
        }

        public static IEnumerable<string> CollectPackages(string directory, bool recursive)
        {
            // B13：单个不可访问子目录不能拖垮整批；跳过重解析点（junction/符号链接）避免成环反复枚举。
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = recursive,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
                MatchCasing = MatchCasing.CaseInsensitive,
                ReturnSpecialDirectories = false
            };

            return Directory.EnumerateFiles(directory, "*.pkg", options)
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
                SetStatus("gui.status.readingManifests", $"{pending.Count}");

                // O5：清单/条目表解析是磁盘与 TEX 头探测开销，按输入顺序保存结果槽，后台最多 4 路并行读取。
                // UI 集合仍只在当前（UI）线程按输入顺序回填，保持列表顺序、SelectedPackage 与失败隔离语义。
                var results = new PackageViewModel?[pending.Count];
                var degree = Math.Min(4, Math.Max(1, Environment.ProcessorCount));

                await Parallel.ForEachAsync(
                    Enumerable.Range(0, pending.Count),
                    new ParallelOptions { MaxDegreeOfParallelism = degree },
                    (index, _) =>
                    {
                        results[index] = LoadPackage(pending[index]);
                        return ValueTask.CompletedTask;
                    }).ConfigureAwait(true);

                foreach (var package in results)
                {
                    if (package == null)
                    {
                        failed++;
                        continue;
                    }

                    // 加载期间用户可能已手动加入/移除了同名路径：按绝对路径去重，不覆盖用户操作。
                    if (Packages.Any(existing => string.Equals(existing.Path, package.Path, StringComparison.OrdinalIgnoreCase)))
                        continue;

                    AttachPackage(package);
                    Packages.Add(package);
                    loaded++;

                    OnPropertyChanged(nameof(PackageCountText));
                    OnPropertyChanged(nameof(HasPackages));
                    SetStatus("gui.status.loadingProgress", loaded, pending.Count);
                }

                OnPropertyChanged(nameof(PackageCountText));
                OnPropertyChanged(nameof(HasPackages));

                if (SelectedPackage == null && Packages.Count > 0)
                    SelectedPackage = Packages[0];

                if (failed == 0)
                    SetStatus("gui.status.loaded", loaded);
                else
                    SetStatus("gui.status.loadedWithFailures", loaded, failed);

                OnPackagesChanged();
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>
        /// 条目分类：扩展名 + TEX 头部视频贴图标记。
        /// 只对 .tex 多读 28 字节头部；读取失败按图片处理（坏包不应让清单打不开）。
        /// </summary>
        private static EntryKind ClassifyEntry(PackageFileSource source, PackageEntry entry)
        {
            var kind = EntryKinds.Classify(entry.FullPath);

            if (kind != EntryKind.Image || !EntryKinds.IsTexExtension(entry.FullPath))
                return kind;

            try
            {
                using var stream = source.OpenEntry(entry);

                return VideoTextureProbe.TryRead(stream, out var isVideoTexture) && isVideoTexture
                    ? EntryKind.Video
                    : kind;
            }
            catch (IOException)
            {
                return kind;
            }
            catch (InvalidDataException)
            {
                return kind;
            }
        }

        private PackageViewModel? LoadPackage(string path)
        {
            try
            {
                using var source = PackageFileSource.Open(path);

                var entries = new List<EntryViewModel>(source.Entries.Count);
                var selectionMode = SelectionMode;
                var includeMaterialJson = IncludeMaterialJsonForSelection;

                foreach (var entry in source.Entries)
                {
                    entries.Add(new EntryViewModel(entry.FullPath, entry.Length, Localizer, entry.Offset,
                        ClassifyEntry(source, entry))
                    {
                        IsSelected = EntrySelectionRules.IsSelectedByDefault(entry.FullPath, selectionMode, includeMaterialJson)
                    });
                }

                string? title = null;
                string? author = null;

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

                        if (document.RootElement.TryGetProperty("author", out var authorElement) &&
                            authorElement.ValueKind == System.Text.Json.JsonValueKind.String)
                        {
                            author = authorElement.GetString();
                        }
                    }
                }
                catch
                {
                    // project.json 缺失/损坏不影响清单加载
                }

                return new PackageViewModel(path, title, entries, source.FileLength, Localizer, author,
                    File.GetLastWriteTime(path));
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
            var folder = await _dialogs.PickFolderAsync(Localizer.Get("gui.dialog.pickPackageFolder"));

            if (folder == null)
                return;

            try
            {
                await LoadAsync(CollectPackages(folder, Recursive));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                ReportReadFailure($"{Path.GetFileName(folder)} — {ex.Message}");
            }
        }

        [RelayCommand]
        private void RemovePackage()
        {
            if (SelectedPackage == null)
                return;

            var removed = SelectedPackage;
            var index = Packages.IndexOf(removed);

            Packages.Remove(removed);
            DetachPackage(removed);

            SelectedPackage = Packages.Count == 0
                ? null
                : Packages[Math.Min(index, Packages.Count - 1)];

            OnPropertyChanged(nameof(PackageCountText));
            OnPropertyChanged(nameof(HasPackages));
            OnPackagesChanged();
        }

        [RelayCommand]
        private void ClearPackages()
        {
            foreach (var package in Packages)
                DetachPackage(package);

            Packages.Clear();
            VisibleEntries.Clear();
            SelectedPackage = null;
            OnPropertyChanged(nameof(PackageCountText));
            OnPropertyChanged(nameof(HasPackages));
            SetStatus("gui.status.cleared");
            OnPackagesChanged();
        }

        [RelayCommand]
        private void SelectAll() => SetVisibleEntriesSelected(true);

        [RelayCommand]
        private void SelectNone() => SetVisibleEntriesSelected(false);

        [RelayCommand]
        private void InvertSelection()
        {
            if (SelectedPackage == null)
                return;

            // 整个可见集合一次批量修改，只重算一次包级三态，避免逐条全表扫描的 O(n²)。
            SelectedPackage.ApplySelectionBatch(VisibleEntries, entry => entry.IsSelected = entry.IsSelected != true);
        }

        private void SetVisibleEntriesSelected(bool selected)
        {
            if (SelectedPackage == null)
                return;

            SelectedPackage.ApplySelectionBatch(VisibleEntries, entry => entry.IsSelected = selected);
        }

        partial void OnSelectedPackageChanged(PackageViewModel? value)
        {
            OnPackageSelectionChanged(value);
            RefreshVisibleEntries();

            if (value == null)
                SelectedEntry = null;
        }

        partial void OnSelectedFilterChanged(EntryKindFilter value) => RefreshVisibleEntries();

        partial void OnSelectedEntryChanged(EntryViewModel? value) => OnEntrySelected(value);

        public void RefreshVisibleEntries()
        {
            if (SelectedPackage == null)
            {
                VisibleEntries.ReplaceAll(Array.Empty<EntryViewModel>());
                return;
            }

            var kind = SelectedFilter.Kind;
            var visible = new List<EntryViewModel>();

            foreach (var entry in SelectedPackage.Entries)
            {
                if ((kind == null || entry.Kind == kind) && IsEntryVisible(entry))
                    visible.Add(entry);
            }

            // 一次性替换并只发一次 Reset，替代 Clear + 逐条 Add 的 N 次集合通知。
            VisibleEntries.ReplaceAll(visible);
        }

        /// <summary>包选择变化的扩展点（预览模式用它重建文件树）。</summary>
        protected virtual void OnPackageSelectionChanged(PackageViewModel? package)
        {
        }

        /// <summary>条目可见性的扩展点（预览模式用它把文件树选中节点作为第二层过滤）。</summary>
        protected virtual bool IsEntryVisible(EntryViewModel entry)
        {
            var keyword = SearchText?.Trim();
            return string.IsNullOrEmpty(keyword)
                   || entry.FullPath.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        protected void SetStatus(string key, params object?[] args)
        {
            _statusKey = key;
            _statusArgs = args;
            RenderStatus();
        }

        /// <summary>把拖放/目录枚举等命令边界的失败显示到当前页状态栏（可随语言刷新）。</summary>
        public void ReportReadFailure(string detail) => SetStatus("gui.status.readFailed", detail);

        protected void RenderStatus() => StatusText = Localizer.Format(_statusKey, _statusArgs);

        /// <summary>换语言后刷新筛选档、包与状态文案；扩展文案由派生类补充。</summary>
        public virtual void RefreshLanguage()
        {
            var previousKind = SelectedFilter?.Kind;

            BuildFilterOptions(previousKind);

            foreach (var package in Packages)
                package.RefreshLanguage();

            RenderStatus();
            OnPropertyChanged(nameof(PackageCountText));
            OnPropertyChanged(nameof(StatusText));
        }

        protected void BuildFilterOptions(EntryKind? selected = null)
        {
            FilterOptions.Clear();
            // v4 D2：预览侧栏按 全部 / 图片 / 视频 / 文本 / 音频 / 其它 排列；Unpack 仍显示完整名称。
            FilterOptions.Add(new EntryKindFilter(Localizer.Get("gui.filter.all"), null, Localizer.Get("gui.filter.allShort")));
            FilterOptions.Add(new EntryKindFilter(Localizer.Get("gui.filter.image"), EntryKind.Image));
            FilterOptions.Add(new EntryKindFilter(Localizer.Get("gui.filter.video"), EntryKind.Video));
            FilterOptions.Add(new EntryKindFilter(Localizer.Get("gui.filter.text"), EntryKind.Text));
            FilterOptions.Add(new EntryKindFilter(Localizer.Get("gui.filter.audio"), EntryKind.Audio));
            FilterOptions.Add(new EntryKindFilter(Localizer.Get("gui.filter.other"), EntryKind.Other));

            SelectedFilter = FilterOptions.FirstOrDefault(option => option.Kind == selected) ?? FilterOptions[0];
        }

        public virtual void Dispose()
        {
            CancelPendingSearchRefresh();

            foreach (var package in Packages)
                DetachPackage(package);

            Packages.Clear();
            VisibleEntries.Clear();
        }
    }

    /// <summary>条目筛选下拉项（文案随语言重建，Kind 是唯一语义）。</summary>
    public sealed class EntryKindFilter
    {
        public EntryKindFilter(string name, EntryKind? kind, string? shortName = null)
        {
            Name = name;
            ShortName = shortName ?? name;
            Kind = kind;
        }

        public string Name { get; }
        public string ShortName { get; }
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
