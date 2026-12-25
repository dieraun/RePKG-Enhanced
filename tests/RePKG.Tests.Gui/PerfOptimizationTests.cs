using System;
using System.Collections.Generic;
using System.IO;
using RePKG.Gui.Localization;
using RePKG.Gui.Services;
using RePKG.Gui.ViewModels;
using RePKG.Shared.Localization;
using RePKG.TestSupport;
using Xunit;

namespace RePKG.Tests.Gui
{
    /// <summary>
    /// v5.1 后性能优化：预览页共享包源缓存（同文件戳复用、换包/改文件失效、进行中租约不被提前释放）
    /// 与复用包源的预览重载。
    /// </summary>
    public sealed class PerfOptimizationTests
    {
        private static Localizer CreateLocalizer()
        {
            var localizer = new Localizer(language: AppLanguage.Chinese);
            GuiCatalogKeys.Ensure(localizer.Catalog);
            return localizer;
        }

        [Fact]
        public void PackageSourceCache_ReusesSameStamp_InvalidatesOnChange_DefersDispose()
        {
            var work = Path.Combine(Path.GetTempPath(), "repkg-perf-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                var pkg = Path.Combine(work, "cache.pkg");
                SyntheticPkgFactory.CreateFromFiles(pkg, new Dictionary<string, byte[]>
                {
                    ["materials/a.txt"] = System.Text.Encoding.UTF8.GetBytes("hello")
                });

                var info = new FileInfo(pkg);
                using var cache = new PreviewPackageSourceCache();

                var lease1 = cache.Acquire(pkg, info.Length, info.LastWriteTimeUtc.Ticks)!;
                var lease2 = cache.Acquire(pkg, info.Length, info.LastWriteTimeUtc.Ticks)!;
                Assert.Same(lease1.Source, lease2.Source);
                Assert.NotNull(lease1.Source.FindEntry("materials/a.txt"));

                // 文件戳变化：换新源；旧源仍被 lease1/lease2 持有，不能提前 Dispose
                var lease3 = cache.Acquire(pkg, info.Length + 1, info.LastWriteTimeUtc.Ticks + 1)!;
                var oldSource = lease1.Source;
                Assert.NotSame(oldSource, lease3.Source);
                Assert.Single(oldSource.Entries);

                lease1.Dispose();
                Assert.True(oldSource.FileLength > 0); // lease2 还持有，句柄必须仍然可用
                lease2.Dispose();
                Assert.Throws<ObjectDisposedException>(() => _ = oldSource.FileLength);

                lease3.Dispose();
                cache.Dispose();
            }
            finally
            {
                try { Directory.Delete(work, recursive: true); } catch (IOException) { }
            }
        }

        [Fact]
        public void PreviewService_LoadFromSharedSource_ReturnsSamePayloadAsPathOverload()
        {
            var localizer = CreateLocalizer();
            var pixels = new byte[4 * 4 * 4];
            for (var i = 0; i < pixels.Length; i++) pixels[i] = (byte)(i * 11 + 3);
            var tex = SyntheticTexFactory.CreateRaw(4, 4, pixels);

            var work = Path.Combine(Path.GetTempPath(), "repkg-perf-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                var pkg = Path.Combine(work, "preview.pkg");
                SyntheticPkgFactory.CreateFromFiles(pkg, new Dictionary<string, byte[]>
                {
                    ["materials/sample.tex"] = tex
                });

                var info = new FileInfo(pkg);
                using var cache = new PreviewPackageSourceCache();
                using var lease = cache.Acquire(pkg, info.Length, info.LastWriteTimeUtc.Ticks)!;

                var fromSource = PreviewService.Load(lease.Source, "materials/sample.tex", EntryKind.Image, localizer);
                var fromPath = PreviewService.Load(pkg, "materials/sample.tex", EntryKind.Image, localizer);

                Assert.NotNull(fromSource.ImageBytes);
                Assert.Equal(fromPath.ImageBytes, fromSource.ImageBytes);
                Assert.Null(fromSource.Note);
            }
            finally
            {
                try { Directory.Delete(work, recursive: true); } catch (IOException) { }
            }
        }
    }
}