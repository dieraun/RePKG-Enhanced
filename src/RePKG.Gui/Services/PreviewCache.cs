// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced 性能优化）
// 预览结果 LRU：缓存不可变的 PreviewData 载荷（已编码字节），不缓存 Avalonia Bitmap/WriteableBitmap 所有权对象。

using System;
using System.Collections.Generic;
using RePKG.Application.Texture.Decoding;
using RePKG.Gui.ViewModels;

namespace RePKG.Gui.Services
{
    /// <summary>
    /// 缓存键：包/条目对象身份 + 源文件长度与修改时间 + 全部影响解码结果的预览参数。
    /// O7：不包含界面语言——图片/视频首帧/波形字节与语言无关；文字型提示本就不入缓存，详情由 PreviewData 按当前语言重新描述。
    /// </summary>
    internal readonly record struct PreviewCacheKey(
        object Package,
        object Entry,
        string EntryFullPath,
        bool Standalone,
        long SourceLength,
        long SourceWriteTicksUtc,
        long MaxBytes,
        PreviewQualityMode Quality,
        int ViewportWidth,
        int ViewportHeight);

    /// <summary>单线程（UI 线程）使用的有界 LRU；仅缓存含图片/帧载荷的成功结果，失败、提示、文本不进缓存。</summary>
    internal sealed class PreviewCache
    {
        public const long DefaultBudgetBytes = 128L * 1024 * 1024;

        private sealed class Item
        {
            public PreviewCacheKey Key;
            public PreviewData Data = null!;
            public long Bytes;
        }

        private readonly long _budgetBytes;
        private readonly Dictionary<PreviewCacheKey, LinkedListNode<Item>> _map = new();
        private readonly LinkedList<Item> _lru = new();
        private long _bytes;

        public PreviewCache(long budgetBytes = DefaultBudgetBytes)
        {
            if (budgetBytes <= 0) throw new ArgumentOutOfRangeException(nameof(budgetBytes));
            _budgetBytes = budgetBytes;
        }

        public int Count => _map.Count;
        public long Bytes => _bytes;

        public bool TryGet(in PreviewCacheKey key, out PreviewData data)
        {
            if (_map.TryGetValue(key, out var node))
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
                data = node.Value.Data;
                return true;
            }

            data = null!;
            return false;
        }

        public bool Add(in PreviewCacheKey key, PreviewData data)
        {
            var image = data.ImageBytes;
            var frame = data.FramePng;
            long bytes = image?.LongLength ?? 0;
            if (frame != null && !ReferenceEquals(frame, image)) bytes += frame.LongLength;

            // 新值无效或单条就超预算：保留同键旧值，不做“先删旧再拒绝”的破坏性更新。
            if (bytes <= 0 || bytes > _budgetBytes)
                return false;

            if (_map.TryGetValue(key, out var existing))
            {
                _bytes -= existing.Value.Bytes;
                _lru.Remove(existing);
                _map.Remove(key);
            }

            var item = new Item { Key = key, Data = data, Bytes = bytes };
            var node = _lru.AddFirst(item);
            _map[key] = node;
            _bytes += bytes;

            while (_bytes > _budgetBytes && _lru.Last != null)
            {
                var last = _lru.Last;
                _lru.RemoveLast();
                _map.Remove(last.Value.Key);
                _bytes -= last.Value.Bytes;
            }

            return true;
        }

        public void Clear()
        {
            _map.Clear();
            _lru.Clear();
            _bytes = 0;
        }
    }
}