// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced 测试）
//
// 只验证能力探测的自洽性：没加载成功时不得去取 configuration；加载成功时要能拿到版本/配置，
// 且本仓库发布用的原生库必须带 MPEG-4 与 AAC 两个编码器。

using System;
using RePKG.Muxing;
using Xunit;

namespace RePKG.Tests.Muxing
{
    public sealed class Mp4CapabilitiesTests
    {
        [Fact]
        public void Probe_ReportsConsistentCapabilities()
        {
            var capabilities = Mp4Capabilities.Probe();

            if (!capabilities.NativeReady)
            {
                Assert.NotNull(capabilities.Error);
                Assert.Null(capabilities.Configuration);
                Assert.False(capabilities.CanEncodeMpeg4);
                Assert.False(capabilities.CanEncodeAac);
                Assert.False(capabilities.CanComposeMp4);
                return;
            }

            Assert.False(string.IsNullOrWhiteSpace(capabilities.NativeVersion));
            Assert.False(string.IsNullOrWhiteSpace(capabilities.Configuration));
            Assert.False(string.IsNullOrWhiteSpace(capabilities.NativeDirectory));
            Assert.True(capabilities.CanEncodeMpeg4, "当前原生库不含 MPEG-4 编码器");
            Assert.True(capabilities.CanEncodeAac, "当前原生库不含 AAC 编码器");
        }
    }
}
