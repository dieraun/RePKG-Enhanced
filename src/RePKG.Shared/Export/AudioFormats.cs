// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// P1-3：音频扩展名的唯一权威清单。条目选择、GUI 分类与 MP4 合成必须共用这一份，
// 禁止再各自写硬编码数组（否则 sounds/ 下的 wav/flac/aac/m4a 会被导出却不参与合成）。

using System;
using System.Collections.Generic;
using System.IO;

namespace RePKG.Shared.Export
{
    /// <summary>可参与导出的音频格式（扩展名含点，比较不区分大小写）。</summary>
    public static class AudioFormats
    {
        /// <summary>支持导出的音频扩展名；MP4 合成也按它筛选音频源。</summary>
        public static readonly IReadOnlySet<string> Supported = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".ogg", ".mp3", ".wav", ".flac", ".aac", ".m4a"
        };

        /// <summary>扩展名是否属于 <see cref="Supported"/>（不要求位于 sounds/ 下）。</summary>
        public static bool IsSupported(string? path)
            => !string.IsNullOrWhiteSpace(path) && Supported.Contains(Path.GetExtension(path));
    }
}
