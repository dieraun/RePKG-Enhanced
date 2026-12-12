// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced 测试）
//
// 重点验证"视频轨零转码"：输入 mp4 的每个视频包的载荷 CRC32 必须与输出 mp4 的逐个相等。

using System;
using System.Collections.Generic;
using System.IO;
using FFmpeg.AutoGen;
using RePKG.Muxing;
using Xunit;

namespace RePKG.Tests.Muxing
{
    public sealed unsafe class Mp4ComposerTests
    {
        private const string SkipReason = "本机/CI 没有 av*.dll，跳过进程内合成测试";

        [Fact]
        public void Compose_WritesMp4WithH264VideoAndAacAudio()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, SkipReason);

            using var temp = new TempDirectory();
            var output = Path.Combine(temp.Path, "out.mp4");

            var result = Mp4Composer.Compose(new Mp4ComposeRequest(
                Fixture("sample-video.mp4"),
                new[] { Fixture("sample-audio.ogg") },
                output));

            Assert.True(File.Exists(output));
            Assert.True(result.BytesWritten > 0);
            Assert.Equal(output, result.OutputPath);
            Assert.True(result.VideoPackets >= 1);
            Assert.True(result.AudioPackets >= 1);

            var (streams, codecs) = Probe(output);

            Assert.Equal(2, streams);
            Assert.Contains("h264", codecs);
            Assert.Contains("aac", codecs);
        }

        [Fact]
        public void Compose_WithoutAudio_WritesVideoOnly()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, SkipReason);

            using var temp = new TempDirectory();
            var output = Path.Combine(temp.Path, "silent.mp4");

            var result = Mp4Composer.Compose(new Mp4ComposeRequest(
                Fixture("sample-video.mp4"),
                Array.Empty<string>(),
                output,
                AllowNoAudio: true));

            Assert.True(File.Exists(output));
            Assert.Equal(1, result.VideoPackets > 0 ? 1 : 0);
            Assert.Equal(0, result.AudioPackets);

            var (streams, codecs) = Probe(output);

            Assert.Equal(1, streams);
            Assert.Contains("h264", codecs);
            Assert.DoesNotContain("aac", codecs);
        }

        [Fact]
        public void Compose_TranscodesHevcAndNotesLoss()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, SkipReason);

            using var temp = new TempDirectory();
            var output = Path.Combine(temp.Path, "hevc.mp4");

            var result = Mp4Composer.Compose(new Mp4ComposeRequest(
                Fixture("sample-hevc.mp4"),
                new[] { Fixture("sample-audio.ogg") },
                output));

            Assert.True(result.Transcoded);
            Assert.NotNull(result.Note);
            Assert.Contains("有损", result.Note);

            var (streams, codecs) = Probe(output);

            Assert.Equal(2, streams);
            // 转码目标由自动优选决定（H.264 优先，全部失败才回退 MPEG-4 Part 2）。
            Assert.Contains(codecs, codec => codec is "h264" or "mpeg4");
            Assert.Contains("aac", codecs);
            Assert.DoesNotContain("hevc", codecs);
        }

        [Fact]
        public void Compose_DurationMatchesVideoWithinTolerance()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, SkipReason);

            using var temp = new TempDirectory();
            var output = Path.Combine(temp.Path, "out.mp4");

            var result = Mp4Composer.Compose(new Mp4ComposeRequest(
                Fixture("sample-video.mp4"),
                new[] { Fixture("sample-audio.ogg") },
                output));

            Assert.InRange(result.Duration.TotalSeconds, 0.9, 1.2);
        }

        [Fact]
        public void Compose_CopiesVideoPacketsVerbatim()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, SkipReason);

            using var temp = new TempDirectory();
            var output = Path.Combine(temp.Path, "out.mp4");

            Mp4Composer.Compose(new Mp4ComposeRequest(
                Fixture("sample-video.mp4"),
                new[] { Fixture("sample-audio.ogg") },
                output));

            var input = VideoPacketCrcs(Fixture("sample-video.mp4"));
            var composed = VideoPacketCrcs(output);

            // 允许 ±1 个包的差异（容器可能在首尾多/少一个包），但载荷必须逐个相同。
            Assert.InRange(Math.Abs(composed.Count - input.Count), 0, 1);

            var count = Math.Min(input.Count, composed.Count);

            for (var i = 0; i < count; i++)
                Assert.Equal(input[i], composed[i]);
        }

        [Fact]
        public void Compose_TwiceOverwritesOutput_WithoutLeftovers()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, SkipReason);

            using var temp = new TempDirectory();
            var output = Path.Combine(temp.Path, "out.mp4");
            var request = new Mp4ComposeRequest(
                Fixture("sample-video.mp4"),
                new[] { Fixture("sample-audio.ogg") },
                output);

            var first = Mp4Composer.Compose(request);
            var second = Mp4Composer.Compose(request);

            Assert.True(File.Exists(output));
            Assert.Equal(first.VideoPackets, second.VideoPackets);
            Assert.Equal(first.AudioPackets, second.AudioPackets);
            Assert.False(File.Exists(output + ".partial"));
            Assert.Empty(Directory.GetFiles(temp.Path, "*.partial"));
        }

        [Fact]
        public void Compose_MissingAudio_Throws_AndLeavesNoHalfWrittenFile()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, SkipReason);

            using var temp = new TempDirectory();
            var output = Path.Combine(temp.Path, "out.mp4");

            Assert.Throws<Mp4ComposeException>(() => Mp4Composer.Compose(new Mp4ComposeRequest(
                Fixture("sample-video.mp4"),
                new[] { Path.Combine(temp.Path, "missing.ogg") },
                output)));

            Assert.False(File.Exists(output));
            Assert.False(File.Exists(output + ".partial"));
        }

        [Fact]
        public void Compose_ConcatenatesMultipleOgg()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, SkipReason);

            using var temp = new TempDirectory();
            var output = Path.Combine(temp.Path, "out.mp4");
            var audio = Fixture("sample-audio.ogg");

            var result = Mp4Composer.Compose(new Mp4ComposeRequest(
                Fixture("sample-video.mp4"),
                new[] { audio, audio },
                output));

            // 两段 1 秒音频会被裁到视频时长（1 秒），包数应明显多于单段但不超过 2 秒。
            Assert.True(result.AudioPackets >= 40);
            Assert.InRange(result.Duration.TotalSeconds, 0.9, 1.2);
        }

        private static string Fixture(string name)
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

            if (!File.Exists(path))
                throw new FileNotFoundException("测试素材缺失：" + path, path);

            return path;
        }

        /// <summary>用 avformat 打开文件，返回（流数量，视频/音频编码名列表）。</summary>
        private static (int Streams, List<string> Codecs) Probe(string path)
        {
            AVFormatContext* context = null;

            try
            {
                if (ffmpeg.avformat_open_input(&context, path, null, null) < 0 || context == null)
                    throw new InvalidOperationException("打不开：" + path);

                if (ffmpeg.avformat_find_stream_info(context, null) < 0)
                    throw new InvalidOperationException("读不出流信息：" + path);

                var codecs = new List<string>();

                for (var i = 0u; i < context->nb_streams; i++)
                {
                    var codecId = context->streams[i]->codecpar->codec_id;
                    var descriptor = ffmpeg.avcodec_descriptor_get(codecId);

                    codecs.Add(descriptor != null ? System.Runtime.InteropServices.Marshal.PtrToStringAnsi((IntPtr)descriptor->name) ?? codecId.ToString() : codecId.ToString());
                }

                return ((int)context->nb_streams, codecs);
            }
            finally
            {
                if (context != null)
                    ffmpeg.avformat_close_input(&context);
            }
        }

        /// <summary>读出文件里第一条视频流的所有包载荷 CRC32（按顺序）。</summary>
        private static List<uint> VideoPacketCrcs(string path)
        {
            AVFormatContext* context = null;
            AVPacket* packet = null;

            try
            {
                if (ffmpeg.avformat_open_input(&context, path, null, null) < 0 || context == null)
                    throw new InvalidOperationException("打不开：" + path);

                if (ffmpeg.avformat_find_stream_info(context, null) < 0)
                    throw new InvalidOperationException("读不出流信息：" + path);

                var index = ffmpeg.av_find_best_stream(context, AVMediaType.AVMEDIA_TYPE_VIDEO, -1, -1, null, 0);

                if (index < 0)
                    throw new InvalidOperationException("没有视频流：" + path);

                packet = ffmpeg.av_packet_alloc();

                if (packet == null)
                    throw new InvalidOperationException("分配 AVPacket 失败。");

                var crcs = new List<uint>();

                while (ffmpeg.av_read_frame(context, packet) >= 0)
                {
                    if (packet->stream_index == index)
                        crcs.Add(Crc32.Compute(new ReadOnlySpan<byte>(packet->data, packet->size)));

                    ffmpeg.av_packet_unref(packet);
                }

                return crcs;
            }
            finally
            {
                if (packet != null)
                    ffmpeg.av_packet_free(&packet);

                if (context != null)
                    ffmpeg.avformat_close_input(&context);
            }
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

        /// <summary>zlib 多项式 CRC32，只用于比对载荷，不追求性能。</summary>
        private static class Crc32
        {
            private static readonly uint[] Table = CreateTable();

            internal static uint Compute(ReadOnlySpan<byte> data)
            {
                var crc = 0xFFFFFFFFu;

                foreach (var b in data)
                    crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);

                return crc ^ 0xFFFFFFFFu;
            }

            private static uint[] CreateTable()
            {
                var table = new uint[256];

                for (uint i = 0; i < 256; i++)
                {
                    var value = i;

                    for (var bit = 0; bit < 8; bit++)
                        value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;

                    table[i] = value;
                }

                return table;
            }
        }
    }
}
