// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced 测试）
//
// 验证进程内媒体预览：mp4 首帧 + 时长/分辨率/编码，ogg 波形。
// 原生库缺失时跳过，与 Mp4ComposerTests 使用同一判定。

using System;
using System.IO;
using System.Linq;
using RePKG.Muxing;
using Xunit;

namespace RePKG.Tests.Muxing
{
    public sealed class MediaPreviewTests
    {
        private const string SkipReason = "本机/CI 没有 av*.dll，跳过进程内媒体预览测试";

        [Fact]
        public void Load_Mp4_ReturnsFirstFrameAndMetadata()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, SkipReason);

            using var stream = File.OpenRead(Fixture("sample-video.mp4"));
            var result = MediaPreview.Load(stream, ".mp4");

            Assert.True(result.NativeAvailable, result.Error);
            Assert.Null(result.Error);
            Assert.InRange(result.Duration.TotalSeconds, 0.5, 10);
            Assert.True(result.Width > 0);
            Assert.True(result.Height > 0);
            Assert.NotNull(result.FrameBgra);
            Assert.True(result.FrameBgra!.Length >= result.FrameWidth * result.FrameHeight * 4);
            Assert.Equal(result.Width, result.FrameWidth);
            Assert.Equal(result.Height, result.FrameHeight);
            Assert.NotNull(result.VideoCodec);
            Assert.Contains("h264", result.VideoCodec!.ToLowerInvariant());
        }

        [Fact]
        public void Load_Ogg_ReturnsWaveform()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, SkipReason);

            using var stream = File.OpenRead(Fixture("sample-audio.ogg"));
            var result = MediaPreview.Load(stream, ".ogg");

            Assert.True(result.NativeAvailable, result.Error);
            Assert.Null(result.Error);
            Assert.NotNull(result.Waveform);
            Assert.Equal(200, result.Waveform!.Length);
            Assert.Contains(result.Waveform, value => value > 0);
            Assert.NotNull(result.AudioCodec);
            Assert.Null(result.FrameBgra);
        }

        private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
    }
}
