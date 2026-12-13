// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced 测试）
// 验证内置 MPEG-4 Part 2 编码器与转码器的基本输出，不依赖外部 ffmpeg.exe。

using System;
using System.IO;
using RePKG.Muxing;
using Xunit;

namespace RePKG.Tests.Muxing
{
    public sealed class Mp4EncoderTests
    {
        private const string SkipReason = "本机/CI 没有 av*.dll，跳过编码器测试";

        [Fact]
        public void EncodeBgra_WritesDecodableMpeg4Video()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, SkipReason);

            using var temp = new TempDirectory();
            var output = Path.Combine(temp.Path, "encoded.mp4");
            var frame = CreateFrame(64, 64);

            using (var encoder = new Mp4Encoder(output, 64, 64, 10, Mp4EncodeQuality.Balanced, "mpeg4"))
            {
                for (var i = 0; i < 3; i++)
                    encoder.EncodeBgra(frame, 64, 64, 64 * 4);

                Assert.Equal(3, encoder.FrameCount);
                Assert.Equal("mpeg4", encoder.EncoderName);
                encoder.Finish();
            }

            Assert.True(File.Exists(output));
            Assert.True(new FileInfo(output).Length > 0);
            Assert.False(File.Exists(output + ".partial"));

            using var stream = File.OpenRead(output);
            var preview = MediaPreview.Load(stream, ".mp4");

            Assert.True(preview.NativeAvailable);
            Assert.Null(preview.Error);
            Assert.Equal("mpeg4", preview.VideoCodec);
            Assert.InRange(preview.Duration.TotalSeconds, 0.2, 1.2);
            Assert.NotNull(preview.FrameBgra);
        }

        [Fact]
        public void OddDimensions_AreCroppedToEven()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, SkipReason);

            using var temp = new TempDirectory();
            var output = Path.Combine(temp.Path, "odd.mp4");
            var frame = CreateFrame(65, 33);

            using (var encoder = new Mp4Encoder(output, 65, 33, 10))
            {
                Assert.Equal(64, encoder.Width);
                Assert.Equal(32, encoder.Height);

                encoder.EncodeBgra(frame, 65, 33, 65 * 4);
                Assert.True(encoder.Cropped);
                encoder.Finish();
            }

            using var stream = File.OpenRead(output);
            var preview = MediaPreview.Load(stream, ".mp4");

            Assert.Equal(64, preview.Width);
            Assert.Equal(32, preview.Height);
        }

        [Fact]
        public void Transcoder_ReencodesMpeg4IntoPreferredEncoder()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, SkipReason);

            using var temp = new TempDirectory();
            var source = Path.Combine(temp.Path, "source.mp4");
            var target = Path.Combine(temp.Path, "target.mp4");
            var frame = CreateFrame(48, 48);

            using (var encoder = new Mp4Encoder(source, 48, 48, 10, Mp4EncodeQuality.Balanced, "mpeg4"))
            {
                for (var i = 0; i < 2; i++)
                    encoder.EncodeBgra(frame, 48, 48, 48 * 4);

                encoder.Finish();
            }

            var result = Mp4Transcoder.Transcode(source, target);

            Assert.True(File.Exists(target));
            Assert.Equal(2, result.Frames);
            Assert.Equal(48, result.Width);
            Assert.Equal(48, result.Height);
            Assert.False(result.Cropped);
            Assert.Contains("mpeg4", result.SourceCodec, StringComparison.OrdinalIgnoreCase);

            using var stream = File.OpenRead(target);
            var preview = MediaPreview.Load(stream, ".mp4");

            // 转码目标由自动优选决定（H.264 优先，全部失败才回退 MPEG-4 Part 2）。
            Assert.Contains(preview.VideoCodec, new[] { "h264", "mpeg4" });
        }

        private sealed class TempDirectory : IDisposable
        {
            internal TempDirectory()
            {
                Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "repkg-muxing", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Path);
            }

            internal string Path { get; }

            public void Dispose()
            {
                try
                {
                    Directory.Delete(Path, recursive: true);
                }
                catch (IOException)
                {
                }
            }
        }

        private static byte[] CreateFrame(int width, int height)
        {
            var frame = new byte[width * height * 4];

            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var offset = (y * width + x) * 4;
                    frame[offset] = (byte)(x * 255 / Math.Max(1, width - 1));
                    frame[offset + 1] = (byte)(y * 255 / Math.Max(1, height - 1));
                    frame[offset + 2] = 96;
                    frame[offset + 3] = 255;
                }
            }

            return frame;
        }
    }
}
