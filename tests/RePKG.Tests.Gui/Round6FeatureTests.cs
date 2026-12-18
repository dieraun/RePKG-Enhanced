// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced 测试）
// 第六轮：启动封面的固定文案、关于页「打开配置文件」的可见反馈、配置检测推荐逻辑
// （双核 8 GB 不再被压到「极低」）、设置文件注释完整性。

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using RePKG.Gui.Localization;
using RePKG.Gui.Services;
using RePKG.Gui.ViewModels;
using RePKG.Gui.Views;
using RePKG.Shared;
using RePKG.Shared.Localization;
using RePKG.Shared.Settings;
using Xunit;

namespace RePKG.Tests.Gui
{
    public sealed class Round6FeatureTests
    {
        private static ILocalizer CreateLocalizer()
        {
            var catalog = LocalizationCatalog.CreateDefault();
            GuiCatalogKeys.Ensure(catalog);
            return new Localizer(catalog, AppLanguage.Chinese);
        }

        [AvaloniaFact]
        public void Splash_ShowsProductCopyrightAndRepository()
        {
            var localizer = CreateLocalizer();
            var splash = new SplashWindow(localizer);

            Assert.Equal("RePKG-Enhanced", splash.FindControl<TextBlock>("ProductNameText")!.Text);
            Assert.Equal(
                localizer.Format("splash.copyright", DateTime.Now.Year),
                splash.FindControl<TextBlock>("CopyrightText")!.Text);
            Assert.Equal(AppInfo.RepositoryUrl, splash.FindControl<TextBlock>("RepositoryText")!.Text);
            Assert.Equal("v" + AppInfo.Version, splash.FindControl<TextBlock>("VersionText")!.Text);

            splash.Close();
        }

        [AvaloniaFact]
        public async Task Settings_OpenConfig_ShowsVisibleFeedback()
        {
            var localizer = CreateLocalizer();
            var directory = Path.Combine(Path.GetTempPath(), "repkg-r6-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "settings.json");

            try
            {
                var store = new SettingsStore(path);
                store.Save(store.Load());

                var opened = new SettingsViewModel(
                    localizer,
                    store,
                    openTextFile: _ => Task.FromResult(true));

                await opened.OpenConfigCommand.ExecuteAsync(null);

                Assert.True(opened.HasStatus);
                Assert.Equal(localizer.Get("about.config.opened"), opened.Status);

                var failed = new SettingsViewModel(
                    localizer,
                    store,
                    openTextFile: _ => Task.FromResult(false));

                await failed.OpenConfigCommand.ExecuteAsync(null);

                Assert.True(failed.HasStatus);
                Assert.Equal(localizer.Get("about.config.openFailed"), failed.Status);

                string? revealed = null;
                var reveal = new SettingsViewModel(
                    localizer,
                    store,
                    revealInFolder: p => revealed = p);

                reveal.RevealConfigCommand.Execute(null);

                Assert.Equal(path, revealed);
                Assert.Equal(localizer.Get("about.config.revealed"), reveal.Status);
            }
            finally
            {
                try
                {
                    Directory.Delete(directory, recursive: true);
                }
                catch (IOException)
                {
                }
            }
        }

        [Theory]
        // 用户实机：Pentium G2010 双核 + 7.9 GB + 无独显 —— 应该是「低」，不是「极低」。
        [InlineData(2, 7.9d, 0d, 2)]
        // 双核但内存只有 4 GB —— 才压到「极低」。
        [InlineData(2, 3.9d, 0d, 1)]
        // 内存 7.9 GB 按 8 GB 算：4 核 + 无独显仍是中等偏下。
        [InlineData(4, 7.9d, 0d, 3)]
        // 16 GB 实际报 15.6 GB 也要按 16 GB 算。
        [InlineData(8, 15.6d, 6d, 6)]
        // 双核 + 16 GB 仍然是「低」，不再因为核数被压到 1。
        [InlineData(2, 16d, 0d, 2)]
        // 4 核 + 8 GB + 入门独显：均衡。
        [InlineData(4, 8d, 2d, 4)]
        public void HardwareProbe_RecommendationMatchesRealMachines(int cores, double memory, double vram, int expected)
        {
            var reasons = new List<string>();

            var tier = HardwareProbe.Recommend(cores, memory, vram, reasons);

            Assert.Equal(expected, tier);
            Assert.InRange(tier, 1, 8);
            Assert.NotEmpty(reasons);
        }

        [Fact]
        public void HardwareProbe_EntryLevelCpuCapsHighTier()
        {
            var reasons = new List<string>();

            // 核数够多但 CPU 是入门型号：最多给到中等偏下。
            var tier = HardwareProbe.Recommend(4, 16d, 2d, reasons, "Intel(R) Pentium(R) CPU G2010 @ 2.80GHz");

            Assert.Equal(3, tier);
            Assert.Contains(reasons, r => r.Contains("入门型号", StringComparison.Ordinal));
        }

        [Fact]
        public void HardwareProbe_HighEndCpuGetsOneExtraTier()
        {
            var reasons = new List<string>();

            var tier = HardwareProbe.Recommend(6, 16d, 4d, reasons, "Intel(R) Core(TM) i9-9900K CPU @ 3.60GHz");

            Assert.Equal(6, tier);
        }

        [Fact]
        public void SettingsDocument_CommentsEveryPaneWidthInBothLanguages()
        {
            var directory = Path.Combine(Path.GetTempPath(), "repkg-r6-doc-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "settings.json");

            try
            {
                var store = new SettingsStore(path);
                store.Save(store.Load());

                var text = File.ReadAllText(path);

                Assert.Contains("中栏（条目列表）宽度", text, StringComparison.Ordinal);
                Assert.Contains("Entry list pane width", text, StringComparison.Ordinal);
                Assert.Contains("右栏（预览）宽度", text, StringComparison.Ordinal);
                Assert.Contains("Preview pane width", text, StringComparison.Ordinal);
                Assert.Contains("// RePKG-Enhanced 设置文件 / Settings", text, StringComparison.Ordinal);
            }
            finally
            {
                try
                {
                    Directory.Delete(directory, recursive: true);
                }
                catch (IOException)
                {
                }
            }
        }

        [AvaloniaFact]
        public void ToolTip_OpensWithSystemFontForLongPaths()
        {
            var button = new Button { Content = "x" };
            var window = new Window { Width = 600, Height = 300, Content = button };
            window.Show();

            // 用户现场：转换期间把鼠标停在列表项上，ToolTip 弹层用打包字体创建字形失败。
            ToolTip.SetTip(button, @"D:\test\png\p37_1_ori_5.png");
            ToolTip.SetIsOpen(button, true);

            // 能走到这里说明弹层的布局与文本整形没有抛异常。
            Assert.True(button.IsEffectivelyVisible);

            ToolTip.SetIsOpen(button, false);
            window.Close();
        }

        [Fact]
        public void HardwareProbe_DetailsFollowUiLanguage()
        {
            var catalog = LocalizationCatalog.CreateDefault();
            GuiCatalogKeys.Ensure(catalog);
            var english = new Localizer(catalog, AppLanguage.English);

            var report = HardwareProbe.Probe(null, english);

            Assert.Contains(report.Details, d => d.StartsWith("CPU:", StringComparison.Ordinal));
            Assert.Contains(report.Details, d => d.StartsWith("OS:", StringComparison.Ordinal));
            Assert.DoesNotContain(report.Details, d => d.StartsWith("CPU：", StringComparison.Ordinal));
        }

        [Fact]
        public void GuiCatalog_Round6KeysExistInBothLanguages()
        {
            var catalog = LocalizationCatalog.CreateDefault();
            GuiCatalogKeys.Ensure(catalog);

            foreach (var key in new[]
                     {
                         "about.config.reveal",
                         "about.config.opened",
                         "about.config.openFailed",
                         "hw.busy",
                         "hw.lastProbe",
                         "hw.copy",
                         "hw.reason.max",
                         "hw.detail.cpu",
                         "gui.convert.note.frameSummary",
                         "gui.tab.settings",
                         "settings.title",
                         "error.window.title",
                         "error.window.unknown.title",
                         "gui.error.show"
                     })
            {
                Assert.True(catalog.Chinese.ContainsKey(key), "missing zh: " + key);
                Assert.True(catalog.English.ContainsKey(key), "missing en: " + key);
            }
        }
    }
}
