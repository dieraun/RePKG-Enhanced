using System;
using System.IO;
using System.Threading;
using FFmpeg.AutoGen;

namespace RePKG.Muxing
{
    /// <summary>一次视频转码的结果。</summary>
    public sealed record Mp4TranscodeResult(
        string OutputPath,
        int Frames,
        int Width,
        int Height,
        int Fps,
        string SourceCodec,
        bool Cropped);

    /// <summary>把任意可解码的视频文件转成 MPEG-4 Part 2（yuv420p）的 MP4。</summary>
    public static unsafe class Mp4Transcoder
    {
        /// <summary>
        /// 将 <paramref name="inputPath"/> 的视频轨转码到 <paramref name="outputPath"/>。
        /// 不复制音轨；调用方需要音频时再走 <see cref="Mp4Composer"/>。
        /// </summary>
        public static Mp4TranscodeResult Transcode(
            string inputPath,
            string outputPath,
            Mp4EncodeQuality quality = Mp4EncodeQuality.Balanced,
            CancellationToken cancellationToken = default,
            bool compatibilityMode = false)
        {
            if (string.IsNullOrWhiteSpace(inputPath))
                throw new ArgumentException("输入视频路径不能为空。", nameof(inputPath));

            if (string.IsNullOrWhiteSpace(outputPath))
                throw new ArgumentException("输出视频路径不能为空。", nameof(outputPath));

            if (!NativeFfmpeg.EnsureReady(out var nativeError))
                throw new Mp4ComposeUnavailableException(nativeError ?? Mp4ComposeUnavailableException.DefaultMessage);

            AVFormatContext* input = null;
            AVCodecContext* decoder = null;
            AVPacket* packet = null;
            AVFrame* frame = null;
            Mp4Encoder? encoder = null;

            try
            {
                var sourcePath = Path.GetFullPath(inputPath);

                if (!File.Exists(sourcePath))
                    throw new Mp4ComposeException("视频文件不存在：" + sourcePath);

                if (ffmpeg.avformat_open_input(&input, sourcePath, null, null) < 0 || input == null)
                    throw new Mp4ComposeException("打不开视频文件：" + sourcePath);

                if (ffmpeg.avformat_find_stream_info(input, null) < 0)
                    throw new Mp4ComposeException("读不出视频文件的信息：" + sourcePath);

                var streamIndex = ffmpeg.av_find_best_stream(input, AVMediaType.AVMEDIA_TYPE_VIDEO, -1, -1, null, 0);

                if (streamIndex < 0)
                    throw new Mp4ComposeException("视频文件里没有视频流：" + sourcePath);

                var stream = input->streams[streamIndex];
                var codecId = stream->codecpar->codec_id;
                var codec = ffmpeg.avcodec_find_decoder(codecId);

                if (codec == null)
                    throw new Mp4ComposeException("该源编码不支持转码（缺少解码器）：" + ffmpeg.avcodec_get_name(codecId));

                decoder = ffmpeg.avcodec_alloc_context3(codec);

                if (decoder == null)
                    throw new Mp4ComposeException("创建视频解码器失败。");

                if (ffmpeg.avcodec_parameters_to_context(decoder, stream->codecpar) < 0)
                    throw new Mp4ComposeException("复制视频解码参数失败。");

                if (ffmpeg.avcodec_open2(decoder, codec, null) < 0)
                    throw new Mp4ComposeException("打开视频解码器失败：" + ffmpeg.avcodec_get_name(codecId));

                var sourceWidth = stream->codecpar->width;
                var sourceHeight = stream->codecpar->height;

                if (sourceWidth <= 0 || sourceHeight <= 0)
                    throw new Mp4ComposeException("视频尺寸无效。");

                var frameRate = ffmpeg.av_guess_frame_rate(input, stream, null);
                var fps = frameRate.den > 0 ? (int)Math.Round(frameRate.num / (double)frameRate.den) : 30;

                if (fps < 1 || fps > 240)
                    fps = 30;

                encoder = new Mp4Encoder(
                    outputPath, sourceWidth, sourceHeight, fps, quality,
                    compatibilityMode: compatibilityMode);

                packet = ffmpeg.av_packet_alloc();
                frame = ffmpeg.av_frame_alloc();

                if (packet == null || frame == null)
                    throw new Mp4ComposeException("分配视频帧/包失败。");

                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var read = ffmpeg.av_read_frame(input, packet);

                    if (read == ffmpeg.AVERROR_EOF)
                        break;

                    if (read < 0)
                        throw new Mp4ComposeException("读取视频包失败。");

                    if (packet->stream_index != streamIndex)
                    {
                        ffmpeg.av_packet_unref(packet);
                        continue;
                    }

                    var sent = ffmpeg.avcodec_send_packet(decoder, packet);

                    if (sent == ffmpeg.AVERROR(ffmpeg.EAGAIN))
                    {
                        // 解码器输出还没取空：先排空再重送同一个包，不能丢包。
                        DecodeFrames(decoder, frame, encoder, cancellationToken);
                        sent = ffmpeg.avcodec_send_packet(decoder, packet);
                    }

                    ffmpeg.av_packet_unref(packet);

                    if (sent < 0)
                        throw new Mp4ComposeException("送视频包给解码器失败。");

                    DecodeFrames(decoder, frame, encoder, cancellationToken);
                }

                var flush = ffmpeg.avcodec_send_packet(decoder, null);

                if (flush < 0 && flush != ffmpeg.AVERROR_EOF)
                    throw new Mp4ComposeException("刷新视频解码器失败。");

                DecodeFrames(decoder, frame, encoder, cancellationToken);
                encoder.Finish(cancellationToken);

                return new Mp4TranscodeResult(
                    Path.GetFullPath(outputPath),
                    (int)encoder.FrameCount,
                    encoder.Width,
                    encoder.Height,
                    fps,
                    ffmpeg.avcodec_get_name(codecId),
                    encoder.Cropped);
            }
            finally
            {
                encoder?.Dispose();

                if (frame != null)
                {
                    var temporary = frame;
                    ffmpeg.av_frame_free(&temporary);
                }

                if (packet != null)
                {
                    var temporary = packet;
                    ffmpeg.av_packet_free(&temporary);
                }

                if (decoder != null)
                {
                    var temporary = decoder;
                    ffmpeg.avcodec_free_context(&temporary);
                }

                if (input != null)
                {
                    var temporary = input;
                    ffmpeg.avformat_close_input(&temporary);
                }
            }
        }

        private static void DecodeFrames(AVCodecContext* decoder, AVFrame* frame, Mp4Encoder encoder, CancellationToken cancellationToken)
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var received = ffmpeg.avcodec_receive_frame(decoder, frame);

                if (received == ffmpeg.AVERROR(ffmpeg.EAGAIN) || received == ffmpeg.AVERROR_EOF)
                    return;

                if (received < 0)
                    throw new Mp4ComposeException("视频解码失败。");

                encoder.EncodeFrame(frame, cancellationToken);
                ffmpeg.av_frame_unref(frame);
            }
        }
    }
}
