using System;
using System.IO;
using System.Threading;
using FFmpeg.AutoGen;

namespace RePKG.Muxing
{
    /// <summary>MPEG-4 Part 2 视频编码质量档位（与 5.2 的 qscale 对应）。</summary>
    public enum Mp4EncodeQuality
    {
        High,
        Medium,
        Low
    }

    /// <summary>
    /// MPEG-4 Part 2 / YUV420P 的进程内视频编码器（不含音轨）。
    /// 输出先写 <c>.partial</c>，<see cref="Finish"/> 成功后才改名为目标文件。
    /// </summary>
    public sealed unsafe class Mp4Encoder : IDisposable
    {
        private const int GopSize = 60;

        private readonly string _outputPath;
        private readonly string _partialPath;
        private readonly int _width;
        private readonly int _height;
        private readonly int _fps;
        private readonly int _qscale;
        private readonly int _bitRate;

        private AVFormatContext* _output;
        private AVCodecContext* _encoder;
        private AVStream* _stream;
        private SwsContext* _scaler;
        private SwsContext* _bgraScaler;
        private AVFrame* _frame;
        private AVPacket* _packet;
        private bool _finished;
        private long _frameIndex;

        private readonly byte*[] _srcData = new byte*[4];
        private readonly int[] _srcLines = new int[4];
        private readonly byte*[] _dstData = new byte*[4];
        private readonly int[] _dstLines = new int[4];
        private readonly byte*[] _bgraSrcData = new byte*[4];
        private readonly int[] _bgraSrcLines = new int[4];

        /// <summary>创建编码器并写出 MP4 头。</summary>
        public Mp4Encoder(string outputPath, int width, int height, int fps, Mp4EncodeQuality quality = Mp4EncodeQuality.Medium)
        {
            if (string.IsNullOrWhiteSpace(outputPath))
                throw new ArgumentException("输出路径不能为空。", nameof(outputPath));

            if (width <= 0 || height <= 0)
                throw new ArgumentOutOfRangeException(nameof(width), "视频宽高必须大于 0。");

            if (fps <= 0)
                throw new ArgumentOutOfRangeException(nameof(fps), "帧率必须大于 0。");

            _outputPath = Path.GetFullPath(outputPath);
            _partialPath = _outputPath + ".partial";
            _width = width - (width & 1);
            _height = height - (height & 1);
            _fps = fps;

            if (_width < 2 || _height < 2)
                throw new ArgumentOutOfRangeException(nameof(width), "视频宽高至少为 2 像素。");

            switch (quality)
            {
                case Mp4EncodeQuality.High:
                    _qscale = 2;
                    _bitRate = 8_000_000;
                    break;
                case Mp4EncodeQuality.Low:
                    _qscale = 8;
                    _bitRate = 2_000_000;
                    break;
                default:
                    _qscale = 5;
                    _bitRate = 4_000_000;
                    break;
            }

            try
            {
                Initialize();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>实际编码宽（奇数输入会裁掉 1 像素）。</summary>
        public int Width => _width;

        /// <summary>实际编码高（奇数输入会裁掉 1 像素）。</summary>
        public int Height => _height;

        public int Fps => _fps;

        /// <summary>已送入编码器的帧数。</summary>
        public long FrameCount => _frameIndex;

        /// <summary>输入尺寸为奇数时是否需要裁掉 1 像素。</summary>
        public bool Cropped => CroppedWidth || CroppedHeight;

        internal bool CroppedWidth { get; private set; }

        internal bool CroppedHeight { get; private set; }

        private void Initialize()
        {
            var codec = ffmpeg.avcodec_find_encoder(AVCodecID.AV_CODEC_ID_MPEG4);

            if (codec == null)
                throw new Mp4ComposeException("原生库没有 MPEG-4 Part 2 编码器（需要带 mpeg4 编码器的 FFmpeg 共享构建）。");

            _encoder = ffmpeg.avcodec_alloc_context3(codec);

            if (_encoder == null)
                throw new Mp4ComposeException("创建 MPEG-4 编码器失败。");

            _encoder->bit_rate = _bitRate;
            _encoder->width = _width;
            _encoder->height = _height;
            _encoder->time_base = new AVRational { num = 1, den = _fps };
            _encoder->framerate = new AVRational { num = _fps, den = 1 };
            _encoder->gop_size = GopSize;
            _encoder->max_b_frames = 0;
            _encoder->pix_fmt = AVPixelFormat.AV_PIX_FMT_YUV420P;
            _encoder->flags |= ffmpeg.AV_CODEC_FLAG_QSCALE;
            _encoder->global_quality = _qscale * ffmpeg.FF_QP2LAMBDA;

            if (ffmpeg.avcodec_open2(_encoder, codec, null) < 0)
                throw new Mp4ComposeException("打开 MPEG-4 编码器失败。");

            AVFormatContext* output = null;

            if (ffmpeg.avformat_alloc_output_context2(&output, null, "mp4", _outputPath) < 0 || output == null)
                throw new Mp4ComposeException("创建 MP4 输出上下文失败。");

            _output = output;

            _stream = ffmpeg.avformat_new_stream(_output, null);

            if (_stream == null)
                throw new Mp4ComposeException("创建视频输出流失败。");

            _stream->time_base = _encoder->time_base;
            _stream->avg_frame_rate = new AVRational { num = _fps, den = 1 };

            if (ffmpeg.avcodec_parameters_from_context(_stream->codecpar, _encoder) < 0)
                throw new Mp4ComposeException("写出视频流参数失败。");

            var directory = Path.GetDirectoryName(_outputPath);

            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            TryDelete(_partialPath);

            if (ffmpeg.avio_open(&_output->pb, _partialPath, ffmpeg.AVIO_FLAG_WRITE) < 0)
                throw new Mp4ComposeException("创建输出文件失败：" + _partialPath);

            if (ffmpeg.avformat_write_header(_output, null) < 0)
                throw new Mp4ComposeException("写 MP4 头失败。");

            _frame = ffmpeg.av_frame_alloc();

            if (_frame == null)
                throw new Mp4ComposeException("分配视频帧失败。");

            _frame->format = (int)AVPixelFormat.AV_PIX_FMT_YUV420P;
            _frame->width = _width;
            _frame->height = _height;

            if (ffmpeg.av_frame_get_buffer(_frame, 0) < 0)
                throw new Mp4ComposeException("分配视频帧缓冲区失败。");

            _packet = ffmpeg.av_packet_alloc();

            if (_packet == null)
                throw new Mp4ComposeException("分配 AVPacket 失败。");
        }

        /// <summary>写入一帧已解码的视频帧；尺寸不同时按偶数尺寸裁切或缩放。</summary>
        public void EncodeFrame(AVFrame* frame, CancellationToken cancellationToken = default)
        {
            if (frame == null)
                throw new ArgumentNullException(nameof(frame));

            EnsureNotFinished();
            cancellationToken.ThrowIfCancellationRequested();

            if (frame->width == _width && frame->height == _height)
            {
                EnsureScaler((AVPixelFormat)frame->format);

                for (var i = 0; i < 4; i++)
                {
                    _srcData[i] = frame->data[(uint)i];
                    _srcLines[i] = frame->linesize[(uint)i];
                    _dstData[i] = _frame->data[(uint)i];
                    _dstLines[i] = _frame->linesize[(uint)i];
                }

                var scaled = ffmpeg.sws_scale(_scaler, _srcData, _srcLines, 0, _height, _dstData, _dstLines);

                if (scaled != _height)
                    throw new Mp4ComposeException("视频帧转换高度不一致。");

                SendCurrentFrame();
                return;
            }

            if (frame->width < _width || frame->height < _height)
                throw new Mp4ComposeException("视频帧尺寸小于输出尺寸。");

            var temporaryBgra = new byte[checked(frame->width * frame->height * 4)];
            SwsContext* scaler = null;

            try
            {
                scaler = ffmpeg.sws_getContext(
                    frame->width,
                    frame->height,
                    (AVPixelFormat)frame->format,
                    frame->width,
                    frame->height,
                    AVPixelFormat.AV_PIX_FMT_BGRA,
                    (int)SwsFlags.SWS_BILINEAR,
                    null,
                    null,
                    null);

                if (scaler == null)
                    throw new Mp4ComposeException("创建视频转 BGRA 缩放器失败。");

                for (var i = 0; i < 4; i++)
                {
                    _srcData[i] = frame->data[(uint)i];
                    _srcLines[i] = frame->linesize[(uint)i];
                }

                fixed (byte* destination = temporaryBgra)
                {
                    _dstData[0] = destination;
                    _dstLines[0] = frame->width * 4;

                    var scaled = ffmpeg.sws_scale(scaler, _srcData, _srcLines, 0, frame->height, _dstData, _dstLines);

                    if (scaled != frame->height)
                        throw new Mp4ComposeException("视频帧转 BGRA 高度不一致。");
                }

                EncodeBgra(temporaryBgra, frame->width, frame->height, frame->width * 4, cancellationToken);
            }
            finally
            {
                if (scaler != null)
                {
                    var temporary = scaler;
                    ffmpeg.sws_freeContext(temporary);
                }
            }
        }

        /// <summary>写入一帧 BGRA 像素；宽高可以是奇数，内部会裁到偶数。</summary>
        public void EncodeBgra(ReadOnlySpan<byte> bgra, int width, int height, int stride, CancellationToken cancellationToken = default)
        {
            EnsureNotFinished();
            cancellationToken.ThrowIfCancellationRequested();

            if (width <= 0 || height <= 0)
                throw new ArgumentOutOfRangeException(nameof(width), "视频帧宽高必须大于 0。");

            if (stride < width * 4)
                throw new ArgumentOutOfRangeException(nameof(stride), "BGRA 行宽不足。");

            if (width < _width || height < _height)
                throw new Mp4ComposeException("视频帧尺寸小于输出尺寸。");

            CroppedWidth = width != _width;
            CroppedHeight = height != _height;

            if (width == _width && height == _height)
            {
                fixed (byte* source = bgra)
                    EncodeBgraPointer(source, stride);
                return;
            }

            var cropped = new byte[checked(_width * _height * 4)];

            fixed (byte* source = bgra)
            fixed (byte* destination = cropped)
            {
                var rowBytes = _width * 4;

                for (var row = 0; row < _height; row++)
                    Buffer.MemoryCopy(source + (long)row * stride, destination + (long)row * rowBytes, rowBytes, rowBytes);

                EncodeBgraPointer(destination, rowBytes);
            }
        }

        private void EncodeBgraPointer(byte* source, int stride)
        {
            if (_bgraScaler == null)
            {
                _bgraScaler = ffmpeg.sws_getContext(
                    _width,
                    _height,
                    AVPixelFormat.AV_PIX_FMT_BGRA,
                    _width,
                    _height,
                    AVPixelFormat.AV_PIX_FMT_YUV420P,
                    (int)SwsFlags.SWS_BILINEAR,
                    null,
                    null,
                    null);

                if (_bgraScaler == null)
                    throw new Mp4ComposeException("创建 BGRA 转 YUV 缩放器失败。");
            }

            _bgraSrcData[0] = source;
            _bgraSrcLines[0] = stride;

            for (var i = 0; i < 4; i++)
            {
                _dstData[i] = _frame->data[(uint)i];
                _dstLines[i] = _frame->linesize[(uint)i];
            }

            var scaled = ffmpeg.sws_scale(_bgraScaler, _bgraSrcData, _bgraSrcLines, 0, _height, _dstData, _dstLines);

            if (scaled != _height)
                throw new Mp4ComposeException("BGRA 转 YUV 高度不一致。");

            SendCurrentFrame();
        }

        private void SendCurrentFrame()
        {
            _frame->pts = _frameIndex;
            _frame->quality = _qscale * ffmpeg.FF_QP2LAMBDA;
            _frameIndex++;

            var sent = ffmpeg.avcodec_send_frame(_encoder, _frame);

            if (sent < 0)
                throw new Mp4ComposeException("送视频帧给编码器失败。");

            DrainEncoder();
        }

        private void DrainEncoder()
        {
            while (true)
            {
                var received = ffmpeg.avcodec_receive_packet(_encoder, _packet);

                if (received == ffmpeg.AVERROR(ffmpeg.EAGAIN) || received == ffmpeg.AVERROR_EOF)
                    return;

                if (received < 0)
                    throw new Mp4ComposeException("MPEG-4 编码失败。");

                ffmpeg.av_packet_rescale_ts(_packet, _encoder->time_base, _stream->time_base);

                if (ffmpeg.av_interleaved_write_frame(_output, _packet) < 0)
                    throw new Mp4ComposeException("写视频包失败。");

                ffmpeg.av_packet_unref(_packet);
            }
        }

        /// <summary>刷新编码器、写 MP4 尾并把 <c>.partial</c> 改名为目标文件。</summary>
        public void Finish(CancellationToken cancellationToken = default)
        {
            EnsureNotFinished();
            cancellationToken.ThrowIfCancellationRequested();

            if (_output == null || _encoder == null)
                throw new Mp4ComposeException("编码器未初始化。");

            var sent = ffmpeg.avcodec_send_frame(_encoder, null);

            if (sent < 0 && sent != ffmpeg.AVERROR_EOF)
                throw new Mp4ComposeException("刷新视频编码器失败。");

            DrainEncoder();

            if (ffmpeg.av_write_trailer(_output) < 0)
                throw new Mp4ComposeException("写 MP4 尾失败。");

            CloseOutput();

            var length = new FileInfo(_partialPath).Length;
            File.Move(_partialPath, _outputPath, overwrite: true);

            _finished = true;
            DisposeNative();
        }

        /// <summary>输出文件字节数；未成功完成时为 0。</summary>
        public long BytesWritten => _finished && File.Exists(_outputPath) ? new FileInfo(_outputPath).Length : 0;

        private void EnsureNotFinished()
        {
            if (_finished)
                throw new InvalidOperationException("编码器已经完成。");
        }

        private void EnsureScaler(AVPixelFormat format)
        {
            if (_scaler != null)
                return;

            _scaler = ffmpeg.sws_getContext(
                _width,
                _height,
                format,
                _width,
                _height,
                AVPixelFormat.AV_PIX_FMT_YUV420P,
                (int)SwsFlags.SWS_BILINEAR,
                null,
                null,
                null);

            if (_scaler == null)
                throw new Mp4ComposeException("创建视频缩放器失败。");
        }

        private void CloseOutput()
        {
            if (_output == null)
                return;

            if (_output->pb != null)
            {
                var pb = _output->pb;
                ffmpeg.avio_closep(&pb);
                _output->pb = null;
            }

            ffmpeg.avformat_free_context(_output);
            _output = null;
        }

        private void DisposeNative()
        {
            if (_packet != null)
            {
                var packet = _packet;
                _packet = null;
                ffmpeg.av_packet_free(&packet);
            }

            if (_frame != null)
            {
                var frame = _frame;
                _frame = null;
                ffmpeg.av_frame_free(&frame);
            }

            if (_scaler != null)
            {
                var scaler = _scaler;
                _scaler = null;
                ffmpeg.sws_freeContext(scaler);
            }

            if (_bgraScaler != null)
            {
                var scaler = _bgraScaler;
                _bgraScaler = null;
                ffmpeg.sws_freeContext(scaler);
            }

            if (_encoder != null)
            {
                var encoder = _encoder;
                _encoder = null;
                ffmpeg.avcodec_free_context(&encoder);
            }

            CloseOutput();
        }

        public void Dispose()
        {
            if (!_finished)
                TryDelete(_partialPath);

            DisposeNative();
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
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
