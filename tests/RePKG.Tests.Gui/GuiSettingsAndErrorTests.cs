// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced 测试）
// 本轮（GUI-only）新增行为的回归测试：
//   · 随贴图导出材质 JSON 取消勾选要真的取消；
//   · 设置页主题写入并立即应用；
//   · settings.json 便携化 + 旧 %APPDATA% 文件一次性搬迁；
//   · 统一错误窗口的内容分类（常见 vs 未知）；
//   · 启动封面是纯图片（没有进度条）。

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Headless;
using Avalonia.VisualTree;
using RePKG.Gui.Localization;
using RePKG.Gui.Services;
using RePKG.Gui.ViewModels;
using RePKG.Gui.Views;
using RePKG.Shared;
using RePKG.Shared.Diagnostics;
using RePKG.Shared.Localization;
using RePKG.Shared.Settings;
using RePKG.TestSupport;
using Xunit;

namespace RePKG.Tests.Gui
{
    public sealed class GuiSettingsAndErrorTests
    {
        private static ILocalizer CreateLocalizer()
        {
            var catalog = LocalizationCatalog.CreateDefault();
            GuiCatalogKeys.Ensure(catalog);
            return new Localizer(catalog, AppLanguage.Chinese);
        }

        [AvaloniaFact]
        public async Task IncludeMaterialJson_UncheckingDeselectsMaterialEntries()
        {
            var root = SyntheticPkgFactory.CreateWorkDirectory("material-json-toggle");

            try
            {
                var pkg = Path.Combine(root, "wallpaper.pkg");
                SyntheticPkgFactory.CreateFromFiles(pkg, new System.Collections.Generic.Dictionary<string, byte[]>
                {
                    ["project.json"] = "{\"title\":\"Neon\"}"u8.ToArray(),
                    ["materials/p1_1_ori.json"] = "{}"u8.ToArray(),
                    ["materials/p1_1_ori.tex"] = new byte[] { 1, 2, 3 }
                });

                var localizer = CreateLocalizer();
                var dialogs = new NullDialogs();
                using var vm = new UnpackModeViewModel(dialogs, localizer, SettingsStore.InMemory(), true, action => action());

                await vm.LoadAsync(new[] { pkg });

                var package = vm.Packages[0];
                var material = package.Entries.Single(entry =>
                    entry.FullPath.StartsWith("materials/", StringComparison.Ordinal)
                    && entry.FullPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase));

                vm.IncludeMaterialJson = true;
                Assert.True(material.IsSelected);

                // 关键回归：取消勾选后，材质 JSON 必须跟着取消，而不是「开关关了、条目还选着」。
                vm.IncludeMaterialJson = false;
                Assert.False(material.IsSelected);
            }
            finally
            {
                SyntheticPkgFactory.TryDeleteDirectory(root);
            }

            await Task.CompletedTask;
        }

        [AvaloniaFact]
        public void Theme_SelectionPersistsAndApplies()
        {
            var root = SyntheticPkgFactory.CreateWorkDirectory("theme-setting");

            try
            {
                var path = Path.Combine(root, "settings.json");
                var store = new SettingsStore(path);
                var localizer = CreateLocalizer();
                string? applied = null;

                using var vm = new SettingsViewModel(localizer, store, applyTheme: mode => applied = mode);

                vm.SelectedTheme = vm.ThemeOptions.Single(option => option.Value == "light");

                Assert.Equal("light", applied);
                Assert.Equal("light", store.Load().Theme);

                // 仅保留两套主题：旧 system / 非法值统一回落石墨深廊 dark。
                store.Save(new AppSettings { Theme = "purple" });
                Assert.Equal("dark", store.Load().Theme);
            }
            finally
            {
                SyntheticPkgFactory.TryDeleteDirectory(root);
            }
        }

        [Fact]
        public void SettingsFile_LegacyAppDataFileIsCopiedOnce()
        {
            var root = SyntheticPkgFactory.CreateWorkDirectory("settings-migrate");

            try
            {
                var legacy = Path.Combine(root, "appdata", "settings.json");
                var portable = Path.Combine(root, "app", "settings.json");

                Directory.CreateDirectory(Path.GetDirectoryName(legacy)!);
                File.WriteAllText(legacy, "{\"version\": 7, \"language\": \"en\"}");

                var resolved = SettingsStore.ResolvePortable(portable, legacy);

                Assert.Equal(portable, resolved);
                Assert.True(File.Exists(portable));
                Assert.Equal(
                    AppLanguage.English,
                    new SettingsStore(portable).Load().Language);

                // 旧文件保留（用户可能还想回退），再次解析不会覆盖程序目录里的文件。
                Assert.True(File.Exists(legacy));
                File.WriteAllText(portable, "{\"version\": 7, \"language\": \"zh\"}");
                Assert.Equal(portable, SettingsStore.ResolvePortable(portable, legacy));
                Assert.Equal(AppLanguage.Chinese, new SettingsStore(portable).Load().Language);
            }
            finally
            {
                SyntheticPkgFactory.TryDeleteDirectory(root);
            }
        }

        [Fact]
        public void SettingsFile_PortablePathSitsNextToTheExecutable()
        {
            Assert.Equal(
                Path.Combine(AppContext.BaseDirectory, SettingsStore.FileName),
                SettingsStore.PortablePath);

            // 程序目录已经有 settings.json：直接用，不再从 %APPDATA% 搬。
            Assert.Equal(SettingsStore.PortablePath, SettingsStore.ResolvePortablePath());
        }

        [Fact]
        public void SettingsFile_ReadOnlyProgramDirectoryFallsBackToAppData()
        {
            var root = SyntheticPkgFactory.CreateWorkDirectory("settings-readonly");

            try
            {
                // 用同名的普通文件挡住程序目录，模拟只读安装盘：目录建不出来，更写不进去。
                var blocker = Path.Combine(root, "readonly-app");
                File.WriteAllText(blocker, "not a directory");
                var portable = Path.Combine(blocker, SettingsStore.FileName);
                var legacyDirectory = Path.Combine(root, "appdata", "RePKG-Enhanced");
                var legacy = Path.Combine(legacyDirectory, SettingsStore.FileName);
                Directory.CreateDirectory(legacyDirectory);
                File.WriteAllText(legacy, "{\"version\": 7, \"language\": \"en\", \"theme\": \"light\"}");

                var resolved = SettingsStore.ResolvePortable(portable, legacy);

                // 程序目录不可写：改用 %APPDATA% 的回落路径，不去写只读位置。
                Assert.Equal(legacy, resolved);
                Assert.False(File.Exists(portable));

                var store = new SettingsStore(resolved);
                var loaded = store.Load();
                Assert.Equal(AppLanguage.English, loaded.Language);

                // v7 的 light 属于旧皮肤时代：迁移到 v8 时一次性回到石墨深廊，并已重写文件。
                Assert.Equal("dark", loaded.Theme);
                var rewritten = File.ReadAllText(legacy);
                Assert.Contains("\"theme\": \"dark\"", rewritten);
                Assert.Contains("\"version\": " + SettingsStore.CurrentVersion, rewritten);

                // 回落位置仍能保存；迁移完成后用户显式选择 light 会被 v8 原样保留。
                loaded.Theme = "light";
                Assert.True(store.Save(loaded));
                Assert.Equal("light", new SettingsStore(legacy).Load().Theme);

                using var vm = new SettingsViewModel(CreateLocalizer(), store, applyTheme: _ => { });
                Assert.Equal(legacy, vm.ConfigPath);
            }
            finally
            {
                SyntheticPkgFactory.TryDeleteDirectory(root);
            }
        }

        [Fact]
        public void ErrorDirectory_UnwritableProgramDirectoryFallsBackToAppData()
        {
            var root = SyntheticPkgFactory.CreateWorkDirectory("errors-readonly");

            try
            {
                var blocker = Path.Combine(root, "readonly-app");
                File.WriteAllText(blocker, "not a directory");
                var primary = Path.Combine(blocker, "errors");
                var fallback = Path.Combine(root, "appdata", "RePKG-Enhanced", "errors");

                var chosen = ErrorReportWriter.EnsureDirectory(primary, fallback);

                // 程序目录不可写：返回并建出 %APPDATA% 回落目录，日志也实际写在那里。
                Assert.Equal(fallback, chosen);
                Assert.True(Directory.Exists(fallback));
                var written = ErrorReportWriter.WriteReport(blocker, fallback, "gui", "probe-log");
                Assert.StartsWith(fallback, written, StringComparison.Ordinal);
                Assert.True(File.Exists(written));

                // 程序目录可写时仍然优先用它，不额外创建回落目录。
                var writablePrimary = Path.Combine(root, "writable-app", "errors");
                var unusedFallback = Path.Combine(root, "unused-appdata", "errors");
                Assert.Equal(writablePrimary, ErrorReportWriter.EnsureDirectory(writablePrimary, unusedFallback));
                Assert.True(Directory.Exists(writablePrimary));
                Assert.False(Directory.Exists(unusedFallback));
            }
            finally
            {
                SyntheticPkgFactory.TryDeleteDirectory(root);
            }
        }

        [Fact]
        public void ErrorContent_KnownReasonGetsPlainLanguageAdvice()
        {
            var localizer = CreateLocalizer();

            var content = ErrorDialogContent.FromDetails(
                localizer,
                "UnauthorizedAccessException: 访问被拒绝：D:\\out\\frame.png",
                "D:\\errors");

            Assert.False(content.IsUnknown);
            Assert.Equal(localizer.Get("gui.why.permission"), content.Headline);
            Assert.Contains("UnauthorizedAccess", content.Details);
        }

        [Fact]
        public void ErrorContent_UnknownReasonPointsToErrorFolder()
        {
            var localizer = CreateLocalizer();

            var content = ErrorDialogContent.Unknown(
                localizer,
                "System.InvalidOperationException: boom",
                @"D:\RePKG\errors\20260101-120000-gui.log",
                @"D:\RePKG\errors");

            Assert.True(content.IsUnknown);
            Assert.Equal(localizer.Get("error.window.unknown.title"), content.Title);
            Assert.Equal(@"D:\RePKG\errors", content.ErrorDirectory);
            Assert.Contains("boom", content.Details);
        }

        [AvaloniaFact]
        public void ErrorWindow_RendersBothForms()
        {
            var localizer = CreateLocalizer();
            var artifact = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "artifacts", "gui");

            var known = new ErrorWindow(localizer, ErrorDialogContent.FromDetails(
                localizer,
                "UnauthorizedAccessException: 访问被拒绝：D:\\out\\frame.png",
                "D:\\errors"));

            known.Show();

            var frame = known.CaptureRenderedFrame();
            Assert.NotNull(frame);

            Directory.CreateDirectory(artifact);
#pragma warning disable CS0618
            frame!.Save(Path.Combine(artifact, "error-window-known.png"));
#pragma warning restore CS0618

            known.Close();

            var unknown = new ErrorWindow(localizer, ErrorDialogContent.Unknown(
                localizer,
                "System.InvalidOperationException: boom",
                "D:\\errors\\20260101-120000-gui.log",
                "D:\\errors"));

            unknown.Show();

            var second = unknown.CaptureRenderedFrame();
            Assert.NotNull(second);

#pragma warning disable CS0618
            second!.Save(Path.Combine(artifact, "error-window-unknown.png"));
#pragma warning restore CS0618

            unknown.Close();
        }

        [AvaloniaFact]
        public void Splash_RendersAsPlainImage()
        {
            var window = new SplashWindow(CreateLocalizer());
            // 不再由测试强行改 Opacity：启动封面的默认状态就必须是可显示的。
            Assert.Equal(1d, window.Opacity);
            window.Show();
            Assert.Equal(1d, window.Opacity);

            var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);

            var artifact = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "artifacts", "gui");
            Directory.CreateDirectory(artifact);

#pragma warning disable CS0618
            frame!.Save(Path.Combine(artifact, "splash.png"));
#pragma warning restore CS0618

            window.Close();
        }

        [AvaloniaFact]
        public async Task Splash_FadesInnerContentBothWaysWhileNativeWindowStaysOpaque()
        {
            var window = new SplashWindow(CreateLocalizer());
            Assert.Equal(1d, window.Opacity);
            Assert.Equal(1d, window.ContentOpacity);

            window.Show();

            // 原生整窗全程不透明；淡入只从内部内容层 0 开始，完成后回到 1。
            var intro = window.PlayIntroAsync();
            Assert.Equal(1d, window.Opacity);
            Assert.Equal(0d, window.ContentOpacity);
            await intro;
            Assert.Equal(1d, window.Opacity);
            Assert.Equal(1d, window.ContentOpacity);

            // 淡出同样只动内容层，完成后内容沉入纯黑底而窗口本身仍不透明。
            var outro = window.PlayOutroAsync();
            Assert.Equal(1d, window.Opacity);
            Assert.Equal(1d, window.ContentOpacity);
            await outro;
            Assert.Equal(1d, window.Opacity);
            Assert.Equal(0d, window.ContentOpacity);

            // 两段淡变必须有可感知的持续时间，且完整显示的保持时间足够看清画面。
            Assert.InRange(SplashWindow.IntroDuration.TotalMilliseconds, 220, 360);
            Assert.InRange(SplashWindow.OutroDuration.TotalMilliseconds, 200, 320);
            Assert.InRange(SplashWindow.MinimumOpaqueHold.TotalMilliseconds, 450, 650);

            window.Close();
        }

        [AvaloniaFact]
        public void LanguageSwitch_KeepsDropdownSelectionAndOnlyTwoThemes()
        {
            var root = SyntheticPkgFactory.CreateWorkDirectory("language-dropdown");
            try
            {
                var localizer = CreateLocalizer();
                var store = new SettingsStore(Path.Combine(root, "settings.json"));
                using var vm = new SettingsViewModel(localizer, store, applyTheme: _ => { });

                var language = vm.SelectedLanguage;
                var theme = vm.SelectedTheme;
                Assert.NotNull(language);
                Assert.NotNull(theme);
                Assert.False(string.IsNullOrWhiteSpace(language!.Name));
                Assert.Equal(2, vm.ThemeOptions.Count);
                Assert.Equal(new[] { "dark", "light" }, vm.ThemeOptions.Select(o => o.Value).ToArray());
                Assert.Equal(new[] { "石墨深廊", "纸素画廊" }, vm.ThemeOptions.Select(o => o.Name).ToArray());
                Assert.Equal("dark", theme!.Value);

                // 切到英文：选中对象不重建、不置空，名称原位刷新，下拉选中项仍有效。
                localizer.SetLanguage(AppLanguage.English);
                Assert.Same(language, vm.SelectedLanguage);
                Assert.Same(theme, vm.SelectedTheme);
                Assert.Equal("Follow system", vm.SelectedLanguage!.Name);
                Assert.Contains(vm.SelectedLanguage, vm.LanguageOptions);
                Assert.Equal(new[] { "Graphite Gallery", "Paper Gallery" }, vm.ThemeOptions.Select(o => o.Name).ToArray());
                Assert.Equal("Graphite Gallery", vm.SelectedTheme!.Name);
            }
            finally
            {
                SyntheticPkgFactory.TryDeleteDirectory(root);
            }
        }


        [AvaloniaFact]
        public void Splash_IsPlainImageWithoutProgressBar()
        {
            var splash = new SplashWindow(CreateLocalizer());

            // 进度条已删除：整棵树里没有任何 ProgressBar。
            Assert.Empty(splash.GetVisualDescendants().OfType<ProgressBar>());

            splash.Close();
        }
    }

    internal sealed class NullDialogs : RePKG.Gui.Services.IDialogService
    {
        public Task<System.Collections.Generic.IReadOnlyList<string>> PickPackagesAsync()
            => Task.FromResult<System.Collections.Generic.IReadOnlyList<string>>(Array.Empty<string>());

        public Task<System.Collections.Generic.IReadOnlyList<string>> PickFilesAsync(string title, System.Collections.Generic.IReadOnlyList<string> patterns, bool allowMultiple = true)
            => Task.FromResult<System.Collections.Generic.IReadOnlyList<string>>(Array.Empty<string>());

        public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);

        public void RevealInFileManager(string path)
        {
        }

        public Task OpenExternalAsync(string url) => Task.CompletedTask;

        public Task<RePKG.Gui.Services.PackageConflictChoice> ResolvePackageConflictAsync(string proposedName, string existingDirectory)
            => Task.FromResult(RePKG.Gui.Services.PackageConflictChoice.NewFolder);

        public Task<bool> ConfirmCompatibilityModeAsync() => Task.FromResult(false);
    }
}
