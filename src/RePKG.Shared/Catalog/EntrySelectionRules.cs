// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 默认选中规则：CLI 与 GUI 共用这一份判定，禁止界面层另写一套。
// 规则只看 pkg 内的相对路径（'/' 分隔或 '\\' 均可），不依赖任何 UI 类型。
// T7：扩为六档；旧字符串 "media" 仍按旧语义（成品媒体 + materials/*.tex + sounds 音频）解析，
// 写成 Recommended。新的「媒体」档不含音频，序列化为 "media-only"，避免旧配置被静默改义。

using System;
using System.Collections.Generic;

namespace RePKG.Shared.Catalog
{
    /// <summary>加载 pkg 时的默认勾选模式。</summary>
    public enum DefaultSelectionMode
    {
        /// <summary>全部勾选。</summary>
        All = 0,

        /// <summary>全部不勾选。</summary>
        None = 1,

        /// <summary>成品媒体 + materials/**/*.tex（不含音频）。</summary>
        Media = 2,

        /// <summary>文本类（json/txt/frag/vert 等）。</summary>
        Text = 3,

        /// <summary>sounds/ 下的音频。</summary>
        Audio = 4,

        /// <summary>不属于媒体/文本/音频的剩余二进制。</summary>
        Other = 5,

        /// <summary>媒体 + 音频；旧 settings/CLI 的 "media" 映射到这一档。</summary>
        Recommended = 6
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

        private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".json", ".txt", ".html", ".htm", ".css", ".js", ".xml", ".md", ".ini", ".cfg",
            ".shader", ".vert", ".frag", ".glsl", ".hlsl"
        };

        private static readonly HashSet<string> ToolingExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".frag", ".vert", ".glsl", ".hlsl"
        };

        /// <summary>
        /// 解析 settings / CLI 的档位字符串。
        /// 旧值 all|media|none 保持兼容："media" 仍指旧 Media 语义（含音频），映射为 <see cref="DefaultSelectionMode.Recommended"/>。
        /// 缺省或无法识别时返回 <see cref="DefaultSelectionMode.All"/>（保持 CLI 无参的旧行为）。
        /// </summary>
        public static DefaultSelectionMode ParseMode(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return DefaultSelectionMode.All;

            switch (value!.Trim().ToLowerInvariant())
            {
                case "all": return DefaultSelectionMode.All;
                case "none": return DefaultSelectionMode.None;
                case "media": return DefaultSelectionMode.Recommended;
                case "media-only": return DefaultSelectionMode.Media;
                case "text": return DefaultSelectionMode.Text;
                case "audio": return DefaultSelectionMode.Audio;
                case "other": return DefaultSelectionMode.Other;
                case "recommended": return DefaultSelectionMode.Recommended;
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
                DefaultSelectionMode.Media => "media-only",
                DefaultSelectionMode.Text => "text",
                DefaultSelectionMode.Audio => "audio",
                DefaultSelectionMode.Other => "other",
                DefaultSelectionMode.Recommended => "media",
                _ => "all"
            };
        }

        /// <summary>
        /// 单个条目是否按默认规则勾选。
        /// </summary>
        /// <param name="fullPath">pkg 内相对路径（不区分大小写）。</param>
        /// <param name="mode">默认模式。</param>
        /// <param name="includeMaterialJson">是否随媒体/推荐档导出 materials/**/*.json。</param>
        public static bool IsSelectedByDefault(string? fullPath, DefaultSelectionMode mode, bool includeMaterialJson = false)
        {
            if (mode == DefaultSelectionMode.All) return true;
            if (mode == DefaultSelectionMode.None) return false;
            if (string.IsNullOrWhiteSpace(fullPath)) return false;

            var path = fullPath!.Replace('\\', '/').TrimStart('/');

            var isMedia = IsFinishedMedia(path) || IsMaterialTexture(path);
            var isAudio = IsAudioFile(path);
            var isText = IsTextFile(path);

            // materials/**/*.json 只在媒体/推荐档受开关控制；文本档本身就把 json 当文本。
            if (includeMaterialJson && IsMaterialJson(path) && (mode == DefaultSelectionMode.Media || mode == DefaultSelectionMode.Recommended))
                return true;

            return mode switch
            {
                DefaultSelectionMode.Media => isMedia,
                DefaultSelectionMode.Recommended => isMedia || isAudio,
                DefaultSelectionMode.Text => isText,
                DefaultSelectionMode.Audio => isAudio,
                DefaultSelectionMode.Other => !isMedia && !isAudio && !isText,
                _ => false
            };
        }

        /// <summary>是否 sounds/ 下的音频文件。</summary>
        public static bool IsAudioFile(string? fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return false;

            var path = fullPath!.Replace('\\', '/').TrimStart('/');
            return IsUnder(path, "sounds/") && AudioExtensions.Contains(GetExtension(path));
        }

        /// <summary>是否音频扩展名（不要求位于 sounds/ 下）。</summary>
        public static bool HasAudioExtension(string? fullPath)
        {
            return fullPath != null && AudioExtensions.Contains(GetExtension(fullPath.Replace('\\', '/')));
        }

        /// <summary>是否文本类文件（json/txt/frag/vert 等）。</summary>
        public static bool IsTextFile(string? fullPath)
        {
            return fullPath != null && TextExtensions.Contains(GetExtension(fullPath.Replace('\\', '/')));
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
