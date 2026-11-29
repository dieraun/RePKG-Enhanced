using System;

namespace RePKG.Muxing
{
    /// <summary>合成失败（输入损坏、编码器缺失、写盘失败等）。</summary>
    public sealed class Mp4ComposeException : InvalidOperationException
    {
        public Mp4ComposeException(string message) : base(message)
        {
        }

        public Mp4ComposeException(string message, Exception innerException) : base(message, innerException)
        {
        }
    }

    /// <summary>
    /// 进程内 FFmpeg 不可用：找不到可加载的原生 av*.dll，或者加载后初始化失败。
    /// 调用方可以据此降级（例如提示用户把共享构建的 dll 放到程序目录）。
    /// </summary>
    public sealed class Mp4ComposeUnavailableException : InvalidOperationException
    {
        /// <summary>没有原生库时的默认说明。</summary>
        public const string DefaultMessage =
            "进程内 FFmpeg 不可用：需要在程序目录（或环境变量 REPKG_FFMPEG_PATH 指向的目录）提供 " +
            "avcodec-63.dll、avformat-63.dll、avutil-61.dll、swresample-7.dll、swscale-10.dll。";

        public Mp4ComposeUnavailableException(string message) : base(message)
        {
        }
    }
}
