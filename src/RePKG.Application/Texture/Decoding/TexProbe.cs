#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using RePKG.Application.Exceptions;
using RePKG.Core.Texture;

namespace RePKG.Application.Texture.Decoding
{
    /// <summary>
    /// 只读 TEX 元数据：复用上游稳定的 Header/Container/FrameInfo 读取顺序与全部魔数/计数校验，
    /// 但以 readMipmapBytes:false 跳过像素区（可 seek 流只移动指针，不分配 mipmap byte[]）。
    /// 输出不可变 TexInfo，保留每层 DataOffset、StoredBytes、DecompressedBytes 与 TotalMipmapCount。
    /// </summary>
    public sealed class TexProbe : ITexProbe
    {
        public TexInfo Read(Stream stream)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            if (!stream.CanSeek)
                throw new TexReadException(TexErrorCode.UnsupportedFormat, "TexProbe requires a seekable stream to skip pixel data without buffering");

            try
            {
                var legacy = TexReader.Create(long.MaxValue, decompressMipmaps: false, maxDecodeBytes: 0,
                    mipmapLevel: null, readMipmapBytes: false).ReadFrom(stream, leaveOpen: true);
                return Map(legacy);
            }
            catch (TexReadException)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                throw Translate(ex);
            }
        }

        private static TexInfo Map(ITex tex)
        {
            var header = new TexHeaderInfo(tex.Header.TextureWidth, tex.Header.TextureHeight,
                tex.Header.Format, tex.Header.Flags)
            {
                ImageWidth = tex.Header.ImageWidth,
                ImageHeight = tex.Header.ImageHeight
            };
            var images = new List<TexImageInfo>();
            var flattened = new List<TexMipmapInfo>();
            var container = tex.ImagesContainer;

            if (container?.Images == null || container.Images.Count == 0)
                throw new TexReadException(TexErrorCode.InvalidCount, "TEX image count must be positive");

            for (var imageIndex = 0; imageIndex < container.Images.Count; imageIndex++)
            {
                var image = container.Images[imageIndex];
                var total = image is TexImage concrete && concrete.TotalMipmapCount > 0
                    ? concrete.TotalMipmapCount
                    : image.Mipmaps.Count;

                if (total <= 0 || image.Mipmaps.Count == 0)
                    throw new TexReadException(TexErrorCode.InvalidCount, $"TEX image {imageIndex} has invalid mipmap count {total}");

                var mipmaps = new List<TexMipmapInfo>(image.Mipmaps.Count);
                for (var index = 0; index < image.Mipmaps.Count; index++)
                {
                    var mipmap = image.Mipmaps[index];
                    if (mipmap is null)
                        throw new TexReadException(TexErrorCode.Truncated, $"TEX image {imageIndex} mipmap {index} metadata missing");

                    var stored = mipmap.StoredByteCount > 0
                        ? mipmap.StoredByteCount
                        : mipmap.Bytes?.LongLength ?? 0;
                    var decompressed = mipmap.DecompressedBytesCount > 0
                        ? mipmap.DecompressedBytesCount
                        : (int)Math.Min(int.MaxValue, stored);

                    var info = new TexMipmapInfo(index, mipmap.Width, mipmap.Height, decompressed, stored, mipmap.Format)
                    {
                        ImageIndex = imageIndex,
                        DataOffset = mipmap.DataOffset,
                        IsLz4Compressed = mipmap.IsLZ4Compressed
                    };
                    mipmaps.Add(info);
                    flattened.Add(info);
                }

                images.Add(new TexImageInfo(imageIndex, total, mipmaps));
            }

            var frames = new List<TexFrameInfoInfo>();
            var frameContainer = tex.FrameInfoContainer;

            if (frameContainer != null)
            {
                foreach (var frame in frameContainer.Frames)
                {
                    frames.Add(new TexFrameInfoInfo(
                        (int)Math.Round(frame.X), (int)Math.Round(frame.Y),
                        (int)Math.Round(frame.Width), (int)Math.Round(frame.Height))
                    {
                        ImageId = frame.ImageId,
                        Frametime = frame.Frametime,
                        ExactX = frame.X,
                        ExactY = frame.Y,
                        ExactWidth = frame.Width,
                        ExactHeight = frame.Height,
                        WidthY = frame.WidthY,
                        HeightX = frame.HeightX
                    });
                }
            }

            return new TexInfo(header, flattened, images[0].TotalMipmapCount, frames,
                frameContainer?.GifWidth ?? 0, frameContainer?.GifHeight ?? 0,
                tex.IsVideoTexture || header.IsVideoTexture, tex.Magic1 ?? "TEXV0005")
            {
                Magic2 = tex.Magic2 ?? "TEXI0001",
                ImageFormat = container.ImageFormat,
                ContainerVersion = container.ImageContainerVersion,
                ImageCount = images.Count,
                HasFrameInfo = frameContainer != null,
                Images = images
            };
        }

        internal static TexReadException Translate(Exception ex)
        {
            switch (ex)
            {
                case UnknownMagicException unknown:
                    if (unknown.Message.Contains("TexImageContainerReader", StringComparison.Ordinal) ||
                        unknown.Message.Contains("TexFrameInfoContainerReader", StringComparison.Ordinal))
                        return new TexReadException(TexErrorCode.Version, unknown.Message, unknown);
                    return new TexReadException(TexErrorCode.MagicMismatch, unknown.Message, unknown);

                case EnumNotValidException<TexFormat> or EnumNotValidException<FreeImageFormat>:
                    return new TexReadException(TexErrorCode.UnsupportedFormat, ex.Message, ex);

                case TexEntryLimitException limit:
                    return new TexReadException(TexErrorCode.MipmapTooLarge, limit.Message, limit);

                case TexDecodeBudgetException budget:
                    return new TexReadException(TexErrorCode.DecodeBudgetExceeded, budget.Message, budget);

                case UnsafeTexException unsafeTex:
                    if (unsafeTex.Message.Contains("LZ4", StringComparison.Ordinal))
                        return new TexReadException(TexErrorCode.Lz4Corrupt, unsafeTex.Message, unsafeTex);
                    if (unsafeTex.Message.Contains("exceeds stream length", StringComparison.Ordinal))
                        return new TexReadException(TexErrorCode.Truncated, unsafeTex.Message, unsafeTex);
                    if (unsafeTex.Message.Contains("unknow param", StringComparison.Ordinal) ||
                        unsafeTex.Message.Contains("is not supported", StringComparison.Ordinal))
                        return new TexReadException(TexErrorCode.Version, unsafeTex.Message, unsafeTex);
                    if (unsafeTex.Message.Contains("count", StringComparison.OrdinalIgnoreCase) ||
                        unsafeTex.Message.Contains("byte count", StringComparison.OrdinalIgnoreCase) ||
                        unsafeTex.Message.Contains("length", StringComparison.OrdinalIgnoreCase))
                        return new TexReadException(TexErrorCode.InvalidCount, unsafeTex.Message, unsafeTex);
                    return new TexReadException(TexErrorCode.UnsupportedFormat, unsafeTex.Message, unsafeTex);

                case EndOfStreamException or InvalidDataException:
                    return new TexReadException(TexErrorCode.Truncated, ex.Message, ex);

                case IOException io:
                    return new TexReadException(TexErrorCode.Io, io.Message, io);

                case ArgumentOutOfRangeException or NotSupportedException:
                    return new TexReadException(TexErrorCode.UnsupportedFormat, ex.Message, ex);

                default:
                    return new TexReadException(TexErrorCode.UnsupportedFormat, ex.Message, ex);
            }
        }
    }
}
