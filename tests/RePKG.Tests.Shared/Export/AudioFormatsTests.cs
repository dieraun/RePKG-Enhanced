// P1-3：音频扩展名清单唯一化后的回归用例（不需要 av*.dll）。

using System;
using System.IO;
using RePKG.Shared.Catalog;
using RePKG.Shared.Export;
using Xunit;

namespace RePKG.Tests.Shared.Export
{
    public sealed class AudioFormatsTests
    {
        [Theory]
        [InlineData(".ogg")]
        [InlineData(".mp3")]
        [InlineData(".wav")]
        [InlineData(".flac")]
        [InlineData(".aac")]
        [InlineData(".m4a")]
        public void IsSupported_AcceptsAllDocumentedFormats(string extension)
        {
            Assert.True(AudioFormats.Supported.Contains(extension));
            Assert.True(AudioFormats.IsSupported("sounds/x" + extension));
            Assert.True(AudioFormats.IsSupported("sounds/x" + extension.ToUpperInvariant()));
        }

        [Theory]
        [InlineData(".wma")]
        [InlineData(".opus")]
        [InlineData("")]
        public void IsSupported_RejectsOtherFormats(string extension)
        {
            Assert.False(AudioFormats.IsSupported("sounds/x" + extension));
        }

        [Fact]
        public void EntrySelectionRules_UseSharedAudioFormats()
        {
            // sounds/ 下的 wav 必须被默认规则选为音频（此前就选中、但没进合成）。
            Assert.True(EntrySelectionRules.IsAudioFile("sounds/x.wav"));
            Assert.True(EntrySelectionRules.HasAudioExtension("x.flac"));
            Assert.False(EntrySelectionRules.IsAudioFile("materials/x.wav"));
            Assert.False(EntrySelectionRules.HasAudioExtension("sounds/x.wma"));
        }

        [Fact]
        public void Composition_RecordsUnsupportedSoundsAudio()
        {
            var root = Path.Combine(Path.GetTempPath(), "repkg-audiofmt-" + Guid.NewGuid().ToString("N"));

            try
            {
                Directory.CreateDirectory(Path.Combine(root, "sounds"));
                File.WriteAllBytes(Path.Combine(root, "sounds", "w.wav"), Array.Empty<byte>());
                File.WriteAllBytes(Path.Combine(root, "sounds", "v.wma"), Array.Empty<byte>());

                // 没有视频时在原生库检查之前就 Skip，因此这个用例离线也能跑。
                var result = Mp4Composition.TryCompose(Path.Combine(root, "x.pkg"), root);

                Assert.True(result.Skipped);
                var skipped = Assert.Single(result.SkippedAudioPaths);
                Assert.EndsWith("v.wma", skipped);
            }
            finally
            {
                try
                {
                    if (Directory.Exists(root))
                        Directory.Delete(root, true);
                }
                catch (IOException)
                {
                }
            }
        }
    }
}
