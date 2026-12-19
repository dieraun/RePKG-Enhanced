// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 一个 pkg 的清单视图模型：条目列表 + 三态勾选 + 统计。

using System;
using System.Collections.Generic;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using RePKG.Shared.Localization;

namespace RePKG.Gui.ViewModels
{
    public sealed partial class PackageViewModel : ObservableObject
    {
        private bool _suppressSelectionPropagation;
        private readonly ILocalizer? _localizer;

        /// <summary>B4：本包内任意条目/包级/批量勾选导致选中数变化后触发一次（构造期间无订阅者）。</summary>
        public event EventHandler? SelectionChanged;
        private readonly long _totalBytes;

        public PackageViewModel(
            string path,
            string? title,
            IReadOnlyList<EntryViewModel> entries,
            long packageSize,
            ILocalizer? localizer = null,
            string? author = null,
            System.DateTime? modified = null,
            string? pathText = null,
            bool isStandalone = false)
        {
            Path = path;
            _pathText = string.IsNullOrWhiteSpace(pathText) ? null : pathText;
            IsStandalone = isStandalone;
            Title = string.IsNullOrWhiteSpace(title) ? null : title!.Trim();
            Author = string.IsNullOrWhiteSpace(author) ? null : author!.Trim();
            Modified = modified;
            Entries = entries;
            PackageSize = packageSize;
            _localizer = localizer;

            var totalBytes = 0L;
            foreach (var entry in entries)
            {
                totalBytes += entry.Length;
                entry.PropertyChanged += OnEntryPropertyChanged;
            }

            _totalBytes = totalBytes;

            RefreshSelectionState();
        }

        private readonly string? _pathText;

        public string Path { get; }

        /// <summary>是否为拖入的单个文件（虚拟包，不对应真实 pkg）。</summary>
        public bool IsStandalone { get; }

        /// <summary>project.json 的 title（可能为空）。</summary>
        public string? Title { get; }

        /// <summary>project.json 的 author（可能为空）。</summary>
        public string? Author { get; }

        /// <summary>pkg 文件的最后修改时间（可能为空）。</summary>
        public System.DateTime? Modified { get; }

        public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
        public string DisplayName => Title ?? Name;
        public string FileName => System.IO.Path.GetFileName(Path);
        public IReadOnlyList<EntryViewModel> Entries { get; }
        public long PackageSize { get; }

        public int EntryCount => Entries.Count;
        // 条目长度来自 pkg 条目表且不可变；构造时求和一次，Summary/语言切换不再反复全表累加。
        public long TotalBytes => _totalBytes;

        public string Summary => _localizer?.Format("gui.package.summary", EntryCount, ByteSize.Format(TotalBytes))
                                 ?? $"{EntryCount} 个条目 · {ByteSize.Format(TotalBytes)}";

        /// <summary>路径列文案：独立文件虚拟包显示「独立文件」，其余显示 pkg 路径。</summary>
        public string PathText => _pathText ?? Path;

        [ObservableProperty]
        private bool? _isSelected = true;

        [ObservableProperty]
        private int _selectedCount;

        /// <summary>
        /// 用户点击包级三态框：只做「全选本包 / 全不选本包」，不保留部分态。
        /// 三态框点击会在 true→null→false 之间循环，null 视为取消全选（点一个全选的包通常是想取消它）。
        /// </summary>
        partial void OnIsSelectedChanged(bool? value)
        {
            if (_suppressSelectionPropagation)
                return;

            ApplyAllEntries(value == true);
        }

        private void ApplyAllEntries(bool selected)
        {
            _suppressSelectionPropagation = true;

            try
            {
                foreach (var entry in Entries)
                    entry.IsSelected = selected;

                SelectedCount = selected ? Entries.Count : 0;
                IsSelected = selected;
            }
            finally
            {
                _suppressSelectionPropagation = false;
            }

            NotifySelectionChanged();
        }

        /// <summary>
        /// 批量修改一组条目的勾选状态：抑制每个条目变化触发的全表重算，全部改完只汇总一次。
        /// 供可见条目全选/全不选/反选以及材质 JSON 联动使用，避免大包逐条操作退化为 O(n²)。
        /// </summary>
        public void ApplySelectionBatch(IEnumerable<EntryViewModel> entries, Action<EntryViewModel> update)
        {
            if (entries == null) throw new ArgumentNullException(nameof(entries));
            if (update == null) throw new ArgumentNullException(nameof(update));

            var previousSuppression = _suppressSelectionPropagation;
            _suppressSelectionPropagation = true;

            try
            {
                foreach (var entry in entries)
                    update(entry);
            }
            finally
            {
                _suppressSelectionPropagation = previousSuppression;
            }

            RefreshSelectionState();
        }

        /// <summary>用户勾选单个条目后，重新计算包的三态。</summary>
        public void RefreshSelectionState()
        {
            if (_suppressSelectionPropagation)
                return;

            var selected = 0;

            foreach (var entry in Entries)
            {
                if (entry.IsSelected == true)
                    selected++;
            }

            _suppressSelectionPropagation = true;

            try
            {
                SelectedCount = selected;
                IsSelected = selected == 0
                    ? false
                    : selected == Entries.Count
                        ? true
                        : null;
            }
            finally
            {
                _suppressSelectionPropagation = false;
            }

            NotifySelectionChanged();
        }

        private void NotifySelectionChanged() => SelectionChanged?.Invoke(this, EventArgs.Empty);

        public IEnumerable<EntryViewModel> SelectedEntries()
        {
            foreach (var entry in Entries)
            {
                if (entry.IsSelected == true)
                    yield return entry;
            }
        }

        /// <summary>从列表里移除时取消订阅，避免 VM 之间互相持有。</summary>
        public void Detach()
        {
            foreach (var entry in Entries)
                entry.PropertyChanged -= OnEntryPropertyChanged;
        }

        /// <summary>换语言后刷新派生文案（本包与所有条目）。</summary>
        public void RefreshLanguage()
        {
            OnPropertyChanged(nameof(Summary));

            foreach (var entry in Entries)
                entry.RefreshLanguage();
        }

        private void OnEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(EntryViewModel.IsSelected))
                RefreshSelectionState();
        }
    }
}
