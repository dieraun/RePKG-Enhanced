using System.Collections.Generic;

namespace RePKG.Muxing
{
    /// <summary>一次 MP4 合成的输入。</summary>
    /// <param name="VideoPath">已编码的 H.264 视频文件（mp4）；其视频轨会被原样复制，不解码、不转码。</param>
    /// <param name="AudioPaths">ogg 音频文件，按顺序拼接；全部解码后编码为 AAC。</param>
    /// <param name="OutputPath">输出 mp4 路径；已存在时覆盖。</param>
    public sealed record Mp4ComposeRequest(string VideoPath, IReadOnlyList<string> AudioPaths, string OutputPath);
}
