// 图像路径不依赖 av*.dll：PNG/JPG/GIF 全部由 SkiaSharp 与托管量化器完成。
// 需要原生库的 MP4 用例在 tests/RePKG.Tests.Muxing/ConversionEngineTests.cs。

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RePKG.Muxing;
using RePKG.Shared.Conversion;
using SkiaSharp;
using Xunit;

namespace RePKG.Tests.Shared.Export
{
    public sealed class ConversionEngineTests : IDisposable
    {
        private readonly string _root;

        public ConversionEngineTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "repkg-convert-" + Guid.NewGuid().ToString("N"));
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
            }
        }

        [Fact]
        public void ImagesToJpeg_WritesNumberedFiles()
        {
            var input = Path.Combine(_root, "in");
            var output = Path.Combine(_root, "out");
            Directory.CreateDirectory(input);
            var first = WritePng(Path.Combine(input, "a.png"), 8, 8, SKColors.Red);
            var second = WritePng(Path.Combine(input, "b.png"), 8, 8, SKColors.Blue);

            var result = ConversionEngine.ImagesToJpeg(new[] { first, second }, output);

            Assert.True(result.Success, Describe(result));
            Assert.Equal(2, result.FileCount);
            Assert.True(result.BytesWritten > 0);
            var batch = Path.Combine(output, "a-frames-jpg");
            Assert.True(File.Exists(Path.Combine(batch, "0001.jpg")));
            Assert.True(File.Exists(Path.Combine(batch, "0002.jpg")));

            using var codec = SKCodec.Create(Path.Combine(batch, "0001.jpg"));
            Assert.NotNull(codec);
            Assert.Equal(8, codec!.Info.Width);
        }

        [Fact]
        public void ImagesToJpeg_ReportsSizeMismatchWithBothFiles()
        {
            var input = Path.Combine(_root, "in");
            Directory.CreateDirectory(input);
            var first = WritePng(Path.Combine(input, "first.png"), 8, 8, SKColors.Red);
            var second = WritePng(Path.Combine(input, "second.png"), 8, 6, SKColors.Blue);

            var result = ConversionEngine.ImagesToJpeg(
                new[] { first, second },
                Path.Combine(_root, "out"),
                default,
                FrameFitMode.Reject);

            Assert.False(result.Success);
            var error = Assert.Single(result.Errors);
            Assert.Equal("gui.convert.error.sizeMismatch", error.Key);
            Assert.Contains("second.png", error.Arguments[0]);
            Assert.Equal("8×6", error.Arguments[1]);
            Assert.Contains("first.png", error.Arguments[2]);
            Assert.Equal("8×8", error.Arguments[3]);
        }

        [Fact]
        public void ImagesToJpeg_PadsMismatchedFramesToFirstFrameCanvas()
        {
            // 第一张 8×8 是基准，第二张 8×6 会被等比缩放后居中补黑边，输出全是 8×8。
            var input = Path.Combine(_root, "in");
            var output = Path.Combine(_root, "out");
            Directory.CreateDirectory(input);
            var first = WritePng(Path.Combine(input, "a.png"), 8, 8, SKColors.Red);
            var second = WritePng(Path.Combine(input, "b.png"), 8, 6, SKColors.Blue);

            var result = ConversionEngine.ImagesToJpeg(new[] { first, second }, output);

            Assert.True(result.Success, Describe(result));
            Assert.Contains(result.Notes, note => note.Key == "gui.convert.note.sizePadded");

            using var codec = SKCodec.Create(Path.Combine(output, "a-frames-jpg", "0002.jpg"));
            Assert.NotNull(codec);
            Assert.Equal(8, codec!.Info.Width);
            Assert.Equal(8, codec.Info.Height);
        }

        [Fact]
        public void ImagesToGif_CropsMismatchedFramesWhenAsked()
        {
            var input = Path.Combine(_root, "in");
            var output = Path.Combine(_root, "out");
            Directory.CreateDirectory(input);
            var first = WritePng(Path.Combine(input, "a.png"), 10, 10, SKColors.Red);
            var second = WritePng(Path.Combine(input, "b.png"), 20, 10, SKColors.Blue);

            var result = ConversionEngine.ImagesToGif(
                new[] { first, second },
                output,
                100,
                default,
                FrameFitMode.Crop);

            Assert.True(result.Success, Describe(result));
            Assert.Contains(result.Notes, note => note.Key == "gui.convert.note.sizeCropped");

            using var codec = SKCodec.Create(Path.Combine(output, "a-frames-gif", ConversionEngine.GifFileName));
            Assert.NotNull(codec);
            Assert.Equal(10, codec!.Info.Width);
            Assert.Equal(10, codec.Info.Height);
        }

        [Fact]
        public void ImagesToJpeg_ReportsNonImageAndDuplicateNames()
        {
            var input = Path.Combine(_root, "in");
            Directory.CreateDirectory(input);
            var image = WritePng(Path.Combine(input, "a.png"), 8, 8, SKColors.Red);
            var text = Path.Combine(input, "note.txt");
            File.WriteAllText(text, "not an image");

            var nonImage = ConversionEngine.ImagesToJpeg(new[] { image, text }, Path.Combine(_root, "out"));
            Assert.False(nonImage.Success);
            Assert.Contains(nonImage.Errors, e => e.Key == "gui.convert.error.notImage" && e.Arguments[0] == text);

            var duplicate = ConversionEngine.ImagesToJpeg(new[] { image, image }, Path.Combine(_root, "out"));
            Assert.False(duplicate.Success);
            Assert.Contains(duplicate.Errors, e => e.Key == "gui.convert.error.duplicateName");
        }

        [Fact]
        public void ImagesToJpeg_EmptySequence_ReportsNoFrames()
        {
            var result = ConversionEngine.ImagesToJpeg(Array.Empty<string>(), Path.Combine(_root, "out"));

            Assert.False(result.Success);
            Assert.Contains(result.Errors, e => e.Key == "gui.convert.error.noFrames");
        }

        [Fact]
        public void ImagesToGif_WritesSingleFileWithConfiguredDelay()
        {
            var input = Path.Combine(_root, "in");
            var output = Path.Combine(_root, "out");
            Directory.CreateDirectory(input);
            var first = WritePng(Path.Combine(input, "a.png"), 8, 8, SKColors.Red);
            var second = WritePng(Path.Combine(input, "b.png"), 8, 8, SKColors.Blue);

            var result = ConversionEngine.ImagesToGif(new[] { first, second }, output, 100);

            Assert.True(result.Success, Describe(result));
            Assert.Equal(1, result.FileCount);
            var target = Path.Combine(output, "a-frames-gif", ConversionEngine.GifFileName);
            Assert.True(File.Exists(target));
            Assert.Equal(target, result.OutputPath);

            using var codec = SKCodec.Create(target);
            Assert.NotNull(codec);
            Assert.Equal(2, codec!.FrameCount);
            Assert.Equal(100, codec.FrameInfo[0].Duration);
        }

        [Fact]
        public void ImagesToJpegThenGif_KeepsBothOutputsInSeparateFolders()
        {
            // 同一批 PNG 先转 JPG 再转 GIF：GIF 不能把上一轮的产物覆盖或删掉。
            var input = Path.Combine(_root, "in");
            var output = Path.Combine(_root, "out");
            Directory.CreateDirectory(input);
            var first = WritePng(Path.Combine(input, "a.png"), 8, 8, SKColors.Red);
            var second = WritePng(Path.Combine(input, "b.png"), 8, 8, SKColors.Blue);

            var jpeg = ConversionEngine.ImagesToJpeg(new[] { first, second }, output);
            var gif = ConversionEngine.ImagesToGif(new[] { first, second }, output, 100);

            Assert.True(jpeg.Success, Describe(jpeg));
            Assert.True(gif.Success, Describe(gif));

            var jpegDirectory = Path.Combine(output, "a-frames-jpg");
            var gifDirectory = Path.Combine(output, "a-frames-gif");

            Assert.True(File.Exists(Path.Combine(jpegDirectory, "0001.jpg")));
            Assert.True(File.Exists(Path.Combine(jpegDirectory, "0002.jpg")));
            Assert.True(File.Exists(Path.Combine(gifDirectory, ConversionEngine.GifFileName)));
            Assert.False(File.Exists(Path.Combine(gifDirectory, "0001.jpg")));
            Assert.False(File.Exists(Path.Combine(jpegDirectory, ConversionEngine.GifFileName)));
        }

        [Fact]
        public void ImagesToGif_RejectsDelayOutsideRange()
        {
            var result = ConversionEngine.ImagesToGif(
                new[] { WritePng(Path.Combine(_root, "a.png"), 8, 8, SKColors.Red) },
                Path.Combine(_root, "out"),
                10);

            Assert.False(result.Success);
            Assert.Contains(result.Errors, e => e.Key == "gui.convert.error.invalidDelay");
        }

        [Fact]
        public void ComposeDirectory_MissingDirectory_Reports()
        {
            var result = ConversionEngine.ComposeDirectory(
                Path.Combine(_root, "missing"),
                Path.Combine(_root, "out"),
                Mp4EncodeQuality.Balanced);

            Assert.False(result.Success);
            Assert.Contains(result.Errors, e => e.Key == "gui.convert.error.missingDirectory");
        }

        [Fact]
        public void ImagesToMp4_WithoutAudio_WritesSilentSourceMp4()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, "本机没有 av*.dll，跳过 MP4 转换用例。");

            var input = Path.Combine(_root, "in");
            var output = Path.Combine(_root, "out");
            Directory.CreateDirectory(input);
            var first = WritePng(Path.Combine(input, "a.png"), 16, 16, SKColors.Red);
            var second = WritePng(Path.Combine(input, "b.png"), 16, 16, SKColors.Green);
            var third = WritePng(Path.Combine(input, "c.png"), 16, 16, SKColors.Blue);

            var result = ConversionEngine.ImagesToMp4(
                new[] { first, second, third },
                Array.Empty<string>(),
                output,
                30,
                Mp4EncodeQuality.Balanced);

            Assert.True(result.Success, Describe(result));
            Assert.Equal(1, result.FileCount);
            var target = Path.Combine(output, "a-frames-mp4", ConversionEngine.Mp4FileName);
            Assert.Equal(target, result.OutputPath);
            Assert.True(File.Exists(target));

            using var stream = File.OpenRead(target);
            var preview = MediaPreview.Load(stream, ".mp4");

            Assert.True(preview.NativeAvailable);
            Assert.Null(preview.Error);
            Assert.NotNull(preview.FrameBgra);
            Assert.Null(preview.AudioCodec);
            Assert.False(string.IsNullOrEmpty(preview.VideoCodec));
            Assert.InRange(preview.Duration.TotalSeconds, 0.05, 2.0);
        }

        [Fact]
        public void ImagesToMp4_UsesFrameCountOverFrameRate()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, "本机没有 av*.dll，跳过 MP4 转换用例。");

            var input = Path.Combine(_root, "frames");
            var output = Path.Combine(_root, "timed");
            Directory.CreateDirectory(input);
            var frames = new List<string>();

            for (var i = 0; i < 10; i++)
            {
                var path = Path.Combine(input, $"{i:000}.png");
                WritePng(path, 16, 16, new SKColor((byte)(i * 20), 0, 0));
                frames.Add(path);
            }

            var result = ConversionEngine.ImagesToMp4(
                frames,
                Array.Empty<string>(),
                output,
                30,
                Mp4EncodeQuality.Balanced);

            Assert.True(result.Success, Describe(result));
            Assert.Equal(1, result.FileCount);
            var batch = Path.Combine(output, "000-frames-mp4");
            var target = Path.Combine(batch, ConversionEngine.Mp4FileName);
            Assert.Equal(new[] { target }, Directory.GetFiles(batch));

            using var stream = File.OpenRead(target);
            var preview = MediaPreview.Load(stream, ".mp4");

            Assert.Null(preview.Error);
            Assert.InRange(preview.Duration.TotalSeconds, 0.30, 0.40);
        }

        [Fact]
        public void ImagesToMp4_FrameHoldSetsDuration()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, "本机没有 av*.dll，跳过 MP4 转换用例。");

            var input = Path.Combine(_root, "hold");
            var output = Path.Combine(_root, "held");
            Directory.CreateDirectory(input);
            var frames = new List<string>();

            for (var i = 0; i < 5; i++)
                frames.Add(WritePng(Path.Combine(input, $"f{i}.png"), 16, 16, SKColors.Red));

            var result = ConversionEngine.ImagesToMp4(
                frames,
                Array.Empty<string>(),
                output,
                30,
                Mp4EncodeQuality.Balanced,
                1000);

            Assert.True(result.Success, Describe(result));

            using var stream = File.OpenRead(result.OutputPath!);
            var preview = MediaPreview.Load(stream, ".mp4");

            Assert.Null(preview.Error);
            Assert.InRange(preview.Duration.TotalSeconds, 4.9, 5.1);
        }

        [Fact]
        public void ImagesToMp4_LoopsRepeatFrames()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, "本机没有 av*.dll，跳过 MP4 转换用例。");

            var input = Path.Combine(_root, "loop");
            var output = Path.Combine(_root, "looped");
            Directory.CreateDirectory(input);
            var frames = new List<string>();

            for (var i = 0; i < 5; i++)
                frames.Add(WritePng(Path.Combine(input, $"g{i}.png"), 16, 16, SKColors.Blue));

            var result = ConversionEngine.ImagesToMp4(
                frames,
                Array.Empty<string>(),
                output,
                30,
                Mp4EncodeQuality.Balanced,
                1000,
                3);

            Assert.True(result.Success, Describe(result));

            using var stream = File.OpenRead(result.OutputPath!);
            var preview = MediaPreview.Load(stream, ".mp4");

            Assert.Null(preview.Error);
            Assert.InRange(preview.Duration.TotalSeconds, 14.7, 15.3);
        }

        [Fact]
        public void ImagesToMp4_CompatibilityMode_PutsMoovBeforeMdatAndKeepsH264()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, "本机没有 av*.dll，跳过 MP4 转换用例。");

            var input = Path.Combine(_root, "compat");
            var output = Path.Combine(_root, "compat-out");
            Directory.CreateDirectory(input);
            var frames = new List<string>();

            for (var i = 0; i < 3; i++)
                frames.Add(WritePng(Path.Combine(input, $"c{i}.png"), 16, 16, SKColors.Green));

            var result = ConversionEngine.ImagesToMp4(
                frames,
                Array.Empty<string>(),
                output,
                30,
                Mp4EncodeQuality.Balanced,
                500,
                1,
                null,
                compatibilityMode: true);

            Assert.True(result.Success, Describe(result));

            var bytes = File.ReadAllBytes(result.OutputPath!);
            var moov = FindTopLevelBox(bytes, "moov");
            var mdat = FindTopLevelBox(bytes, "mdat");

            Assert.True(moov >= 0, "兼容模式产物缺少 moov。");
            Assert.True(mdat >= 0, "兼容模式产物缺少 mdat。");
            Assert.True(moov < mdat, "兼容模式产物没有把 moov 前置。");

            using var stream = File.OpenRead(result.OutputPath!);
            var preview = MediaPreview.Load(stream, ".mp4");

            Assert.Null(preview.Error);
            Assert.Equal("h264", preview.VideoCodec);
            Assert.InRange(preview.Duration.TotalSeconds, 1.4, 1.6);
        }

        private static int FindTopLevelBox(byte[] bytes, string type)
        {
            var offset = 0;

            while (offset + 8 <= bytes.Length)
            {
                var size = (bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];
                var name = Encoding.ASCII.GetString(bytes, offset + 4, 4);

                if (name == type)
                    return offset;
                if (size <= 0)
                    break;
                offset += size;
            }

            return -1;
        }

        [Fact]
        public void ImagesToMp4_WithAudio_AttachesAudioTrack()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, "本机没有 av*.dll，跳过 MP4 转换用例。");

            var input = Path.Combine(_root, "in");
            var output = Path.Combine(_root, "out");
            Directory.CreateDirectory(input);
            var first = WritePng(Path.Combine(input, "a.png"), 16, 16, SKColors.Red);
            var second = WritePng(Path.Combine(input, "b.png"), 16, 16, SKColors.Blue);
            var audio = Fixture("sample-audio.ogg");
            Assert.True(File.Exists(audio), "缺少 Fixtures/sample-audio.ogg");

            var result = ConversionEngine.ImagesToMp4(
                new[] { first, second },
                new[] { audio },
                output,
                30,
                Mp4EncodeQuality.Balanced);

            Assert.True(result.Success, Describe(result));
            var target = Path.Combine(output, "a-frames-mp4", ConversionEngine.Mp4FileName);
            using var stream = File.OpenRead(target);
            var preview = MediaPreview.Load(stream, ".mp4");

            Assert.Null(preview.Error);
            Assert.NotNull(preview.FrameBgra);
            Assert.NotNull(preview.AudioCodec);
            Assert.False(string.IsNullOrEmpty(preview.VideoCodec));
            Assert.Contains(result.Notes, n => n.Key == "gui.convert.note.audioAttached");
        }

        [Fact]
        public void Mp4WithAudio_OutputsAudioSuffixAndNeverOverwritesInput()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, "本机没有 av*.dll，跳过 MP4 转换用例。");

            var input = Path.Combine(_root, "clip.mp4");
            File.Copy(Fixture("sample-video.mp4"), input);
            var original = File.ReadAllBytes(input);

            var result = ConversionEngine.Mp4WithAudio(
                input,
                new[] { Fixture("sample-audio.ogg") },
                _root,
                Mp4EncodeQuality.Balanced);

            Assert.True(result.Success, Describe(result));
            var target = Path.Combine(_root, "clip-audio", "clip-audio.mp4");
            Assert.Equal(target, result.OutputPath);
            Assert.True(File.Exists(target));
            Assert.Equal(original, File.ReadAllBytes(input));

            using var stream = File.OpenRead(target);
            var preview = MediaPreview.Load(stream, ".mp4");

            Assert.Null(preview.Error);
            Assert.NotNull(preview.AudioCodec);
            Assert.Contains(result.Notes, n => n.Key == "gui.convert.note.audioAttached");
        }

        [Fact]
        public void ComposeDirectory_WritesDirectoryNameMp4ToChosenOutput()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, "本机没有 av*.dll，跳过目录合成用例。");

            var input = Path.Combine(_root, "scene");
            var output = Path.Combine(_root, "out");
            Directory.CreateDirectory(Path.Combine(input, "materials"));
            Directory.CreateDirectory(Path.Combine(input, "sounds"));
            File.Copy(Fixture("sample-video.mp4"), Path.Combine(input, "materials", "movie.mp4"));
            File.Copy(Fixture("sample-audio.ogg"), Path.Combine(input, "sounds", "bgm.ogg"));

            var result = ConversionEngine.ComposeDirectory(input, output, Mp4EncodeQuality.Balanced);

            Assert.True(result.Success, Describe(result));
            var target = Path.Combine(output, "scene-compose", "scene.mp4");
            Assert.Equal(target, result.OutputPath);
            Assert.True(File.Exists(target));

            using var stream = File.OpenRead(target);
            var preview = MediaPreview.Load(stream, ".mp4");

            Assert.Null(preview.Error);
            Assert.NotNull(preview.AudioCodec);
        }

        [Fact]
        public void Mp4WithAudio_AcceptsWavAudio()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, "本机没有 av*.dll，跳过 MP4 转换用例。");

            var video = Path.Combine(_root, "clip.mp4");
            File.Copy(Fixture("sample-video.mp4"), video);
            var audio = WriteWav(Path.Combine(_root, "clip.wav"));

            var result = ConversionEngine.Mp4WithAudio(
                video,
                new[] { audio },
                Path.Combine(_root, "wav-out"),
                Mp4EncodeQuality.Balanced);

            Assert.True(result.Success, Describe(result));

            using var stream = File.OpenRead(result.OutputPath!);
            var preview = MediaPreview.Load(stream, ".mp4");

            Assert.Null(preview.Error);
            Assert.NotNull(preview.AudioCodec);
        }

        [Fact]
        public void ComposeDirectory_WavAudioIsComposed()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, "本机没有 av*.dll，跳过目录合成用例。");

            var input = Path.Combine(_root, "wav-scene");
            var output = Path.Combine(_root, "wav-out");
            Directory.CreateDirectory(Path.Combine(input, "sounds"));
            File.Copy(Fixture("sample-video.mp4"), Path.Combine(input, "movie.mp4"));
            WriteWav(Path.Combine(input, "sounds", "song.wav"));

            var result = ConversionEngine.ComposeDirectory(input, output, Mp4EncodeQuality.Balanced);

            Assert.True(result.Success, Describe(result));

            using var stream = File.OpenRead(result.OutputPath!);
            var preview = MediaPreview.Load(stream, ".mp4");

            Assert.Null(preview.Error);
            // P1-3：wav 必须真的进入音轨，而不是被导出后静默丢弃。
            Assert.NotNull(preview.AudioCodec);
            Assert.DoesNotContain(result.Notes, n => n.Key == "gui.convert.note.audioSkipped");
        }

        [Fact]
        public void ComposeDirectory_UnsupportedAudioReportsSkippedNote()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, "本机没有 av*.dll，跳过目录合成用例。");

            var input = Path.Combine(_root, "skip-scene");
            var output = Path.Combine(_root, "skip-out");
            Directory.CreateDirectory(Path.Combine(input, "sounds"));
            File.Copy(Fixture("sample-video.mp4"), Path.Combine(input, "movie.mp4"));
            File.Copy(Fixture("sample-audio.ogg"), Path.Combine(input, "sounds", "bgm.ogg"));
            File.WriteAllBytes(Path.Combine(input, "sounds", "voice.wma"), new byte[] { 1, 2, 3, 4 });

            var result = ConversionEngine.ComposeDirectory(input, output, Mp4EncodeQuality.Balanced);

            Assert.True(result.Success, Describe(result));
            var note = Assert.Single(result.Notes, n => n.Key == "gui.convert.note.audioSkipped");
            Assert.Contains("voice.wma", string.Join("、", note.Arguments));
        }

        [Fact]
        public void ImagesToMp4_PreservesColorChannels()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, "本机没有 av*.dll，跳过颜色通道用例。");

            var input = Path.Combine(_root, "color-in");
            var output = Path.Combine(_root, "color-out");
            Directory.CreateDirectory(input);
            var first = WritePng(Path.Combine(input, "r0.png"), 32, 32, SKColors.Red);
            var second = WritePng(Path.Combine(input, "r1.png"), 32, 32, SKColors.Red);

            var result = ConversionEngine.ImagesToMp4(
                new[] { first, second },
                Array.Empty<string>(),
                output,
                30,
                Mp4EncodeQuality.Balanced,
                holdMilliseconds: 200);

            Assert.True(result.Success, Describe(result));

            using var stream = File.OpenRead(result.OutputPath!);
            var preview = MediaPreview.Load(stream, ".mp4");

            Assert.Null(preview.Error);
            Assert.NotNull(preview.FrameBgra);

            var frame = preview.FrameBgra!;
            var pixel = (preview.FrameHeight / 2 * preview.FrameWidth + preview.FrameWidth / 2) * 4;

            // BGRA：纯红必须仍偏红。图片帧是 RGBA，编码器按 BGRA 解释时红蓝会互换。
            Assert.True(frame[pixel + 2] > 180, "R=" + frame[pixel + 2]);
            Assert.True(frame[pixel + 1] < 80, "G=" + frame[pixel + 1]);
            Assert.True(frame[pixel] < 80, "B=" + frame[pixel]);
        }

        // 16-bit 单声道 8 kHz 正弦 WAV：不依赖外部工具，用来验证 wav 参与合成。
        private static string WriteWav(string path, int sampleRate = 8000, double seconds = 0.5)
        {
            var samples = (int)(sampleRate * seconds);
            var dataBytes = samples * 2;

            using var writeStream = File.Create(path);
            using var writer = new BinaryWriter(writeStream);

            writer.Write("RIFF"u8.ToArray());
            writer.Write(36 + dataBytes);
            writer.Write("WAVE"u8.ToArray());
            writer.Write("fmt "u8.ToArray());
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(sampleRate);
            writer.Write(sampleRate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8.ToArray());
            writer.Write(dataBytes);

            for (var i = 0; i < samples; i++)
                writer.Write((short)(Math.Sin(2 * Math.PI * 440 * i / sampleRate) * 12000));

            return path;
        }

        private static string Fixture(string name)
            => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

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

        private static string Describe(ConversionOutcome result)
        {
            return result.Errors.Count == 0
                ? result.Detail ?? string.Empty
                : string.Join("; ", result.Errors.Select(e => e.Key + "[" + string.Join(",", e.Arguments) + "]"));
        }
    }
}
