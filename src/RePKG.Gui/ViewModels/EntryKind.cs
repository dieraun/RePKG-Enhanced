// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 条目分类：只按扩展名判定，供筛选与预览分派使用（与导出过滤无关）。

using System;
using System.IO;
using RePKG.Shared.Export;

namespace RePKG.Gui.ViewModels
{
    public enum EntryKind
    {
        Image,
        Text,
        Video,
        Audio,
        Other
    }

    public static class EntryKinds
    {
        private static readonly string[] ImageExtensions =
        {
            ".tex", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".tga"
        };

        private static readonly string[] TextExtensions =
        {
            ".json", ".txt", ".html", ".htm", ".css", ".js", ".xml", ".md", ".ini", ".cfg", ".shader", ".vert", ".frag"
        };

        private static readonly string[] VideoExtensions =
        {
            ".mp4", ".webm", ".mov", ".mkv", ".avi"
        };

        /// <summary>是否 TEX 容器扩展名（大小写不敏感）。</summary>
        public static bool IsTexExtension(string? fullPath)
            => string.Equals(Path.GetExtension(fullPath), ".tex", StringComparison.OrdinalIgnoreCase);

        public static EntryKind Classify(string fullPath)
        {
            var extension = Path.GetExtension(fullPath);

            if (Matches(extension, ImageExtensions)) return EntryKind.Image;
            if (Matches(extension, TextExtensions)) return EntryKind.Text;
            if (Matches(extension, VideoExtensions)) return EntryKind.Video;
            // P1-3：音频扩展名与导出/合成共用 AudioFormats，避免 GUI 分类与导出规则分叉。
            if (AudioFormats.IsSupported(extension)) return EntryKind.Audio;

            return EntryKind.Other;
        }

        private static bool Matches(string extension, string[] candidates)
        {
            foreach (var candidate in candidates)
            {
                if (string.Equals(candidate, extension, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }
    }
}
