// 只测判定规则（不需要 av*.dll）：判定发生在原生库检查之前，因此 CI 离线也能跑。
// 真正的合成路径在 tests/RePKG.Tests.Muxing 里（那里会拷贝原生库）。

using System;
using System.IO;
using RePKG.Shared.Export;
using Xunit;

namespace RePKG.Tests.Shared.Export
{
    public sealed class Mp4CompositionTests : IDisposable
    {
        private readonly string _root;

        public Mp4CompositionTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "repkg-mp4comp-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_root))
                    Directory.Delete(_root, true);
            }
            catch (IOException)
            {
                // 临时目录清理失败不影响断言结果。
            }
        }

        [Fact]
        public void TryCompose_WithoutTopLevelVideo_Skips()
        {
            var sounds = Path.Combine(_root, "sounds");
            Directory.CreateDirectory(sounds);
            File.WriteAllBytes(Path.Combine(sounds, "a.ogg"), new byte[] { 0x4F, 0x67, 0x67, 0x53 });

            var result = Mp4Composition.TryCompose(Path.Combine(_root, "wallpaper.pkg"), _root);

            Assert.Equal(Mp4CompositionStatus.Skipped, result.Status);
            Assert.True(result.Skipped);
            Assert.NotNull(result.Reason);
            Assert.False(File.Exists(Path.Combine(_root, "wallpaper.pkg.mp4")));
        }

        [Fact]
        public void TryCompose_WithTwoTopLevelVideos_Skips()
        {
            File.WriteAllBytes(Path.Combine(_root, "a.mp4"), Array.Empty<byte>());
            File.WriteAllBytes(Path.Combine(_root, "b.mp4"), Array.Empty<byte>());

            var result = Mp4Composition.TryCompose(Path.Combine(_root, "wallpaper.pkg"), _root);

            Assert.Equal(Mp4CompositionStatus.Skipped, result.Status);
            Assert.Contains("多个", result.Reason);
            Assert.Contains("a.mp4", result.Reason);
            Assert.Contains("b.mp4", result.Reason);
        }

        [Fact]
        public void TryCompose_WithoutAudio_DoesNotSkipForMissingAudio()
        {
            File.WriteAllBytes(Path.Combine(_root, "a.mp4"), Array.Empty<byte>());

            var result = Mp4Composition.TryCompose(Path.Combine(_root, "wallpaper.pkg"), _root);

            Assert.False(result.Success);
            Assert.DoesNotContain("ogg", result.Reason);
            Assert.DoesNotContain("至少需要一个音频", result.Reason);
        }

        [Fact]
        public void TryCompose_PackagesOwnStem_WinsOverOtherVideo()
        {
            // CLI 输出名是 scene.pkg.mp4；包内的 scene.mp4 应优先于同样短、但名字无关的 other.mp4。
            File.WriteAllBytes(Path.Combine(_root, "scene.mp4"), Array.Empty<byte>());
            File.WriteAllBytes(Path.Combine(_root, "other.mp4"), Array.Empty<byte>());

            var result = Mp4Composition.TryCompose(Path.Combine(_root, "scene.pkg"), _root);

            Assert.DoesNotContain("多个", result.Reason ?? string.Empty);

            if ((result.Reason ?? string.Empty).Contains("打不开视频文件", StringComparison.Ordinal))
                Assert.Contains("scene.mp4", result.Reason);
        }

        [Fact]
        public void Compose_InvalidOutputFileName_Fails()
        {
            var result = Mp4Composition.Compose(_root, "bad/name.mp4");

            Assert.Equal(Mp4CompositionStatus.Failed, result.Status);
            Assert.Contains("输出文件名无效", result.Reason);
        }

        [Fact]
        public void TryCompose_MissingOutputDirectory_Skips()
        {
            var missing = Path.Combine(_root, "not-created");

            var result = Mp4Composition.TryCompose(Path.Combine(_root, "wallpaper.pkg"), missing);

            Assert.Equal(Mp4CompositionStatus.Skipped, result.Status);
            Assert.NotNull(result.Reason);
        }

        [Fact]
        public void TryCompose_NullArguments_Throw()
        {
            Assert.Throws<ArgumentNullException>(() => Mp4Composition.TryCompose(null!, _root));
            Assert.Throws<ArgumentNullException>(() => Mp4Composition.TryCompose("a.pkg", null!));
        }

        [Fact]
        public void ComposeExported_WithoutJobs_ReturnsZeroCounts()
        {
            var summary = Mp4Composition.ComposeExported(Array.Empty<ExportJobResult>());

            Assert.Equal(0, summary.Total);
            Assert.Equal(0, summary.Composed);
            Assert.Equal(0, summary.BytesWritten);
        }
    }
}
