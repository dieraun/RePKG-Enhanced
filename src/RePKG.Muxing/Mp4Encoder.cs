using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using FFmpeg.AutoGen;

namespace RePKG.Muxing
{
    /// <summary>
    /// 视频编码质量档位，从低到高共 9 档（与界面下拉顺序一致，数值直接当 SelectedIndex 用）。
    /// H.264 走码率、MPEG-4 Part 2 兜底走 qscale，两套参数都随档位单调变化。
    /// </summary>
    public enum Mp4EncodeQuality
    {
        /// <summary>最低：只求能看，体积优先。</summary>
        Lowest = 0,

        /// <summary>极低</summary>
        VeryLow = 1,

        /// <summary>低</summary>
        Low = 2,

        /// <summary>中等偏下</summary>
        BelowMedium = 3,

        /// <summary>均衡（默认）</summary>
        Balanced = 4,

        /// <summary>中等偏上</summary>
        AboveMedium = 5,

        /// <summary>高</summary>
        High = 6,

        /// <summary>极高</summary>
        VeryHigh = 7,

        /// <summary>最高：画质优先，码率与文件体积最大。</summary>
        Maximum = 8
    }

    /// <summary>
    /// H.264（High，不支持时回退 Baseline）优先、MPEG-4 Part 2 兜底的进程内视频编码器（不含音轨）。
    /// 输出先写 <c>.partial</c>，<see cref="Finish"/> 成功后才改名为目标文件。
    /// </summary>
    public sealed unsafe class Mp4Encoder : IDisposable
    {
        private const int GopSize = 60;

        // FF_PROFILE_H264_HIGH / FF_PROFILE_H264_BASELINE（FFmpeg 的 profile 常量）。
        private const int H264ProfileHigh = 100;
        private const int H264ProfileBaseline = 66;

        // 自动优选顺序：系统 Media Foundation → OpenH264 → 硬件编码器 → MPEG-4 Part 2 兜底。
        private static readonly string[] PreferredEncoderNames =
        {
            "h264_mf",
            "libopenh264",
            "h264_qsv",
            "h264_nvenc",
            "h264_amf"
        };

        private readonly string _outputPath;
        private readonly string _partialPath;
        private readonly int _width;
        private readonly int _height;
        private readonly int _fps;
        private readonly int _qscale;
        private readonly int _bitRate;
        private readonly string? _preferredEncoder;
        private readonly int _frameHoldMilliseconds;
        private readonly bool _compatibilityMode;

        private string _encoderName = string.Empty;
        private bool _isH264;
        private bool _useQscale;
        private bool _usedCodecFallback;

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

        /// <summary>
        /// 创建编码器并写出 MP4 头。
        /// <paramref name="frameHoldMilliseconds"/> 大于 0 时按"每帧停留毫秒"计时（时间基 1/1000），
        /// 否则沿用 1/fps 的旧行为（既有调用零改动）。
        /// </summary>
        public Mp4Encoder(
            string outputPath,
            int width,
            int height,
            int fps,
            Mp4EncodeQuality quality = Mp4EncodeQuality.Balanced,
            string? preferredEncoder = null,
            int frameHoldMilliseconds = 0,
            bool compatibilityMode = false)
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
            _preferredEncoder = string.IsNullOrWhiteSpace(preferredEncoder) ? null : preferredEncoder.Trim();
            _frameHoldMilliseconds = frameHoldMilliseconds > 0 ? frameHoldMilliseconds : 0;
            _compatibilityMode = compatibilityMode;

            if (_width < 2 || _height < 2)
                throw new ArgumentOutOfRangeException(nameof(width), "视频宽高至少为 2 像素。");

            // 9 档：qscale 越小画质越好（MPEG-4 兜底用），码率随档位单调上升（H.264 用）。
            (_qscale, _bitRate) = quality switch
            {
                Mp4EncodeQuality.Maximum => (1, 16_000_000),
                Mp4EncodeQuality.VeryHigh => (2, 12_000_000),
                Mp4EncodeQuality.High => (3, 8_000_000),
                Mp4EncodeQuality.AboveMedium => (4, 6_000_000),
                Mp4EncodeQuality.Balanced => (5, 4_000_000),
                Mp4EncodeQuality.BelowMedium => (6, 3_000_000),
                Mp4EncodeQuality.Low => (8, 2_000_000),
                Mp4EncodeQuality.VeryLow => (12, 1_500_000),
                _ => (18, 1_000_000)
            };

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

        /// <summary>实际使用的编码器名（例如 <c>h264_mf</c>、<c>mpeg4</c>）。</summary>
        public string EncoderName => _encoderName;

        /// <summary>自动优选全部失败、回退到 MPEG-4 Part 2 时为 true（调用方可据此提示播放兼容性）。</summary>
        public bool UsedCodecFallback => _usedCodecFallback;

        /// <summary>兼容模式下无法设置 High profile、退回 Baseline 时为 true。</summary>
        public bool UsedBaselineProfile { get; private set; }

        /// <summary>已送入编码器的帧数。</summary>
        public long FrameCount => _frameIndex;

        /// <summary>输入尺寸为奇数时是否需要裁掉 1 像素。</summary>
        public bool Cropped => CroppedWidth || CroppedHeight;

        internal bool CroppedWidth { get; private set; }

        internal bool CroppedHeight { get; private set; }

        private void Initialize()
        {
            var attempts = BuildEncoderAttempts();

            // 兼容模式必须走 H.264；找不到可用编码器时直接失败，绝不静默回退到 MPEG-4 Part 2。
            if (_compatibilityMode && attempts.Count == 0)
                throw new Mp4ComposeException("兼容模式需要 H.264 编码器，但原生库没有可用的 H.264 编码器。");

            foreach (var attempt in attempts)
            {
                AVCodecContext* context = ffmpeg.avcodec_alloc_context3(attempt.Codec);

                if (context == null)
                    continue;

                ConfigureEncoder(context, attempt);

                if (ffmpeg.avcodec_open2(context, attempt.Codec, null) < 0)
                {
                    ffmpeg.avcodec_free_context(&context);
                    continue;
                }

                _encoder = context;
                _encoderName = attempt.Name;
                _isH264 = attempt.IsH264;
                _usedCodecFallback = attempt.IsFallback;
                UsedBaselineProfile = attempt.IsH264 && attempt.Profile == H264ProfileBaseline;
                break;
            }

            if (_encoder == null)
            {
                throw new Mp4ComposeException(_preferredEncoder == null
                    ? "原生库没有可用的视频编码器（H.264 与 MPEG-4 Part 2 都无法打开，需要带编码器的 FFmpeg 共享构建）。"
                    : "打开指定的视频编码器失败：" + _preferredEncoder);
            }

            // H.264 用码率控制；只有 MPEG-4 Part 2 走 QSCALE（见任务卡 T2）。
            _useQscale = !_isH264;

            AVFormatContext* output = null;

            if (ffmpeg.avformat_alloc_output_context2(&output, null, "mp4", _outputPath) < 0 || output == null)
                throw new Mp4ComposeException("创建 MP4 输出上下文失败。");

            _output = output;

            _stream = ffmpeg.avformat_new_stream(_output, null);

            if (_stream == null)
                throw new Mp4ComposeException("创建视频输出流失败。");

            _stream->time_base = _encoder->time_base;
            _stream->avg_frame_rate = _encoder->framerate;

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

        private List<EncoderAttempt> BuildEncoderAttempts()
        {
            var attempts = new List<EncoderAttempt>();

            if (_preferredEncoder != null)
            {
                var codec = ffmpeg.avcodec_find_encoder_by_name(_preferredEncoder);

                if (codec == null)
                    throw new Mp4ComposeException("找不到指定的视频编码器：" + _preferredEncoder);

                var isH264 = IsH264Name(_preferredEncoder);

                // 兼容模式只允许 H.264：显式指定 mpeg4 时明确报错，而不是悄悄换成别的编码器。
                if (_compatibilityMode && !isH264)
                    throw new Mp4ComposeException("兼容模式只支持 H.264 编码器，当前指定的是：" + _preferredEncoder);

                attempts.Add(new EncoderAttempt { Codec = codec, Name = _preferredEncoder, IsH264 = isH264 });

                // 显式指定的编码器也要支持 High → Baseline 的降级重试。
                if (isH264)
                    attempts.Add(new EncoderAttempt { Codec = codec, Name = _preferredEncoder, IsH264 = true, Profile = H264ProfileBaseline });

                return attempts;
            }

            foreach (var name in PreferredEncoderNames)
            {
                var codec = ffmpeg.avcodec_find_encoder_by_name(name);

                if (codec == null)
                    continue;

                attempts.Add(new EncoderAttempt { Codec = codec, Name = name, IsH264 = true });
                attempts.Add(new EncoderAttempt { Codec = codec, Name = name, IsH264 = true, Profile = H264ProfileBaseline });
            }

            if (_compatibilityMode)
                return attempts;

            var mpeg4 = ffmpeg.avcodec_find_encoder(AVCodecID.AV_CODEC_ID_MPEG4);

            if (mpeg4 != null)
                attempts.Add(new EncoderAttempt { Codec = mpeg4, Name = "mpeg4", IsFallback = true });

            return attempts;
        }

        private static bool IsH264Name(string name)
            => name.StartsWith("h264", StringComparison.OrdinalIgnoreCase)
               || string.Equals(name, "libopenh264", StringComparison.OrdinalIgnoreCase);

        private void ConfigureEncoder(AVCodecContext* context, EncoderAttempt attempt)
        {
            context->bit_rate = _bitRate;
            context->width = _width;
            context->height = _height;
            context->max_b_frames = 0;
            context->pix_fmt = AVPixelFormat.AV_PIX_FMT_YUV420P;

            // 明确写 BT.709 色彩信息：RGB 源按 BT.709 转 YUV，并把结果标进容器，
            // 避免播放器按未知矩阵/量化范围猜测导致色偏（P0-2 颜色修正）。
            context->color_range = AVColorRange.AVCOL_RANGE_MPEG;
            context->colorspace = AVColorSpace.AVCOL_SPC_BT709;
            context->color_primaries = AVColorPrimaries.AVCOL_PRI_BT709;
            context->color_trc = AVColorTransferCharacteristic.AVCOL_TRC_BT709;

            // MP4 的 SPS/PPS 应放在 extradata（avcC）里。
            context->flags |= ffmpeg.AV_CODEC_FLAG_GLOBAL_HEADER;

            if (_frameHoldMilliseconds > 0)
            {
                context->time_base = new AVRational { num = 1, den = 1000 };
                context->framerate = new AVRational { num = 1000, den = _frameHoldMilliseconds };
            }
            else
            {
                context->time_base = new AVRational { num = 1, den = _fps };
                context->framerate = new AVRational { num = _fps, den = 1 };
            }

            if (attempt.IsH264)
            {
                context->gop_size = _fps;

                if (attempt.Profile != 0)
                    context->profile = attempt.Profile;
            }
            else
            {
                context->gop_size = GopSize;
                context->flags |= ffmpeg.AV_CODEC_FLAG_QSCALE;
                context->global_quality = _qscale * ffmpeg.FF_QP2LAMBDA;
            }
        }

        private sealed class EncoderAttempt
        {
            public AVCodec* Codec;
            public string Name = string.Empty;
            public bool IsH264;
            public int Profile;
            public bool IsFallback;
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

                // sRGB 全范围 -> BT.709 limited 范围；系数必须与容器里的颜色标记一致。
                var bt709 = ffmpeg.sws_getCoefficients(ffmpeg.SWS_CS_ITU709);
                int_array4 table = default;

                for (var i = 0; i < 4; i++)
                    ((int*)&table)[i] = bt709[i];

                ffmpeg.sws_setColorspaceDetails(_bgraScaler, table, 1, table, 0, 0, 1 << 16, 1 << 16);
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
            _frame->pts = _frameHoldMilliseconds > 0
                ? _frameIndex * _frameHoldMilliseconds
                : _frameIndex;

            if (_useQscale)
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
                    throw new Mp4ComposeException("视频编码失败：" + _encoderName + "。");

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
