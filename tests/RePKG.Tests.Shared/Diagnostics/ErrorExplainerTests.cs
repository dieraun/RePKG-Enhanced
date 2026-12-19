// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced 测试）
// 常见报错 → 可读原因的归类，覆盖中文/英文/HRESULT 与异常类型两条路径。

using System;
using System.IO;
using RePKG.Application.Texture.Decoding;
using RePKG.Shared.Diagnostics;
using Xunit;

namespace RePKG.Tests.Shared.Diagnostics
{
    public sealed class ErrorExplainerTests
    {
        [Theory]
        [InlineData("对路径“D:\\out”的访问被拒绝。", ErrorReason.Permission)]
        [InlineData("Access to the path 'C:\\Windows\\x' is denied.", ErrorReason.Permission)]
        [InlineData("磁盘空间不足。", ErrorReason.DiskFull)]
        [InlineData("There is not enough space on the disk.", ErrorReason.DiskFull)]
        [InlineData("指定的路径或文件名太长。", ErrorReason.PathTooLong)]
        [InlineData("该进程无法访问此文件，因为另一进程正在使用它。", ErrorReason.FileInUse)]
        [InlineData("Unable to load DLL 'avcodec-63.dll': 找不到指定的模块。", ErrorReason.NativeMissing)]
        [InlineData("Exception of type 'System.OutOfMemoryException' was thrown.", ErrorReason.OutOfMemory)]
        [InlineData("图片解码失败（InvalidInput）：D:\\a.png", ErrorReason.CorruptImage)]
        [InlineData("Invalid argument", ErrorReason.FfmpegArgument)]
        [InlineData("Could not find file 'D:\\x.png'.", ErrorReason.NotFound)]
        public void Classify_RecognisesCommonMessages(string text, ErrorReason expected)
            => Assert.Equal(expected, ErrorExplainer.Classify(text));

        [Fact]
        public void Classify_UsesExceptionTypeFirst()
        {
            Assert.Equal(ErrorReason.Permission, ErrorExplainer.Classify(new UnauthorizedAccessException("随便说点啥")));
            Assert.Equal(ErrorReason.PathTooLong, ErrorExplainer.Classify(new PathTooLongException("x")));
            Assert.Equal(ErrorReason.NotFound, ErrorExplainer.Classify(new FileNotFoundException("x")));
            Assert.Equal(ErrorReason.NativeMissing, ErrorExplainer.Classify(new DllNotFoundException("x")));
            Assert.Equal(ErrorReason.DiskFull, ErrorExplainer.Classify(new IOException("x") { HResult = unchecked((int)0x80070070) }));
        }

        [Fact]
        public void Classify_UnknownReturnsNull()
        {
            Assert.Null(ErrorExplainer.Classify("something odd happened"));
            Assert.Null(ErrorExplainer.Classify(string.Empty));
            Assert.Null(ErrorExplainer.Classify((Exception?)null));
        }

        [Theory]
        [InlineData(TexErrorCode.MagicMismatch, ErrorReason.TexMagicMismatch)]
        [InlineData(TexErrorCode.Truncated, ErrorReason.TexTruncated)]
        [InlineData(TexErrorCode.UnsupportedFormat, ErrorReason.TexUnsupportedFormat)]
        [InlineData(TexErrorCode.Version, ErrorReason.TexVersion)]
        [InlineData(TexErrorCode.InvalidCount, ErrorReason.TexInvalidCount)]
        [InlineData(TexErrorCode.MipmapTooLarge, ErrorReason.TexMipmapTooLarge)]
        [InlineData(TexErrorCode.DecodeBudgetExceeded, ErrorReason.TexDecodeBudget)]
        [InlineData(TexErrorCode.Lz4Corrupt, ErrorReason.TexLz4Corrupt)]
        [InlineData(TexErrorCode.DxtInvalidDimensions, ErrorReason.TexDxtInvalidDimensions)]
        [InlineData(TexErrorCode.Io, ErrorReason.TexIo)]
        public void Classify_TexReadException_MapsEveryCodeWithoutReadingMessage(TexErrorCode code, ErrorReason expected)
        {
            var exception = new TexReadException(code, "arbitrary wording that matches no keyword");
            Assert.Equal(expected, ErrorExplainer.ForTexError(code));
            Assert.Equal(expected, ErrorExplainer.Classify(exception));
        }

        [Fact]
        public void EveryTexErrorCodeHasItsOwnReasonAndKey()
        {
            var reasons = new System.Collections.Generic.HashSet<ErrorReason>();
            var keys = new System.Collections.Generic.HashSet<string>();
            foreach (var code in Enum.GetValues<TexErrorCode>())
            {
                var reason = ErrorExplainer.ForTexError(code);
                Assert.True(reasons.Add(reason), "TexErrorCode 应各自映射独立 ErrorReason: " + code);
                Assert.True(keys.Add("gui.why." + ErrorExplainer.ToKey(reason)));
            }
        }

        [Fact]
        public void EveryReasonHasDistinctCatalogKey()
        {
            var keys = new System.Collections.Generic.HashSet<string>();

            foreach (ErrorReason reason in Enum.GetValues<ErrorReason>())
                Assert.True(keys.Add("gui.why." + ErrorExplainer.ToKey(reason)));
        }
    }
}
