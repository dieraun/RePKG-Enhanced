using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RePKG.Application.Package;
using RePKG.Core.Package;
using RePKG.Shared.Export;
using RePKG.TestSupport;
using Xunit;

namespace RePKG.Tests.Shared.Export
{
    /// <summary>v5.0.0 源码审查修复回归：并发字节门、实际耗时、入队计数、目标互斥。</summary>
    public sealed class ExportQueueReviewV5Tests : IDisposable
    {
        private readonly string _dir;
        private readonly string _out;

        public ExportQueueReviewV5Tests()
        {
            _dir = SyntheticPkgFactory.CreateWorkDirectory("queue-v5-review");
            _out = Path.Combine(_dir, "out");
            Directory.CreateDirectory(_out);
        }

        public void Dispose() => SyntheticPkgFactory.TryDeleteDirectory(_dir);

        private static ExportOptions Options(Action<ExportOptions>? configure = null)
        {
            var options = new ExportOptions { WriteLog = false, Concurrency = 1 };
            configure?.Invoke(options);
            return options;
        }

        [Fact]
        public async Task EntryByteGate_WaitsForFullCost_AndPairsReleaseOnEveryCoreCount()
        {
            var pkg = Path.Combine(_dir, "byte-gate.pkg");
            SyntheticPkgFactory.Create(pkg, new[]
            {
                new SyntheticPkgFactory.EntrySpec("one.tex", 4096),
                new SyntheticPkgFactory.EntrySpec("two.tex", 4096)
            });

            var converter = new DelayedConverter(TimeSpan.FromMilliseconds(160));

            await using var queue = new ExportQueue(
                Options(o =>
                {
                    o.EntryConcurrency = 2;
                    // 注入生效并发：即使在 2 核 CI 上也强制走 byteGate 的真实并发分支。
                    o.EffectiveEntryConcurrency = 2;
                    o.EntryConcurrencyByteLimit = 1024;
                }),
                converter: converter);

            Assert.Equal(2, queue.EffectiveEntryConcurrency);

            var result = await queue.EnqueueAsync(pkg, _out);
            var summary = await queue.CompleteAsync();

            Assert.Null(result.FatalError);
            Assert.Equal(2, result.Succeeded);
            Assert.Equal(0, result.Failed);
            Assert.Equal(2, summary.Succeeded);
            Assert.Equal(0, summary.Failed);
            // 两条各 4 KiB，预算只有 1024 字节：每条都必须按完整 cost 取得额度，任何时刻只能有一条在途。
            Assert.Equal(1, converter.Peak);
            Assert.True(File.Exists(Path.Combine(_out, "one.tex")));
            Assert.True(File.Exists(Path.Combine(_out, "two.tex")));
        }

        [Fact]
        public async Task EffectiveEntryConcurrency_OverrideRunsDifferentTargetsInParallel()
        {
            var pkg = Path.Combine(_dir, "parallel-override.pkg");
            SyntheticPkgFactory.Create(pkg, new[]
            {
                new SyntheticPkgFactory.EntrySpec("left.tex", 4096),
                new SyntheticPkgFactory.EntrySpec("right.tex", 4096)
            });

            var converter = new DelayedConverter(TimeSpan.FromMilliseconds(20), rendezvous: true);

            await using var queue = new ExportQueue(
                Options(o =>
                {
                    o.EntryConcurrency = 2;
                    o.EffectiveEntryConcurrency = 2;
                    o.EntryConcurrencyByteLimit = 0;
                }),
                converter: converter);

            var result = await queue.EnqueueAsync(pkg, _out);

            Assert.Equal(2, result.Succeeded);
            Assert.Equal(2, converter.Peak);
        }

        [Fact]
        public async Task SummaryDuration_IsWholeQueueWallClock_NotSlowestSingleJob()
        {
            var paths = new List<string>();

            for (var i = 0; i < 2; i++)
            {
                var pkg = Path.Combine(_dir, "duration-" + i + ".pkg");
                SyntheticPkgFactory.Create(pkg, new[] { new SyntheticPkgFactory.EntrySpec("slow.tex", 64) });
                paths.Add(pkg);
            }

            var converter = new DelayedConverter(TimeSpan.FromMilliseconds(190));

            await using var queue = new ExportQueue(
                Options(o =>
                {
                    o.Concurrency = 1;
                    o.EntryConcurrency = 1;
                    o.EntryConcurrencyByteLimit = 0;
                }),
                converter: converter);

            var results = await queue.EnqueueManyAsync(paths, _out);
            var summary = await queue.CompleteAsync();

            Assert.All(results, r => Assert.Equal(1, r.Succeeded));
            Assert.All(results, r => Assert.True(r.Duration >= TimeSpan.FromMilliseconds(150), "单包应耗时约一个延时"));

            // 串行两包：过去取最大单包耗时（约 190ms），现在必须是队列墙钟（约 380ms）。
            Assert.True(summary.Duration >= TimeSpan.FromMilliseconds(330),
                "summary.Duration 应覆盖整个队列的实际耗时，实得 " + summary.Duration.TotalMilliseconds.ToString("0.0") + " ms");
        }

        [Fact]
        public async Task CanceledEnqueue_IsNotCountedInProgressPackagesTotal()
        {
            var firstPkg = Path.Combine(_dir, "accepted.pkg");
            var rejectedPkg = Path.Combine(_dir, "rejected.pkg");
            SyntheticPkgFactory.Create(firstPkg, new[] { new SyntheticPkgFactory.EntrySpec("first.tex", 64) });
            SyntheticPkgFactory.Create(rejectedPkg, new[] { new SyntheticPkgFactory.EntrySpec("second.tex", 64) });

            await using var queue = new ExportQueue(Options(), converter: new DelayedConverter(TimeSpan.FromMilliseconds(20)));
            var progress = new List<ExportProgress>();
            queue.ProgressChanged += p =>
            {
                lock (progress)
                    progress.Add(p);
            };

            queue.Control.Pause();
            var pending = queue.EnqueueAsync(firstPkg, _out);

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var rejected = await queue.EnqueueAsync(rejectedPkg, _out, cancellationToken: cts.Token);

            Assert.Equal(1, rejected.Canceled);

            queue.Control.Resume();
            var result = await pending.WaitAsync(TimeSpan.FromSeconds(10));
            var summary = await queue.CompleteAsync();

            Assert.Equal(1, result.Succeeded);
            Assert.Equal(1, summary.Packages);

            lock (progress)
            {
                Assert.NotEmpty(progress);
                Assert.All(progress, p => Assert.Equal(1, p.PackagesTotal));
            }
        }

        [Fact]
        public async Task SamePlannedTarget_IsSerialized_AndDoesNotOverwriteTwice_WhenOverwriteIsFalse()
        {
            var pkg = Path.Combine(_dir, "same-target.pkg");
            SyntheticPkgFactory.Create(pkg, new[]
            {
                new SyntheticPkgFactory.EntrySpec("a.tex", 128),
                new SyntheticPkgFactory.EntrySpec("a.TEX", 128)
            });

            var converter = new PlanningFileConverter(TimeSpan.FromMilliseconds(180));

            await using var queue = new ExportQueue(
                Options(o =>
                {
                    o.EntryConcurrency = 2;
                    o.EffectiveEntryConcurrency = 2;
                    o.EntryConcurrencyByteLimit = 0;
                    o.Overwrite = false;
                }),
                converter: converter);

            var result = await queue.EnqueueAsync(pkg, _out);

            Assert.Null(result.FatalError);
            Assert.Equal(1, result.Succeeded);
            Assert.Equal(1, result.Skipped);
            Assert.Equal(0, result.Failed);
            Assert.Equal(1, converter.Peak);
            Assert.True(File.Exists(Path.Combine(_out, "a.png")));
            Assert.Empty(Directory.GetFiles(_out, "*.tmp", SearchOption.AllDirectories));
        }

        [Fact]
        public async Task DifferentPlannedTargets_RemainConcurrent_WhenEntryConcurrencyIsInjected()
        {
            var pkg = Path.Combine(_dir, "different-targets.pkg");
            SyntheticPkgFactory.Create(pkg, new[]
            {
                new SyntheticPkgFactory.EntrySpec("alpha.tex", 128),
                new SyntheticPkgFactory.EntrySpec("beta.tex", 128)
            });

            var converter = new PlanningFileConverter(TimeSpan.FromMilliseconds(20), rendezvous: true);

            await using var queue = new ExportQueue(
                Options(o =>
                {
                    o.EntryConcurrency = 2;
                    o.EffectiveEntryConcurrency = 2;
                    o.EntryConcurrencyByteLimit = 0;
                    o.Overwrite = true;
                }),
                converter: converter);

            var result = await queue.EnqueueAsync(pkg, _out);

            Assert.Equal(2, result.Succeeded);
            Assert.Equal(2, converter.Peak);
            Assert.True(File.Exists(Path.Combine(_out, "alpha.png")));
            Assert.True(File.Exists(Path.Combine(_out, "beta.png")));
        }

        private sealed class DelayedConverter : IEntryConverter
        {
            private readonly TimeSpan _delay;
            private readonly ManualResetEventSlim? _rendezvous;
            private int _current;
            private int _peak;
            private int _arrived;

            public DelayedConverter(TimeSpan delay, bool rendezvous = false)
            {
                _delay = delay;
                _rendezvous = rendezvous ? new ManualResetEventSlim(false) : null;
            }

            public int Peak => Volatile.Read(ref _peak);

            public bool CanConvert(PackageEntry entry) => true;

            public ConversionResult Convert(
                PackageFileSource source,
                PackageEntry entry,
                string targetPath,
                ExportOptions options,
                CancellationToken cancellationToken)
            {
                var now = Interlocked.Increment(ref _current);

                while (true)
                {
                    var peak = Volatile.Read(ref _peak);
                    if (now <= peak || Interlocked.CompareExchange(ref _peak, now, peak) == peak)
                        break;
                }

                try
                {
                    if (_rendezvous != null)
                    {
                        // 两个转换器都在途才放行：把“不同目标确实并行”从 sleep 竞态变成确定性会合。
                        if (Interlocked.Increment(ref _arrived) >= 2)
                            _rendezvous.Set();
                        else
                            _rendezvous.Wait(TimeSpan.FromSeconds(10));
                    }

                    Thread.Sleep(_delay);
                    // 真实写出目标，避免依赖“转换器不写盘”的统计假象。
                    File.WriteAllBytes(targetPath, new byte[] { 1, 2, 3 });
                    return new ConversionResult(targetPath, 3);
                }
                finally
                {
                    Interlocked.Decrement(ref _current);
                }
            }
        }

        /// <summary>声明 a.tex 会派生出 a.png/a.json，再实际按此写入，用于验证队列按计划目标加锁。</summary>
        private sealed class PlanningFileConverter : IEntryConverter, IEntryOutputPlanner
        {
            private readonly TimeSpan _delay;
            private readonly ManualResetEventSlim? _rendezvous;
            private int _current;
            private int _peak;
            private int _arrived;

            public PlanningFileConverter(TimeSpan delay, bool rendezvous = false)
            {
                _delay = delay;
                _rendezvous = rendezvous ? new ManualResetEventSlim(false) : null;
            }

            public int Peak => Volatile.Read(ref _peak);

            public bool CanConvert(PackageEntry entry)
                => entry.FullPath.EndsWith(".tex", StringComparison.OrdinalIgnoreCase);

            public IReadOnlyCollection<string> GetPlannedOutputPaths(PackageEntry entry, string targetPath, ExportOptions options)
                => new[]
                {
                    Path.ChangeExtension(targetPath, ".png"),
                    Path.ChangeExtension(targetPath, ".json")
                };

            public ConversionResult Convert(
                PackageFileSource source,
                PackageEntry entry,
                string targetPath,
                ExportOptions options,
                CancellationToken cancellationToken)
            {
                var now = Interlocked.Increment(ref _current);

                while (true)
                {
                    var peak = Volatile.Read(ref _peak);
                    if (now <= peak || Interlocked.CompareExchange(ref _peak, now, peak) == peak)
                        break;
                }

                try
                {
                    if (_rendezvous != null)
                    {
                        if (Interlocked.Increment(ref _arrived) >= 2)
                            _rendezvous.Set();
                        else
                            _rendezvous.Wait(TimeSpan.FromSeconds(10));
                    }

                    Thread.Sleep(_delay);
                    var imagePath = Path.ChangeExtension(targetPath, ".png");
                    var jsonPath = Path.ChangeExtension(targetPath, ".json");

                    if (!options.Overwrite && File.Exists(imagePath))
                        return ConversionResult.Skip;

                    File.WriteAllBytes(imagePath, new byte[] { 0x89, 0x50, 0x4E, 0x47 });
                    if (options.WriteTexInfo && (options.Overwrite || !File.Exists(jsonPath)))
                        File.WriteAllBytes(jsonPath, "{}"u8.ToArray());

                    return new ConversionResult(imagePath, 4);
                }
                finally
                {
                    Interlocked.Decrement(ref _current);
                }
            }
        }
    }
}
