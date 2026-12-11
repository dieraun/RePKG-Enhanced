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
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using RePKG.Gui.Services;
using RePKG.Shared.Export;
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

            PreviewMaxMegabytes = TexLimits.NormalizeMegabytes(
                _settings.Load().PreviewMaxMegabytes,
                TexLimits.GuiMaximumMegabytes);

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

        private void PersistSettings()
        {
            if (_suspendSettingsSave)
                return;

            var settings = _settings.Load().Clone();
            settings.PreviewMaxMegabytes = TexLimits.NormalizeMegabytes(PreviewMaxMegabytes, TexLimits.GuiMaximumMegabytes);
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

        [ObservableProperty]
        private bool _fastMode;

        public ObservableCollection<PreviewTreeNode> TreeNodes { get; } = new();

        [ObservableProperty]
        private PreviewTreeNode? _selectedNode;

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

        protected override void OnPackageSelectionChanged(PackageViewModel? package) => BuildTree();

        protected override bool IsEntryVisible(EntryViewModel entry)
        {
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
            var maxBytes = TexLimits.BytesFromMegabytes(PreviewMaxMegabytes, TexLimits.GuiMaximumMegabytes);

            try
            {
                var data = await Task.Run(
                        () => PreviewService.Load(packagePath, entry.FullPath, entry.Kind, Localizer, maxBytes,
                            PreviewService.PreviewDecodeBudgetBytes, token),
                        token)
                    .ConfigureAwait(true);

                if (version != _previewVersion || token.IsCancellationRequested)
                    return;

                PreviewText = data.Text;
                PreviewNote = data.Note;
                PreviewDetails = data.Details;

                if (data.ImageBytes is {Length: > 0})
                {
                    using var stream = new MemoryStream(data.ImageBytes);
                    PreviewImage = new Bitmap(stream);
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

        private void BuildTree(string? selectPath = null)
        {
            var previousPath = selectPath ?? SelectedNode?.FullPath;

            _rebuildingTree = true;

            try
            {
                TreeNodes.Clear();

                if (SelectedPackage == null)
                {
                    SelectedNode = null;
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
                SelectedEntry = null;
            }
            finally
            {
                _rebuildingTree = false;
            }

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

        public override void RefreshLanguage()
        {
            var selectedPath = SelectedNode?.FullPath;

            base.RefreshLanguage();
            BuildTree(selectedPath);
            UpdateInfo();
            OnPropertyChanged(nameof(PreviewDetails));
        }

        public override void Dispose()
        {
            CancelPendingPreview();
            PreviewImage = null;
            base.Dispose();
        }
    }
}
