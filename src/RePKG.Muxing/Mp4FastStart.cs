// 纯托管 MP4 faststart（moov 前置）实现（G5 兼容模式）：
// 不引入 NuGet、不外挂 ffmpeg.exe。做法是把 moov 从文件尾部搬到 mdat 之前，
// 并把 moov 内 stco/co64 的 chunk 偏移统一加上 moov 的字节数（mdat 因此后移的量）。
// 只处理常见的「moov 在所有 mdat 之后」布局；已经是 moov 前置的文件直接返回成功。

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace RePKG.Muxing
{
    public static class Mp4FastStart
    {
        private readonly record struct Box(string Type, long Offset, long Size);

        /// <summary>
        /// 把 <paramref name="path"/> 原地重排成 moov 前置。成功（含本来就不需要重排）返回 true。
        /// </summary>
        public static bool TryRelocate(string path, out string? error)
        {
            error = null;

            try
            {
                Relocate(path);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                           or ArgumentException or OverflowException)
            {
                error = ex.Message;
                return false;
            }
        }

        private static void Relocate(string path)
        {
            using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

            var boxes = ReadTopLevelBoxes(source);
            Box? moov = null;
            Box? mdat = null;

            foreach (var box in boxes)
            {
                if (box.Type == "moov" && moov == null)
                    moov = box;
                else if (box.Type == "mdat" && mdat == null)
                    mdat = box;
            }

            if (moov == null || mdat == null || moov.Value.Offset < mdat.Value.Offset)
                return;

            var moovSize = moov.Value.Size;

            if (moovSize <= 0 || moovSize > int.MaxValue)
                throw new InvalidDataException("moov 大小异常，无法重排。");

            var moovBytes = new byte[moovSize];
            source.Position = moov.Value.Offset;
            source.ReadExactly(moovBytes);

            PatchChunkOffsets(moovBytes, moovSize);

            var temporary = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".faststart.tmp";

            try
            {
                using (var target = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    // 先把 mdat 之前的盒子（通常是 ftyp/free）原样写出。
                    // 注意不能用 moov 的位置做边界：moov 在文件尾部时它前面还有 mdat，
                    // 那样会把 mdat 抄到 moov 前面，等于没做 faststart。
                    foreach (var box in boxes)
                    {
                        if (box.Type == "moov")
                            continue;

                        if (box.Offset >= mdat.Value.Offset)
                            break;

                        CopyBox(source, target, box);
                    }

                    target.Write(moovBytes);

                    // 再从 mdat 开始写其余盒子，保持原有顺序。
                    foreach (var box in boxes)
                    {
                        if (box.Type == "moov" || box.Offset < mdat.Value.Offset)
                            continue;

                        CopyBox(source, target, box);
                    }
                }

                source.Dispose();
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    try
                    {
                        File.Delete(temporary);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // 临时文件清理失败不影响主流程。
                    }
                }
            }
        }

        private static List<Box> ReadTopLevelBoxes(Stream stream)
        {
            var boxes = new List<Box>();
            var length = stream.Length;
            long position = 0;

            while (position + 8 <= length)
            {
                stream.Position = position;
                var header = new byte[8];
                stream.ReadExactly(header);

                var size = (long) BinaryPrimitives.ReadUInt32BigEndian(header);
                var type = System.Text.Encoding.ASCII.GetString(header, 4, 4);
                var headerSize = 8L;

                if (size == 1)
                {
                    var large = new byte[8];
                    stream.ReadExactly(large);
                    var largeSize = BinaryPrimitives.ReadUInt64BigEndian(large);

                    if (largeSize > long.MaxValue)
                        throw new InvalidDataException("MP4 盒子大小超出范围。");

                    size = (long) largeSize;
                    headerSize = 16;
                }
                else if (size == 0)
                {
                    size = length - position;
                }

                if (size < headerSize || position + size > length)
                    throw new InvalidDataException("MP4 盒子结构损坏。");

                boxes.Add(new Box(type, position, size));
                position += size;
            }

            return boxes;
        }

        private static void CopyBox(Stream source, Stream target, Box box)
        {
            source.Position = box.Offset;
            var remaining = box.Size;
            var buffer = new byte[64 * 1024];

            while (remaining > 0)
            {
                var read = source.Read(buffer, 0, (int) Math.Min(buffer.Length, remaining));

                if (read <= 0)
                    throw new InvalidDataException("复制 MP4 盒子时意外结束。");

                target.Write(buffer, 0, read);
                remaining -= read;
            }
        }

        /// <summary>把 moov 里所有 stco/co64 的 chunk 偏移加上 moov 的字节数。</summary>
        private static void PatchChunkOffsets(byte[] moov, long delta)
        {
            PatchBoxes(moov, 0, moov.Length, delta);
        }

        private static void PatchBoxes(byte[] data, int start, int end, long delta)
        {
            var position = start;

            while (position + 8 <= end)
            {
                var size = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(position, 4));
                var type = System.Text.Encoding.ASCII.GetString(data, position + 4, 4);
                var headerSize = 8;

                if (size == 1)
                {
                    if (position + 16 > end)
                        return;

                    var large = BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan(position + 8, 8));

                    if (large > int.MaxValue)
                        return;

                    size = (uint) large;
                    headerSize = 16;
                }
                else if (size == 0)
                {
                    size = (uint) (end - position);
                }

                if (size < headerSize || position + size > end)
                    return;

                switch (type)
                {
                    case "stco":
                        PatchStco(data, position + headerSize, (int) size - headerSize, delta);
                        break;
                    case "co64":
                        PatchCo64(data, position + headerSize, (int) size - headerSize, delta);
                        break;
                    case "moov":
                    case "trak":
                    case "mdia":
                    case "minf":
                    case "stbl":
                    case "edts":
                    case "udta":
                        PatchBoxes(data, position + headerSize, position + (int) size, delta);
                        break;
                }

                position += (int) size;
            }
        }

        private static void PatchStco(byte[] data, int start, int length, long delta)
        {
            if (length < 8)
                return;

            var count = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(start + 4, 4));

            if (count > (length - 8) / 4)
                return;

            for (var i = 0; i < count; i++)
            {
                var offset = start + 8 + i * 4;
                var value = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset, 4));
                BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset, 4),
                    checked((uint) (value + delta)));
            }
        }

        private static void PatchCo64(byte[] data, int start, int length, long delta)
        {
            if (length < 8)
                return;

            var count = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(start + 4, 4));

            if (count > (length - 8) / 8)
                return;

            for (var i = 0; i < count; i++)
            {
                var offset = start + 8 + i * 8;
                var value = BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan(offset, 8));
                BinaryPrimitives.WriteUInt64BigEndian(data.AsSpan(offset, 8),
                    checked(value + (ulong) delta));
            }
        }
    }
}
