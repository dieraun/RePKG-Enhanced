// 依据 src/RePKG.Shared/Export/ExportMetrics.cs：
// Add 以 Interlocked 累加 ticks 与次数，elapsed<=0 忽略；Snapshot 固定返回 10 个阶段（含计数为 0 的阶段）。

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using RePKG.Shared.Export;
using Xunit;

namespace RePKG.Tests.Shared.Export
{
    public class ExportMetricsTests
    {
        private static readonly string[] ExpectedStageNames =
        {
            "open-package", "read-index", "queue-wait", "copy", "tex-read",
            "decode", "png-encode", "gif-quantize", "gif-lzw", "write"
        };

        [Fact]
        public void Snapshot_ReturnsAllStagesInFixedOrder()
        {
            var snapshot = new ExportMetrics().Snapshot();

            Assert.Equal(10, snapshot.Count);
            Assert.Equal(ExpectedStageNames, snapshot.Select(t => t.Name));
            Assert.All(snapshot, t => Assert.Equal(0, t.Count));
            Assert.All(snapshot, t => Assert.Equal(TimeSpan.Zero, t.Elapsed));
        }

        [Fact]
        public void Snapshot_AccumulatesTicksAndCountsPerStage()
        {
            var metrics = new ExportMetrics();

            metrics.Add(ConversionStage.TexRead, TimeSpan.FromTicks(100));
            metrics.Add(ConversionStage.TexRead, TimeSpan.FromTicks(50));
            metrics.Add(ConversionStage.Decode, TimeSpan.FromTicks(20));
            metrics.Add(ConversionStage.Write, TimeSpan.FromTicks(7));

            var snapshot = metrics.Snapshot();

            var texRead = Find(snapshot, "tex-read");
            Assert.Equal(TimeSpan.FromTicks(150), texRead.Elapsed);
            Assert.Equal(2, texRead.Count);

            var decode = Find(snapshot, "decode");
            Assert.Equal(TimeSpan.FromTicks(20), decode.Elapsed);
            Assert.Equal(1, decode.Count);

            var write = Find(snapshot, "write");
            Assert.Equal(TimeSpan.FromTicks(7), write.Elapsed);
            Assert.Equal(1, write.Count);

            var copy = Find(snapshot, "copy");
            Assert.Equal(TimeSpan.Zero, copy.Elapsed);
            Assert.Equal(0, copy.Count);
        }

        [Fact]
        public void Add_IgnoresZeroAndNegativeElapsed()
        {
            var metrics = new ExportMetrics();

            metrics.Add(ConversionStage.Copy, TimeSpan.Zero);
            metrics.Add(ConversionStage.Copy, TimeSpan.FromTicks(-5));

            var copy = Find(metrics.Snapshot(), "copy");
            Assert.Equal(0, copy.Count);
            Assert.Equal(TimeSpan.Zero, copy.Elapsed);
        }

        [Theory]
        [InlineData("tex-read", "tex-read")]
        [InlineData("decode", "decode")]
        [InlineData("png-encode", "png-encode")]
        [InlineData("gif-quantize", "gif-quantize")]
        [InlineData("gif-lzw", "gif-lzw")]
        [InlineData("write", "write")]
        [InlineData("copy", "copy")]
        public void Add_StringStage_MapsToConversionStage(string stage, string expectedName)
        {
            var metrics = new ExportMetrics();

            metrics.Add(stage, TimeSpan.FromTicks(11));

            var timing = Find(metrics.Snapshot(), expectedName);
            Assert.Equal(1, timing.Count);
            Assert.Equal(TimeSpan.FromTicks(11), timing.Elapsed);
            Assert.Single(metrics.Snapshot(), t => t.Count != 0);
        }

        [Theory]
        [InlineData("open-package")]
        [InlineData("read-index")]
        [InlineData("queue-wait")]
        [InlineData("nonsense")]
        public void Add_StringStage_IgnoresUnmappedNames(string stage)
        {
            var metrics = new ExportMetrics();

            metrics.Add(stage, TimeSpan.FromTicks(11));

            Assert.All(metrics.Snapshot(), t => Assert.Equal(0, t.Count));
        }

        [Fact]
        public void Measure_AddsStopwatchElapsed()
        {
            var metrics = new ExportMetrics();
            var stopwatch = Stopwatch.StartNew();

            Thread.SpinWait(2000);
            stopwatch.Stop();

            metrics.Measure(ConversionStage.PngEncode, stopwatch);

            var timing = Find(metrics.Snapshot(), "png-encode");
            Assert.Equal(1, timing.Count);
            Assert.True(timing.Elapsed > TimeSpan.Zero);
        }

        private static ExportStageTiming Find(IReadOnlyList<ExportStageTiming> snapshot, string name)
            => snapshot.Single(t => t.Name == name);
    }
}
