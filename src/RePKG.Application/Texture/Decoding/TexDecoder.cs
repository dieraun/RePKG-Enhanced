#nullable enable
using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using K4os.Compression.LZ4;
using RePKG.Application.Texture.Helpers;
using RePKG.Core.Texture;

namespace RePKG.Application.Texture.Decoding
{
    /// <summary>
    /// 新解码内核：按不可变 TexInfo 只读取/解压选中 mipmap，不构造旧 ITex DTO。
    /// 输出缓冲区来自 ArrayPool，由 DecodedTex.Dispose 全路径归还；DXT/LZ4 均在此处校验预算/长度并响应取消。
    /// </summary>
    public sealed class TexDecoder : ITexDecoder
    {
        private struct DecodedBuffer
        {
            public byte[] Buffer;
            public int Length;
            public int Width;
            public int Height;
            public MipmapFormat Format;
        }

        public DecodedTex Decode(Stream stream, TexInfo info, TexDecodeOptions options, CancellationToken ct = default)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            if (info == null) throw new ArgumentNullException(nameof(info));
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (!stream.CanSeek)
                throw new TexReadException(TexErrorCode.UnsupportedFormat, "TexDecoder requires a seekable stream to decode a selected mipmap");
            if (options.MaxMipmapBytes < 0) throw new ArgumentOutOfRangeException(nameof(options.MaxMipmapBytes));
            if (options.MaxDecodeBytes < 0) throw new ArgumentOutOfRangeException(nameof(options.MaxDecodeBytes));

            ct.ThrowIfCancellationRequested();

            var level = options.MipmapLevel ?? 0;
            var selected = SelectMipmaps(info, level);
            var owners = new List<byte[]>();
            var images = new List<DecodedImage>(selected.Count);
            var totalEstimated = 0L;

            try
            {
                foreach (var mipmap in selected)
                {
                    ct.ThrowIfCancellationRequested();

                    var estimated = MipmapSelectionPolicy.EstimateDecodedBytes(mipmap.Width, mipmap.Height);
                    if (options.MaxDecodeBytes > 0 && estimated > 0 && estimated > options.MaxDecodeBytes - totalEstimated)
                    {
                        var total = estimated > long.MaxValue - totalEstimated ? long.MaxValue : totalEstimated + estimated;
                        throw new TexReadException(TexErrorCode.DecodeBudgetExceeded,
                            $"解码后超出内存预算（估算 {total} 字节，预算 {options.MaxDecodeBytes} 字节）");
                    }

                    totalEstimated = estimated > long.MaxValue - totalEstimated ? long.MaxValue : totalEstimated + estimated;

                    var decoded = DecodeMipmap(stream, mipmap, options, owners, ct);
                    images.Add(new DecodedImage(decoded.Buffer, decoded.Length, decoded.Width, decoded.Height,
                        decoded.Format, images.Count));
                }

                if (images.Count == 0)
                    throw new TexReadException(TexErrorCode.InvalidCount, "TEX contains no decodable image");

                return new DecodedTex(info, level, images, owners);
            }
            catch
            {
                foreach (var owner in owners)
                    ArrayPool<byte>.Shared.Return(owner);
                throw;
            }
        }

        public void DecodeTo(Stream stream, TexInfo info, TexDecodeOptions options, ITexPixelSink sink, CancellationToken ct = default)
        {
            if (sink == null) throw new ArgumentNullException(nameof(sink));

            using var decoded = Decode(stream, info, options, ct);
            foreach (var image in decoded.ImagesInternal)
            {
                ct.ThrowIfCancellationRequested();
                sink.Begin(image.Index, image.Width, image.Height, image.Format);
                sink.WritePixels(new ReadOnlySpan<byte>(image.Buffer, 0, image.Length));
            }
        }

        private static List<TexMipmapInfo> SelectMipmaps(TexInfo info, int level)
        {
            var result = new List<TexMipmapInfo>();
            var images = info.Images;

            if (images == null || images.Count == 0)
                throw new TexReadException(TexErrorCode.InvalidCount, "TEX probe metadata has no images");

            foreach (var image in images)
            {
                var found = false;
                foreach (var mipmap in image.Mipmaps)
                {
                    if (mipmap.Index != level) continue;
                    result.Add(mipmap);
                    found = true;
                    break;
                }

                if (!found)
                    throw new TexReadException(TexErrorCode.InvalidCount,
                        $"TEX image {image.Index} has no mipmap level {level} (total {image.TotalMipmapCount})");
            }

            return result;
        }

        private static DecodedBuffer DecodeMipmap(Stream stream, TexMipmapInfo mipmap, TexDecodeOptions options,
            List<byte[]> finalOwners, CancellationToken ct)
        {
            if (mipmap.StoredBytes < 0 || mipmap.StoredBytes > int.MaxValue)
                throw new TexReadException(TexErrorCode.MipmapTooLarge, $"Mipmap stored length {mipmap.StoredBytes} is out of range");

            var storedLength = (int)mipmap.StoredBytes;
            if (options.MaxMipmapBytes > 0 && storedLength > options.MaxMipmapBytes)
                throw new TexReadException(TexErrorCode.MipmapTooLarge,
                    $"Mipmap stored length {storedLength} exceeds limit {options.MaxMipmapBytes}");

            ct.ThrowIfCancellationRequested();

            var working = ArrayPool<byte>.Shared.Rent(Math.Max(1, storedLength));
            try
            {
                stream.Position = mipmap.DataOffset;
                ReadExactly(stream, working, storedLength, ct);
                var workingLength = storedLength;

                if (!options.Decompress)
                {
                    finalOwners.Add(working);
                    var raw = working;
                    working = null!;
                    return new DecodedBuffer
                    {
                        Buffer = raw, Length = workingLength, Width = mipmap.Width, Height = mipmap.Height,
                        Format = mipmap.Format
                    };
                }

                if (mipmap.IsLz4Compressed)
                {
                    ct.ThrowIfCancellationRequested();
                    var knownLength = mipmap.DecompressedBytes;
                    if (knownLength < 0)
                        throw new TexReadException(TexErrorCode.Lz4Corrupt, $"Invalid LZ4 decompressed length {knownLength}");
                    if (options.MaxMipmapBytes > 0 && knownLength > options.MaxMipmapBytes)
                        throw new TexReadException(TexErrorCode.MipmapTooLarge,
                            $"LZ4 decompressed length {knownLength} exceeds limit {options.MaxMipmapBytes}");

                    var decompressed = ArrayPool<byte>.Shared.Rent(Math.Max(1, knownLength));
                    int decoded;
                    try
                    {
                        decoded = LZ4Codec.Decode(working, 0, storedLength, decompressed, 0, knownLength);
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        ArrayPool<byte>.Shared.Return(decompressed);
                        throw new TexReadException(TexErrorCode.Lz4Corrupt, "LZ4 decompression failed: " + ex.Message, ex);
                    }

                    if (decoded != knownLength)
                    {
                        ArrayPool<byte>.Shared.Return(decompressed);
                        throw new TexReadException(TexErrorCode.Lz4Corrupt,
                            $"Invalid LZ4 payload: expected {knownLength} bytes, decoded {decoded} bytes");
                    }

                    ArrayPool<byte>.Shared.Return(working);
                    working = decompressed;
                    workingLength = knownLength;
                }

                ct.ThrowIfCancellationRequested();

                var format = mipmap.Format;
                if (format == MipmapFormat.CompressedDXT1 || format == MipmapFormat.CompressedDXT3 || format == MipmapFormat.CompressedDXT5)
                {
                    if (mipmap.Width <= 0 || mipmap.Height <= 0)
                        throw new TexReadException(TexErrorCode.DxtInvalidDimensions,
                            $"Invalid DXT dimensions {mipmap.Width}x{mipmap.Height}");

                    var outputLength = (long)mipmap.Width * mipmap.Height * 4;
                    if (outputLength <= 0 || outputLength > int.MaxValue)
                        throw new TexReadException(TexErrorCode.MipmapTooLarge,
                            $"DXT decoded size {outputLength} bytes is too large");

                    var output = ArrayPool<byte>.Shared.Rent((int)outputLength);
                    try
                    {
                        var flags = format == MipmapFormat.CompressedDXT1 ? DXTFlags.DXT1
                            : format == MipmapFormat.CompressedDXT3 ? DXTFlags.DXT3 : DXTFlags.DXT5;
                        DXT.DecompressImageInto(mipmap.Width, mipmap.Height, working, workingLength, flags, output, ct);
                    }
                    catch
                    {
                        ArrayPool<byte>.Shared.Return(output);
                        throw;
                    }

                    ct.ThrowIfCancellationRequested();
                    ArrayPool<byte>.Shared.Return(working);
                    working = null!;
                    finalOwners.Add(output);
                    return new DecodedBuffer
                    {
                        Buffer = output, Length = (int)outputLength, Width = mipmap.Width, Height = mipmap.Height,
                        Format = MipmapFormat.RGBA8888
                    };
                }

                ct.ThrowIfCancellationRequested();
                var result = working;
                working = null!;
                finalOwners.Add(result);
                return new DecodedBuffer
                {
                    Buffer = result, Length = workingLength, Width = mipmap.Width, Height = mipmap.Height, Format = format
                };
            }
            finally
            {
                if (working != null)
                    ArrayPool<byte>.Shared.Return(working);
            }
        }

        private static void ReadExactly(Stream stream, byte[] buffer, int count, CancellationToken ct)
        {
            var offset = 0;
            while (offset < count)
            {
                ct.ThrowIfCancellationRequested();
                var read = stream.Read(buffer, offset, count - offset);
                if (read <= 0)
                    throw new TexReadException(TexErrorCode.Truncated,
                        $"Failed to read mipmap bytes: stream ended after {offset} of {count} bytes");
                offset += read;
            }
        }
    }
}
