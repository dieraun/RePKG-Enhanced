// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 默认选中规则：CLI 与 GUI 共用这一份判定，禁止界面层另写一套。
// 规则只看 pkg 内的相对路径（'/' 分隔或 '\\' 均可），不依赖任何 UI 类型。

using System;
using System.Collections.Generic;

namespace RePKG.Shared.Catalog
{
    /// <summary>加载 pkg 时的默认勾选模式。</summary>
    public enum DefaultSelectionMode
    {
        /// <summary>只勾选贴图 / 音频 / 成品媒体（默认）。</summary>
        Media = 0,

        /// <summary>全部勾选。</summary>
        All = 1,

        /// <summary>全部不勾选。</summary>
        None = 2
    }

    /// <summary>默认勾选模式与逐条目判定的唯一实现。</summary>
    public static class EntrySelectionRules
    {
        private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".ogg", ".mp3", ".wav", ".flac", ".aac", ".m4a"
        };

        private static readonly HashSet<string> FinishedMediaExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".mp4", ".png", ".gif", ".jpg", ".jpeg", ".webp"
        };

        private static readonly HashSet<string> ToolingExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".frag", ".vert", ".glsl", ".hlsl"
        };

        /// <summary>解析 settings / CLI 的 all|media|none；缺省或无法识别时返回 <see cref="DefaultSelectionMode.All"/>（保持旧行为）。</summary>
        public static DefaultSelectionMode ParseMode(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return DefaultSelectionMode.All;

            switch (value!.Trim().ToLowerInvariant())
            {
                case "all": return DefaultSelectionMode.All;
                case "media": return DefaultSelectionMode.Media;
                case "none": return DefaultSelectionMode.None;
                default: return DefaultSelectionMode.All;
            }
        }

        /// <summary>写进 settings.json / CLI 帮助的规范值。</summary>
        public static string ToSettingValue(DefaultSelectionMode mode)
        {
            return mode switch
            {
                DefaultSelectionMode.All => "all",
                DefaultSelectionMode.None => "none",
                _ => "media"
            };
        }

        /// <summary>
        /// 单个条目是否按默认规则勾选。
        /// </summary>
        /// <param name="fullPath">pkg 内相对路径（不区分大小写）。</param>
        /// <param name="mode">默认模式。</param>
        /// <param name="includeMaterialJson">是否随贴图导出 materials/**/*.json。</param>
        public static bool IsSelectedByDefault(string? fullPath, DefaultSelectionMode mode, bool includeMaterialJson = false)
        {
            if (mode == DefaultSelectionMode.All) return true;
            if (mode == DefaultSelectionMode.None) return false;
            if (string.IsNullOrWhiteSpace(fullPath)) return false;

            var path = fullPath!.Replace('\\', '/').TrimStart('/');
            var extension = GetExtension(path);

            // 成品媒体：pkg 里已打包好的最终产物，导出即可直接用。
            if (FinishedMediaExtensions.Contains(extension)) return true;

            var underMaterials = IsUnder(path, "materials/");
            var underSounds = IsUnder(path, "sounds/");

            if (underMaterials && string.Equals(extension, ".tex", StringComparison.OrdinalIgnoreCase)) return true;

            // 音频：只认 sounds/ 下的音频文件（与规格一致）。
            if (underSounds && AudioExtensions.Contains(extension)) return true;

            // 材质 JSON 默认不勾；用户打开"随贴图导出材质 JSON"后才跟着贴图一起勾上。
            if (underMaterials && string.Equals(extension, ".json", StringComparison.OrdinalIgnoreCase)) return includeMaterialJson;

            // 其余（models/effects/shaders、scene.json、manifest、*.frag/*.vert 等）默认不勾。
            return false;
        }

        /// <summary>是否 sounds/ 下的音频文件。</summary>
        public static bool IsAudioFile(string? fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return false;

            var path = fullPath!.Replace('\\', '/').TrimStart('/');
            return IsUnder(path, "sounds/") && AudioExtensions.Contains(GetExtension(path));
        }

        /// <summary>是否成品媒体（mp4/png/gif/jpg/webp）。</summary>
        public static bool IsFinishedMedia(string? fullPath)
        {
            return fullPath != null && FinishedMediaExtensions.Contains(GetExtension(fullPath.Replace('\\', '/')));
        }

        /// <summary>是否材质贴图（materials/**/*.tex）。</summary>
        public static bool IsMaterialTexture(string? fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return false;

            var path = fullPath!.Replace('\\', '/').TrimStart('/');
            return IsUnder(path, "materials/") && string.Equals(GetExtension(path), ".tex", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>是否材质 JSON（materials/**/*.json）。</summary>
        public static bool IsMaterialJson(string? fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return false;

            var path = fullPath!.Replace('\\', '/').TrimStart('/');
            return IsUnder(path, "materials/") && string.Equals(GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>是否编辑器/着色器工具链文件（默认不勾）。</summary>
        public static bool IsToolingAsset(string? fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return false;

            var path = fullPath!.Replace('\\', '/').TrimStart('/');

            if (ToolingExtensions.Contains(GetExtension(path))) return true;

            return IsUnder(path, "models/") || IsUnder(path, "effects/") || IsUnder(path, "shaders/");
        }

        private static bool IsUnder(string path, string prefix)
        {
            return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        private static string GetExtension(string path)
        {
            var dot = path.LastIndexOf('.');

            if (dot < 0 || dot < path.LastIndexOf('/')) return string.Empty;

            return path.Substring(dot);
        }
    }
}
