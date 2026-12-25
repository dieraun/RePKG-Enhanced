// 基于 notscuffed/RePKG (MIT) 二次修改 —— 重写文件（RePKG-Enhanced）
// 预览模式：包列表 + 文件树 + 条目表 + 按需预览。
// 预览上限对每个条目生效；TEX 在解析阶段挑选装得下的最低 mipmap，并受 512 MB 解码预算约束。
// 预览序号 + CancellationToken 保证快速连点只显示最后一次结果。

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RePKG.Application.Texture.Decoding;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RePKG.Gui.Services;
using RePKG.Shared.Export;
using RePKG.Shared.IO;
using RePKG.Shared.Localization;
using RePKG.Shared.Settings;

namespace RePKG.Gui.ViewModels
{
    public sealed partial class PreviewModeViewModel : PackageModeViewModel
    {
        private readonly SettingsStore _settings;
        private bool _suspendSettingsSave = true;
        private Bitmap? _previewImage;
        private CancellationTokenSource? _previewCts;
        private int _previewVersion;
        private bool _rebuildingTree;
        private byte[]? _framePng;
        private byte[]? _previewBytes;
        private string? _standalonePath;
        private readonly PreviewCache _previewCache = new();
        private readonly PreviewPackageSourceCache _packageSources = new();

        /// <summary>缓存命中/未命中计数（只用于诊断与回归测试，不参与业务逻辑）。</summary>
        internal int PreviewCacheHits { get; private set; }
        internal int PreviewCacheMisses { get; private set; }
        internal int PreviewCacheEntries => _previewCache.Count;

        public PreviewModeViewModel(IDialogService dialogs, ILocalizer localizer, Action<Action> post)
            : this(dialogs, localizer, SettingsStore.InMemory(), post)
        {
        }

        public PreviewModeViewModel(
            IDialogService dialogs,
            ILocalizer localizer,
            SettingsStore settings,
            Action<Action> post)
            : base(dialogs, localizer, post)
        {
            _settings = settings ?? SettingsStore.InMemory();

            var saved = _settings.Load();

            PreviewMaxMegabytes = TexLimits.NormalizeMegabytes(
                saved.PreviewMaxMegabytes,
                TexLimits.GuiMaximumMegabytes);

            PreviewQualityModeIndex = (int) MipmapSelectionPolicy.Parse(saved.PreviewQualityMode);

            _suspendSettingsSave = false;
        }

        /// <summary>预览上限（MB）：与解包的单条 TEX 上限独立，默认 300，硬顶 2048。</summary>
        [ObservableProperty]
        private int _previewMaxMegabytes = TexLimits.DefaultMegabytes;

        partial void OnPreviewMaxMegabytesChanged(int value)
        {
            PersistSettings();

            if (!_suspendSettingsSave && !FastMode && SelectedEntry != null)
                _ = LoadPreviewAsync(SelectedEntry);
        }

        /// <summary>预览画质下拉框下标：0 自适应，1 高质量，2 中质量，3 超快速。</summary>
        [ObservableProperty]
        private int _previewQualityModeIndex;

        private PreviewQualityMode QualityMode =>
            (PreviewQualityMode) Math.Clamp(PreviewQualityModeIndex, 0, 3);

        private int _viewportWidth;
        private int _viewportHeight;

        partial void OnPreviewQualityModeIndexChanged(int value)
        {
            PersistSettings();

            if (!_suspendSettingsSave && !FastMode && SelectedEntry != null)
                _ = LoadPreviewAsync(SelectedEntry);
        }

        /// <summary>
        /// 预览区的实际像素尺寸（已乘 RenderScaling）：自适应档位据此挑最接近的 mipmap。
        /// 尺寸变化超过 10% 才重载，避免拖动分栏时疯狂重解码。
        /// </summary>
        public void UpdatePreviewViewport(int width, int height)
        {
            if (width <= 0 || height <= 0)
                return;

            var changed = Math.Abs(width - _viewportWidth) > _viewportWidth * 0.1
                          || Math.Abs(height - _viewportHeight) > _viewportHeight * 0.1;

            _viewportWidth = width;
            _viewportHeight = height;

            if (!changed || _suspendSettingsSave || FastMode || SelectedEntry == null)
                return;

            if (QualityMode == PreviewQualityMode.Auto)
                _ = LoadPreviewAsync(SelectedEntry);
        }

        /// <summary>预览是否正在加载（低档位/大贴图时给用户可见提示；切换条目会取消上一次）。</summary>
        [ObservableProperty]
        private bool _isPreviewLoading;

        /// <summary>当前预览图像的原始字节：放大查看时自行解码，避免复用到会被替换释放的 Bitmap。</summary>
        public byte[]? PreviewImageBytes => _previewBytes;

        public string ZoomTitle => Localizer.Format("gui.preview.zoomTitle",
            SelectedEntry?.FullPath ?? string.Empty);

        /// <summary>放大视图底部的操作提示（G3：拖动平移、滚轮缩放、双击切换、Esc 关闭）。</summary>
        public string ZoomControlsHint => Localizer.Get("gui.preview.zoomControls");

        private void PersistSettings()
        {
            if (_suspendSettingsSave)
                return;

            var settings = _settings.Load().Clone();
            settings.PreviewMaxMegabytes = TexLimits.NormalizeMegabytes(PreviewMaxMegabytes, TexLimits.GuiMaximumMegabytes);
            settings.PreviewQualityMode = MipmapSelectionPolicy.ToSettingValue(QualityMode);
            _settings.Save(settings);
        }

        [ObservableProperty]
        private string? _previewText;

        [ObservableProperty]
        private string? _previewNote;

        [ObservableProperty]
        private string? _previewDetails;

        [ObservableProperty]
        private string? _entryInfoText;

        [ObservableProperty]
        private string? _packageInfoText;

        /// <summary>当前预览是否是视频首帧封面（P0-3：只给封面，不做内联播放）。</summary>
        [ObservableProperty]
        private bool _hasVideoCover;

        /// <summary>首帧能否导出成 PNG（待确认：只有独立文件才有同目录可写，包内条目暂不导出）。</summary>
        [ObservableProperty]
        private bool _canExportFirstFrame;

        [ObservableProperty]
        private bool _fastMode;

        public ObservableCollection<PreviewTreeNode> TreeNodes { get; } = new();

        [ObservableProperty]
        private PreviewTreeNode? _selectedNode;

        // —— 石墨画廊画布壳属性（只读展示，不改预览解码逻辑） ——
        public bool HasSelectedEntry => SelectedEntry != null;
        public bool HasTreeNodes => TreeNodes.Count > 0;

        public string CanvasTitle => SelectedEntry != null
            ? (SelectedPackage?.DisplayName ?? string.Empty) + "  ›  " + SelectedEntry.FullPath
            : Localizer.IsChinese ? "预览 · 尚未选择条目" : "Preview · No item selected";

        public string CanvasBadge
        {
            get
            {
                if (SelectedEntry == null) return string.Empty;
                var ext = Path.GetExtension(SelectedEntry.FullPath).TrimStart('.').ToUpperInvariant();
                return string.IsNullOrEmpty(ext) ? "FILE" : ext;
            }
        }

        public string CanvasMetaText => SelectedEntry == null ? string.Empty : SelectedEntry.LengthText + " · " + SelectedEntry.KindText;

        public string CanvasPathText => SelectedEntry?.FullPath ?? string.Empty;

        public string CanvasEmptyHint => Localizer.IsChinese
            ? "将 .pkg 拖到这里，或在左侧添加并选择条目"
            : "Drop a .pkg here, or add one and choose an item on the left";

        public string PreviewOptionsText => Localizer.IsChinese ? "预览选项" : "Preview options";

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

        /// <summary>
        /// A4：放大窗口的「上一张 / 下一张」。只在同筛选内的图片条目之间移动，
        /// 视频贴图、音频、文本一律跳过；到边界返回 null 表示没有可去的那一张。
        /// </summary>
        public EntryViewModel? FindNeighbourImage(int direction)
        {
            if (direction == 0 || SelectedEntry == null)
                return null;

            var step = Math.Sign(direction);
            var index = VisibleEntries.IndexOf(SelectedEntry);

            if (index < 0)
                return null;

            for (var i = index + step; i >= 0 && i < VisibleEntries.Count; i += step)
            {
                if (VisibleEntries[i].Kind == EntryKind.Image)
                    return VisibleEntries[i];
            }

            return null;
        }

        /// <summary>A4：切换到上一张 / 下一张图片；没有目标时什么都不做。</summary>
        public bool GoToNeighbourImage(int direction)
        {
            var target = FindNeighbourImage(direction);

            if (target == null)
                return false;

            SelectedEntry = target;

            return true;
        }

        protected override void OnPackageSelectionChanged(PackageViewModel? package)
        {
            // O3：BuildTree 内部不再自行刷新列表，由基类 OnSelectedPackageChanged 统一刷新一次，切包不再重建两遍。
            BuildTree(refreshVisible: false);
            NotifyCanvasShell();
        }

        private void NotifyCanvasShell()
        {
            OnPropertyChanged(nameof(HasSelectedEntry));
            OnPropertyChanged(nameof(CanvasTitle));
            OnPropertyChanged(nameof(CanvasBadge));
            OnPropertyChanged(nameof(CanvasMetaText));
            OnPropertyChanged(nameof(CanvasPathText));
        }

        protected override bool IsEntryVisible(EntryViewModel entry)
        {
            if (!base.IsEntryVisible(entry))
                return false;

            if (SelectedNode == null || string.IsNullOrEmpty(SelectedNode.FullPath))
                return true;

            var prefix = SelectedNode.FullPath.TrimEnd('/') + "/";

            return entry.FullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        partial void OnSelectedNodeChanged(PreviewTreeNode? value)
        {
            if (_rebuildingTree)
                return;

            SelectedEntry = null;
            RefreshVisibleEntries();
        }

        protected override void OnEntrySelected(EntryViewModel? entry)
        {
            UpdateInfo();
            NotifyCanvasShell();
            _ = LoadPreviewAsync(entry);
        }

        partial void OnFastModeChanged(bool value)
        {
            if (value)
            {
                CancelPendingPreview();
                PreviewImage = null;
                PreviewText = null;
                PreviewDetails = null;
                _framePng = null;
                _previewBytes = null;
                HasVideoCover = false;
                CanExportFirstFrame = false;
                // O8：放大镜监听 PreviewImageBytes；快速模式暂停预览时清空载荷，旧图窗口随之关闭。
                OnPropertyChanged(nameof(PreviewImageBytes));
                PreviewNote = Localizer.Get("gui.preview.fastModeSuspended");
            }
            else if (SelectedEntry != null)
            {
                _ = LoadPreviewAsync(SelectedEntry);
            }
        }

        public async Task LoadPreviewAsync(EntryViewModel? entry)
        {
            var version = ++_previewVersion;

            _previewCts?.Cancel();
            _previewCts?.Dispose();
            _previewCts = null;

            PreviewImage = null;
            PreviewText = null;
            PreviewNote = null;
            PreviewDetails = null;
            _framePng = null;
            _previewBytes = null;
            OnPropertyChanged(nameof(PreviewImageBytes));
            _standalonePath = null;
            HasVideoCover = false;
            CanExportFirstFrame = false;

            UpdateInfo();

            if (FastMode)
            {
                PreviewNote = Localizer.Get("gui.preview.fastModeSuspended");
                return;
            }

            if (entry == null || SelectedPackage == null)
                return;

            var cts = new CancellationTokenSource();
            _previewCts = cts;
            var token = cts.Token;
            var packagePath = SelectedPackage.Path;
            var standalone = SelectedPackage.IsStandalone;
            var maxBytes = TexLimits.BytesFromMegabytes(PreviewMaxMegabytes, TexLimits.GuiMaximumMegabytes);
            var qualityMode = QualityMode;
            var viewportWidth = _viewportWidth;
            var viewportHeight = _viewportHeight;
            var sourceLength = 0L;
            var sourceWriteTicks = 0L;
            try
            {
                var sourceInfo = new FileInfo(packagePath);
                if (sourceInfo.Exists)
                {
                    sourceLength = sourceInfo.Length;
                    sourceWriteTicks = sourceInfo.LastWriteTimeUtc.Ticks;
                }
            }
            catch (Exception)
            {
                // 拿不到文件戳时按 0 处理，只失去缓存复用，不影响预览。
            }

            // 预览 A → B → A：成功载荷按完整解码参数 + 源文件戳缓存；O7：语言不进键，切语言仍可复用同一份图片字节。
            var cacheKey = new PreviewCacheKey(
                SelectedPackage, entry, entry.FullPath, standalone, sourceLength, sourceWriteTicks,
                maxBytes, qualityMode, viewportWidth, viewportHeight);

            IsPreviewLoading = true;

            try
            {
                PreviewData data;
                Bitmap? decodedBitmap = null;

                if (_previewCache.TryGet(cacheKey, out var cached))
                {
                    PreviewCacheHits++;
                    data = cached;
                }
                else
                {
                    PreviewCacheMisses++;
                    var entryFullPath = entry.FullPath;
                    var entryKind = entry.Kind;
                    var loaded = await Task.Run(
                            () =>
                            {
                                PreviewData loadedData;

                                if (standalone)
                                {
                                    loadedData = PreviewService.LoadStandalone(packagePath, entryKind, Localizer, maxBytes,
                                        PreviewService.PreviewDecodeBudgetBytes, token, qualityMode, viewportWidth, viewportHeight);
                                }
                                else
                                {
                                    // 性能优化：同一包连续预览复用已解析的包源，省掉每次点选都重新读条目表 + 建索引。
                                    using var lease = _packageSources.Acquire(packagePath, sourceLength, sourceWriteTicks);

                                    loadedData = lease != null
                                        ? PreviewService.Load(lease.Source, entryFullPath, entryKind, Localizer, maxBytes,
                                            PreviewService.PreviewDecodeBudgetBytes, token, qualityMode, viewportWidth, viewportHeight)
                                        : PreviewService.Load(packagePath, entryFullPath, entryKind, Localizer, maxBytes,
                                            PreviewService.PreviewDecodeBudgetBytes, token, qualityMode, viewportWidth, viewportHeight);
                                }

                                // Windows（Avalonia/Skia）下大图 PNG/Skia 解码要几十到上百毫秒，放在 UI 线程会卡住
                                // 窗口重绘与输入；Bitmap 本身不可变，在同一个后台任务里顺带构造，回到 UI 线程只做赋值。
                                Bitmap? bitmap = null;

                                if (loadedData.ImageBytes is {Length: > 0} bytes)
                                {
                                    using var stream = new MemoryStream(bytes);
                                    bitmap = new Bitmap(stream);
                                }

                                return (Data: loadedData, Bitmap: bitmap);
                            },
                            token)
                        .ConfigureAwait(true);

                    data = loaded.Data;
                    decodedBitmap = loaded.Bitmap;
                }

                if (version != _previewVersion || token.IsCancellationRequested)
                {
                    decodedBitmap?.Dispose();
                    return;
                }

                if (!_previewCache.TryGet(cacheKey, out _))
                    _previewCache.Add(cacheKey, data);

                _framePng = data.FramePng;
                _standalonePath = standalone ? packagePath : null;
                HasVideoCover = data.FramePng != null;
                CanExportFirstFrame = data.FramePng != null && _standalonePath != null;

                PreviewText = data.Text;
                PreviewNote = data.Note;
                PreviewDetails = data.DescribeDetails(Localizer);

                if (data.ImageBytes is {Length: > 0})
                {
                    var imageBytes = data.ImageBytes;

                    if (decodedBitmap == null)
                    {
                        // 缓存命中：字节已解码过，仍走原有同步路径（语言刷新/回看同一张图时保持同步完成语义）。
                        using var stream = new MemoryStream(imageBytes);
                        decodedBitmap = new Bitmap(stream);
                    }

                    _previewBytes = imageBytes;
                    OnPropertyChanged(nameof(PreviewImageBytes));
                    PreviewImage = decodedBitmap;
                }
            }
            catch (OperationCanceledException)
            {
                // 被更新的选择取代，不显示任何错误。
            }
            catch (Exception ex)
            {
                if (version == _previewVersion)
                    PreviewNote = Localizer.Format("gui.preview.failed", ex.Message);
            }
            finally
            {
                if (version == _previewVersion)
                    IsPreviewLoading = false;

                if (ReferenceEquals(_previewCts, cts))
                    _previewCts = null;

                cts.Dispose();
            }
        }

        private void CancelPendingPreview()
        {
            _previewVersion++;
            _previewCts?.Cancel();
            _previewCts?.Dispose();
            _previewCts = null;
        }

        /// <summary>
        /// P0-3：把拖入的单个媒体文件当虚拟包加载（.mp4/.png/.tex），预览页路径列显示「独立文件」。
        /// 只读元数据，不解码；预览由 SelectedEntry 变化触发。
        /// </summary>
        public Task LoadSingleFileAsync(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return Task.CompletedTask;

            var fullPath = Path.GetFullPath(path);
            var existing = Packages.FirstOrDefault(package =>
                package.IsStandalone && string.Equals(package.Path, fullPath, StringComparison.OrdinalIgnoreCase));

            if (existing != null)
            {
                SelectedPackage = existing;

                return Task.CompletedTask;
            }

            if (!File.Exists(fullPath))
            {
                SetStatus("gui.status.readFailed",
                    $"{Path.GetFileName(path)} — {Localizer.Get("gui.preview.entryMissing")}");

                return Task.CompletedTask;
            }

            var info = new FileInfo(fullPath);
            var name = Path.GetFileName(fullPath);
            var entry = new EntryViewModel(name, info.Length, Localizer);
            var package = new PackageViewModel(fullPath, name, new[] { entry }, info.Length, Localizer, null,
                info.LastWriteTime, Localizer.Get("gui.preview.standaloneFile"), isStandalone: true);

            Packages.Add(package);
            OnPropertyChanged(nameof(PackageCountText));
            OnPropertyChanged(nameof(HasPackages));

            SelectedPackage = package;
            SelectedEntry = entry;

            OnPackagesChanged();

            return Task.CompletedTask;
        }

        /// <summary>P0-3：拖入的非 pkg 文件里 .mp4/.png/.tex 走单文件预览，其余提示不支持。</summary>
        protected override async Task OnDroppedFilesAsync(IReadOnlyList<string> files)
        {
            foreach (var file in files)
            {
                var extension = Path.GetExtension(file);

                if (string.Equals(extension, ".mp4", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(extension, ".png", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(extension, ".tex", StringComparison.OrdinalIgnoreCase))
                {
                    await LoadSingleFileAsync(file);
                }
                else
                {
                    SetStatus("gui.status.unsupportedFile", Path.GetFileName(file));
                }
            }
        }

        /// <summary>
        /// P0-3：把当前预览的视频首帧写成同目录同名 .png（走 AtomicFileWriter，提交后才出现目标文件）。
        /// </summary>
        [RelayCommand]
        private async Task ExportFirstFrameAsync()
        {
            var frame = _framePng;
            var source = _standalonePath;

            if (frame == null || string.IsNullOrEmpty(source))
                return;

            var target = Path.ChangeExtension(source, ".png");

            try
            {
                await Task.Run(() =>
                    {
                        using var writer = AtomicFileWriter.Create(target);
                        writer.Stream.Write(frame, 0, frame.Length);
                        writer.Commit();
                    })
                    .ConfigureAwait(true);

                PreviewNote = Localizer.Format("gui.preview.exportFirstFrameDone", target);
                Dialogs.RevealInFileManager(target);
            }
            catch (Exception ex)
            {
                PreviewNote = Localizer.Format("gui.preview.exportFirstFrameFailed", ex.Message);
            }
        }

        private void UpdateInfo()
        {
            if (SelectedPackage == null)
            {
                PackageInfoText = null;
                EntryInfoText = null;
                return;
            }

            var author = string.IsNullOrWhiteSpace(SelectedPackage.Author)
                ? Localizer.Get("gui.preview.authorUnknown")
                : SelectedPackage.Author!;
            var modified = SelectedPackage.Modified.HasValue
                ? SelectedPackage.Modified.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture)
                : Localizer.Get("gui.preview.modifiedUnknown");

            PackageInfoText = Localizer.Format("gui.preview.packageInfo",
                SelectedPackage.DisplayName, PreviewService.FormatBytes(SelectedPackage.PackageSize), author, modified);

            EntryInfoText = SelectedEntry == null
                ? null
                : Localizer.Format("gui.preview.entryInfo",
                    SelectedEntry.LengthText, SelectedEntry.Offset, SelectedEntry.KindText);
        }

        private void BuildTree(string? selectPath = null, string? selectEntryPath = null, bool refreshVisible = true)
        {
            var previousPath = selectPath ?? SelectedNode?.FullPath;

            _rebuildingTree = true;

            try
            {
                TreeNodes.Clear();

                if (SelectedPackage == null)
                {
                    SelectedNode = null;
                    SelectedEntry = null;
                    return;
                }

                var root = new PreviewTreeNode(Localizer.Get("gui.preview.allEntries"), string.Empty, true)
                {
                    IsExpanded = true
                };
                var directories = new Dictionary<string, PreviewTreeNode>(StringComparer.OrdinalIgnoreCase);

                foreach (var entry in SelectedPackage.Entries)
                {
                    var normalized = entry.FullPath.Replace('\\', '/').Trim('/');
                    var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);

                    if (segments.Length < 2)
                        continue;

                    var parent = root;
                    var builder = new StringBuilder();

                    for (var i = 0; i < segments.Length - 1; i++)
                    {
                        if (i > 0)
                            builder.Append('/');

                        builder.Append(segments[i]);
                        var path = builder.ToString();

                        if (!directories.TryGetValue(path, out var node))
                        {
                            var isSpecial = parent == root &&
                                            (string.Equals(segments[i], "materials", StringComparison.OrdinalIgnoreCase) ||
                                             string.Equals(segments[i], "sounds", StringComparison.OrdinalIgnoreCase));

                            node = new PreviewTreeNode(segments[i], path, true)
                            {
                                Parent = parent,
                                IsExpanded = isSpecial
                            };

                            directories[path] = node;
                            parent.Children.Add(node);
                        }

                        parent = node;
                    }
                }

                SortChildren(root, isRoot: true);
                TreeNodes.Add(root);

                var target = root;

                if (!string.IsNullOrEmpty(previousPath) && directories.TryGetValue(previousPath, out var found))
                {
                    target = found;

                    for (var parent = target.Parent; parent != null; parent = parent.Parent)
                        parent.IsExpanded = true;
                }

                SelectedNode = target;

                // B6：切语言重建树时按条目 FullPath 恢复原选中项；OnEntrySelected 会从语言无关的缓存重载预览
                // （命中时保留同一份图片字节，只按新语言重新描述 Details）。普通切包/切节点仍清空选中项。
                if (!string.IsNullOrEmpty(selectEntryPath))
                {
                    var restored = SelectedPackage.Entries.FirstOrDefault(entry =>
                        string.Equals(entry.FullPath, selectEntryPath, StringComparison.Ordinal));

                    if (!ReferenceEquals(SelectedEntry, restored))
                    {
                        SelectedEntry = null;
                        SelectedEntry = restored;
                    }
                    else if (restored != null)
                    {
                        OnEntrySelected(restored);
                    }
                }
                else
                {
                    SelectedEntry = null;
                }
            }
            finally
            {
                _rebuildingTree = false;
                // 也覆盖 SelectedPackage == null 的提前返回：清空包后树必须真正收起。
                OnPropertyChanged(nameof(HasTreeNodes));
            }

            if (refreshVisible)
                RefreshVisibleEntries();
        }

        private static void SortChildren(PreviewTreeNode node, bool isRoot)
        {
            var ordered = node.Children
                .OrderBy(child => isRoot ? PinRank(child.Name) : 2)
                .ThenBy(child => child.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            node.Children.Clear();

            foreach (var child in ordered)
            {
                node.Children.Add(child);
                SortChildren(child, isRoot: false);
            }
        }

        private static int PinRank(string name)
        {
            if (string.Equals(name, "materials", StringComparison.OrdinalIgnoreCase))
                return 0;

            return string.Equals(name, "sounds", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
        }

        protected override void OnPackagesChanged()
        {
            // 包集合增删/重载后旧对象的缓存不再有意义，立即释放其字节占用。
            _previewCache.Clear();
        }

        public override void RefreshLanguage()
        {
            // O7：图片/首帧/波形载荷与语言无关，不再清空整个 LRU；语言相关的 Details 由缓存数据的工厂按新语言重算。
            OnPropertyChanged(nameof(CanvasTitle));
            OnPropertyChanged(nameof(CanvasBadge));
            OnPropertyChanged(nameof(CanvasMetaText));
            OnPropertyChanged(nameof(CanvasPathText));
            OnPropertyChanged(nameof(CanvasEmptyHint));
            OnPropertyChanged(nameof(PreviewOptionsText));
            var selectedPath = SelectedNode?.FullPath;
            var selectedEntryPath = SelectedEntry?.FullPath;

            base.RefreshLanguage();
            BuildTree(selectedPath, selectedEntryPath);
            UpdateInfo();
            OnPropertyChanged(nameof(PreviewDetails));
        }

        public override void Dispose()
        {
            CancelPendingPreview();
            PreviewImage = null;
            _previewCache.Clear();
            _packageSources.Dispose();
            base.Dispose();
        }
    }
}
