/*
 * Copyright (c) <2011> <by Xalcon @ mmowned.com-Forum>
 * Permission is hereby granted, free of charge, to any person obtaining
 * a copy of this software and associated documentation files (the "Software"),
 * to deal in the Software without restriction, including without limitation
 * the rights to use, copy, modify, merge, publish, distribute, sublicense,
 * and/or sell copies of the Software, and to permit persons to whom the
 * Software is furnished to do so, subject to the following conditions:
 * 
 * The above copyright notice and this permission notice shall be included
 * in all copies or substantial portions of the Software.
 * 
 * THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
 * IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
 * FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
 * COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY,
 * WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
 * OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
 */

// most of the algorithms and data used in this Class-file has been ported from LibSquish!
// http://code.google.com/p/libsquish/

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using RePKG.Application.Texture.Decoding;
using RePKG.Core.Texture;

namespace RePKG.Application.Texture.Helpers
{
    public static class DXT
    {
        private static void Decompress(Span<byte> rgba, ReadOnlySpan<byte> block, int blockIndex, DXTFlags flags)
        {
            // get the block locations
            var colorBlockIndex = blockIndex;

            if ((flags & (DXTFlags.DXT3 | DXTFlags.DXT5)) != 0)
                colorBlockIndex += 8;

            // decompress color
            DecompressColor(rgba, block, colorBlockIndex, (flags & DXTFlags.DXT1) != 0);

            // decompress alpha separately if necessary
            if ((flags & DXTFlags.DXT3) != 0)
                DecompressAlphaDxt3(rgba, block, blockIndex);
            else if ((flags & DXTFlags.DXT5) != 0)
                DecompressAlphaDxt5(rgba, block, blockIndex);
        }

        private static void DecompressAlphaDxt3(Span<byte> rgba, ReadOnlySpan<byte> block, int blockIndex)
        {
            // Unpack the alpha values pairwise
            for (var i = 0; i < 8; i++)
            {
                // Quantise down to 4 bits
                var quant = block[blockIndex + i];

                var lo = (byte)(quant & 0x0F);
                var hi = (byte)(quant & 0xF0);

                // Convert back up to bytes
                rgba[8 * i + 3] = (byte)(lo | (lo << 4));
                rgba[8 * i + 7] = (byte)(hi | (hi >> 4));
            }
        }

        private static void DecompressAlphaDxt5(Span<byte> rgba, ReadOnlySpan<byte> block, int blockIndex)
        {
            // Get the two alpha values
            var alpha0 = block[blockIndex + 0];
            var alpha1 = block[blockIndex + 1];

            // compare the values to build the codebook（栈上 8 字节，避免每块一次堆分配）
            Span<byte> codes = stackalloc byte[8];
            codes[0] = alpha0;
            codes[1] = alpha1;
            if (alpha0 <= alpha1)
            {
                // Use 5-Alpha Codebook
                for (var i = 1; i < 5; i++)
                    codes[1 + i] = (byte)(((5 - i) * alpha0 + i * alpha1) / 5);
                codes[6] = 0;
                codes[7] = 255;
            }
            else
            {
                // Use 7-Alpha Codebook
                for (var i = 1; i < 7; i++)
                {
                    codes[i + 1] = (byte)(((7 - i) * alpha0 + i * alpha1) / 7);
                }
            }

            // decode indices：6 字节小端 = 16 个 3-bit 索引，逐像素直接查表写回 alpha
            ulong value = 0;
            for (var j = 0; j < 6; j++)
                value |= (ulong)block[blockIndex + 2 + j] << (8 * j);

            for (var i = 0; i < 16; i++)
            {
                rgba[4 * i + 3] = codes[(int)((value >> (3 * i)) & 0x07)];
            }
        }

        // 5/6 bit 到 8 bit 的展开表：避免每块重复做移位或运算。
        private static readonly byte[] Expand5 = CreateExpandTable(32, 3, 2);
        private static readonly byte[] Expand6 = CreateExpandTable(64, 2, 4);

        private static byte[] CreateExpandTable(int size, int shift, int rightShift)
        {
            var table = new byte[size];
            for (var i = 0; i < size; i++)
                table[i] = (byte) ((i << shift) | (i >> rightShift));
            return table;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint PackRgba(byte r, byte g, byte b, byte a)
            => (uint) r | ((uint) g << 8) | ((uint) b << 16) | ((uint) a << 24);

        private static void DecompressColor(Span<byte> rgba, ReadOnlySpan<byte> block, int blockIndex, bool isDxt1)
        {
            // Unpack Endpoints（低字节在前，与 RGBA8888 字节序一致）
            var a = Unpack565(block, blockIndex, 0, out var r0, out var g0, out var b0);
            var b = Unpack565(block, blockIndex, 2, out var r1, out var g1, out var b1);

            Span<uint> palette = stackalloc uint[4];
            palette[0] = PackRgba(r0, g0, b0, 255);
            palette[1] = PackRgba(r1, g1, b1, 255);

            // generate Midpoints
            if (isDxt1 && a <= b)
            {
                palette[2] = PackRgba((byte) ((r0 + r1) / 2), (byte) ((g0 + g1) / 2), (byte) ((b0 + b1) / 2), 255);
                palette[3] = 0; // 透明黑
            }
            else
            {
                palette[2] = PackRgba((byte) ((2 * r0 + r1) / 3), (byte) ((2 * g0 + g1) / 3), (byte) ((2 * b0 + b1) / 3), 255);
                palette[3] = PackRgba((byte) ((r0 + 2 * r1) / 3), (byte) ((g0 + 2 * g1) / 3), (byte) ((b0 + 2 * b1) / 3), 255);
            }

            // unpack the indices：4 字节小端 = 16 个 2-bit 索引；按 uint 一次写 4 字节 RGBA，
            // 把原先每像素 4 次 byte 写入合并为 1 次 32 位写入（scratch 恒为 64 字节 = 16 像素）。
            var packed = (uint) block[blockIndex + 4]
                         | ((uint) block[blockIndex + 5] << 8)
                         | ((uint) block[blockIndex + 6] << 16)
                         | ((uint) block[blockIndex + 7] << 24);

            var pixels = MemoryMarshal.Cast<byte, uint>(rgba.Slice(0, 64));

            for (var i = 0; i < 16; i++)
            {
                pixels[i] = palette[(int) (packed & 0x3)];
                packed >>= 2;
            }
        }

        private static int Unpack565(ReadOnlySpan<byte> block, int blockIndex, int packedOffset,
            out byte r, out byte g, out byte b)
        {
            // Build packed value
            var value = block[blockIndex + packedOffset] | (block[blockIndex + 1 + packedOffset] << 8);

            // get components in the stored range
            var red = (value >> 11) & 0x1F;
            var green = (value >> 5) & 0x3F;
            var blue = value & 0x1F;

            // Scale up to 8 Bit（查表）
            r = Expand5[red];
            g = Expand6[green];
            b = Expand5[blue];

            return value;
        }

        // 低于该像素数时串行解码：线程调度开销会盖过并行收益。
        private const int ParallelDecompressMinimumPixels = 256 * 256;

        public static byte[] DecompressImage(int width, int height, byte[] data, DXTFlags flags)
        {
            var rgba = new byte[checked(width * height * 4)];
            DecompressImageInto(width, height, data, flags, rgba);
            return rgba;
        }

        /// <summary>
        /// Phase 3：把解压结果直接写进调用方提供的缓冲（可来自 ArrayPool / 像素接收器），避免再分配一份 RGBA。
        /// 位运算/颜色/alpha 块算法与旧入口完全共用 DecompressBlockRow，未改动 DXT 编码语义。
        /// </summary>
        public static void DecompressImageInto(int width, int height, byte[] data, DXTFlags flags, byte[] rgba,
            CancellationToken cancellationToken = default)
            => DecompressImageInto(width, height, data, data?.Length ?? 0, flags, rgba, cancellationToken);

        public static void DecompressImageInto(int width, int height, byte[] data, int dataLength, DXTFlags flags, byte[] rgba,
            CancellationToken cancellationToken = default)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (rgba == null) throw new ArgumentNullException(nameof(rgba));
            if (width <= 0 || height <= 0)
                throw new TexReadException(TexErrorCode.DxtInvalidDimensions, $"Invalid DXT dimensions {width}x{height}");

            var required = (long)width * height * 4;
            if (required > int.MaxValue || rgba.LongLength < required)
                throw new TexReadException(TexErrorCode.MipmapTooLarge, $"DXT destination too small for {width}x{height}");

            cancellationToken.ThrowIfCancellationRequested();

            // 每块 8 字节（DXT1）或 16 字节（DXT3/DXT5）
            var bytesPerBlock = (flags & DXTFlags.DXT1) != 0 ? 8 : 16;
            var blockColumns = (width + 3) / 4;
            var blockRows = (height + 3) / 4;

            if ((long) width * height >= ParallelDecompressMinimumPixels)
            {
                Parallel.For(
                    0,
                    blockRows,
                    new ParallelOptions { CancellationToken = cancellationToken },
                    () => new byte[4 * 16],
                    (blockRow, _, targetRGBA) =>
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        DecompressBlockRow(
                            rgba.AsSpan(), data.AsSpan(), dataLength, width, height, blockColumns, blockRow, bytesPerBlock, flags, targetRGBA);
                        return targetRGBA;
                    },
                    _ => { });
            }
            else
            {
                var targetRGBA = new byte[4 * 16];

                for (var blockRow = 0; blockRow < blockRows; blockRow++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    DecompressBlockRow(
                        rgba.AsSpan(), data.AsSpan(), dataLength, width, height, blockColumns, blockRow, bytesPerBlock, flags, targetRGBA);
                }
            }
        }

        /// <summary>
        /// 解压一个块行（最多 4 行像素）。只写入 <paramref name="rgba"/> 中该块行对应的像素区间，
        /// 因此不同块行可以安全地并行执行。
        /// </summary>
        private static void DecompressBlockRow(
            Span<byte> rgba,
            ReadOnlySpan<byte> data,
            int dataLength,
            int width,
            int height,
            int blockColumns,
            int blockRow,
            int bytesPerBlock,
            DXTFlags flags,
            byte[] targetRGBA)
        {
            var y = blockRow * 4;
            var firstBlock = blockRow * blockColumns;
            var scratch = targetRGBA.AsSpan();

            for (var blockColumn = 0; blockColumn < blockColumns; blockColumn++)
            {
                var sourceBlock_pos = (firstBlock + blockColumn) * bytesPerBlock;

                // 与上游行为一致：数据提前结束时，剩余块保持全 0（透明黑）
                if ((long) sourceBlock_pos + bytesPerBlock > dataLength)
                    return;

                Decompress(scratch, data, sourceBlock_pos, flags);

                var x = blockColumn * 4;

                if (x + 4 <= width)
                {
                    // 常见路径：整块 4×4 都在图内，每行 4 像素 = 16 字节整段拷贝（4 行）
                    for (var py = 0; py < 4; py++)
                    {
                        var sy = y + py;

                        if (sy >= height)
                            break;

                        scratch.Slice(py * 16, 16).CopyTo(rgba.Slice(4 * (width * sy + x), 16));
                    }

                    continue;
                }

                // 右边界裁剪块：逐像素写入
                for (var py = 0; py < 4; py++)
                {
                    var sy = y + py;

                    if (sy >= height)
                        break;

                    for (var px = 0; px < 4; px++)
                    {
                        var sx = x + px;

                        if (sx >= width)
                            continue;

                        var targetPixel = 4 * (width * sy + sx);
                        var targetRGBA_pos = 4 * (py * 4 + px);

                        rgba[targetPixel + 0] = scratch[targetRGBA_pos + 0];
                        rgba[targetPixel + 1] = scratch[targetRGBA_pos + 1];
                        rgba[targetPixel + 2] = scratch[targetRGBA_pos + 2];
                        rgba[targetPixel + 3] = scratch[targetRGBA_pos + 3];
                    }
                }
            }
        }
    }
}
