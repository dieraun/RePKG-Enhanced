// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced 测试支撑）
// 用途：在没有真实 Wallpaper Engine 样本的前提下，按 TEX 容器格式手工合成最小合法 tex 字节，
//       用于验证解析链路（TEXV0005/TEXI0001 + TEXB0001/TEXB0004 + TEXS0003）。

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RePKG.Core.Texture;

namespace RePKG.TestSupport
{
    public static class SyntheticTexFactory
    {
        public readonly record struct GifFrameSpec(
            int ImageId,
            float Frametime,
            float X,
            float Y,
            float Width,
            float Height);

        /// <summary>
        /// 合成一张单图、单 mipmap 的原始格式 TEX（TEXB0001 容器，字节序为小端）。
        /// </summary>
        public static byte[] CreateRaw(
            int width,
            int height,
            byte[] pixels,
            TexFormat format = TexFormat.RGBA8888,
            TexFlags flags = TexFlags.None,
            int imageWidth = -1,
            int imageHeight = -1)
        {
            if (pixels == null) throw new ArgumentNullException(nameof(pixels));

            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            {
                WriteHeader(writer, format, flags, width, height, imageWidth, imageHeight);
                WriteNString(writer, "TEXB0001");

                writer.Write(1); // image count
                writer.Write(1); // mipmap count
                writer.Write(width);
                writer.Write(height);
                writer.Write(pixels.Length);
                writer.Write(pixels);
                writer.Flush();

                return stream.ToArray();
            }
        }

        /// <summary>
        /// 合成一张单图、多 mipmap 的原始格式 TEX（TEXB0001）。
        /// 用于验证"多级总和超过单条上限、但每级单独都不超限"的场景。
        /// </summary>
        public static byte[] CreateMultiMipmapRaw(int width, int height, IReadOnlyList<byte[]> mipmaps)
        {
            if (mipmaps == null) throw new ArgumentNullException(nameof(mipmaps));
            if (mipmaps.Count == 0) throw new ArgumentException("至少需要一个 mipmap", nameof(mipmaps));

            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            {
                WriteHeader(writer, TexFormat.RGBA8888, TexFlags.None, width, height, width, height);
                WriteNString(writer, "TEXB0001");

                writer.Write(1); // image count
                writer.Write(mipmaps.Count);

                foreach (var mipmap in mipmaps)
                {
                    if (mipmap == null) throw new ArgumentException("mipmap 不得为 null", nameof(mipmaps));

                    writer.Write(width);
                    writer.Write(height);
                    writer.Write(mipmap.Length);
                    writer.Write(mipmap);
                }

                writer.Flush();

                return stream.ToArray();
            }
        }

        /// <summary>单个 mipmap 的尺寸与字节，用于构造“不同级别分辨率不同”的 TEX。</summary>
        public readonly record struct MipmapSpec(int Width, int Height, byte[] Bytes);

        /// <summary>
        /// 合成一张单图、多 mipmap 且每级尺寸不同的原始格式 TEX（TEXB0001）。
        /// 用于验证预览在更大级别超限时能降到更低分辨率的 mipmap。
        /// </summary>
        public static byte[] CreateMultiMipmapRaw(IReadOnlyList<MipmapSpec> mipmaps)
        {
            if (mipmaps == null) throw new ArgumentNullException(nameof(mipmaps));
            if (mipmaps.Count == 0) throw new ArgumentException("至少需要一个 mipmap", nameof(mipmaps));

            var first = mipmaps[0];
            if (first.Bytes == null) throw new ArgumentException("mipmap 不得为 null", nameof(mipmaps));

            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            {
                WriteHeader(writer, TexFormat.RGBA8888, TexFlags.None, first.Width, first.Height, first.Width, first.Height);
                WriteNString(writer, "TEXB0001");

                writer.Write(1); // image count
                writer.Write(mipmaps.Count);

                foreach (var mipmap in mipmaps)
                {
                    if (mipmap.Bytes == null) throw new ArgumentException("mipmap 不得为 null", nameof(mipmaps));

                    writer.Write(mipmap.Width);
                    writer.Write(mipmap.Height);
                    writer.Write(mipmap.Bytes.Length);
                    writer.Write(mipmap.Bytes);
                }

                writer.Flush();

                return stream.ToArray();
            }
        }

        /// <summary>
        /// 合成一张声明为 LZ4 压缩的 TEX（TEXB0002）。
        /// 调用方可以传入伪造/截断的压缩字节，用于验证解码失败必须抛异常而不是返回全零缓冲。
        /// </summary>
        public static byte[] CreateLz4Raw(
            int width,
            int height,
            int decompressedBytesCount,
            byte[] compressedBytes)
        {
            if (compressedBytes == null) throw new ArgumentNullException(nameof(compressedBytes));

            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            {
                WriteHeader(writer, TexFormat.RGBA8888, TexFlags.None, width, height, width, height);
                WriteNString(writer, "TEXB0002");

                writer.Write(1); // image count
                writer.Write(1); // mipmap count
                writer.Write(width);
                writer.Write(height);
                writer.Write(1); // is LZ4 compressed
                writer.Write(decompressedBytesCount);
                writer.Write(compressedBytes.Length);
                writer.Write(compressedBytes);
                writer.Flush();

                return stream.ToArray();
            }
        }

        /// <summary>
        /// 合成单图多级、每级用真实 LZ4 压缩的 TEX（TEXB0002）。用于金样本与 TexDecoder 预算/解码测试。
        /// </summary>
        public static byte[] CreateLz4MultiMipmapRaw(IReadOnlyList<MipmapSpec> mipmaps)
        {
            if (mipmaps == null) throw new ArgumentNullException(nameof(mipmaps));
            if (mipmaps.Count == 0) throw new ArgumentException("至少需要一个 mipmap", nameof(mipmaps));

            var first = mipmaps[0];
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            {
                WriteHeader(writer, TexFormat.RGBA8888, TexFlags.None, first.Width, first.Height, first.Width, first.Height);
                WriteNString(writer, "TEXB0002");
                writer.Write(1);
                writer.Write(mipmaps.Count);

                foreach (var mipmap in mipmaps)
                {
                    if (mipmap.Bytes == null) throw new ArgumentException("mipmap 不得为 null", nameof(mipmaps));
                    var compressed = CompressLz4(mipmap.Bytes);
                    writer.Write(mipmap.Width);
                    writer.Write(mipmap.Height);
                    writer.Write(1); // is LZ4 compressed
                    writer.Write(mipmap.Bytes.Length);
                    writer.Write(compressed.Length);
                    writer.Write(compressed);
                }

                writer.Flush();
                return stream.ToArray();
            }
        }

        /// <summary>用仓库现有 K4os LZ4 生成合法压缩块，供合成 TEX 与解码单测共用。</summary>
        public static byte[] CompressLz4(byte[] raw)
        {
            if (raw == null) throw new ArgumentNullException(nameof(raw));
            var destination = new byte[K4os.Compression.LZ4.LZ4Codec.MaximumOutputSize(raw.Length)];
            var written = K4os.Compression.LZ4.LZ4Codec.Encode(
                raw, 0, raw.Length, destination, 0, destination.Length, K4os.Compression.LZ4.LZ4Level.L00_FAST);
            if (written <= 0) throw new InvalidOperationException("LZ4 合成压缩失败");
            System.Array.Resize(ref destination, written);
            return destination;
        }

        /// <summary>
        /// 合成一张 DXT1/DXT3/DXT5 TEX。压缩块由固定种子 LCG 生成（每个块字节确定、非全零），
        /// 宽高可不必是 4 的倍数，用来覆盖边缘块裁剪。
        /// </summary>
        public static byte[] CreateDxt(int width, int height, TexFormat format, int seed = 0x51A7)
        {
            int bytesPerBlock;
            switch (format)
            {
                case TexFormat.DXT1: bytesPerBlock = 8; break;
                case TexFormat.DXT3:
                case TexFormat.DXT5: bytesPerBlock = 16; break;
                default: throw new ArgumentException("format 必须是 DXT1/DXT3/DXT5", nameof(format));
            }

            var blockColumns = (width + 3) / 4;
            var blockRows = (height + 3) / 4;
            var compressed = new byte[blockColumns * blockRows * bytesPerBlock];
            ulong state = (ulong)(uint)seed * 0x9E3779B97F4A7C15UL + 0xD1B54A32D192ED03UL;

            for (var i = 0; i < compressed.Length; i++)
            {
                state = state * 6364136223846793005UL + 1442695040888963407UL;
                compressed[i] = (byte)(state >> 40);
            }

            return CreateRaw(width, height, compressed, format, TexFlags.None, width, height);
        }

        /// <summary>R8 灰度图：每个像素 1 字节。</summary>
        public static byte[] CreateR8(int width, int height, byte[] gray, TexFlags flags = TexFlags.None)
            => CreateRaw(width, height, gray, TexFormat.R8, flags, width, height);

        /// <summary>RG88：每像素 [alpha, gray] 两字节，与上游隐式转换语义一致。</summary>
        public static byte[] CreateRg88(int width, int height, byte[] grayAlpha, TexFlags flags = TexFlags.None)
            => CreateRaw(width, height, grayAlpha, TexFormat.RG88, flags, width, height);

        /// <summary>
        /// 合成真实布局的视频贴图：TEXB0004、FIF_UNKNOWN + isVideoMp4=1、版本 4 mipmap 包装。
        /// payload 应为以 ftyp box 开头的 MP4 字节。probe 可从 flags/容器直接判定 IsVideoTexture。
        /// </summary>
        public static byte[] CreateVideoTexture(int width, int height, byte[] mp4Payload)
        {
            if (mp4Payload == null) throw new ArgumentNullException(nameof(mp4Payload));

            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            {
                WriteHeader(writer, TexFormat.RGBA8888, TexFlags.IsVideoTexture, width, height, width, height);
                WriteNString(writer, "TEXB0004");
                writer.Write(1); // image count
                writer.Write((int)FreeImageFormat.FIF_UNKNOWN);
                writer.Write(1); // isVideoMp4
                writer.Write(1); // mipmap count (version 4 layout)
                writer.Write(1); // param1
                writer.Write(2); // param2
                WriteNString(writer, string.Empty); // condition json
                writer.Write(1); // param3
                writer.Write(width);
                writer.Write(height);
                writer.Write(0); // isLZ4Compressed
                writer.Write(mp4Payload.Length);
                writer.Write(mp4Payload.Length);
                writer.Write(mp4Payload);
                writer.Flush();
                return stream.ToArray();
            }
        }

        /// <summary>
        /// 多图动画 TEX：每个 image 是独立 RGBA8888 spritesheet；帧信息可跨图引用，支持矩形裁剪。
        /// 与 CreateGif 的区别是该重载会写入多个 image（GifFrameEnumerator 按 ImageId 惰性装载）。
        /// </summary>
        public static byte[] CreateGifMultiImage(
            IReadOnlyList<MipmapSpec> images,
            IReadOnlyList<GifFrameSpec> frames,
            int gifWidth,
            int gifHeight)
        {
            if (images == null) throw new ArgumentNullException(nameof(images));
            if (frames == null) throw new ArgumentNullException(nameof(frames));
            if (images.Count == 0) throw new ArgumentException("至少需要一个 image", nameof(images));

            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            {
                var first = images[0];
                WriteHeader(writer, TexFormat.RGBA8888, TexFlags.IsGif, first.Width, first.Height, first.Width, first.Height);
                WriteNString(writer, "TEXB0001");
                writer.Write(images.Count);

                foreach (var image in images)
                {
                    writer.Write(1); // mipmap count
                    writer.Write(image.Width);
                    writer.Write(image.Height);
                    writer.Write(image.Bytes.Length);
                    writer.Write(image.Bytes);
                }

                WriteNString(writer, "TEXS0003");
                writer.Write(frames.Count);
                writer.Write(gifWidth);
                writer.Write(gifHeight);
                foreach (var frame in frames)
                {
                    writer.Write(frame.ImageId);
                    writer.Write(frame.Frametime);
                    writer.Write(frame.X);
                    writer.Write(frame.Y);
                    writer.Write(frame.Width);
                    writer.Write(frame.Height);
                    writer.Write(0f);
                    writer.Write(0f);
                }

                writer.Flush();
                return stream.ToArray();
            }
        }

        /// <summary>
        /// 合成一张动画 TEX：一个 spritesheet 图 + TEXS0003 帧信息。
        /// </summary>
        public static byte[] CreateGif(
            int width,
            int height,
            byte[] rgba,
            IReadOnlyList<GifFrameSpec> frames,
            int gifWidth,
            int gifHeight,
            TexFormat format = TexFormat.RGBA8888)
        {
            if (rgba == null) throw new ArgumentNullException(nameof(rgba));
            if (frames == null) throw new ArgumentNullException(nameof(frames));

            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            {
                WriteHeader(writer, format, TexFlags.IsGif, width, height, width, height);
                WriteNString(writer, "TEXB0001");

                writer.Write(1); // image count
                writer.Write(1); // mipmap count
                writer.Write(width);
                writer.Write(height);
                writer.Write(rgba.Length);
                writer.Write(rgba);

                WriteNString(writer, "TEXS0003");
                writer.Write(frames.Count);
                writer.Write(gifWidth);
                writer.Write(gifHeight);

                foreach (var frame in frames)
                {
                    writer.Write(frame.ImageId);
                    writer.Write(frame.Frametime);
                    writer.Write(frame.X);
                    writer.Write(frame.Y);
                    writer.Write(frame.Width);
                    writer.Write(frame.Height);
                    writer.Write(0f); // WidthY
                    writer.Write(0f); // HeightX
                }

                writer.Flush();
                return stream.ToArray();
            }
        }

        private static void WriteHeader(
            BinaryWriter writer,
            TexFormat format,
            TexFlags flags,
            int width,
            int height,
            int imageWidth,
            int imageHeight)
        {
            WriteNString(writer, "TEXV0005");
            WriteNString(writer, "TEXI0001");

            writer.Write((int) format);
            writer.Write((int) flags);
            writer.Write(width);
            writer.Write(height);
            writer.Write(imageWidth < 0 ? width : imageWidth);
            writer.Write(imageHeight < 0 ? height : imageHeight);
            writer.Write(0u); // UnkInt0
        }

        private static void WriteNString(BinaryWriter writer, string value)
        {
            writer.Write(Encoding.UTF8.GetBytes(value));
            writer.Write((byte) 0);
        }
    }

    /// <summary>
    /// 每次 Read 最多只返回少量字节的流，用来暴露「单次 Read 短读」类断言——
    /// 真实文件流在缓冲边界、管道与网络流上都会出现短读。
    /// </summary>
    public sealed class ChunkedReadStream : Stream
    {
        private readonly Stream _inner;
        private readonly int _maxChunk;

        public ChunkedReadStream(Stream inner, int maxChunk)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));

            if (maxChunk <= 0) throw new ArgumentOutOfRangeException(nameof(maxChunk));

            _maxChunk = maxChunk;
        }

        public override bool CanRead => true;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => _inner.Length;

        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count)
            => _inner.Read(buffer, offset, Math.Min(count, _maxChunk));

        public override int Read(Span<byte> buffer)
            => _inner.Read(buffer.Slice(0, Math.Min(buffer.Length, _maxChunk)));

        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) _inner.Dispose();

            base.Dispose(disposing);
        }
    }
}
