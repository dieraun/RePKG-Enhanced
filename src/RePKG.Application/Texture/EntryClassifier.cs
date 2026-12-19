// Phase 1 重构：条目内容分类的唯一权威。GUI 筛选、预览分派、转换素材分类与音频格式表都委托到这里，
// 不再在 PackageModeViewModel / EntryKinds / ConvertModeViewModel 各维护一份扩展名或 TEX 标记探测。

using System;
using System.IO;
using RePKG.Application.Package;
using RePKG.Core.Package;

namespace RePKG.Application.Texture
{
    public enum EntryContentKind
    {
        Image,
        Text,
        Video,
        Audio,
        Other
    }

    public static class EntryClassifier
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

        /// <summary>可导出的音频扩展名（含点，不区分大小写）；Shared.AudioFormats 与 GUI 共用这一份。</summary>
        public static readonly string[] AudioExtensions =
        {
            ".ogg", ".mp3", ".wav", ".flac", ".aac", ".m4a"
        };

        public static bool IsTexExtension(string fullPath)
            => string.Equals(Path.GetExtension(fullPath), ".tex", StringComparison.OrdinalIgnoreCase);

        public static bool IsAudioExtension(string fullPath)
        {
            var extension = Path.GetExtension(fullPath);
            foreach (var candidate in AudioExtensions)
            {
                if (string.Equals(candidate, extension, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>仅按扩展名分类；不触碰流，永远不会抛 IO 异常。</summary>
        public static EntryContentKind Classify(string fullPath)
        {
            var extension = Path.GetExtension(fullPath);

            if (Matches(extension, ImageExtensions)) return EntryContentKind.Image;
            if (Matches(extension, TextExtensions)) return EntryContentKind.Text;
            if (Matches(extension, VideoExtensions)) return EntryContentKind.Video;
            if (IsAudioExtension(fullPath)) return EntryContentKind.Audio;
            return EntryContentKind.Other;
        }

        /// <summary>
        /// 对包内条目分类：普通扩展名直接判定；.tex 读取一次头部标记，视频贴图归入 Video（G1）。
        /// 坏头/权限错误只降级为扩展名分类，不让清单加载失败。
        /// </summary>
        public static EntryContentKind Classify(PackageFileSource source, PackageEntry entry, bool probeTexHeader = true)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (entry == null) throw new ArgumentNullException(nameof(entry));

            var kind = Classify(entry.FullPath);
            if (!probeTexHeader || kind != EntryContentKind.Image || !IsTexExtension(entry.FullPath))
                return kind;

            try
            {
                using var stream = source.OpenEntry(entry);
                return IsVideoTexture(stream) ? EntryContentKind.Video : kind;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
            {
                return kind;
            }
        }

        /// <summary>对独立磁盘文件分类；.tex 仅多开一次只读流探测视频贴图标志。</summary>
        public static EntryContentKind ClassifyFile(string fullPath)
        {
            var kind = Classify(fullPath);
            if (kind != EntryContentKind.Image || !IsTexExtension(fullPath))
                return kind;

            try
            {
                using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                return IsVideoTexture(stream) ? EntryContentKind.Video : kind;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
            {
                return kind;
            }
        }

        private static bool IsVideoTexture(Stream stream)
            => VideoTextureProbe.TryRead(stream, out var isVideoTexture) && isVideoTexture;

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
