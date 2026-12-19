// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增回归测试（RePKG-Enhanced v4）
// 覆盖：默认石墨深廊、旧配置一次性迁移、显式浅色持久化、主题字典值、动效时长预算、转换页 D6 结构。

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using RePKG.Gui.Localization;
using RePKG.Gui.Services;
using RePKG.Gui.ViewModels;
using RePKG.Gui.Views;
using RePKG.Shared.Localization;
using RePKG.Shared.Diagnostics;
using RePKG.Shared.Settings;
using RePKG.TestSupport;
using SkiaSharp;
using Xunit;

namespace RePKG.Tests.Gui
{
    public sealed class ThemeV4RegressionTests : IDisposable
    {
        private readonly string _root;

        public ThemeV4RegressionTests()
        {
            _root = SyntheticPkgFactory.CreateWorkDirectory("v4-theme");
        }

        public void Dispose() => SyntheticPkgFactory.TryDeleteDirectory(_root);

        private static ILocalizer CreateLocalizer()
        {
            var catalog = LocalizationCatalog.CreateDefault();
            GuiCatalogKeys.Ensure(catalog);
            return new Localizer(catalog, AppLanguage.Chinese);
        }

        private sealed class FakeDialogs : IDialogService
        {
            public Task<IReadOnlyList<string>> PickPackagesAsync() => Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
            public Task<IReadOnlyList<string>> PickFilesAsync(string title, IReadOnlyList<string> patterns, bool allowMultiple = true) => Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
            public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);
            public void RevealInFileManager(string path) { }
            public Task OpenExternalAsync(string url) => Task.CompletedTask;
            public Task ShowAboutAsync() => Task.CompletedTask;
            public Task<PackageConflictChoice> ResolvePackageConflictAsync(string proposedName, string existingDirectory) => Task.FromResult(PackageConflictChoice.NewFolder);
            public Task<bool> ConfirmCompatibilityModeAsync() => Task.FromResult(false);
        }

        [Fact]
        public void GuiTheme_ToVariant_OnlyEverReturnsDarkOrLight()
        {
            Assert.Equal(ThemeVariant.Dark, GuiTheme.ToVariant(null));
            Assert.Equal(ThemeVariant.Dark, GuiTheme.ToVariant(""));
            Assert.Equal(ThemeVariant.Dark, GuiTheme.ToVariant("dark"));
            Assert.Equal(ThemeVariant.Dark, GuiTheme.ToVariant("system"));
            Assert.Equal(ThemeVariant.Dark, GuiTheme.ToVariant("purple"));
            Assert.Equal(ThemeVariant.Light, GuiTheme.ToVariant("light"));
            Assert.Equal(ThemeVariant.Light, GuiTheme.ToVariant(" LIGHT "));
        }

        [Fact]
        public void FreshStore_Load_DefaultsToGraphiteDark()
        {
            var path = Path.Combine(_root, "fresh", "settings.json");
            var store = new SettingsStore(path);

            var loaded = store.Load();

            Assert.Equal("dark", loaded.Theme);
            Assert.False(File.Exists(path), "读取默认值不应凭空写出配置；首次启动由 App 保存。");
        }

        [Theory]
        [InlineData(2, "light")]
        [InlineData(3, "light")]
        [InlineData(7, "light")]
        [InlineData(2, "system")]
        [InlineData(7, "system")]
        public void LegacySettings_OldLightOrSystem_MigrateOnceToDarkAndAreRewritten(int version, string oldTheme)
        {
            var path = Path.Combine(_root, "legacy-" + version + "-" + oldTheme, "settings.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "{\"version\":" + version + ",\"language\":\"en\",\"theme\":\"" + oldTheme + "\",\"pngCompressionLevel\":9}");

            var loaded = new SettingsStore(path).Load();

            Assert.Equal("dark", loaded.Theme);
            Assert.Equal(AppLanguage.English, loaded.Language);
            Assert.Equal(9, loaded.PngCompressionLevel);

            var text = File.ReadAllText(path);
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            Assert.Equal(SettingsStore.CurrentVersion, document.RootElement.GetProperty("version").GetInt32());
            Assert.Equal("dark", document.RootElement.GetProperty("theme").GetString());
            Assert.Equal(9, document.RootElement.GetProperty("pngCompressionLevel").GetInt32());
        }

        [Fact]
        public void Migration_ThenExplicitLightChoice_IsPreservedAcrossReloads()
        {
            var path = Path.Combine(_root, "explicit-light", "settings.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "{\"version\":7,\"theme\":\"light\"}");

            var store = new SettingsStore(path);
            var loaded = store.Load();
            Assert.Equal("dark", loaded.Theme);
            Assert.Contains("\"theme\": \"dark\"", File.ReadAllText(path));

            loaded.Theme = "light";
            Assert.True(store.Save(loaded));

            var afterExplicitChoice = new SettingsStore(path).Load();
            Assert.Equal("light", afterExplicitChoice.Theme);
            Assert.Contains("\"theme\": \"light\"", File.ReadAllText(path));
            Assert.Contains("\"version\": " + SettingsStore.CurrentVersion, File.ReadAllText(path));
        }

        [Fact]
        public void ThemeCards_SelectLightCommand_AppliesAndPersists_ThenCanSwitchBack()
        {
            var path = Path.Combine(_root, "theme-cards", "settings.json");
            var store = new SettingsStore(path);
            var applied = new List<string>();
            using var vm = new SettingsViewModel(CreateLocalizer(), store, applyTheme: applied.Add);

            Assert.Equal(2, vm.ThemeOptions.Count);
            Assert.True(vm.IsDarkThemeSelected);
            Assert.False(vm.IsLightThemeSelected);

            vm.SelectLightThemeCommand.Execute(null);
            Assert.Equal(new[] { "light" }, applied);
            Assert.True(vm.IsLightThemeSelected);
            Assert.Equal("light", new SettingsStore(path).Load().Theme);

            vm.SelectDarkThemeCommand.Execute(null);
            Assert.Equal(new[] { "light", "dark" }, applied);
            Assert.Equal("dark", new SettingsStore(path).Load().Theme);
        }

        [AvaloniaFact]
        public void ThemeDictionaries_ResolveV4TokensForDarkAndLight()
        {
            var app = global::Avalonia.Application.Current!;
            var previous = app.RequestedThemeVariant;

            try
            {
                GuiTheme.Apply("dark");
                Assert.Equal(ThemeVariant.Dark, app.RequestedThemeVariant);

                var darkSolids = new Dictionary<string, string>
                {
                    ["GgCanvasBrush"] = "#FF08090A",
                    ["GgCanvasBorderBrush"] = "#FF202226",
                    ["GgCanvasHeaderBrush"] = "#FF111214",
                    ["GgOnCanvasBrush"] = "#FFF4F3F0",
                    ["GgOnCanvasMutedBrush"] = "#FF9A968E",
                    ["GgCheckerABrush"] = "#FF0B0C0E",
                    ["GgCheckerBBrush"] = "#FF141517",
                    ["GgBrandTileBrush"] = "#FF08090A",
                    ["GgBrandTileStrokeABrush"] = "#FFFF5A36",
                    ["GgBrandTileStrokeBBrush"] = "#FFF4F3F0",
                    ["GgHeroBgBrush"] = "#FF08090A",
                    ["GgHeroInkBrush"] = "#FFF4F3F0",
                    ["GgHeroMutedBrush"] = "#FFB5B2AB"
                };

                foreach (var pair in darkSolids)
                {
                    Assert.True(app.TryGetResource(pair.Key, ThemeVariant.Dark, out var value), "missing dark " + pair.Key);
                    var brush = Assert.IsType<SolidColorBrush>(value);
                    Assert.Equal(Color.Parse(pair.Value), brush.Color);
                }

                Assert.True(app.TryGetResource("GgHeroScrimBrush", ThemeVariant.Dark, out var darkScrim));
                Assert.IsType<LinearGradientBrush>(darkScrim);

                GuiTheme.Apply("light");
                Assert.Equal(ThemeVariant.Light, app.RequestedThemeVariant);

                var lightSolids = new Dictionary<string, string>
                {
                    ["GgCanvasBrush"] = "#FFEBE6DA",
                    ["GgCanvasBorderBrush"] = "#FFD6CFC0",
                    ["GgCanvasHeaderBrush"] = "#FFE0D9C9",
                    ["GgOnCanvasBrush"] = "#FF26231E",
                    ["GgOnCanvasMutedBrush"] = "#FF6E675A",
                    ["GgCheckerABrush"] = "#FFE6E0D3",
                    ["GgCheckerBBrush"] = "#FFDBD4C4",
                    ["GgBrandTileBrush"] = "#FFC2410C",
                    ["GgBrandTileStrokeABrush"] = "#FFFFFFFF",
                    ["GgBrandTileStrokeBBrush"] = "#FFFFE9DE",
                    ["GgHeroInkBrush"] = "#FF1B1A17",
                    ["GgHeroMutedBrush"] = "#FF5A544A",
                    ["GgBgAppBrush"] = "#FFF4F2ED"
                };

                foreach (var pair in lightSolids)
                {
                    Assert.True(app.TryGetResource(pair.Key, ThemeVariant.Light, out var value), "missing light " + pair.Key);
                    var brush = Assert.IsType<SolidColorBrush>(value);
                    Assert.Equal(Color.Parse(pair.Value), brush.Color);
                }

                Assert.True(app.TryGetResource("GgHeroBgBrush", ThemeVariant.Light, out var lightHero));
                var hero = Assert.IsType<LinearGradientBrush>(lightHero);
                Assert.Equal(2, hero.GradientStops.Count);
                Assert.True(app.TryGetResource("GgHeroScrimBrush", ThemeVariant.Light, out var lightScrim));
                var scrim = Assert.IsType<LinearGradientBrush>(lightScrim);
                Assert.Equal(Color.Parse("#00F7F3EA"), scrim.GradientStops[scrim.GradientStops.Count - 1].Color);
            }
            finally
            {
                app.RequestedThemeVariant = previous;
            }
        }

        [AvaloniaFact]
        public void MainWindow_OnFreshStore_StartsInGraphiteDark()
        {
            var app = global::Avalonia.Application.Current!;
            var previous = app.RequestedThemeVariant;
            try
            {
                GuiTheme.Apply("dark");
                var localizer = CreateLocalizer();
                LocalizationResources.Apply(app, localizer);
                using var vm = new MainWindowViewModel(new FakeDialogs(), localizer, SettingsStore.InMemory(), action => action());
                var window = new MainWindow { DataContext = vm };
                window.Show();
                try
                {
                    Assert.Equal("dark", vm.Settings.SelectedTheme.Value);
                    Assert.True(vm.Settings.IsDarkThemeSelected);
                    Assert.Equal(ThemeVariant.Dark, app.RequestedThemeVariant);
                    Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
                }
                finally
                {
                    window.Close();
                }
            }
            finally
            {
                app.RequestedThemeVariant = previous;
            }
        }

        [AvaloniaFact]
        public void ErrorWindows_InLightTheme_RenderWithPaperSurfacesAndSharedIcon()
        {
            var app = global::Avalonia.Application.Current!;
            var previous = app.RequestedThemeVariant;
            var artifact = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "artifacts", "gui", "v4");
            Directory.CreateDirectory(artifact);

            try
            {
                GuiTheme.Apply("light");
                var localizer = CreateLocalizer();
                LocalizationResources.Apply(app, localizer);

                var known = new ErrorWindow(localizer, ErrorDialogContent.FromDetails(
                    localizer,
                    "UnauthorizedAccessException: 访问被拒绝：D:\\out\\frame.png",
                    "D:\\errors"));
                known.Show();
                var knownFrame = known.CaptureRenderedFrame();
                Assert.NotNull(knownFrame);
                Assert.NotNull(known.Icon);
                var knownPath = Path.Combine(artifact, "21-error-known-light.png");
#pragma warning disable CS0618
                knownFrame!.Save(knownPath);
#pragma warning restore CS0618
                known.Close();

                var unknown = new ErrorWindow(localizer, ErrorDialogContent.Unknown(
                    localizer,
                    "System.InvalidOperationException: boom",
                    "D:\\errors\\20260101-120000-gui.log",
                    "D:\\errors"));
                unknown.Show();
                var unknownFrame = unknown.CaptureRenderedFrame();
                Assert.NotNull(unknownFrame);
                Assert.NotNull(unknown.Icon);
                var unknownPath = Path.Combine(artifact, "22-error-unknown-light.png");
#pragma warning disable CS0618
                unknownFrame!.Save(unknownPath);
#pragma warning restore CS0618
                unknown.Close();

                Assert.True(AverageBrightness(knownPath) > 180d, "浅色错误窗（常见）不应是深色底");
                Assert.True(AverageBrightness(unknownPath) > 180d, "浅色错误窗（未知）不应是深色底");
            }
            finally
            {
                app.RequestedThemeVariant = previous;
            }
        }

        private static double AverageBrightness(string pngPath)
        {
            using var bitmap = SKBitmap.Decode(pngPath);
            if (bitmap == null)
                return 0d;
            var sum = 0d;
            var count = 0;
            for (var y = 0; y < bitmap.Height; y += 2)
            {
                for (var x = 0; x < bitmap.Width; x += 2)
                {
                    var pixel = bitmap.GetPixel(x, y);
                    sum += 0.299 * pixel.Red + 0.587 * pixel.Green + 0.114 * pixel.Blue;
                    count++;
                }
            }
            return count == 0 ? 0d : sum / count;
        }

        [Fact]
        public void Motion_Timing_StaysWithinTheLowEndBudget()
        {
            var original = GuiMotion.Enabled;
            try
            {
                GuiMotion.Enabled = true;
                Assert.True(GuiMotion.Enabled);
                Assert.Equal(170, PageMotion.ModuleEnterMilliseconds);
                Assert.Equal(200, PageMotion.FirstEnterMilliseconds);
                Assert.Equal(140, PageMotion.FlyoutMilliseconds);
                Assert.Equal(130, PageMotion.PreviewFadeMilliseconds);
                Assert.InRange(PageMotion.ModuleEnterMilliseconds, 1, 220);
                Assert.InRange(PageMotion.FirstEnterMilliseconds, 1, 220);
                Assert.InRange(PageMotion.FlyoutMilliseconds, 1, 220);
                Assert.InRange(PageMotion.PreviewFadeMilliseconds, 1, 220);
            }
            finally
            {
                GuiMotion.Enabled = original;
            }
        }

        [AvaloniaFact]
        public void ConvertPage_HasOnePrimaryAction_FiveVerticalFormatCards_AndSegmentedFit()
        {
            var localizer = CreateLocalizer();
            var app = global::Avalonia.Application.Current!;
            LocalizationResources.Apply(app, localizer);
            using var vm = new ConvertModeViewModel(new FakeDialogs(), localizer, SettingsStore.InMemory(), action => action());
            var view = new ConvertModeView { DataContext = vm };
            var window = new Window { Width = 1200, Height = 800, Content = view };
            window.Show();
            window.UpdateLayout();
            Assert.NotNull(window.CaptureRenderedFrame());

            try
            {
                var buttons = view.GetVisualDescendants().OfType<Button>().ToList();
                Assert.Single(buttons, button => button.Classes.Contains("primary"));
                var addMedia = buttons.Single(button => button.Name == "AddMediaButton");
                Assert.IsType<Flyout>(addMedia.Flyout);
                Assert.DoesNotContain(buttons, button => ReferenceEquals(button, addMedia) && button.Classes.Contains("primary"));

                var lists = view.GetVisualDescendants().OfType<ListBox>().ToList();
                var formatList = lists.Single(list => list.ItemCount == 5);
                var fitList = lists.Single(list => list.ItemCount == 3);
                Assert.Equal(vm.SelectedFormatIndex, formatList.SelectedIndex);
                Assert.Equal(vm.FrameFitIndex, fitList.SelectedIndex);
                Assert.InRange(formatList.SelectedIndex, 0, 4);
                Assert.True(formatList.ItemCount > fitList.ItemCount);

                // 输出格式：纵向排列的 5 张单选卡，每张高 42。
                Assert.IsType<VirtualizingStackPanel>(formatList.ItemsPanelRoot);
                var formatItems = formatList.GetRealizedContainers().OfType<ListBoxItem>().ToList();
                Assert.Equal(5, formatItems.Count);
                Assert.All(formatItems, item => Assert.InRange(item.Bounds.Height, 41.5, 42.5));
                for (var i = 1; i < formatItems.Count; i++)
                    Assert.True(formatItems[i].Bounds.Y > formatItems[i - 1].Bounds.Y, "输出格式卡必须纵向排列");

                // 尺寸策略：单行三段等分。
                Assert.IsType<UniformGrid>(fitList.ItemsPanelRoot);
                Assert.Equal(3, ((UniformGrid)fitList.ItemsPanelRoot!).Columns);
                var fitItems = fitList.GetRealizedContainers().OfType<ListBoxItem>().ToList();
                Assert.Equal(3, fitItems.Count);
                for (var i = 1; i < fitItems.Count; i++)
                    Assert.True(fitItems[i].Bounds.X > fitItems[i - 1].Bounds.X, "尺寸策略必须单行三段");
                Assert.All(fitItems, item => Assert.InRange(item.Bounds.Height, 25.5, 26.5));
            }
            finally
            {
                window.Close();
            }
        }
    }
}
