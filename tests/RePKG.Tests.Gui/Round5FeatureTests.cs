// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced 测试）
// 第五轮：环境检测页的行数与状态符号、配置检测的建议分档（含最高档可达）。

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using RePKG.Gui.Localization;
using RePKG.Gui.Services;
using RePKG.Gui.ViewModels;
using RePKG.Shared.Localization;
using Xunit;

namespace RePKG.Tests.Gui
{
    public sealed class Round5FeatureTests
    {
        private static ILocalizer CreateLocalizer()
        {
            var catalog = LocalizationCatalog.CreateDefault();
            GuiCatalogKeys.Ensure(catalog);
            return new Localizer(catalog, AppLanguage.Chinese);
        }

        [AvaloniaFact]
        public async Task EnvironmentCheck_ListsEveryComponentWithGlyphAndOfficialUrl()
        {
            var opened = new List<string>();
            using var viewModel = new EnvironmentCheckViewModel(
                CreateLocalizer(),
                url =>
                {
                    opened.Add(url);
                    return Task.CompletedTask;
                });

            await viewModel.RefreshCompletion;

            Assert.Equal(8, viewModel.Rows.Count);

            foreach (var row in viewModel.Rows)
            {
                Assert.True(row.StatusGlyph is "✓" or "✗");
                Assert.StartsWith("https://github.com/", row.Url);
                Assert.DoesNotContain("releases", row.Url, StringComparison.OrdinalIgnoreCase);
                Assert.False(string.IsNullOrWhiteSpace(row.Detail));
            }

            await viewModel.Rows[0].OpenCommand.ExecuteAsync(null);
            Assert.Equal(viewModel.Rows[0].Url, Assert.Single(opened));
        }

        [AvaloniaFact]
        public async Task Settings_OpenConfig_WritesCommentedFileAndOpensIt()
        {
            var root = RePKG.TestSupport.SyntheticPkgFactory.CreateWorkDirectory("about-config");

            try
            {
                var path = System.IO.Path.Combine(root, "settings.json");
                var settings = new RePKG.Shared.Settings.SettingsStore(path);
                string? opened = null;

                using var viewModel = new SettingsViewModel(
                    CreateLocalizer(),
                    settings,
                    openTextFile: p =>
                    {
                        opened = p;
                        return Task.FromResult(true);
                    });

                Assert.Equal(path, viewModel.ConfigPath);

                await viewModel.OpenConfigCommand.ExecuteAsync(null);

                Assert.Equal(path, opened);
                Assert.True(System.IO.File.Exists(path));

                var text = System.IO.File.ReadAllText(path);
                Assert.Contains("// RePKG-Enhanced 设置文件", text);
                Assert.Equal(4, new RePKG.Shared.Settings.SettingsStore(path).Load().ConversionQuality);
            }
            finally
            {
                RePKG.TestSupport.SyntheticPkgFactory.TryDeleteDirectory(root);
            }
        }

        [Theory]
        // 2013 年的四核 / 8 GB / 无独显：中等偏下，别让老机器去跑高档。
        [InlineData(4, 8d, 0d, 3)]
        // 六核 + 12 GB + 4 GB 独显
        [InlineData(6, 12d, 4d, 5)]
        // 八核 + 16 GB + 6 GB 独显
        [InlineData(8, 16d, 6d, 6)]
        // 八核 + 16 GB + 8 GB 独显：加分后到「极高」
        [InlineData(12, 16d, 8d, 7)]
        // 十六核 + 32 GB + 12 GB：最高档必须够得着
        [InlineData(16, 32d, 12d, 8)]
        // 双核 / 4 GB：压到极低
        [InlineData(2, 4d, 0d, 1)]
        // 内存极小：即便核多也只给极低
        [InlineData(8, 3d, 0d, 1)]
        public void HardwareProbe_RecommendsTierWithinRange(int cores, double memory, double vram, int expected)
        {
            var reasons = new List<string>();

            var tier = HardwareProbe.Recommend(cores, memory, vram, reasons);

            Assert.Equal(expected, tier);
            Assert.InRange(tier, 0, 8);
            Assert.NotEmpty(reasons);
        }

        [Fact]
        public void HardwareProbe_EveryTierIsReachable()
        {
            var reached = new HashSet<int>();

            for (var cores = 1; cores <= 32; cores += 1)
            for (var memory = 2d; memory <= 64d; memory += 2d)
            for (var vram = 0d; vram <= 16d; vram += 2d)
                reached.Add(HardwareProbe.Recommend(cores, memory, vram, new List<string>()));

            Assert.Equal(8, reached.Max());
            Assert.DoesNotContain(0, reached);
        }
    }
}
