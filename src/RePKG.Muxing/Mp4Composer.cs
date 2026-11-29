// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
//
// 进程内 MP4 合成：
//   * 视频轨：只做 avcodec_parameters_copy + 包级 av_interleaved_write_frame，绝不解码、不转码
//     （pkg 里取出的 H.264 纹理序列已经是成品码流）；
//   * 音频轨：每条 ogg 解码 → swresample 统一成 48 kHz / 立体声 / fltp → AAC 编码，
//     按时间戳与视频包交错写入，最后按视频时长裁剪（允许 ±1 个包的误差）。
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

        /// <summary>AAC 目标码率。</summary>
        private const int AudioBitRate = 192_000;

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

            if (request.AudioPaths == null || request.AudioPaths.Count == 0)
                throw new Mp4ComposeException("至少需要一个音频文件。");

            var audioPaths = new List<string>(request.AudioPaths.Count);

            foreach (var path in request.AudioPaths)
                audioPaths.Add(RequireFile(path, "音频"));

            if (string.IsNullOrWhiteSpace(request.OutputPath))
                throw new Mp4ComposeException("输出路径不能为空。");

            var outputPath = Path.GetFullPath(request.OutputPath);
            var directory = Path.GetDirectoryName(outputPath);

            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var partialPath = outputPath + ".partial";

            TryDelete(partialPath);

            try
            {
                var (videoPackets, audioPackets, duration) = Mux(videoPath, audioPaths, partialPath, cancellationToken);
                var bytes = new FileInfo(partialPath).Length;

                File.Move(partialPath, outputPath, overwrite: true);

                return new Mp4ComposeResult(outputPath, bytes, videoPackets, audioPackets, duration);
            }
            catch
            {
                TryDelete(partialPath);
                throw;
            }
        }

        private static (int VideoPackets, int AudioPackets, TimeSpan Duration) Mux(
            string videoPath,
            List<string> audioPaths,
            string outputPath,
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
                        stream->codecpar->codec_id == AVCodecID.AV_CODEC_ID_H264)
                    {
                        videoIndex = (int)i;
                        break;
                    }
                }

                if (videoIndex < 0)
                    throw new Mp4ComposeException("视频文件里没有 H.264 视频流（直通要求 H.264）。");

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

                var aacCodec = ffmpeg.avcodec_find_encoder(AVCodecID.AV_CODEC_ID_AAC);

                if (aacCodec == null)
                    throw new Mp4ComposeException("原生库没有 AAC 编码器（需要带 aac 编码器的 FFmpeg 共享构建）。");

                encoder = ffmpeg.avcodec_alloc_context3(aacCodec);

                if (encoder == null)
                    throw new Mp4ComposeException("创建 AAC 编码器失败。");

                encoder->sample_fmt = AVSampleFormat.AV_SAMPLE_FMT_FLTP;
                encoder->sample_rate = AudioSampleRate;
                ffmpeg.av_channel_layout_default(&encoder->ch_layout, AudioChannels);
                encoder->bit_rate = AudioBitRate;
                encoder->time_base = new AVRational { num = 1, den = AudioSampleRate };

                if (ffmpeg.avcodec_open2(encoder, aacCodec, null) < 0)
                    throw new Mp4ComposeException("打开 AAC 编码器失败。");

                var outputAudio = ffmpeg.avformat_new_stream(output, null);

                if (outputAudio == null)
                    throw new Mp4ComposeException("创建音频输出流失败。");

                outputAudio->time_base = encoder->time_base;

                if (ffmpeg.avcodec_parameters_from_context(outputAudio->codecpar, encoder) < 0)
                    throw new Mp4ComposeException("写出音频流参数失败。");

                if (ffmpeg.avio_open(&output->pb, outputPath, ffmpeg.AVIO_FLAG_WRITE) < 0)
                    throw new Mp4ComposeException("创建输出文件失败：" + outputPath);

                if (ffmpeg.avformat_write_header(output, null) < 0)
                    throw new Mp4ComposeException("写 MP4 头失败。");

                headerWritten = true;

                // ── 4. 音频：逐条解码 → 重采样 → AAC 编码，包先攒起来 ────────
                long sampleCursor = 0;

                foreach (var audio in audioInputs)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    sampleCursor = audio.DecodeAndEncode(encoder, sampleCursor, audioPackets, cancellationToken);
                }

                FlushEncoder(encoder, audioPackets);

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

                    audioCursor = DrainAudio(audioPackets, audioCursor, position, videoSeconds, output, outputAudio->index, encoder->time_base);

                    packet->stream_index = outputVideo->index;
                    ffmpeg.av_packet_rescale_ts(packet, videoStream->time_base, outputVideo->time_base);

                    if (ffmpeg.av_interleaved_write_frame(output, packet) < 0)
                        throw new Mp4ComposeException("写视频包失败。");

                    videoPackets++;
                }

                // 视频读完后把剩下的音频全部写出（仍按视频时长裁剪）。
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

