// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 把 .NET / FFmpeg / 文件系统的原始报错归类成「人话」原因，界面再按语言翻成中文或英文。
// 只做归类，不改原文：原始信息永远保留在错误区，解释以「→」另起一行附在后面。

using System;
using System.IO;
using RePKG.Application.Texture.Decoding;

namespace RePKG.Shared.Diagnostics
{
    /// <summary>常见错误类型；界面用 <c>gui.why.&lt;code&gt;</c> 取对应文案。</summary>
    public enum ErrorReason
    {
        Permission,
        DiskFull,
        PathTooLong,
        NotFound,
        FileInUse,
        NativeMissing,
        CodecMissing,
        FfmpegArgument,
        OutOfMemory,
        CorruptImage,
        TexMagicMismatch,
        TexTruncated,
        TexUnsupportedFormat,
        TexVersion,
        TexInvalidCount,
        TexMipmapTooLarge,
        TexDecodeBudget,
        TexLz4Corrupt,
        TexDxtInvalidDimensions,
        TexIo
    }

    public static class ErrorExplainer
    {
        /// <summary>从一段原始报错里认出原因；认不出返回 null（界面就只显示原文）。</summary>
        public static ErrorReason? Classify(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;

            var value = text;

            if (Contains(value, "拒绝访问", "访问被拒绝", "Access is denied", "Access to the path", "Permission denied",
                    "UnauthorizedAccess", "0x80070005", "EACCES"))
                return ErrorReason.Permission;

            if (Contains(value, "磁盘空间不足", "not enough space", "No space left", "disk is full",
                    "0x80070070", "0x80070027"))
                return ErrorReason.DiskFull;

            if (Contains(value, "路径过长", "太长", "path is too long", "too long", "MAX_PATH", "0x800700CE"))
                return ErrorReason.PathTooLong;

            if (Contains(value, "正由另一进程使用", "另一进程正在使用", "being used by another process",
                    "used by another process", "0x80070020"))
                return ErrorReason.FileInUse;

            if (Contains(value, "avcodec-", "avformat-", "swscale-", "DllNotFound", "BadImageFormat",
                    "找不到指定的模块", "0x8007007E", "libSkiaSharp"))
                return ErrorReason.NativeMissing;

            if (Contains(value, "OutOfMemory", "内存不足", "Exception of type 'System.OutOfMemoryException'"))
                return ErrorReason.OutOfMemory;

            if (Contains(value, "解码失败", "InvalidDataException", "无法读取图片", "不是 PNG/JPG", "CRC",
                    "corrupt"))
                return ErrorReason.CorruptImage;

            if (Contains(value, "编码器", "encoder not found", "codec not found", "Unknown encoder",
                    "avcodec_open2"))
                return ErrorReason.CodecMissing;

            if (Contains(value, "Invalid argument", "0xFFFFFFEA", "AVERROR(EINVAL)"))
                return ErrorReason.FfmpegArgument;

            if (Contains(value, "找不到", "does not exist", "No such file", "Could not find file",
                    "FileNotFound", "DirectoryNotFound", "0x80070002", "0x80070003"))
                return ErrorReason.NotFound;

            return null;
        }

        /// <summary>异常版本：类型优先，其次看消息文本。</summary>
        public static ErrorReason? Classify(Exception? exception)
        {
            if (exception == null)
                return null;

            switch (exception)
            {
                case TexReadException tex:
                    return ForTexError(tex.Code);
                case UnauthorizedAccessException:
                    return ErrorReason.Permission;
                case PathTooLongException:
                    return ErrorReason.PathTooLong;
                case FileNotFoundException:
                case DirectoryNotFoundException:
                    return ErrorReason.NotFound;
                case OutOfMemoryException:
                    return ErrorReason.OutOfMemory;
                case DllNotFoundException:
                case BadImageFormatException:
                    return ErrorReason.NativeMissing;
                case System.IO.IOException io when io.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027):
                    return ErrorReason.DiskFull;
                case System.IO.IOException io when io.HResult == unchecked((int)0x80070020):
                    return ErrorReason.FileInUse;
            }

            return Classify(exception.Message);
        }

        /// <summary>Phase 3：TEX 错误码只按 Code 归类，不再匹配底层异常消息文本。</summary>
        public static ErrorReason ForTexError(TexErrorCode code) => code switch
        {
            TexErrorCode.MagicMismatch => ErrorReason.TexMagicMismatch,
            TexErrorCode.Truncated => ErrorReason.TexTruncated,
            TexErrorCode.UnsupportedFormat => ErrorReason.TexUnsupportedFormat,
            TexErrorCode.Version => ErrorReason.TexVersion,
            TexErrorCode.InvalidCount => ErrorReason.TexInvalidCount,
            TexErrorCode.MipmapTooLarge => ErrorReason.TexMipmapTooLarge,
            TexErrorCode.DecodeBudgetExceeded => ErrorReason.TexDecodeBudget,
            TexErrorCode.Lz4Corrupt => ErrorReason.TexLz4Corrupt,
            TexErrorCode.DxtInvalidDimensions => ErrorReason.TexDxtInvalidDimensions,
            _ => ErrorReason.TexIo
        };

        /// <summary>文案键后缀（与 <see cref="ErrorReason"/> 同名，全小写驼峰）。</summary>
        public static string ToKey(ErrorReason reason)
            => reason switch
            {
                ErrorReason.Permission => "permission",
                ErrorReason.DiskFull => "diskFull",
                ErrorReason.PathTooLong => "pathTooLong",
                ErrorReason.NotFound => "notFound",
                ErrorReason.FileInUse => "fileInUse",
                ErrorReason.NativeMissing => "nativeMissing",
                ErrorReason.CodecMissing => "codecMissing",
                ErrorReason.FfmpegArgument => "ffmpegArgument",
                ErrorReason.OutOfMemory => "outOfMemory",
                ErrorReason.CorruptImage => "corruptImage",
                ErrorReason.TexMagicMismatch => "texMagicMismatch",
                ErrorReason.TexTruncated => "texTruncated",
                ErrorReason.TexUnsupportedFormat => "texUnsupportedFormat",
                ErrorReason.TexVersion => "texVersion",
                ErrorReason.TexInvalidCount => "texInvalidCount",
                ErrorReason.TexMipmapTooLarge => "texMipmapTooLarge",
                ErrorReason.TexDecodeBudget => "texDecodeBudget",
                ErrorReason.TexLz4Corrupt => "texLz4Corrupt",
                ErrorReason.TexDxtInvalidDimensions => "texDxtInvalidDimensions",
                ErrorReason.TexIo => "texIo",
                _ => "unknown"
            };

        private static bool Contains(string text, params string[] needles)
        {
            foreach (var needle in needles)
            {
                if (text.Contains(needle, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }
    }
}
