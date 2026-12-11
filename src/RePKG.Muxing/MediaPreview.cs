// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
//
// 进程内媒体预览：
//   * 直接从 pkg 条目流读，不落临时文件（自定义 AVIOContext）；
//   * 视频只解首帧并缩放到 BGRA，供 GUI 显示；
//   * 音频只解前 30 秒，按固定 200 个 bin 取峰值，供 GUI 画波形；
//   * 原生库缺失时返回 NativeAvailable=false，不抛异常。

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using FFmpeg.AutoGen;

namespace RePKG.Muxing
{
    /// <summary>媒体预览结果。NativeAvailable=false 时 Error 说明原生库为什么不可用。</summary>
    public sealed class MediaPreviewResult
    {
        public bool NativeAvailable { get; init; }
        public string? Error { get; init; }
        public string? Note { get; init; }
        public TimeSpan Duration { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }
        public string? VideoCodec { get; init; }
        public string? AudioCodec { get; init; }
        public byte[]? FrameBgra { get; init; }
        public int FrameWidth { get; init; }
        public int FrameHeight { get; init; }
        public float[]? Waveform { get; init; }
    }

    /// <summary>进程内媒体预览。线程安全：FFmpeg 绑定是进程级全局状态，内部串行化。</summary>
    public static unsafe class MediaPreview
    {
        private const int WaveformBins = 200;
        private const int WaveformSeconds = 30;

        // FFmpeg 的 AVERROR(errno) 需要 POSIX errno 数值；Windows 上 EIO=5、ENOSYS=38。
        private const int Eio = 5;
        private const int Enosys = 38;

        private static readonly object Gate = new object();

        public static MediaPreviewResult Load(Stream stream, string extension, CancellationToken cancellationToken = default)
        {
            if (stream == null)
                throw new ArgumentNullException(nameof(stream));

            if (!NativeFfmpeg.EnsureReady(out var error))
                return new MediaPreviewResult { NativeAvailable = false, Error = error };

            lock (Gate)
            {
                try
                {
                    var result = LoadCore(stream, extension, cancellationToken);
                    return result;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    return new MediaPreviewResult { NativeAvailable = true, Error = ex.Message };
                }
            }
        }

        private static MediaPreviewResult LoadCore(Stream stream, string extension, CancellationToken cancellationToken)
        {
            AVFormatContext* context = null;
            var io = OpenInput(stream, out context);

            try
            {
                var duration = context->duration > 0
                    ? TimeSpan.FromSeconds(context->duration / (double)ffmpeg.AV_TIME_BASE)
                    : TimeSpan.Zero;

                var videoIndex = ffmpeg.av_find_best_stream(context, AVMediaType.AVMEDIA_TYPE_VIDEO, -1, -1, null, 0);
                var audioIndex = ffmpeg.av_find_best_stream(context, AVMediaType.AVMEDIA_TYPE_AUDIO, -1, -1, null, 0);
                if (videoIndex < 0) videoIndex = -1;
                if (audioIndex < 0) audioIndex = -1;

                var videoStream = videoIndex >= 0 ? context->streams[videoIndex] : null;
                var audioStream = audioIndex >= 0 ? context->streams[audioIndex] : null;

                var width = videoStream != null ? videoStream->codecpar->width : 0;
                var height = videoStream != null ? videoStream->codecpar->height : 0;
                var videoCodec = videoStream != null ? CodecName(videoStream->codecpar->codec_id) : null;
                var audioCodec = audioStream != null ? CodecName(audioStream->codecpar->codec_id) : null;

                byte[]? frame = null;
                var frameWidth = 0;
                var frameHeight = 0;
                var note = default(string);

                if (videoStream != null)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    frame = DecodeFirstFrame(context, videoIndex, videoStream, cancellationToken, out frameWidth, out frameHeight);

                    if (frame != null)
                    {
                        width = frameWidth;
                        height = frameHeight;
                    }

                    // 音频解码要从头开始：视频首帧可能已经消费了一部分包。
                    SeekToStart(context);
                }

                float[]? waveform = null;

                if (audioStream != null)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    waveform = DecodeWaveform(context, audioIndex, audioStream, duration, cancellationToken, out var waveformNote);

                    if (waveform == null && waveformNote != null)
                        note = waveformNote;
                }

                if (frame == null && videoStream != null)
                    note = "视频首帧解码失败。";

                if (waveform == null && audioStream != null && note == null)
                    note = "音频波形不可用。";

                return new MediaPreviewResult
                {
                    NativeAvailable = true,
                    Duration = duration,
                    Width = width,
                    Height = height,
                    VideoCodec = videoCodec,
                    AudioCodec = audioCodec,
                    FrameBgra = frame,
                    FrameWidth = frameWidth,
                    FrameHeight = frameHeight,
                    Waveform = waveform,
                    Note = note
                };
            }
            finally
            {
                if (context != null)
                {
                    var temp = context;
                    ffmpeg.avformat_close_input(&temp);
                }

                io.Dispose();
            }
        }

        private static string? CodecName(AVCodecID id)
        {
            var name = ffmpeg.avcodec_get_name(id);
            return string.IsNullOrEmpty(name) ? id.ToString() : name;
        }

        private static void SeekToStart(AVFormatContext* context)
        {
            // 不可 seek 的流上失败可以接受：后续解码从当前位置继续。
            ffmpeg.av_seek_frame(context, -1, 0, ffmpeg.AVSEEK_FLAG_BACKWARD);
        }

        private static byte[]? DecodeFirstFrame(
            AVFormatContext* context,
            int streamIndex,
            AVStream* stream,
            CancellationToken cancellationToken,
            out int width,
            out int height)
        {
            width = 0;
            height = 0;

            AVCodecContext* decoder = null;
            AVPacket* packet = null;
            AVFrame* frame = null;
            SwsContext* sws = null;

            try
            {
                decoder = OpenDecoder(stream, "视频");

                packet = ffmpeg.av_packet_alloc();
                frame = ffmpeg.av_frame_alloc();

                if (packet == null || frame == null)
                    throw new MediaPreviewException("av_frame_alloc/av_packet_alloc 失败（内存不足）");

                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var read = ffmpeg.av_read_frame(context, packet);

                    if (read == ffmpeg.AVERROR_EOF)
                        break;

                    if (read < 0)
                        throw new MediaPreviewException("av_read_frame", read);

                    if (packet->stream_index != streamIndex)
                    {
                        ffmpeg.av_packet_unref(packet);
                        continue;
                    }

                    var sent = ffmpeg.avcodec_send_packet(decoder, packet);
                    ffmpeg.av_packet_unref(packet);

                    if (sent < 0 && sent != ffmpeg.AVERROR(ffmpeg.EAGAIN))
                        throw new MediaPreviewException("avcodec_send_packet(video)", sent);

                    var received = ffmpeg.avcodec_receive_frame(decoder, frame);

                    if (received == 0)
                    {
                        width = frame->width;
                        height = frame->height;

                        if (width <= 0 || height <= 0)
                            return null;

                        sws = ffmpeg.sws_getContext(
                            width,
                            height,
                            (AVPixelFormat)frame->format,
                            width,
                            height,
                            AVPixelFormat.AV_PIX_FMT_BGRA,
                            (int)SwsFlags.SWS_BILINEAR,
                            null,
                            null,
                            null);

                        if (sws == null)
                            throw new MediaPreviewException("sws_getContext 失败（无法转换视频首帧）");

                        var bgra = new byte[checked(width * height * 4)];
                        var srcData = new byte*[4];
                        var srcLines = new int[4];

                        for (var i = 0; i < 4; i++)
                        {
                            srcData[i] = frame->data[(uint)i];
                            srcLines[i] = frame->linesize[(uint)i];
                        }

                        fixed (byte* destination = bgra)
                        {
                            var dstData = new byte*[4];
                            var dstLines = new int[4];
                            dstData[0] = destination;
                            dstLines[0] = width * 4;

                            var scaled = ffmpeg.sws_scale(sws, srcData, srcLines, 0, height, dstData, dstLines);

                            if (scaled != height)
                                throw new MediaPreviewException("sws_scale 返回的行数与视频高度不一致");
                        }

                        return bgra;
                    }

                    if (received != ffmpeg.AVERROR(ffmpeg.EAGAIN) && received != ffmpeg.AVERROR_EOF)
                        throw new MediaPreviewException("avcodec_receive_frame(video)", received);
                }

                // 输入读完：把解码器里的残留帧取出来。
                ffmpeg.avcodec_send_packet(decoder, null);

                if (ffmpeg.avcodec_receive_frame(decoder, frame) == 0)
                {
                    width = frame->width;
                    height = frame->height;
                }

                return null;
            }
            finally
            {
                if (sws != null)
                {
                    var temp = sws;
                    ffmpeg.sws_freeContext(temp);
                }

                if (frame != null)
                {
                    var temp = frame;
                    ffmpeg.av_frame_free(&temp);
                }

                if (packet != null)
                {
                    var temp = packet;
                    ffmpeg.av_packet_free(&temp);
                }

                if (decoder != null)
                {
                    var temp = decoder;
                    ffmpeg.avcodec_free_context(&temp);
                }
            }
        }

        private static float[]? DecodeWaveform(
            AVFormatContext* context,
            int streamIndex,
            AVStream* stream,
            TimeSpan duration,
            CancellationToken cancellationToken,
            out string? note)
        {
            note = null;

            AVCodecContext* decoder = null;
            AVPacket* packet = null;
            AVFrame* frame = null;

            try
            {
                decoder = OpenDecoder(stream, "音频");

                packet = ffmpeg.av_packet_alloc();
                frame = ffmpeg.av_frame_alloc();

                if (packet == null || frame == null)
                    throw new MediaPreviewException("av_frame_alloc/av_packet_alloc 失败（内存不足）");

                var sampleRate = stream->codecpar->sample_rate > 0 ? stream->codecpar->sample_rate : 48000;
                var durationSeconds = duration > TimeSpan.Zero ? duration.TotalSeconds : WaveformSeconds;
                var totalSamples = Math.Max(1L, (long)(durationSeconds * sampleRate));
                var maxSamples = Math.Min(totalSamples, (long)WaveformSeconds * sampleRate);
                var bins = new float[WaveformBins];
                var supported = true;
                long cursor = 0;

                while (supported && cursor < maxSamples)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var read = ffmpeg.av_read_frame(context, packet);

                    if (read == ffmpeg.AVERROR_EOF)
                        break;

                    if (read < 0)
                        throw new MediaPreviewException("av_read_frame(audio)", read);

                    if (packet->stream_index != streamIndex)
                    {
                        ffmpeg.av_packet_unref(packet);
                        continue;
                    }

                    var sent = ffmpeg.avcodec_send_packet(decoder, packet);
                    ffmpeg.av_packet_unref(packet);

                    if (sent < 0 && sent != ffmpeg.AVERROR(ffmpeg.EAGAIN))
                        throw new MediaPreviewException("avcodec_send_packet(audio)", sent);

                    while (true)
                    {
                        var received = ffmpeg.avcodec_receive_frame(decoder, frame);

                        if (received == ffmpeg.AVERROR(ffmpeg.EAGAIN) || received == ffmpeg.AVERROR_EOF)
                            break;

                        if (received < 0)
                            throw new MediaPreviewException("avcodec_receive_frame(audio)", received);

                        cancellationToken.ThrowIfCancellationRequested();
                        ClockAudioFrame(frame, bins, maxSamples, cursor, ref supported);
                        cursor += frame->nb_samples;
                        ffmpeg.av_frame_unref(frame);

                        if (!supported || cursor >= maxSamples)
                            break;
                    }
                }

                if (!supported)
                {
                    note = "音频采样格式不支持波形预览。";
                    return null;
                }

                for (var i = 0; i < bins.Length; i++)
                    bins[i] = Math.Clamp(bins[i], 0f, 1f);

                var any = false;

                foreach (var value in bins)
                {
                    if (value > 0)
                    {
                        any = true;
                        break;
                    }
                }

                return any ? bins : null;
            }
            finally
            {
                if (frame != null)
                {
                    var temp = frame;
                    ffmpeg.av_frame_free(&temp);
                }

                if (packet != null)
                {
                    var temp = packet;
                    ffmpeg.av_packet_free(&temp);
                }

                if (decoder != null)
                {
                    var temp = decoder;
                    ffmpeg.avcodec_free_context(&temp);
                }
            }
        }

        private static void ClockAudioFrame(AVFrame* frame, float[] bins, long maxSamples, long cursor, ref bool supported)
        {
            var channels = Math.Max(1, frame->ch_layout.nb_channels);
            var samples = frame->nb_samples;
            var format = (AVSampleFormat)frame->format;
            var planar = format is AVSampleFormat.AV_SAMPLE_FMT_U8P
                or AVSampleFormat.AV_SAMPLE_FMT_S16P
                or AVSampleFormat.AV_SAMPLE_FMT_S32P
                or AVSampleFormat.AV_SAMPLE_FMT_FLTP
                or AVSampleFormat.AV_SAMPLE_FMT_DBLP
                or AVSampleFormat.AV_SAMPLE_FMT_S64P;

            for (var i = 0; i < samples; i++)
            {
                var global = cursor + i;

                if (global >= maxSamples)
                    return;

                var bin = (int)(global * bins.Length / maxSamples);

                if (bin >= bins.Length)
                    bin = bins.Length - 1;

                var peak = 0f;

                for (var channel = 0; channel < channels; channel++)
                {
                    var index = planar ? i : i * channels + channel;
                    var data = planar ? frame->extended_data[channel] : frame->extended_data[0];
                    var value = ReadSample(data, index, format, out var ok);

                    if (!ok)
                    {
                        supported = false;
                        return;
                    }

                    var magnitude = Math.Abs(value);

                    if (magnitude > peak)
                        peak = magnitude;
                }

                if (peak > bins[bin])
                    bins[bin] = peak;
            }
        }

        private static float ReadSample(byte* data, int index, AVSampleFormat format, out bool ok)
        {
            ok = true;

            switch (format)
            {
                case AVSampleFormat.AV_SAMPLE_FMT_U8:
                case AVSampleFormat.AV_SAMPLE_FMT_U8P:
                    return (((int)data[index]) - 128) / 128f;
                case AVSampleFormat.AV_SAMPLE_FMT_S16:
                case AVSampleFormat.AV_SAMPLE_FMT_S16P:
                    return ((short*)data)[index] / 32768f;
                case AVSampleFormat.AV_SAMPLE_FMT_S32:
                case AVSampleFormat.AV_SAMPLE_FMT_S32P:
                    return ((int*)data)[index] / 2147483648f;
                case AVSampleFormat.AV_SAMPLE_FMT_FLT:
                case AVSampleFormat.AV_SAMPLE_FMT_FLTP:
                    return ((float*)data)[index];
                case AVSampleFormat.AV_SAMPLE_FMT_DBL:
                case AVSampleFormat.AV_SAMPLE_FMT_DBLP:
                    return (float)((double*)data)[index];
                case AVSampleFormat.AV_SAMPLE_FMT_S64:
                case AVSampleFormat.AV_SAMPLE_FMT_S64P:
                    return (float)(((long*)data)[index] / 9223372036854775808.0);
                default:
                    ok = false;
                    return 0f;
            }
        }

        private static AVCodecContext* OpenDecoder(AVStream* stream, string label)
        {
            var codec = ffmpeg.avcodec_find_decoder(stream->codecpar->codec_id);

            if (codec == null)
                throw new MediaPreviewException(label + "解码器不存在（原生库缺少对应解码器）");

            var context = ffmpeg.avcodec_alloc_context3(codec);

            if (context == null)
                throw new MediaPreviewException("avcodec_alloc_context3(" + label + ") 失败（内存不足）");

            var ret = ffmpeg.avcodec_parameters_to_context(context, stream->codecpar);

            if (ret < 0)
            {
                ffmpeg.avcodec_free_context(&context);
                throw new MediaPreviewException("avcodec_parameters_to_context(" + label + ")", ret);
            }

            ret = ffmpeg.avcodec_open2(context, codec, null);

            if (ret < 0)
            {
                ffmpeg.avcodec_free_context(&context);
                throw new MediaPreviewException("avcodec_open2(" + label + ")", ret);
            }

            return context;
        }

        private static StreamIo OpenInput(Stream stream, out AVFormatContext* context)
        {
            var io = new StreamIo(stream);
            context = null;
            var opened = false;

            try
            {
                context = ffmpeg.avformat_alloc_context();

                if (context == null)
                    throw new MediaPreviewException("avformat_alloc_context 失败（内存不足）");

                context->pb = io.Context;
                context->flags |= ffmpeg.AVFMT_FLAG_CUSTOM_IO;

                var handle = context;
                var ret = ffmpeg.avformat_open_input(&handle, null, null, null);
                context = handle;

                if (ret < 0)
                    throw new MediaPreviewException("avformat_open_input", ret);

                opened = true;

                ret = ffmpeg.avformat_find_stream_info(context, null);

                if (ret < 0)
                    throw new MediaPreviewException("avformat_find_stream_info", ret);

                return io;
            }
            catch
            {
                if (opened && context != null)
                {
                    var temp = context;
                    ffmpeg.avformat_close_input(&temp);
                }

                context = null;
                io.Dispose();
                throw;
            }
        }

        private sealed unsafe class StreamIo : IDisposable
        {
            // 必须保留委托实例：FFmpeg.AutoGen 的隐式转换只保存函数指针，
            // 委托一旦被 GC 回收，原生侧再调用就是野指针（VSTest 下表现为进程 FailFast）。
            private static readonly avio_alloc_context_read_packet ReadPacketDelegate = ReadPacket;
            private static readonly avio_alloc_context_seek SeekDelegate = Seek;

            private static readonly avio_alloc_context_read_packet_func ReadCallback =
                (avio_alloc_context_read_packet_func)ReadPacketDelegate;

            private static readonly avio_alloc_context_seek_func SeekCallback =
                (avio_alloc_context_seek_func)SeekDelegate;

            private readonly Stream _stream;
            private readonly GCHandle _handle;
            private AVIOContext* _context;
            private byte* _buffer;

            public StreamIo(Stream stream)
            {
                _stream = stream;
                _handle = GCHandle.Alloc(this);

                _buffer = (byte*)ffmpeg.av_malloc(32 * 1024);

                if (_buffer == null)
                    throw new MediaPreviewException("av_malloc(AVIO buffer) 失败（内存不足）");

                _context = ffmpeg.avio_alloc_context(
                    _buffer,
                    32 * 1024,
                    0,
                    (void*)GCHandle.ToIntPtr(_handle),
                    ReadCallback,
                    null,
                    SeekCallback);

                if (_context == null)
                {
                    ffmpeg.av_free(_buffer);
                    _buffer = null;
                    _handle.Free();
                    throw new MediaPreviewException("avio_alloc_context 失败（内存不足）");
                }
            }

            public AVIOContext* Context => _context;

            private static int ReadPacket(void* opaque, byte* buffer, int bufferSize)
            {
                try
                {
                    var io = (StreamIo)GCHandle.FromIntPtr((IntPtr)opaque).Target!;
                    return io._stream.Read(new Span<byte>(buffer, bufferSize));
                }
                catch
                {
                    return ffmpeg.AVERROR(Eio);
                }
            }

            private static long Seek(void* opaque, long offset, int whence)
            {
                var io = (StreamIo)GCHandle.FromIntPtr((IntPtr)opaque).Target!;

                if ((whence & ffmpeg.AVSEEK_SIZE) != 0)
                    return io._stream.CanSeek ? io._stream.Length : ffmpeg.AVERROR(Enosys);

                try
                {
                    if (!io._stream.CanSeek)
                        return ffmpeg.AVERROR(Enosys);

                    var origin = whence & ~ffmpeg.AVSEEK_FORCE;
                    io._stream.Seek(offset, origin switch
                    {
                        0 => SeekOrigin.Begin,
                        1 => SeekOrigin.Current,
                        2 => SeekOrigin.End,
                        _ => SeekOrigin.Begin
                    });

                    return io._stream.Position;
                }
                catch
                {
                    return ffmpeg.AVERROR(Eio);
                }
            }

            public void Dispose()
            {
                if (_context != null)
                {
                    var temp = _context;
                    _context = null;
                    ffmpeg.avio_context_free(&temp);
                    _buffer = null;
                }

                if (_handle.IsAllocated)
                    _handle.Free();
            }
        }
    }

    /// <summary>媒体预览过程中的 FFmpeg 调用失败。</summary>
    public sealed class MediaPreviewException : Exception
    {
        public MediaPreviewException(string message) : base(message)
        {
        }

        public MediaPreviewException(string function, int errorCode)
            : base($"{function} 失败（错误码 {errorCode}）")
        {
            Function = function;
            ErrorCode = errorCode;
        }

        public string? Function { get; }
        public int ErrorCode { get; }
    }
}
