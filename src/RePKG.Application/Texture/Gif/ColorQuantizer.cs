// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 改动点：原版把每一帧都构造成 ImageSharp 的 Image 对象并全部驻留内存；
//         这里改为“逐帧量化 + 立即写盘”，只保留当前帧。
// 性能优化（v5.1 后）：像素分桶由 Dictionary<int,Bucket> 逐像素哈希改为定长数组（32768 桶）+
//         插入顺序表；最近色缓存由 Dictionary 改为开放寻址小表（有探测上限，仅作记忆化，不影响结果）；
//         中位切分按 Box 缓存色域范围并原地排序。输出调色板/索引与旧实现逐字节一致。

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace RePKG.Application.Texture.Gif
{
    /// <summary>
    /// 中位切分（median cut）量化：把 RGBA8888 像素压到 ≤256 色，供 GIF89a 局部色表使用。
    /// 全程只处理一份索引图（W*H 字节）+ 一份 ≤256 色的调色板。
    /// </summary>
    internal static class ColorQuantizer
    {
        public sealed class Result
        {
            public byte[] Indices;
            public byte[] Palette;      // RGB 三元组，长度 = ColorCount * 3
            public int ColorCount;
            public int TransparentIndex; // -1 表示无透明色

            public int GetTableSize()
            {
                var size = 2;
                while (size < ColorCount) size <<= 1;
                return size;
            }
        }

        private const int BucketBits = 5;
        private const int BucketShift = 8 - BucketBits;
        private const int AlphaCutoff = 128;
        private const int BucketCount = 1 << (BucketBits * 3); // 32768

        public static Result Quantize(ReadOnlySpan<byte> rgba, int pixelCount, bool allowTransparency)
        {
            if (pixelCount <= 0) throw new ArgumentOutOfRangeException(nameof(pixelCount));

            var transparent = allowTransparency && HasTransparency(rgba, pixelCount);
            var capacity = transparent ? 255 : 256;

            // 5 bit/通道分桶：最多 32768 个桶，避免逐像素全色直方图带来的内存与排序开销。
            // 旧实现用 Dictionary<int,Bucket> 逐像素读写；这里改成四张定长数组 + 插入顺序表，
            // 桶的插入顺序与旧 Dictionary 枚举顺序一致，后续中位切分结果逐字节相同。
            var counts = ArrayPool<int>.Shared.Rent(BucketCount);
            var sumR = ArrayPool<int>.Shared.Rent(BucketCount);
            var sumG = ArrayPool<int>.Shared.Rent(BucketCount);
            var sumB = ArrayPool<int>.Shared.Rent(BucketCount);
            var order = ArrayPool<int>.Shared.Rent(Math.Min(BucketCount, pixelCount));

            try
            {
                Array.Clear(counts, 0, BucketCount);
                Array.Clear(sumR, 0, BucketCount);
                Array.Clear(sumG, 0, BucketCount);
                Array.Clear(sumB, 0, BucketCount);

                var distinct = 0;

                for (var i = 0; i < pixelCount; i++)
                {
                    var offset = i * 4;
                    var a = rgba[offset + 3];

                    if (transparent && a < AlphaCutoff)
                        continue;

                    var r = rgba[offset];
                    var g = rgba[offset + 1];
                    var b = rgba[offset + 2];
                    var key = ((r >> BucketShift) << (BucketBits * 2)) | ((g >> BucketShift) << BucketBits) | (b >> BucketShift);

                    if (counts[key] == 0)
                        order[distinct++] = key;

                    counts[key]++;
                    sumR[key] += r;
                    sumG[key] += g;
                    sumB[key] += b;
                }

                var items = new List<Item>(distinct);

                for (var k = 0; k < distinct; k++)
                {
                    var key = order[k];
                    var count = counts[key];
                    items.Add(new Item
                    {
                        R = (byte) ((sumR[key] + count / 2) / count),
                        G = (byte) ((sumG[key] + count / 2) / count),
                        B = (byte) ((sumB[key] + count / 2) / count),
                        Count = count
                    });
                }

                return BuildResult(rgba, pixelCount, transparent, capacity, items);
            }
            finally
            {
                ArrayPool<int>.Shared.Return(counts);
                ArrayPool<int>.Shared.Return(sumR);
                ArrayPool<int>.Shared.Return(sumG);
                ArrayPool<int>.Shared.Return(sumB);
                ArrayPool<int>.Shared.Return(order);
            }
        }

        private static Result BuildResult(ReadOnlySpan<byte> rgba, int pixelCount, bool transparent, int capacity,
            List<Item> items)
        {
            var initial = new Box(0, items.Count);
            ComputeRanges(items, ref initial);
            var boxes = new List<Box>(capacity) { initial };
            Split(items, boxes, capacity);

            // 找到最近色时用的是紧凑调色板（从 0 开始），但 GIF 里的索引要整体后移一位给透明色让位，
            // 所以输出调色板必须同样后移：table[0] 留给透明，真实颜色从 table[1] 开始。
            var paletteOffset = transparent ? 1 : 0;
            var colors = new byte[boxes.Count * 3];

            for (var i = 0; i < boxes.Count; i++)
            {
                var color = AverageOf(items, boxes[i]);
                colors[i * 3] = color.R;
                colors[i * 3 + 1] = color.G;
                colors[i * 3 + 2] = color.B;
            }

            var palette = new byte[(boxes.Count + paletteOffset) * 3];

            if (paletteOffset > 0)
                Buffer.BlockCopy(colors, 0, palette, 3, colors.Length);
            else
                palette = colors;

            var indices = new byte[pixelCount];
            var nearest = new PaletteNearest(colors, boxes.Count);

            // 最近色缓存：旧实现是 Dictionary<int,byte>（每像素一次哈希）；这里用可扩容的开放寻址小表。
            // 表只做记忆化（同一 RGB 的 FindNearest 是纯函数），扩容到上限后未命中就直接算，不影响输出。
            using (var cache = new ColorLookupCache())
            {
                for (var i = 0; i < pixelCount; i++)
                {
                    var offset = i * 4;

                    if (transparent && rgba[offset + 3] < AlphaCutoff)
                    {
                        indices[i] = 0;
                        continue;
                    }

                    var r = rgba[offset];
                    var g = rgba[offset + 1];
                    var b = rgba[offset + 2];
                    var stored = ((r << 16) | (g << 8) | b) + 1; // 0 表示空槽

                    if (cache.TryGet(stored, out var index))
                    {
                        indices[i] = index;
                        continue;
                    }

                    index = (byte) (nearest.Find(r, g, b) + paletteOffset);
                    cache.TryAdd(stored, index);
                    indices[i] = index;
                }
            }

            return new Result
            {
                Indices = indices,
                Palette = palette,
                ColorCount = boxes.Count + paletteOffset,
                TransparentIndex = transparent ? 0 : -1
            };
        }

        private static bool HasTransparency(ReadOnlySpan<byte> rgba, int pixelCount)
        {
            for (var i = 0; i < pixelCount; i++)
            {
                if (rgba[i * 4 + 3] < AlphaCutoff) return true;
            }

            return false;
        }

        private struct Item
        {
            public byte R;
            public byte G;
            public byte B;
            public int Count;
        }

        private struct Box
        {
            public Box(int start, int end)
            {
                Start = start;
                End = end;
                MinR = MinG = MinB = 0;
                MaxR = MaxG = MaxB = 0;
            }

            public int Start;
            public int End;
            public byte MinR, MaxR, MinG, MaxG, MinB, MaxB;

            public int Length => End - Start;
        }

        private readonly struct ChannelComparer : IComparer<Item>
        {
            private readonly int _channel;

            public ChannelComparer(int channel) => _channel = channel;

            public int Compare(Item x, Item y) => Channel(x, _channel).CompareTo(Channel(y, _channel));
        }

        private static void Split(List<Item> items, List<Box> boxes, int capacity)
        {
            while (boxes.Count < capacity)
            {
                var target = -1;
                var targetRange = 0;
                var targetChannel = 0;

                for (var i = 0; i < boxes.Count; i++)
                {
                    var box = boxes[i];

                    if (box.Length < 2) continue;

                    var rRange = box.MaxR - box.MinR;
                    var gRange = box.MaxG - box.MinG;
                    var bRange = box.MaxB - box.MinB;
                    var best = rRange;
                    var channel = 0;

                    if (gRange > best)
                    {
                        best = gRange;
                        channel = 1;
                    }

                    if (bRange > best)
                    {
                        best = bRange;
                        channel = 2;
                    }

                    if (best > targetRange)
                    {
                        targetRange = best;
                        target = i;
                        targetChannel = channel;
                    }
                }

                if (target < 0 || targetRange == 0) break;

                var boxToSplit = boxes[target];

                // 与旧实现“取子区间副本 → Sort → 写回”等价，但原地排序不分配子列表。
                // List.Sort(index,count,comparer) 与子列表 Sort(comparer) 走同一套内省排序，比较函数相同，
                // 因此排列结果逐项一致，中位切分点不变。
                items.Sort(boxToSplit.Start, boxToSplit.Length, new ChannelComparer(targetChannel));

                var total = 0;

                for (var i = boxToSplit.Start; i < boxToSplit.End; i++) total += items[i].Count;

                var running = 0;
                var splitAt = boxToSplit.Start + 1;

                for (var i = boxToSplit.Start; i < boxToSplit.End - 1; i++)
                {
                    running += items[i].Count;

                    if (running * 2 >= total)
                    {
                        splitAt = i + 1;
                        break;
                    }
                }

                if (splitAt <= boxToSplit.Start) splitAt = boxToSplit.Start + 1;
                if (splitAt >= boxToSplit.End) splitAt = boxToSplit.End - 1;

                var left = new Box(boxToSplit.Start, splitAt);
                ComputeRanges(items, ref left);
                boxes[target] = left;

                var right = new Box(splitAt, boxToSplit.End);
                ComputeRanges(items, ref right);
                boxes.Add(right);
            }
        }

        private static int Channel(in Item item, int channel)
        {
            switch (channel)
            {
                case 0: return item.R;
                case 1: return item.G;
                default: return item.B;
            }
        }

        /// <summary>与旧 Ranges 相同的扫描；结果缓存在 Box 上，避免每轮切分把所有盒子重复扫描。</summary>
        private static void ComputeRanges(List<Item> items, ref Box box)
        {
            int minR = 255, minG = 255, minB = 255, maxR = 0, maxG = 0, maxB = 0;
            var span = CollectionsMarshal.AsSpan(items);

            for (var i = box.Start; i < box.End; i++)
            {
                ref readonly var item = ref span[i];

                if (item.R < minR) minR = item.R;
                if (item.R > maxR) maxR = item.R;
                if (item.G < minG) minG = item.G;
                if (item.G > maxG) maxG = item.G;
                if (item.B < minB) minB = item.B;
                if (item.B > maxB) maxB = item.B;
            }

            box.MinR = (byte) minR;
            box.MaxR = (byte) maxR;
            box.MinG = (byte) minG;
            box.MaxG = (byte) maxG;
            box.MinB = (byte) minB;
            box.MaxB = (byte) maxB;
        }

        private static (byte R, byte G, byte B) AverageOf(List<Item> items, Box box)
        {
            long r = 0, g = 0, b = 0, count = 0;
            var span = CollectionsMarshal.AsSpan(items);

            for (var i = box.Start; i < box.End; i++)
            {
                ref readonly var item = ref span[i];
                r += (long) item.R * item.Count;
                g += (long) item.G * item.Count;
                b += (long) item.B * item.Count;
                count += item.Count;
            }

            if (count == 0) return (0, 0, 0);

            return ((byte) ((r + count / 2) / count), (byte) ((g + count / 2) / count), (byte) ((b + count / 2) / count));
        }

        /// <summary>
        /// RGB→调色板索引的开放寻址缓存（线性探测，负载 ≥75% 时翻倍，上限 4M 槽）。
        /// 只负责加速重复颜色的最近色查询，装不下时 TryAdd 返回 false，调用方照常计算即可。
        /// </summary>
        private sealed class ColorLookupCache : IDisposable
        {
            private const int InitialBits = 14;
            private const int MaxBits = 22;

            private int[] _keys;
            private byte[] _values;
            private int _bits;
            private int _mask;
            private int _count;
            private bool _disposed;

            public ColorLookupCache()
            {
                _bits = InitialBits;
                _mask = (1 << InitialBits) - 1;
                _keys = ArrayPool<int>.Shared.Rent(1 << InitialBits);
                _values = ArrayPool<byte>.Shared.Rent(1 << InitialBits);
                Array.Clear(_keys, 0, 1 << InitialBits);
            }

            public bool TryGet(int stored, out byte value)
            {
                var slot = Hash(stored);

                while (true)
                {
                    var existing = _keys[slot];

                    if (existing == 0)
                    {
                        value = 0;
                        return false;
                    }

                    if (existing == stored)
                    {
                        value = _values[slot];
                        return true;
                    }

                    slot = (slot + 1) & _mask;
                }
            }

            public void TryAdd(int stored, byte value)
            {
                if (_count * 4 >= (_mask + 1) * 3)
                {
                    if (_bits >= MaxBits)
                        return; // 表已到上限：继续命中已有项，新的颜色不缓存

                    Grow();
                }

                var slot = Hash(stored);

                while (_keys[slot] != 0)
                {
                    if (_keys[slot] == stored)
                    {
                        _values[slot] = value;
                        return;
                    }

                    slot = (slot + 1) & _mask;
                }

                _keys[slot] = stored;
                _values[slot] = value;
                _count++;
            }

            private int Hash(int stored)
                => (int) ((uint) (stored * unchecked((int) 0x9E3779B1)) >> (32 - _bits)) & _mask;

            private void Grow()
            {
                var oldKeys = _keys;
                var oldValues = _values;
                var oldSize = _mask + 1;

                _bits++;
                var newSize = 1 << _bits;
                _mask = newSize - 1;
                _keys = ArrayPool<int>.Shared.Rent(newSize);
                _values = ArrayPool<byte>.Shared.Rent(newSize);
                Array.Clear(_keys, 0, newSize);
                _count = 0;

                for (var i = 0; i < oldSize; i++)
                {
                    var key = oldKeys[i];

                    if (key == 0) continue;

                    var slot = Hash(key);

                    while (_keys[slot] != 0)
                        slot = (slot + 1) & _mask;

                    _keys[slot] = key;
                    _values[slot] = oldValues[i];
                    _count++;
                }

                ArrayPool<int>.Shared.Return(oldKeys);
                ArrayPool<byte>.Shared.Return(oldValues);
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                ArrayPool<int>.Shared.Return(_keys);
                ArrayPool<byte>.Shared.Return(_values);
                _keys = Array.Empty<int>();
                _values = Array.Empty<byte>();
            }
        }

        /// <summary>
        /// 调色板最近色查询。旧实现逐色线性扫 256 项；纹理唯一 RGB 常达十几万种 → 数千万次距离计算。
        /// 这里用 SIMD（256 位可用时 8 路，否则 128 位 4 路）批量算平方距离，返回与线性扫描完全相同的
        /// 下标（距离相同取下标最小），只是把循环向量化。
        /// </summary>
        private sealed class PaletteNearest
        {
            private readonly int[] _r;
            private readonly int[] _g;
            private readonly int[] _b;
            private readonly int _count;
            private readonly bool _use256;

            public PaletteNearest(byte[] colors, int count)
            {
                _count = count;
                _use256 = Vector256.IsHardwareAccelerated;
                var padded = (count + 7) & ~7;
                _r = new int[padded];
                _g = new int[padded];
                _b = new int[padded];

                for (var i = 0; i < count; i++)
                {
                    _r[i] = colors[i * 3];
                    _g[i] = colors[i * 3 + 1];
                    _b[i] = colors[i * 3 + 2];
                }
            }

            public int Find(byte r, byte g, byte b)
            {
                var best = -1;
                var bestDistance = int.MaxValue;
                var i = 0;
                ref var pr = ref MemoryMarshal.GetArrayDataReference(_r);
                ref var pg = ref MemoryMarshal.GetArrayDataReference(_g);
                ref var pb = ref MemoryMarshal.GetArrayDataReference(_b);

                if (_use256)
                {
                    var vr = Vector256.Create((int) r);
                    var vg = Vector256.Create((int) g);
                    var vb = Vector256.Create((int) b);
                    var vBest = Vector256.Create(int.MaxValue);
                    var vBestIndex = Vector256.Create(int.MaxValue);
                    var vIndex = Vector256.Create(0, 1, 2, 3, 4, 5, 6, 7);
                    var vStep = Vector256.Create(8);

                    for (; i + 8 <= _count; i += 8)
                    {
                        var dr = vr - Vector256.LoadUnsafe(ref pr, (nuint) i);
                        var dg = vg - Vector256.LoadUnsafe(ref pg, (nuint) i);
                        var db = vb - Vector256.LoadUnsafe(ref pb, (nuint) i);
                        var dist = dr * dr + dg * dg + db * db;

                        // 下标递增比较：只有严格更近才替换，等距时保留更小的下标
                        var mask = Vector256.LessThan(dist, vBest);
                        vBest = Vector256.ConditionalSelect(mask, dist, vBest);
                        vBestIndex = Vector256.ConditionalSelect(mask, vIndex, vBestIndex);
                        vIndex += vStep;
                    }

                    Span<int> distances = stackalloc int[8];
                    Span<int> indices = stackalloc int[8];
                    vBest.CopyTo(distances);
                    vBestIndex.CopyTo(indices);

                    for (var lane = 0; lane < 8; lane++)
                    {
                        // 等距时跨 lane 还要按下标取小（lane0 的候选下标可能大于 lane1）
                        if (distances[lane] < bestDistance || (distances[lane] == bestDistance && indices[lane] < best))
                        {
                            bestDistance = distances[lane];
                            best = indices[lane];
                        }
                    }
                }
                else if (Vector128.IsHardwareAccelerated)
                {
                    var vr = Vector128.Create((int) r);
                    var vg = Vector128.Create((int) g);
                    var vb = Vector128.Create((int) b);
                    var vBest = Vector128.Create(int.MaxValue);
                    var vBestIndex = Vector128.Create(int.MaxValue);
                    var vIndex = Vector128.Create(0, 1, 2, 3);
                    var vStep = Vector128.Create(4);

                    for (; i + 4 <= _count; i += 4)
                    {
                        var dr = vr - Vector128.LoadUnsafe(ref pr, (nuint) i);
                        var dg = vg - Vector128.LoadUnsafe(ref pg, (nuint) i);
                        var db = vb - Vector128.LoadUnsafe(ref pb, (nuint) i);
                        var dist = dr * dr + dg * dg + db * db;

                        var mask = Vector128.LessThan(dist, vBest);
                        vBest = Vector128.ConditionalSelect(mask, dist, vBest);
                        vBestIndex = Vector128.ConditionalSelect(mask, vIndex, vBestIndex);
                        vIndex += vStep;
                    }

                    Span<int> distances = stackalloc int[4];
                    Span<int> indices = stackalloc int[4];
                    vBest.CopyTo(distances);
                    vBestIndex.CopyTo(indices);

                    for (var lane = 0; lane < 4; lane++)
                    {
                        if (distances[lane] < bestDistance || (distances[lane] == bestDistance && indices[lane] < best))
                        {
                            bestDistance = distances[lane];
                            best = indices[lane];
                        }
                    }
                }

                // 尾部不足一个向量的调色板项（或非 SIMD 环境）：逐项比较，等距同样取更小下标
                for (; i < _count; i++)
                {
                    var dr = _r[i] - r;
                    var dg = _g[i] - g;
                    var db = _b[i] - b;
                    var distance = dr * dr + dg * dg + db * db;

                    if (distance < bestDistance || (distance == bestDistance && i < best))
                    {
                        bestDistance = distance;
                        best = i;
                    }
                }

                return best;
            }
        }
    }
}