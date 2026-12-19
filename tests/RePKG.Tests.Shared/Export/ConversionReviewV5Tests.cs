using System;
using System.IO;
using System.Linq;
using RePKG.Muxing;
using RePKG.Shared.Conversion;
using SkiaSharp;
using Xunit;

namespace RePKG.Tests.Shared.Export
{
    /// <summary>v5.0.0 审查修复回归：B10 二次转换覆盖提示、O6 小帧缓冲/弱耐久原子写。</summary>
    public sealed class ConversionReviewV5Tests : IDisposable
    {
        private readonly string _root;

        public ConversionReviewV5Tests()
        {
            _root = Path.Combine(Path.GetTempPath(), "repkg-convert-v5-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_root))
                    Directory.Delete(_root, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        private static string WritePng(string path, int width, int height, SKColor color)
        {
            using var bitmap = new SKBitmap(width, height);
            bitmap.Erase(color);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = File.Create(path);
            data.SaveTo(stream);
            return path;
        }

        private string[] CreateFrames(int count, int size)
        {
            var input = Path.Combine(_root, "in-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(input);
            var colors = new[] { SKColors.Red, SKColors.Green, SKColors.Blue };

            return Enumerable.Range(0, count)
                .Select(i => WritePng(Path.Combine(input, "frame-" + i.ToString("D2") + ".png"), size, size, colors[i % colors.Length]))
                .ToArray();
        }

        [Fact]
        public void ImagesToJpeg_SecondRunReportsOverwrittenFrames_AndLeavesNoTempFiles()
        {
            var frames = CreateFrames(3, 16);
            var output = Path.Combine(_root, "jpg-out");

            var first = ConversionEngine.ImagesToJpeg(frames, output);
            Assert.True(first.Success, Describe(first));
            Assert.DoesNotContain(first.Notes, note => note.Key == "gui.convert.note.overwritten");

            var second = ConversionEngine.ImagesToJpeg(frames, output);

            Assert.True(second.Success, Describe(second));
            Assert.Equal(3, second.FileCount);
            foreach (var name in new[] { "0001.jpg", "0002.jpg", "0003.jpg" })
            {
                Assert.Contains(second.Notes, note => note.Key == "gui.convert.note.overwritten"
                    && note.Arguments.Count == 1 && note.Arguments[0] == name);
                Assert.True(File.Exists(Path.Combine(output, "frame-frames-jpg", name)));
            }

            Assert.Empty(Directory.GetFiles(output, "*.tmp", SearchOption.AllDirectories));
        }

        [Fact]
        public void ImagesToGif_SecondRunReportsOverwrittenSourceGif()
        {
            var frames = CreateFrames(2, 16);
            var output = Path.Combine(_root, "gif-out");

            var first = ConversionEngine.ImagesToGif(frames, output, 100);
            Assert.True(first.Success, Describe(first));
            Assert.DoesNotContain(first.Notes, note => note.Key == "gui.convert.note.overwritten");

            var second = ConversionEngine.ImagesToGif(frames, output, 100);

            Assert.True(second.Success, Describe(second));
            Assert.Contains(second.Notes, note => note.Key == "gui.convert.note.overwritten"
                && note.Arguments.Count == 1 && note.Arguments[0] == ConversionEngine.GifFileName);
            Assert.True(File.Exists(Path.Combine(output, "frame-frames-gif", ConversionEngine.GifFileName)));
        }

        [Fact]
        public void ImagesToMp4_SecondRunReportsOverwrittenSourceMp4()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, "本机没有可用的 av*.dll，跳过 MP4 覆盖提示用例。");

            var frames = CreateFrames(2, 16);
            var output = Path.Combine(_root, "mp4-out");

            var first = ConversionEngine.ImagesToMp4(frames, Array.Empty<string>(), output, 30, Mp4EncodeQuality.Balanced);
            Assert.True(first.Success, Describe(first));
            Assert.DoesNotContain(first.Notes, note => note.Key == "gui.convert.note.overwritten");

            var second = ConversionEngine.ImagesToMp4(frames, Array.Empty<string>(), output, 30, Mp4EncodeQuality.Balanced);

            Assert.True(second.Success, Describe(second));
            Assert.Contains(second.Notes, note => note.Key == "gui.convert.note.overwritten"
                && note.Arguments.Count == 1 && note.Arguments[0] == ConversionEngine.Mp4FileName);
            Assert.True(File.Exists(Path.Combine(output, "frame-frames-mp4", ConversionEngine.Mp4FileName)));
        }

        private static string Describe(ConversionOutcome outcome)
            => string.Join("; ", outcome.Errors.Select(error => error.Key + " [" + string.Join(",", error.Arguments) + "]"));
    }
}
