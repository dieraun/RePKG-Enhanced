// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 原生 FFmpeg 能力快照：把「库是否加载 / 版本 / 构建配置 / 编码器是否存在」集中成只读结果，
// 供 GUI 置灰按钮与启动自检使用。这里只探测，不编码。

using System;
using FFmpeg.AutoGen;

namespace RePKG.Muxing
{
    /// <summary>进程内 FFmpeg 的能力快照（构造后不变）。</summary>
    public sealed class Mp4Capabilities
    {
        internal Mp4Capabilities(
            bool nativeReady,
            string? nativeVersion,
            string? nativeDirectory,
            string? configuration,
            bool canEncodeMpeg4,
            bool canEncodeAac,
            string? error)
        {
            NativeReady = nativeReady;
            NativeVersion = nativeVersion;
            NativeDirectory = nativeDirectory;
            Configuration = configuration;
            CanEncodeMpeg4 = canEncodeMpeg4;
            CanEncodeAac = canEncodeAac;
            Error = error;
        }

        /// <summary>av*.dll 是否加载成功。</summary>
        public bool NativeReady { get; }

        /// <summary>原生库版本（av_version_info）；未就绪时为 null。</summary>
        public string? NativeVersion { get; }

        /// <summary>实际使用的原生库目录；未就绪时为 null。</summary>
        public string? NativeDirectory { get; }

        /// <summary>原生库构建配置（avcodec_configuration）；未就绪时为 null（不强行调用）。</summary>
        public string? Configuration { get; }

        /// <summary>是否带 MPEG-4 Part 2 编码器。</summary>
        public bool CanEncodeMpeg4 { get; }

        /// <summary>是否带 AAC 编码器。</summary>
        public bool CanEncodeAac { get; }

        /// <summary>未就绪时的可读原因；就绪时为 null。</summary>
        public string? Error { get; }

        /// <summary>合成 MP4 的条件：原生库就绪且带 AAC 编码器（视频轨按 H.264/MPEG-4 直通）。</summary>
        public bool CanComposeMp4 => NativeReady && CanEncodeAac;

        /// <summary>视频重编码的条件：原生库就绪且带 MPEG-4 编码器。</summary>
        public bool CanEncodeVideo => NativeReady && CanEncodeMpeg4;

        /// <summary>探测一次（幂等；原生库已加载时只是读静态字段）。不抛异常。</summary>
        public static Mp4Capabilities Probe()
        {
            if (!NativeFfmpeg.EnsureReady(out var error))
            {
                // 未就绪时不能调用 avcodec_configuration()，否则会再抛一次加载异常。
                return new Mp4Capabilities(false, null, null, null, false, false, error);
            }

            return new Mp4Capabilities(
                true,
                NativeFfmpeg.Version,
                NativeFfmpeg.Directory,
                NativeFfmpeg.Configuration,
                NativeFfmpeg.HasEncoder(AVCodecID.AV_CODEC_ID_MPEG4),
                NativeFfmpeg.HasEncoder(AVCodecID.AV_CODEC_ID_AAC),
                null);
        }
    }
}
