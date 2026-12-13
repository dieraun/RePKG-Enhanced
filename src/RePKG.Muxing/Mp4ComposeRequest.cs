using System.Collections.Generic;

namespace RePKG.Muxing
{
    /// <summary>一次 MP4 合成的输入。</summary>
    /// <param name="VideoPath">视频文件（mp4）；H.264/MPEG-4 直通，其它编码会先转码。</param>
    /// <param name="AudioPaths">ogg/mp3 音频文件，按顺序拼接；全部解码后编码为 AAC。</param>
    /// <param name="OutputPath">输出 mp4 路径；已存在时覆盖。</param>
    /// <param name="Quality">MPEG-4 转码质量（直通时不影响视频）。</param>
    /// <param name="AllowNoAudio">没有音频时是否仍写出只有视频轨的 MP4。</param>
    /// <param name="CompatibilityMode">兼容模式：视频必须是 H.264，音频 AAC 128 kbps；非 H.264 源会被转码。</param>
    public sealed record Mp4ComposeRequest(
        string VideoPath,
        IReadOnlyList<string> AudioPaths,
        string OutputPath,
        Mp4EncodeQuality Quality = Mp4EncodeQuality.Balanced,
        bool AllowNoAudio = false,
        // 封存（2026-12-12）：兼容模式不再修改，保留现状；Windows 自带播放器不作为验收条件。
        // 留个纪念，别再动它了。
        bool CompatibilityMode = false);
}
