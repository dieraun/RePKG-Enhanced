using System;

namespace RePKG.Muxing
{
    /// <summary>合成结果。</summary>
    /// <param name="OutputPath">输出 mp4 的绝对路径。</param>
    /// <param name="BytesWritten">输出文件字节数。</param>
    /// <param name="VideoPackets">写入的视频包数（直通时等于输入视频包数）。</param>
    /// <param name="AudioPackets">写入的音频包数（AAC 编码后）。</param>
    /// <param name="Duration">输出时长，取视频轨时长（音频会被裁到该长度）。</param>
    /// <param name="Transcoded">视频轨是否经过 MPEG-4 转码。</param>
    /// <param name="Note">需要向用户说明的附加信息（例如转码有损、奇数尺寸裁切）。</param>
    public sealed record Mp4ComposeResult(
        string OutputPath,
        long BytesWritten,
        int VideoPackets,
        int AudioPackets,
        TimeSpan Duration,
        bool Transcoded = false,
        string? Note = null);
}
