#nullable enable
using System;

namespace RePKG.Application.Texture.Decoding
{
    /// <summary>TEX 读取/解码的统一错误分类；上层只按 Code 决定降级、报错或跳过。</summary>
    public enum TexErrorCode
    {
        MagicMismatch,
        Truncated,
        UnsupportedFormat,
        Version,
        InvalidCount,
        MipmapTooLarge,
        DecodeBudgetExceeded,
        Lz4Corrupt,
        DxtInvalidDimensions,
        Io
    }

    public sealed class TexReadException : Exception
    {
        public TexReadException(TexErrorCode code, string message, Exception? innerException = null)
            : base(message, innerException)
        {
            Code = code;
        }

        public TexErrorCode Code { get; }
    }
}
