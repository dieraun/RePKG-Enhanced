// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced 性能优化）
// 可一次性整体替换元素的 ObservableCollection：只发一次 Reset，避免 Clear + 逐条 Add 引发 N 次 UI 通知。

using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace RePKG.Gui.ViewModels
{
    public sealed class RangeObservableCollection<T> : ObservableCollection<T>
    {
        /// <summary>用给定序列整体替换当前内容；内容不变时也保持与原 Clear + Add 路径一致的 Reset 语义。</summary>
        public void ReplaceAll(IEnumerable<T> items)
        {
            if (items == null) throw new System.ArgumentNullException(nameof(items));

            var replacement = items as IList<T> ?? new List<T>(items);
            CheckReentrancy();

            Items.Clear();
            foreach (var item in replacement)
                Items.Add(item);

            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }
}