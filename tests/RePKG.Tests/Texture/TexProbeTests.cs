#pragma warning disable xUnit1051 // 这些用例显式注入/取消 CancellationToken，不使用 TestContext 默认令牌
using System;
using System.IO;
using System.Linq;
using System.Text;
using RePKG.Application.Texture;
using RePKG.Application.Texture.Decoding;
using RePKG.Core.Texture;
using RePKG.TestSupport;
using Xunit;

namespace RePKG.Tests.Texture
{
    /// <summary>Phase 2：TexProbe 只读元数据、不分配像素；所有错误映射到 TexErrorCode。</summary>
    public sealed class TexProbeTests
    {
        private static TexInfo Probe(byte[] tex) => new TexProbe().Read(new MemoryStream(tex, writable: false));

        private static TexErrorCode CodeOf(byte[] tex)
        {
            var ex = Assert.Throws<TexReadException>(() => Probe(tex));
            return ex.Code;
        }

        private static int FindMipmapCountOffset(byte[] tex)
        {
            var marker = Encoding.ASCII.GetBytes("TEXB0001\0");
            var index = tex.AsSpan().IndexOf(marker);
            Assert.True(index >= 0);
            return index + marker.Length + 4; // 跳过 imageCount
        }

        [Fact]
        public void Read_ReportsHeaderMipmapsFramesAndVideoFlagsWithoutPixels()
        {
            var pixels = Enumerable.Range(0, 8 * 4 * 4).Select(i => (byte)i).ToArray();
            var info = Probe(SyntheticTexFactory.CreateRaw(8, 4, pixels));

            Assert.Equal("TEXV0005", info.Magic);
            Assert.Equal("TEXI0001", info.Magic2);
            Assert.Equal(8, info.Header.Width);
            Assert.Equal(4, info.Header.Height);
            Assert.Equal(TexFormat.RGBA8888, info.Header.Format);
            Assert.Equal(1, info.TotalMipmapCount);
            Assert.Single(info.Mipmaps);
            var mip = info.Mipmaps[0];
            Assert.Equal(0, mip.Index);
            Assert.Equal(8, mip.Width);
            Assert.Equal(4, mip.Height);
            Assert.Equal(pixels.Length, mip.StoredBytes);
            Assert.Equal(MipmapFormat.RGBA8888, mip.Format);
            Assert.True(mip.DataOffset > 0);
            Assert.False(info.IsVideoTexture);
            Assert.False(info.IsGif);
            Assert.Empty(info.Frames);

            var video = Probe(SyntheticTexFactory.CreateVideoTexture(64, 64, new byte[64]));
            Assert.True(video.IsVideoTexture);
            Assert.Equal(FreeImageFormat.FIF_MP4, video.ImageFormat);
            Assert.Equal(TexImageContainerVersion.Version4, video.ContainerVersion);

            var gif = Probe(SyntheticTexFactory.CreateGifMultiImage(
                new[] { new SyntheticTexFactory.MipmapSpec(4, 4, new byte[64]), new SyntheticTexFactory.MipmapSpec(4, 4, new byte[64]) },
                new[]
                {
                    new SyntheticTexFactory.GifFrameSpec(0, 0.05f, 0, 0, 2, 2),
                    new SyntheticTexFactory.GifFrameSpec(1, 0.10f, 2, 2, 2, 2)
                },
                4, 4));
            Assert.True(gif.IsGif);
            Assert.True(gif.HasFrameInfo);
            Assert.Equal(2, gif.ImageCount);
            Assert.Equal(2, gif.Images.Count);
            Assert.Equal(2, gif.Frames.Count);
            Assert.Equal(0.05f, gif.Frames[0].Frametime);
            Assert.Equal(1, gif.Frames[1].ImageId);
        }

        private sealed class CountingStream : Stream
        {
            private readonly MemoryStream _inner;
            public CountingStream(byte[] data) => _inner = new MemoryStream(data, false);
            public long BytesRead { get; private set; }
            public override bool CanRead => true;
            public override bool CanSeek => true;
            public override bool CanWrite => false;
            public override long Length => _inner.Length;
            public override long Position { get => _inner.Position; set => _inner.Position = value; }
            public override int Read(byte[] buffer, int offset, int count)
            {
                var n = _inner.Read(buffer, offset, count);
                BytesRead += n;
                return n;
            }
            public override int Read(Span<byte> buffer)
            {
                var n = _inner.Read(buffer);
                BytesRead += n;
                return n;
            }
            public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
            public override void Flush() { }
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            protected override void Dispose(bool disposing) { if (disposing) _inner.Dispose(); base.Dispose(disposing); }
        }

        [Fact]
        public void Read_SkipsPixelBytesOnSeekableStream_ReadsLessThanOneKiB()
        {
            var tex = SyntheticTexFactory.CreateRaw(512, 512, new byte[512 * 512 * 4]);
            using var counting = new CountingStream(tex);

            var info = new TexProbe().Read(counting);

            Assert.Single(info.Mipmaps);
            Assert.Equal(512 * 512 * 4, info.Mipmaps[0].StoredBytes);
            Assert.True(counting.BytesRead < 1024, "只读元数据读取字节数应 <1 KiB，实际 " + counting.BytesRead);
        }

        [Fact]
        public void Read_MapsMalformedInputsToStableErrorCodes()
        {
            var valid = SyntheticTexFactory.CreateRaw(4, 4, new byte[64]);

            var badMagic = (byte[])valid.Clone(); badMagic[0] = (byte)'X';
            Assert.Equal(TexErrorCode.MagicMismatch, CodeOf(badMagic));

            var badMagic2 = (byte[])valid.Clone(); badMagic2[9] = (byte)'X';
            Assert.Equal(TexErrorCode.MagicMismatch, CodeOf(badMagic2));

            Assert.Equal(TexErrorCode.Truncated, CodeOf(valid.Take(12).ToArray()));

            var badFormat = (byte[])valid.Clone();
            BitConverter.GetBytes(999).CopyTo(badFormat, 18);
            Assert.Equal(TexErrorCode.UnsupportedFormat, CodeOf(badFormat));

            var badVersion = (byte[])valid.Clone();
            var containerOffset = valid.AsSpan().IndexOf(Encoding.ASCII.GetBytes("TEXB0001"));
            Assert.True(containerOffset > 0);
            Encoding.ASCII.GetBytes("TEXB0099").CopyTo(badVersion, containerOffset);
            Assert.Equal(TexErrorCode.Version, CodeOf(badVersion));

            var badCount = (byte[])valid.Clone();
            BitConverter.GetBytes(Application.Constants.MaximumMipmapCount + 1).CopyTo(badCount, FindMipmapCountOffset(badCount));
            Assert.Equal(TexErrorCode.InvalidCount, CodeOf(badCount));

            var truncatedPixels = valid.Take(valid.Length - 1).ToArray();
            Assert.Equal(TexErrorCode.Truncated, CodeOf(truncatedPixels));

            // IsGif 但完全缺少 TEXS 帧信息（文件止于图像数据）→ 截断。
            var missingFrames = SyntheticTexFactory.CreateRaw(4, 4, new byte[64], flags: TexFlags.IsGif);
            Assert.Equal(TexErrorCode.Truncated, CodeOf(missingFrames));

            var lz4CorruptShape = SyntheticTexFactory.CreateLz4Raw(4, 4, 64, new byte[] { 1, 2, 3 });
            var lz4Info = Probe(lz4CorruptShape);
            Assert.True(lz4Info.Mipmaps[0].IsLz4Compressed);
            Assert.Equal(TexErrorCode.Lz4Corrupt,
                Assert.Throws<TexReadException>(() => new TexDecoder().Decode(new MemoryStream(lz4CorruptShape), lz4Info,
                    new TexDecodeOptions(long.MaxValue, TexDecodeBudget.DefaultBytes, 0, true))).Code);
        }
    }
}
