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
using System.Threading;
using System.Threading.Tasks;
using RePKG.Application.Texture.Decoding;
using RePKG.Core.Texture;

namespace RePKG.Application.Texture.Helpers
{
    public static class DXT
    {
        private static void Decompress(byte[] rgba, byte[] block, int blockIndex, DXTFlags flags)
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

        private static void DecompressAlphaDxt3(byte[] rgba, byte[] block, int blockIndex)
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

        private static void DecompressAlphaDxt5(byte[] rgba, byte[] block, int blockIndex)
        {
            // Get the two alpha values
            var alpha0 = block[blockIndex + 0];
            var alpha1 = block[blockIndex + 1];

            // compare the values to build the codebook
            var codes = new byte[8];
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

            // decode indices
            var indices = new byte[16];
            var blockSrc_pos = 2;
            var indices_pos = 0;
            for (var i = 0; i < 2; i++)
            {
                // grab 3 bytes
                var value = 0;
                for (var j = 0; j < 3; j++)
                {
                    int _byte = block[blockIndex + blockSrc_pos++];
                    value |= (_byte << 8 * j);
                }

                // unpack 8 3-bit values from it
                for (var j = 0; j < 8; j++)
                {
                    var index = (value >> 3 * j) & 0x07;
                    indices[indices_pos++] = (byte)index;
                }
            }

            // write out the indexed codebook values
            for (var i = 0; i < 16; i++)
            {
                rgba[4 * i + 3] = codes[indices[i]];
            }
        }

        private static void DecompressColor(byte[] rgba, byte[] block, int blockIndex, bool isDxt1)
        {
            // Unpack Endpoints
            var codes = new byte[16];
            var a = Unpack565(block, blockIndex, 0, codes, 0);
            var b = Unpack565(block, blockIndex, 2, codes, 4);

            // generate Midpoints
            for (var i = 0; i < 3; i++)
            {
                int c = codes[i];
                int d = codes[4 + i];

                if (isDxt1 && a <= b)
                {
                    codes[8 + i] = (byte)((c + d) / 2);
                    codes[12 + i] = 0;
                }
                else
                {
                    codes[8 + i] = (byte)((2 * c + d) / 3);
                    codes[12 + i] = (byte)((c + 2 * d) / 3);
                }
            }

            // Fill in alpha for intermediate values
            codes[8 + 3] = 255;
            codes[12 + 3] = (isDxt1 && a <= b) ? (byte)0 : (byte)255;

            // unpack the indices
            var indices = new byte[16];
            for (var i = 0; i < 4; i++)
            {
                var packed = block[blockIndex + 4 + i];

                indices[0 + i * 4] = (byte)(packed & 0x3);
                indices[1 + i * 4] = (byte)((packed >> 2) & 0x3);
                indices[2 + i * 4] = (byte)((packed >> 4) & 0x3);
                indices[3 + i * 4] = (byte)((packed >> 6) & 0x3);
            }

            // store out the colours
            for (var i = 0; i < 16; i++)
            {
                var offset = 4 * indices[i];

                rgba[4 * i + 0] = codes[offset + 0];
                rgba[4 * i + 1] = codes[offset + 1];
                rgba[4 * i + 2] = codes[offset + 2];
                rgba[4 * i + 3] = codes[offset + 3];
            }
        }

        private static int Unpack565(byte[] block, int blockIndex, int packed_offset, byte[] colour, int colour_offset)
        {
            // Build packed value
            var value = block[blockIndex + packed_offset] | (block[blockIndex + 1 + packed_offset] << 8);

            // get components in the stored range
            var red = (byte)((value >> 11) & 0x1F);
            var green = (byte)((value >> 5) & 0x3F);
            var blue = (byte)(value & 0x1F);

            // Scale up to 8 Bit
            colour[0 + colour_offset] = (byte)((red << 3) | (red >> 2));
            colour[1 + colour_offset] = (byte)((green << 2) | (green >> 4));
            colour[2 + colour_offset] = (byte)((blue << 3) | (blue >> 2));
            colour[3 + colour_offset] = 255;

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
                            rgba, data, dataLength, width, height, blockColumns, blockRow, bytesPerBlock, flags, targetRGBA);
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
                        rgba, data, dataLength, width, height, blockColumns, blockRow, bytesPerBlock, flags, targetRGBA);
                }
            }
        }

        /// <summary>
        /// 解压一个块行（最多 4 行像素）。只写入 <paramref name="rgba"/> 中该块行对应的像素区间，
        /// 因此不同块行可以安全地并行执行。
        /// </summary>
        private static void DecompressBlockRow(
            byte[] rgba,
            byte[] data,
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

            for (var blockColumn = 0; blockColumn < blockColumns; blockColumn++)
            {
                var sourceBlock_pos = (firstBlock + blockColumn) * bytesPerBlock;

                // 与上游行为一致：数据提前结束时，剩余块保持全 0（透明黑）
                if ((long) sourceBlock_pos + bytesPerBlock > dataLength)
                    return;

                Decompress(targetRGBA, data, sourceBlock_pos, flags);

                var x = blockColumn * 4;

                // Write the decompressed pixels to the correct image locations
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

                        rgba[targetPixel + 0] = targetRGBA[targetRGBA_pos + 0];
                        rgba[targetPixel + 1] = targetRGBA[targetRGBA_pos + 1];
                        rgba[targetPixel + 2] = targetRGBA[targetRGBA_pos + 2];
                        rgba[targetPixel + 3] = targetRGBA[targetRGBA_pos + 3];
                    }
                }
            }
        }
    }
}
