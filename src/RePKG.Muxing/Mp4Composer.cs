// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
//
// 进程内 MP4 合成：
//   * 视频轨：H.264 / MPEG-4 Part 2 走参数拷贝直通；其它编码先由 Mp4Transcoder 解码并
//     重编码为 MPEG-4 Part 2（有损，结果里带 Note）；
//   * 音频轨：每条 ogg/mp3 解码 → swresample 统一成 48 kHz / 立体声 / fltp → AAC 编码，
//     按时间戳与视频包交错写入；短音频补静音，长音频按视频时长裁剪（允许 ±1 个包的误差）；
//   * 没有音频时允许写只有视频轨的 MP4（AllowNoAudio）。
//   * 输出后复核流数（有音 1+1、无音 1+0）。
//
// 为什么不用 FFMediaToolkit：它的 API 只有"解码到原始帧 / 从原始帧编码"，视频必须二次编码，
// 不满足"视频轨零转码"的硬要求。
//
// 线程安全：FFmpeg.AutoGen 的绑定是进程级全局状态，Compose 内部用静态锁串行化。

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using FFmpeg.AutoGen;

namespace RePKG.Muxing
{
    /// <summary>把 H.264 视频轨与 ogg 音频合成 MP4 的进程内实现。</summary>
    public static unsafe class Mp4Composer
    {
        /// <summary>统一的重采样目标采样率。</summary>
        private const int AudioSampleRate = 48000;

        /// <summary>统一的重采样目标声道数（立体声）。</summary>
        private const int AudioChannels = 2;

        /// <summary>每次送给编码器的采样数上限。</summary>
        private const int AudioChunkSamples = 4096;

        /// <summary>裁剪音频时允许超出的秒数（约一个 AAC 包）。</summary>
        private const double TrimTolerance = 0.1;

        private static readonly object Gate = new object();

        /// <summary>原生库是否存在且能取到版本号。</summary>
        public static bool IsAvailable => NativeFfmpeg.EnsureReady(out _);

        /// <summary>实际加载到的原生库版本（不可用时为 null），用于诊断输出。</summary>
        public static string? NativeVersion => NativeFfmpeg.EnsureReady(out _) ? NativeFfmpeg.Version : null;

        /// <summary>实际使用的原生库目录（不可用时为 null）。</summary>
        public static string? NativeDirectory => NativeFfmpeg.EnsureReady(out _) ? NativeFfmpeg.Directory : null;

        /// <summary>
        /// 合成 MP4。失败时抛 <see cref="Mp4ComposeException"/>；
        /// 原生库不可用时抛 <see cref="Mp4ComposeUnavailableException"/>。
        /// 不留下半成品文件（先写 <c>.partial</c>，成功后才改名）。
        /// </summary>
        public static Mp4ComposeResult Compose(Mp4ComposeRequest request, CancellationToken cancellationToken = default)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            if (!NativeFfmpeg.EnsureReady(out var error))
                throw new Mp4ComposeUnavailableException(error ?? Mp4ComposeUnavailableException.DefaultMessage);

            lock (Gate)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return ComposeCore(request, cancellationToken);
            }
        }

        private static Mp4ComposeResult ComposeCore(Mp4ComposeRequest request, CancellationToken cancellationToken)
        {
            var videoPath = RequireFile(request.VideoPath, "视频");
            var audioPaths = new List<string>(request.AudioPaths?.Count ?? 0);

            if (request.AudioPaths != null)
            {
                foreach (var path in request.AudioPaths)
                    audioPaths.Add(RequireFile(path, "音频"));
            }

            if (audioPaths.Count == 0 && !request.AllowNoAudio)
                throw new Mp4ComposeException("至少需要一个音频文件（或显式允许无声视频）。");

            if (string.IsNullOrWhiteSpace(request.OutputPath))
                throw new Mp4ComposeException("输出路径不能为空。");

            var outputPath = Path.GetFullPath(request.OutputPath);
            var directory = Path.GetDirectoryName(outputPath);

            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var partialPath = outputPath + ".partial";

            TryDelete(partialPath);

            string? temporaryVideo = null;

            try
            {
                var prepared = PrepareVideo(videoPath, request.Quality, request.CompatibilityMode, cancellationToken);
                temporaryVideo = prepared.TemporaryPath;

                var (videoPackets, audioPackets, duration) = Mux(
                    prepared.VideoPath,
                    audioPaths,
                    partialPath,
                    request.AllowNoAudio,
                    request.CompatibilityMode ? CompatibilityAudioBitRate : GetAudioBitRate(request.Quality),
                    request.CompatibilityMode,
                    cancellationToken);

                VerifyStreamCounts(partialPath, audioPaths.Count > 0);

                var bytes = new FileInfo(partialPath).Length;

                File.Move(partialPath, outputPath, overwrite: true);

                return new Mp4ComposeResult(
                    outputPath,
                    bytes,
                    videoPackets,
                    audioPackets,
                    duration,
                    prepared.Transcoded,
                    prepared.Note);
            }
            catch
            {
                TryDelete(partialPath);
                throw;
            }
            finally
            {
                if (temporaryVideo != null)
                    TryDelete(temporaryVideo);
            }
        }

        private static (string VideoPath, string? TemporaryPath, bool Transcoded, string? Note) PrepareVideo(
            string videoPath,
            Mp4EncodeQuality quality,
            bool compatibilityMode,
            CancellationToken cancellationToken)
        {
            var codecId = ProbeVideoCodec(videoPath);

            // 兼容模式要求视频轨是 H.264：MPEG-4 Part 2 源也要转码。
            if (codecId == AVCodecID.AV_CODEC_ID_H264 || (codecId == AVCodecID.AV_CODEC_ID_MPEG4 && !compatibilityMode))
                return (videoPath, null, false, null);

            var codecName = ffmpeg.avcodec_get_name(codecId);

            if (ffmpeg.avcodec_find_decoder(codecId) == null)
                throw new Mp4ComposeException("该源编码不支持转码（缺少解码器）：" + codecName);

            var temporaryPath = Path.Combine(Path.GetTempPath(), "repkg-" + Guid.NewGuid().ToString("N") + ".mp4");

            var transcoded = Mp4Transcoder.Transcode(
                videoPath, temporaryPath, quality, cancellationToken, compatibilityMode);
            var note = compatibilityMode
                ? "已转码，画质有损（" + transcoded.SourceCodec + " → H.264）"
                : "已转码，画质有损（" + transcoded.SourceCodec + " → MPEG-4 Part 2）";

            if (transcoded.Cropped)
                note += "；源尺寸为奇数，已裁为偶数";

            return (temporaryPath, temporaryPath, true, note);
        }

        private static AVCodecID ProbeVideoCodec(string videoPath)
        {
            AVFormatContext* input = null;

            try
            {
                if (ffmpeg.avformat_open_input(&input, videoPath, null, null) < 0 || input == null)
                    throw new Mp4ComposeException("打不开视频文件：" + videoPath);

                if (ffmpeg.avformat_find_stream_info(input, null) < 0)
                    throw new Mp4ComposeException("读不出视频文件的信息：" + videoPath);

                var index = ffmpeg.av_find_best_stream(input, AVMediaType.AVMEDIA_TYPE_VIDEO, -1, -1, null, 0);

                if (index < 0)
                    throw new Mp4ComposeException("视频文件里没有视频流：" + videoPath);

                return input->streams[index]->codecpar->codec_id;
            }
            finally
            {
                if (input != null)
                    ffmpeg.avformat_close_input(&input);
            }
        }

        private static void VerifyStreamCounts(string path, bool hasAudio)
        {
            AVFormatContext* input = null;

            try
            {
                if (ffmpeg.avformat_open_input(&input, path, null, null) < 0 || input == null)
                    throw new Mp4ComposeException("合成后复核失败：打不开输出文件。");

                if (ffmpeg.avformat_find_stream_info(input, null) < 0)
                    throw new Mp4ComposeException("合成后复核失败：读不出输出文件信息。");

                var video = 0;
                var audio = 0;

                for (var i = 0u; i < input->nb_streams; i++)
                {
                    switch (input->streams[i]->codecpar->codec_type)
                    {
                        case AVMediaType.AVMEDIA_TYPE_VIDEO:
                            video++;
                            break;
                        case AVMediaType.AVMEDIA_TYPE_AUDIO:
                            audio++;
                            break;
                    }
                }

                var expectedAudio = hasAudio ? 1 : 0;

                if (video != 1 || audio != expectedAudio)
                    throw new Mp4ComposeException($"合成后复核失败：期望 {1 + expectedAudio} 条流（视频 1 / 音频 {expectedAudio}），实际视频 {video} / 音频 {audio}。");
            }
            finally
            {
                if (input != null)
                    ffmpeg.avformat_close_input(&input);
            }
        }

        // 兼容模式统一 AAC-LC 128 kbps（G5 验收口径）。
        private const int CompatibilityAudioBitRate = 128_000;

        private static int GetAudioBitRate(Mp4EncodeQuality quality)
            => quality switch
            {
                Mp4EncodeQuality.Maximum or Mp4EncodeQuality.VeryHigh => 256_000,
                Mp4EncodeQuality.High => 192_000,
                Mp4EncodeQuality.AboveMedium => 160_000,
                Mp4EncodeQuality.Balanced or Mp4EncodeQuality.BelowMedium => 128_000,
                _ => 96_000
            };

        private static (int VideoPackets, int AudioPackets, TimeSpan Duration) Mux(
            string videoPath,
            List<string> audioPaths,
            string outputPath,
            bool allowNoAudio,
            int audioBitRate,
            bool compatibilityMode,
            CancellationToken cancellationToken)
        {
            AVFormatContext* videoInput = null;
            AVFormatContext* output = null;
            AVCodecContext* encoder = null;
            AVPacket* packet = null;
            var audioInputs = new List<AudioInput>(audioPaths.Count);
            var audioPackets = new List<IntPtr>();
            var headerWritten = false;

            var videoPackets = 0;

            if (audioPaths.Count == 0 && !allowNoAudio)
                throw new Mp4ComposeException("至少需要一个音频文件（或显式允许无声视频）。");

            try
            {
                // ── 1. 视频输入 ──────────────────────────────────────────────
                if (ffmpeg.avformat_open_input(&videoInput, videoPath, null, null) < 0 || videoInput == null)
                    throw new Mp4ComposeException("打不开视频文件：" + videoPath);

                if (ffmpeg.avformat_find_stream_info(videoInput, null) < 0)
                    throw new Mp4ComposeException("读不出视频文件的信息：" + videoPath);

                var videoIndex = -1;

                for (var i = 0u; i < videoInput->nb_streams; i++)
                {
                    var stream = videoInput->streams[i];

                    if (stream->codecpar->codec_type == AVMediaType.AVMEDIA_TYPE_VIDEO &&
                        (stream->codecpar->codec_id == AVCodecID.AV_CODEC_ID_H264 ||
                         stream->codecpar->codec_id == AVCodecID.AV_CODEC_ID_MPEG4))
                    {
                        videoIndex = (int)i;
                        break;
                    }
                }

                if (videoIndex < 0)
                    throw new Mp4ComposeException("视频文件里没有 H.264/MPEG-4 视频流。");

                var videoStream = videoInput->streams[videoIndex];
                var videoSeconds = ProbeDuration(videoInput, videoStream);

                // ── 2. 音频输入（先全部打开，坏文件在写出任何东西之前就失败）─────
                foreach (var path in audioPaths)
                    audioInputs.Add(AudioInput.Open(path));

                // ── 3. 输出容器与两条流 ─────────────────────────────────────
                if (ffmpeg.avformat_alloc_output_context2(&output, null, "mp4", outputPath) < 0 || output == null)
                    throw new Mp4ComposeException("创建 MP4 输出上下文失败。");

                var outputVideo = ffmpeg.avformat_new_stream(output, null);

                if (outputVideo == null)
                    throw new Mp4ComposeException("创建视频输出流失败。");

                // 时间基与输入一致：后面 av_packet_rescale_ts 就是恒等变换。
                outputVideo->time_base = videoStream->time_base;

                if (ffmpeg.avcodec_parameters_copy(outputVideo->codecpar, videoStream->codecpar) < 0)
                    throw new Mp4ComposeException("复制视频流参数（含 avcC extradata）失败。");

                if (compatibilityMode)
                {
                    // 兼容模式要求容器带 BT.709 标记；直通源可能没写，补在流参数上。
                    outputVideo->codecpar->color_range = AVColorRange.AVCOL_RANGE_MPEG;
                    outputVideo->codecpar->color_space = AVColorSpace.AVCOL_SPC_BT709;
                    outputVideo->codecpar->color_primaries = AVColorPrimaries.AVCOL_PRI_BT709;
                    outputVideo->codecpar->color_trc = AVColorTransferCharacteristic.AVCOL_TRC_BT709;
                }

                AVStream* outputAudio = null;

                if (audioPaths.Count > 0)
                {
                    var aacCodec = ffmpeg.avcodec_find_encoder(AVCodecID.AV_CODEC_ID_AAC);

                    if (aacCodec == null)
                        throw new Mp4ComposeException("原生库没有 AAC 编码器（需要带 aac 编码器的 FFmpeg 共享构建）。");

                    encoder = ffmpeg.avcodec_alloc_context3(aacCodec);

                    if (encoder == null)
                        throw new Mp4ComposeException("创建 AAC 编码器失败。");

                    encoder->sample_fmt = AVSampleFormat.AV_SAMPLE_FMT_FLTP;
                    encoder->sample_rate = AudioSampleRate;
                    ffmpeg.av_channel_layout_default(&encoder->ch_layout, AudioChannels);
                    encoder->bit_rate = audioBitRate;
                    encoder->time_base = new AVRational { num = 1, den = AudioSampleRate };

                    if (ffmpeg.avcodec_open2(encoder, aacCodec, null) < 0)
                        throw new Mp4ComposeException("打开 AAC 编码器失败。");

                    outputAudio = ffmpeg.avformat_new_stream(output, null);

                    if (outputAudio == null)
                        throw new Mp4ComposeException("创建音频输出流失败。");

                    outputAudio->time_base = encoder->time_base;

                    if (ffmpeg.avcodec_parameters_from_context(outputAudio->codecpar, encoder) < 0)
                        throw new Mp4ComposeException("写出音频流参数失败。");
                }

                if (ffmpeg.avio_open(&output->pb, outputPath, ffmpeg.AVIO_FLAG_WRITE) < 0)
                    throw new Mp4ComposeException("创建输出文件失败：" + outputPath);

                if (ffmpeg.avformat_write_header(output, null) < 0)
                    throw new Mp4ComposeException("写 MP4 头失败。");

                headerWritten = true;

                // ── 4. 音频：逐条解码 → 重采样 → AAC 编码，包先攒起来 ────────
                if (encoder != null)
                {
                    long sampleCursor = 0;

                    foreach (var audio in audioInputs)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        sampleCursor = audio.DecodeAndEncode(encoder, sampleCursor, audioPackets, cancellationToken);
                    }

                    PadSilence(encoder, sampleCursor, videoSeconds, audioPackets, cancellationToken);
                    FlushEncoder(encoder, audioPackets);
                }

                // ── 5. 写包：视频包驱动，按时间戳交错插入音频包 ────────────
                packet = ffmpeg.av_packet_alloc();

                if (packet == null)
                    throw new Mp4ComposeException("分配 AVPacket 失败。");

                var audioCursor = 0;
                var lastVideoSeconds = 0.0;

                while (true)
                {
                    var read = ffmpeg.av_read_frame(videoInput, packet);

                    if (read == ffmpeg.AVERROR_EOF)
                        break;

                    if (read < 0)
                        throw new Mp4ComposeException("读取视频包失败。");

                    cancellationToken.ThrowIfCancellationRequested();

                    if (packet->stream_index != videoIndex)
                    {
                        ffmpeg.av_packet_unref(packet);
                        continue;
                    }

                    var position = PacketSeconds(packet, videoStream->time_base);
                    lastVideoSeconds = Math.Max(lastVideoSeconds, position);

                    if (outputAudio != null && encoder != null)
                        audioCursor = DrainAudio(audioPackets, audioCursor, position, videoSeconds, output, outputAudio->index, encoder->time_base);

                    packet->stream_index = outputVideo->index;
                    ffmpeg.av_packet_rescale_ts(packet, videoStream->time_base, outputVideo->time_base);

                    if (ffmpeg.av_interleaved_write_frame(output, packet) < 0)
                        throw new Mp4ComposeException("写视频包失败。");

                    videoPackets++;
                }

                // 视频读完后把剩下的音频全部写出（仍按视频时长裁剪）。
                if (outputAudio != null && encoder != null)
                    DrainAudio(audioPackets, audioCursor, double.PositiveInfinity, videoSeconds, output, outputAudio->index, encoder->time_base);

                if (ffmpeg.av_write_trailer(output) < 0)
                    throw new Mp4ComposeException("写 MP4 尾失败。");

                // 尾已写完：必须清标记，否则 finally 会再次调用 av_write_trailer，
                // 此时 libavformat 内部状态已释放，会直接原生访问冲突崩溃。
                headerWritten = false;

                var durationSeconds = videoSeconds > 0 ? videoSeconds : lastVideoSeconds;

                return (videoPackets, audioPackets.Count, TimeSpan.FromSeconds(durationSeconds));
            }
            finally
            {
                if (output != null)
                {
                    if (headerWritten)
                        ffmpeg.av_write_trailer(output);

                    if (output->pb != null)
                    {
                        var pb = output->pb;
                        ffmpeg.avio_closep(&pb);
                        output->pb = null;
                    }

                    ffmpeg.avformat_free_context(output);
                }

                foreach (var p in audioPackets)
                {
                    var temp = (AVPacket*)p;
                    ffmpeg.av_packet_free(&temp);
                }

                if (packet != null)
                    ffmpeg.av_packet_free(&packet);

                if (encoder != null)
                    ffmpeg.avcodec_free_context(&encoder);

                foreach (var audio in audioInputs)
                    audio.Dispose();

                if (videoInput != null)
                    ffmpeg.avformat_close_input(&videoInput);
            }
        }
        private static void PadSilence(
            AVCodecContext* encoder,
            long sampleCursor,
            double videoSeconds,
            List<IntPtr> sink,
            CancellationToken cancellationToken)
        {
            if (videoSeconds <= 0)
                return;

            var target = (long)Math.Ceiling(videoSeconds * AudioSampleRate);

            if (sampleCursor >= target)
                return;

            var frameSize = encoder->frame_size > 0 ? encoder->frame_size : 1024;
            AVFrame* frame = null;

            try
            {
                frame = ffmpeg.av_frame_alloc();

                if (frame == null)
                    throw new Mp4ComposeException("分配静音帧失败。");

                frame->format = (int)AVSampleFormat.AV_SAMPLE_FMT_FLTP;
                frame->sample_rate = AudioSampleRate;
                ffmpeg.av_channel_layout_default(&frame->ch_layout, AudioChannels);
                frame->nb_samples = frameSize;

                if (ffmpeg.av_frame_get_buffer(frame, 0) < 0)
                    throw new Mp4ComposeException("分配静音帧缓冲区失败。");

                while (sampleCursor < target)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (ffmpeg.av_frame_make_writable(frame) < 0)
                        throw new Mp4ComposeException("静音帧不可写。");

                    ffmpeg.av_samples_set_silence(frame->extended_data, 0, frameSize, AudioChannels, AVSampleFormat.AV_SAMPLE_FMT_FLTP);
                    frame->nb_samples = frameSize;
                    frame->pts = sampleCursor;

                    if (ffmpeg.avcodec_send_frame(encoder, frame) < 0)
                        throw new Mp4ComposeException("送静音帧给 AAC 编码器失败。");

                    sampleCursor += frameSize;
                    DrainEncoder(encoder, sink);
                }
            }
            finally
            {
                if (frame != null)
                    ffmpeg.av_frame_free(&frame);
            }
        }

        private static string RequireFile(string? path, string label)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new Mp4ComposeException(label + "路径不能为空。");

            var full = Path.GetFullPath(path);

            if (!File.Exists(full))
                throw new Mp4ComposeException(label + "文件不存在：" + full);

            return full;
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (IOException)
            {
                // 清理失败不应掩盖真正的错误。
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private static double ProbeDuration(AVFormatContext* input, AVStream* stream)
        {
            if (stream->duration > 0)
                return stream->duration * ffmpeg.av_q2d(stream->time_base);

            if (input->duration > 0)
                return input->duration / (double)ffmpeg.AV_TIME_BASE;

            return 0;
        }

        private static double PacketSeconds(AVPacket* packet, AVRational timeBase)
        {
            var timestamp = packet->pts;

            if (timestamp == ffmpeg.AV_NOPTS_VALUE)
                timestamp = packet->dts;

            return timestamp == ffmpeg.AV_NOPTS_VALUE ? 0 : timestamp * ffmpeg.av_q2d(timeBase);
        }

        /// <summary>
        /// 把时间戳已到的音频包写进输出。由视频包驱动调用，保证音视频交错。
        /// 超过视频时长的音频包直接丢弃；每次调用都从 <paramref name="cursor"/> 继续。
        /// </summary>
        private static int DrainAudio(
            List<IntPtr> packets,
            int cursor,
            double untilSeconds,
            double videoSeconds,
            AVFormatContext* output,
            int streamIndex,
            AVRational timeBase)
        {
            while (cursor < packets.Count)
            {
                var packet = (AVPacket*)packets[cursor];
                var at = packet->pts == ffmpeg.AV_NOPTS_VALUE ? 0 : packet->pts / (double)AudioSampleRate;

                if (at > untilSeconds)
                    break;

                if (at > videoSeconds + TrimTolerance)
                {
                    cursor++;
                    continue;
                }

                packet->stream_index = streamIndex;
                ffmpeg.av_packet_rescale_ts(packet, timeBase, timeBase);

                if (ffmpeg.av_interleaved_write_frame(output, packet) < 0)
                    throw new Mp4ComposeException("写音频包失败。");

                cursor++;
            }

            return cursor;
        }

        private static void FlushEncoder(AVCodecContext* encoder, List<IntPtr> sink)
        {
            ffmpeg.avcodec_send_frame(encoder, null);
            DrainEncoder(encoder, sink);
        }

        private static void DrainEncoder(AVCodecContext* encoder, List<IntPtr> sink)
        {
            while (true)
            {
                var packet = ffmpeg.av_packet_alloc();

                if (packet == null)
                    throw new Mp4ComposeException("分配 AVPacket 失败。");

                var ret = ffmpeg.avcodec_receive_packet(encoder, packet);

                if (ret == ffmpeg.AVERROR(ffmpeg.EAGAIN) || ret == ffmpeg.AVERROR_EOF)
                {
                    ffmpeg.av_packet_free(&packet);
                    return;
                }

                if (ret < 0)
                {
                    ffmpeg.av_packet_free(&packet);
                    throw new Mp4ComposeException("AAC 编码失败。");
                }

                sink.Add((IntPtr)packet);
            }
        }

        /// <summary>一条 ogg/mp3 输入：解码并重采样到统一的 48 kHz 立体声 fltp。</summary>
        private sealed unsafe class AudioInput : IDisposable
        {
            private AVFormatContext* _context;
            private AVCodecContext* _decoder;
            private SwrContext* _resampler;
            private AVPacket* _packet;
            private AVFrame* _converted;
            private AVFrame* _encodeFrame;
            private int _frameSize;
            private readonly List<float>[] _carry = { new List<float>(), new List<float>() };
            private long _carryStart = -1;
            private int _streamIndex;

            internal static AudioInput Open(string path)
            {
                var input = new AudioInput();

                try
                {
                    AVFormatContext* context = null;

                    if (ffmpeg.avformat_open_input(&context, path, null, null) < 0 || context == null)
                        throw new Mp4ComposeException("打不开音频文件：" + path);

                    input._context = context;

                    if (ffmpeg.avformat_find_stream_info(input._context, null) < 0)
                        throw new Mp4ComposeException("读不出音频文件的信息：" + path);

                    var index = ffmpeg.av_find_best_stream(input._context, AVMediaType.AVMEDIA_TYPE_AUDIO, -1, -1, null, 0);

                    if (index < 0)
                        throw new Mp4ComposeException("音频文件里没有音频流：" + path);

                    input._streamIndex = index;

                    var stream = input._context->streams[index];
                    var codec = ffmpeg.avcodec_find_decoder(stream->codecpar->codec_id);

                    if (codec == null)
                        throw new Mp4ComposeException("原生库没有该音频格式的解码器：" + path);

                    input._decoder = ffmpeg.avcodec_alloc_context3(codec);

                    if (input._decoder == null)
                        throw new Mp4ComposeException("创建音频解码器失败：" + path);

                    if (ffmpeg.avcodec_parameters_to_context(input._decoder, stream->codecpar) < 0)
                        throw new Mp4ComposeException("复制音频解码参数失败：" + path);

                    if (ffmpeg.avcodec_open2(input._decoder, codec, null) < 0)
                        throw new Mp4ComposeException("打开音频解码器失败（不支持的编码？）：" + path);

                    return input;
                }
                catch
                {
                    input.Dispose();
                    throw;
                }
            }

            /// <summary>
            /// 解码整条输入并编码成 AAC 包追加到 <paramref name="sink"/>。
            /// <paramref name="sampleCursor"/> 是跨文件连续的时间轴（采样数），返回新的游标。
            /// </summary>
            internal long DecodeAndEncode(AVCodecContext* encoder, long sampleCursor, List<IntPtr> sink, CancellationToken cancellationToken)
            {
                _packet = ffmpeg.av_packet_alloc();

                if (_packet == null)
                    throw new Mp4ComposeException("分配 AVPacket 失败。");

                while (ffmpeg.av_read_frame(_context, _packet) >= 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (_packet->stream_index != _streamIndex)
                    {
                        ffmpeg.av_packet_unref(_packet);
                        continue;
                    }

                    if (ffmpeg.avcodec_send_packet(_decoder, _packet) < 0)
                        throw new Mp4ComposeException("送音频包给解码器失败。");

                    ffmpeg.av_packet_unref(_packet);
                    sampleCursor = DrainFrames(encoder, sampleCursor, sink, cancellationToken);
                }

                // 解码器内部可能还有残余帧。
                ffmpeg.avcodec_send_packet(_decoder, null);
                sampleCursor = DrainFrames(encoder, sampleCursor, sink, cancellationToken);

                // 重采样器与分片队列里还有尾巴，补齐成整帧写完。
                FlushCarry(encoder, sampleCursor, sink);

                return sampleCursor;
            }

            private long DrainFrames(AVCodecContext* encoder, long sampleCursor, List<IntPtr> sink, CancellationToken cancellationToken)
            {
                while (true)
                {
                    var frame = ffmpeg.av_frame_alloc();

                    if (frame == null)
                        throw new Mp4ComposeException("分配 AVFrame 失败。");

                    var ret = ffmpeg.avcodec_receive_frame(_decoder, frame);

                    if (ret == ffmpeg.AVERROR(ffmpeg.EAGAIN) || ret == ffmpeg.AVERROR_EOF)
                    {
                        ffmpeg.av_frame_free(&frame);
                        return sampleCursor;
                    }

                    if (ret < 0)
                    {
                        ffmpeg.av_frame_free(&frame);
                        throw new Mp4ComposeException("音频解码失败。");
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    sampleCursor = ConvertAndEncode(encoder, frame, sampleCursor, sink);
                    ffmpeg.av_frame_free(&frame);
                }
            }

            private long ConvertAndEncode(AVCodecContext* encoder, AVFrame* frame, long sampleCursor, List<IntPtr> sink)
            {
                EnsureResampler(frame);
                EnsureBuffers(encoder);

                if (ffmpeg.av_frame_make_writable(_converted) < 0)
                    throw new Mp4ComposeException("重采样帧不可写。");

                var produced = ffmpeg.swr_convert(
                    _resampler,
                    _converted->extended_data,
                    AudioChunkSamples,
                    frame->extended_data,
                    frame->nb_samples);

                if (produced < 0)
                    throw new Mp4ComposeException("音频重采样失败。");

                Append(produced, sampleCursor, encoder, sink);
                return sampleCursor + produced;
            }

            private void EnsureBuffers(AVCodecContext* encoder)
            {
                if (_frameSize == 0)
                    _frameSize = encoder->frame_size > 0 ? encoder->frame_size : 1024;

                if (_converted == null)
                {
                    _converted = ffmpeg.av_frame_alloc();

                    if (_converted == null)
                        throw new Mp4ComposeException("分配重采样帧失败。");

                    _converted->format = (int)AVSampleFormat.AV_SAMPLE_FMT_FLTP;
                    _converted->sample_rate = AudioSampleRate;
                    ffmpeg.av_channel_layout_default(&_converted->ch_layout, AudioChannels);
                    _converted->nb_samples = AudioChunkSamples;

                    if (ffmpeg.av_frame_get_buffer(_converted, 0) < 0)
                        throw new Mp4ComposeException("分配重采样帧缓冲区失败。");
                }

                if (_encodeFrame == null)
                {
                    _encodeFrame = ffmpeg.av_frame_alloc();

                    if (_encodeFrame == null)
                        throw new Mp4ComposeException("分配编码帧失败。");

                    _encodeFrame->format = (int)AVSampleFormat.AV_SAMPLE_FMT_FLTP;
                    _encodeFrame->sample_rate = AudioSampleRate;
                    ffmpeg.av_channel_layout_default(&_encodeFrame->ch_layout, AudioChannels);
                    _encodeFrame->nb_samples = _frameSize;

                    if (ffmpeg.av_frame_get_buffer(_encodeFrame, 0) < 0)
                        throw new Mp4ComposeException("分配编码帧缓冲区失败。");
                }
            }

            /// <summary>
            /// 把刚重采样出的样本并入待编码队列，凑满 frame_size 就送一帧。
            /// 原生 AAC 编码器只接受 nb_samples == frame_size 的帧，必须自己分片。
            /// </summary>
            private void Append(int produced, long startSample, AVCodecContext* encoder, List<IntPtr> sink)
            {
                if (produced <= 0)
                    return;

                if (_carry[0].Count == 0)
                    _carryStart = startSample;

                var data = (float**)_converted->extended_data;

                for (var channel = 0; channel < AudioChannels; channel++)
                {
                    var samples = new float[produced];
                    System.Runtime.InteropServices.Marshal.Copy((IntPtr)data[channel], samples, 0, produced);
                    _carry[channel].AddRange(samples);
                }

                while (_carry[0].Count >= _frameSize)
                    Emit(encoder, sink);
            }

            private void Emit(AVCodecContext* encoder, List<IntPtr> sink)
            {
                if (ffmpeg.av_frame_make_writable(_encodeFrame) < 0)
                    throw new Mp4ComposeException("编码帧不可写。");

                var data = (float**)_encodeFrame->extended_data;

                for (var channel = 0; channel < AudioChannels; channel++)
                {
                    var source = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_carry[channel]);
                    var destination = data[channel];

                    for (var i = 0; i < _frameSize; i++)
                        destination[i] = source[i];

                    _carry[channel].RemoveRange(0, _frameSize);
                }

                _encodeFrame->nb_samples = _frameSize;
                _encodeFrame->pts = _carryStart;
                _carryStart += _frameSize;

                if (ffmpeg.avcodec_send_frame(encoder, _encodeFrame) < 0)
                    throw new Mp4ComposeException("送音频帧给编码器失败。");

                DrainEncoder(encoder, sink);
            }

            /// <summary>输入读完：把重采样器和分片队列里的尾巴取出并补零到整帧。</summary>
            private void FlushCarry(AVCodecContext* encoder, long sampleCursor, List<IntPtr> sink)
            {
                if (_resampler == null || _converted == null)
                    return;

                while (true)
                {
                    if (ffmpeg.av_frame_make_writable(_converted) < 0)
                        throw new Mp4ComposeException("重采样帧不可写。");

                    var produced = ffmpeg.swr_convert(_resampler, _converted->extended_data, AudioChunkSamples, null, 0);

                    if (produced <= 0)
                        break;

                    Append(produced, sampleCursor, encoder, sink);
                }

                if (_carry[0].Count == 0)
                    return;

                var padding = _frameSize - _carry[0].Count;

                for (var channel = 0; channel < AudioChannels; channel++)
                {
                    for (var i = 0; i < padding; i++)
                        _carry[channel].Add(0f);
                }

                Emit(encoder, sink);
            }

            private void EnsureResampler(AVFrame* frame)
            {
                if (_resampler != null)
                    return;

                var outputLayout = default(AVChannelLayout);
                ffmpeg.av_channel_layout_default(&outputLayout, AudioChannels);

                var inputLayout = frame->ch_layout;

                var resampler = ffmpeg.swr_alloc();

                if (resampler == null)
                    throw new Mp4ComposeException("创建重采样器失败。");

                var ret = ffmpeg.swr_alloc_set_opts2(
                    &resampler,
                    &outputLayout,
                    AVSampleFormat.AV_SAMPLE_FMT_FLTP,
                    AudioSampleRate,
                    &inputLayout,
                    (AVSampleFormat)frame->format,
                    frame->sample_rate,
                    0,
                    null);

                if (ret < 0)
                {
                    ffmpeg.swr_free(&resampler);
                    throw new Mp4ComposeException("配置重采样器失败。");
                }

                if (ffmpeg.swr_init(resampler) < 0)
                {
                    ffmpeg.swr_free(&resampler);
                    throw new Mp4ComposeException("初始化重采样器失败。");
                }

                _resampler = resampler;
            }

            public void Dispose()
            {
                if (_encodeFrame != null)
                {
                    var encodeFrame = _encodeFrame;
                    _encodeFrame = null;
                    ffmpeg.av_frame_free(&encodeFrame);
                }

                if (_converted != null)
                {
                    var converted = _converted;
                    _converted = null;
                    ffmpeg.av_frame_free(&converted);
                }

                if (_packet != null)
                {
                    var packet = _packet;
                    _packet = null;
                    ffmpeg.av_packet_free(&packet);
                }

                if (_resampler != null)
                {
                    var resampler = _resampler;
                    _resampler = null;
                    ffmpeg.swr_free(&resampler);
                }

                if (_decoder != null)
                {
                    var decoder = _decoder;
                    _decoder = null;
                    ffmpeg.avcodec_free_context(&decoder);
                }

                if (_context != null)
                {
                    var context = _context;
                    _context = null;
                    ffmpeg.avformat_close_input(&context);
                }
            }
        }
    }
}

