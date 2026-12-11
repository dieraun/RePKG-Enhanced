// 依据 src/RePKG.Shared/Export/TexLimits.cs 的实际语义：
// 0/负数回退 300 MB；正数先钳制到 [32, 上限]（默认 8192，GUI 硬顶 2048）；字节换算按 1 MB = 1024*1024。

using System;
using RePKG.Shared.Export;
using Xunit;

namespace RePKG.Tests.Shared.Export
{
    public class TexLimitsTests
    {
        private const long Megabyte = 1024L * 1024L;

        [Theory]
        [InlineData(0, 300)]
        [InlineData(-1, 300)]
        [InlineData(int.MinValue, 300)]
        [InlineData(1, 32)]
        [InlineData(31, 32)]
        [InlineData(32, 32)]
        [InlineData(250, 250)]
        [InlineData(300, 300)]
        [InlineData(8192, 8192)]
        [InlineData(8193, 8192)]
        [InlineData(int.MaxValue, 8192)]
        public void NormalizeMegabytes_FallsBackOrClamps(int input, int expected)
        {
            Assert.Equal(expected, TexLimits.NormalizeMegabytes(input));
        }

        [Theory]
        [InlineData(0, 300)]
        [InlineData(1, 32)]
        [InlineData(2048, 2048)]
        [InlineData(4096, 2048)]
        [InlineData(9000, 2048)]
        public void NormalizeMegabytes_WithGuiMaximum_ClampsTo2048(int input, int expected)
        {
            Assert.Equal(expected, TexLimits.NormalizeMegabytes(input, TexLimits.GuiMaximumMegabytes));
        }

        [Theory]
        [InlineData(0, 300L)]
        [InlineData(-3, 300L)]
        [InlineData(1, 32L)]
        [InlineData(250, 250L)]
        [InlineData(8192, 8192L)]
        [InlineData(100000, 8192L)]
        public void BytesFromMegabytes_UsesNormalizedMegabytes(int megabytes, long expectedMegabytes)
        {
            Assert.Equal(expectedMegabytes * Megabyte, TexLimits.BytesFromMegabytes(megabytes));
        }

        [Fact]
        public void BytesFromMegabytes_WithGuiMaximum_ClampsTo2048()
        {
            Assert.Equal(2048L * Megabyte,
                TexLimits.BytesFromMegabytes(4096, TexLimits.GuiMaximumMegabytes));
        }

        [Theory]
        [InlineData(1L, 1)]
        [InlineData(Megabyte - 1, 1)]
        [InlineData(Megabyte, 1)]
        [InlineData(Megabyte + 1, 2)]
        [InlineData(2L * Megabyte, 2)]
        [InlineData(250L * Megabyte, 250)]
        public void MegabytesFromBytes_RoundsUp(long bytes, int expected)
        {
            Assert.Equal(expected, TexLimits.MegabytesFromBytes(bytes));
        }

        [Theory]
        [InlineData(0L, 300)]
        [InlineData(-1L, 300)]
        [InlineData(long.MinValue, 300)]
        public void MegabytesFromBytes_FallsBackToDefault_ForNonPositive(long bytes, int expected)
        {
            Assert.Equal(expected, TexLimits.MegabytesFromBytes(bytes));
        }

        [Fact]
        public void MegabytesFromBytes_SaturatesForHugeNonOverflowingInput()
        {
            // 取一个不会在 bytes + 1MB - 1 处溢出的最大值；再大就会发生 long 溢出（源码已知边界，不在此固化错误结果）
            Assert.Equal(int.MaxValue, TexLimits.MegabytesFromBytes(long.MaxValue - Megabyte));
        }

        [Fact]
        public void Constants_MatchDocumentedRange()
        {
            Assert.Equal(300, TexLimits.DefaultMegabytes);
            Assert.Equal(32, TexLimits.MinimumMegabytes);
            Assert.Equal(8192, TexLimits.MaximumMegabytes);
            Assert.Equal(2048, TexLimits.GuiMaximumMegabytes);
            Assert.Equal("REPKG_TEX_MAX_ENTRY_MB", TexLimits.EnvironmentVariable);
        }

        [Fact]
        public void ExportOptions_SetTexMaxMegabytes_Normalizes()
        {
            var options = new ExportOptions();

            options.SetTexMaxMegabytes(1);
            Assert.Equal(32 * Megabyte, options.MaxTexEntryBytes);
            Assert.Equal(32, options.TexMaxMegabytes);

            options.SetTexMaxMegabytes(0);
            Assert.Equal(300 * Megabyte, options.MaxTexEntryBytes);
            Assert.Equal(300, options.TexMaxMegabytes);

            options.SetTexMaxMegabytes(9000);
            Assert.Equal(8192 * Megabyte, options.MaxTexEntryBytes);
            Assert.Equal(8192, options.TexMaxMegabytes);
        }

        [Fact]
        public void ExportOptions_SetTexMaxMegabytes_WithGuiMaximum_ClampsTo2048()
        {
            var options = new ExportOptions();

            options.SetTexMaxMegabytes(4096, TexLimits.GuiMaximumMegabytes);

            Assert.Equal(2048 * Megabyte, options.MaxTexEntryBytes);
            Assert.Equal(2048, options.TexMaxMegabytes);
        }

        [Fact]
        public void ExportOptions_Validate_ResetsNonPositiveMaxTexEntryBytes()
        {
            var options = new ExportOptions { MaxTexEntryBytes = 0 };
            options.Validate();
            Assert.Equal(TexLimits.BytesFromMegabytes(TexLimits.DefaultMegabytes), options.MaxTexEntryBytes);
        }
    }
}
