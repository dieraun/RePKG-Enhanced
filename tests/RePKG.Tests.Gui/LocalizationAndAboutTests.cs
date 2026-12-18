// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced 测试）
// 语言切换（设置页立即生效 + 记住选择）、关于页信息、更新检查（离线 stub）。

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using RePKG.Gui.ViewModels;
using RePKG.Shared;
using RePKG.Shared.Localization;
using RePKG.Shared.Settings;
using RePKG.Shared.Updates;
using RePKG.TestSupport;
using Xunit;

namespace RePKG.Tests.Gui
{
    public sealed class LocalizationAndAboutTests : IDisposable
    {
        private readonly string _root;

        public LocalizationAndAboutTests()
        {
            _root = SyntheticPkgFactory.CreateWorkDirectory("gui-l10n");
        }

        public void Dispose() => SyntheticPkgFactory.TryDeleteDirectory(_root);

        private sealed class FakeDialogs : RePKG.Gui.Services.IDialogService
        {
            public Task<IReadOnlyList<string>> PickPackagesAsync() =>
                Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());

            public Task<IReadOnlyList<string>> PickFilesAsync(string title, IReadOnlyList<string> patterns, bool allowMultiple = true) =>
                Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());

            public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);

            public void RevealInFileManager(string path)
            {
            }

            public Task OpenExternalAsync(string url) => Task.CompletedTask;

            public Task<RePKG.Gui.Services.PackageConflictChoice> ResolvePackageConflictAsync(string proposedName, string existingDirectory)
                => Task.FromResult(RePKG.Gui.Services.PackageConflictChoice.NewFolder);

            public Task<bool> ConfirmCompatibilityModeAsync() => Task.FromResult(false);
        }

        private static string CreatePackage(string directory)
        {
            var path = Path.Combine(directory, "wallpaper.pkg");
            SyntheticPkgFactory.CreateFromFiles(path, new Dictionary<string, byte[]>
            {
                ["project.json"] = "{\"title\":\"Neon Night\"}"u8.ToArray(),
                ["a/one.png"] = new byte[] { 1, 2, 3 },
            });

            return path;
        }

        [AvaloniaFact]
        public async Task SetLanguage_UpdatesTextImmediatelyAndPersists()
        {
            var settingsPath = Path.Combine(_root, "settings.json");
            var store = new SettingsStore(settingsPath);
            var localizer = new Localizer(language: AppLanguage.Chinese);

            var vm = new MainWindowViewModel(new FakeDialogs(), localizer, store, action => action());
            await vm.UnpackMode.LoadAsync(new[] { CreatePackage(_root) });

            Assert.Contains("已加载", vm.UnpackMode.StatusText);
            Assert.Equal("图片", vm.UnpackMode.FilterOptions[1].Name);

            // 设置页语言下拉切到英文：界面立刻刷新，并写回 settings.json。
            vm.Settings.SelectedLanguage = vm.Settings.LanguageOptions.Single(option => option.Value == "en");

            Assert.Equal(AppLanguage.English, localizer.Resolved);
            Assert.StartsWith("Loaded", vm.UnpackMode.StatusText);
            Assert.Equal("Images", vm.UnpackMode.FilterOptions[1].Name);
            Assert.Equal(AppLanguage.English, store.Load().Language);
        }

        [AvaloniaFact]
        public async Task SetLanguage_ToSystemFollowsDetectedSystemLanguage()
        {
            var localizer = new Localizer(language: AppLanguage.Chinese);
            var vm = new MainWindowViewModel(new FakeDialogs(), localizer, SettingsStore.InMemory(), action => action());
            await vm.UnpackMode.LoadAsync(new[] { CreatePackage(_root) });

            vm.Settings.SelectedLanguage = vm.Settings.LanguageOptions.Single(option => option.Value == "en");
            Assert.Equal(AppLanguage.English, localizer.Setting);

            vm.Settings.SelectedLanguage = vm.Settings.LanguageOptions.Single(option => option.Value == "system");

            Assert.Equal(AppLanguage.System, localizer.Setting);
            Assert.Equal(SystemLanguage.Detect(), localizer.Resolved);
        }

        [AvaloniaFact]
        public void About_ShowsVersionAuthorRepositoryAndLicense()
        {
            var localizer = new Localizer(language: AppLanguage.Chinese);
            using var about = new AboutPageViewModel(localizer);

            Assert.Equal(AppInfo.Version, about.VersionValue);
            Assert.Equal("dieraun", about.AuthorValue);
            Assert.Equal("https://github.com/dieraun/RePKG-Enhanced", about.RepositoryValue);
            Assert.Contains("MIT", about.LicenseValue);
            // BuildValue 的形状是「系统名 · 架构」：Windows 上必然含 Windows，
            // Linux/macOS 上跑测试时不该因此判红（项目本身 Windows-only）。
            Assert.False(string.IsNullOrWhiteSpace(about.BuildValue));
            Assert.Contains("·", about.BuildValue);

            if (OperatingSystem.IsWindows())
                Assert.Contains("Windows", about.BuildValue);
            Assert.False(string.IsNullOrWhiteSpace(about.InformationalValue));

            Assert.Equal("关于 RePKG-Enhanced", about.Title);
        }

        [AvaloniaFact]
        public void About_FollowsLanguageChanges()
        {
            var localizer = new Localizer(language: AppLanguage.Chinese);
            using var about = new AboutPageViewModel(localizer);

            var chineseTitle = about.Title;
            localizer.SetLanguage(AppLanguage.English);

            Assert.NotEqual(chineseTitle, about.Title);
            Assert.Equal("About RePKG-Enhanced", about.Title);
        }

        [AvaloniaFact]
        public async Task About_ListsThirdPartyLicensesAndFfmpegSource()
        {
            var opened = new List<string>();
            var localizer = new Localizer(language: AppLanguage.English);
            using var about = new AboutPageViewModel(localizer, url =>
            {
                opened.Add(url);
                return Task.CompletedTask;
            });

            Assert.Contains(about.ThirdPartyComponents, item => item.Name == "Avalonia" && item.License == "MIT");
            var ffmpeg = about.ThirdPartyComponents.Single(item => item.Name.StartsWith("FFmpeg shared", StringComparison.Ordinal));
            Assert.Equal("LGPL-3.0-or-later", ffmpeg.License);
            Assert.Equal(AppInfo.FfmpegSourceUrl, ffmpeg.Url);
            Assert.Contains("LGPL", about.ThirdPartyNote);

            await about.OpenFfmpegSourceCommand.ExecuteAsync(null);

            Assert.Contains(AppInfo.FfmpegSourceUrl, opened);
        }

        [AvaloniaFact]
        public async Task About_EmbedsEnvironmentCheckRows()
        {
            var localizer = new Localizer(language: AppLanguage.Chinese);
            using var about = new AboutPageViewModel(localizer);

            await about.Environment.RefreshCompletion;

            // 原「环境检测」标签页并入关于页：表格仍然逐组件列出。
            Assert.NotEmpty(about.Environment.Rows);
            Assert.All(about.Environment.Rows, row => Assert.False(string.IsNullOrWhiteSpace(row.Name)));
        }

        private sealed class StubHandler : HttpMessageHandler
        {
            private readonly string _json;

            public StubHandler(string json) => _json = json;

            public int Requests { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Requests++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(_json) });
            }
        }

        private sealed class FailingHandler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => throw new HttpRequestException("no network");
        }

        private SettingsViewModel CreateSettings(
            ILocalizer localizer,
            SettingsStore store,
            UpdateChecker? checker = null,
            Func<string, Task>? openExternal = null)
            => new(
                localizer,
                store,
                openExternal: openExternal,
                checkerFactory: () => checker ?? throw new InvalidOperationException("no checker"));

        [AvaloniaFact]
        public async Task CheckUpdate_ReportsNewerReleaseFromStub()
        {
            var tag = NextMajorVersion(AppInfo.Version);
            var json = $$"""
                {
                  "tag_name": "v{{tag}}",
                  "html_url": "https://github.com/dieraun/RePKG-Enhanced/releases/tag/v{{tag}}",
                  "body": "notes",
                  "published_at": "2026-11-02T10:00:00Z"
                }
                """;

            var localizer = new Localizer(language: AppLanguage.English);
            using var checker = UpdateChecker.CreateForTesting(new StubHandler(json));
            using var settings = CreateSettings(localizer, SettingsStore.InMemory(), checker);

            await settings.CheckUpdateCommand.ExecuteAsync(null);

            Assert.True(settings.HasUpdate);
            Assert.Contains(tag, settings.UpdateStatus);
            Assert.True(settings.OpenReleaseCommand.CanExecute(null));
        }

        [AvaloniaFact]
        public async Task CheckUpdate_ReportsUpToDateWhenSameVersion()
        {
            var json = $$"""{ "tag_name": "v{{AppInfo.Version}}", "html_url": "https://example.com" }""";

            var localizer = new Localizer(language: AppLanguage.English);
            using var checker = UpdateChecker.CreateForTesting(new StubHandler(json));
            using var settings = CreateSettings(localizer, SettingsStore.InMemory(), checker);

            await settings.CheckUpdateCommand.ExecuteAsync(null);

            Assert.False(settings.HasUpdate);
            Assert.Contains("latest", settings.UpdateStatus, StringComparison.OrdinalIgnoreCase);
        }

        [AvaloniaFact]
        public async Task CheckUpdate_ReportsFailureWithoutThrowing()
        {
            var localizer = new Localizer(language: AppLanguage.English);
            using var checker = UpdateChecker.CreateForTesting(new FailingHandler());
            using var settings = CreateSettings(localizer, SettingsStore.InMemory(), checker);

            await settings.CheckUpdateCommand.ExecuteAsync(null);

            Assert.False(settings.HasUpdate);
            Assert.False(string.IsNullOrWhiteSpace(settings.UpdateStatus));
        }

        [AvaloniaFact]
        public async Task AutoCheck_RunsOnceAndPersistsDoneMarker()
        {
            var store = new SettingsStore(Path.Combine(_root, "auto-check.json"));
            var json = $$"""{ "tag_name": "v{{AppInfo.Version}}", "html_url": "https://example.com" }""";
            var handler = new StubHandler(json);
            var localizer = new Localizer(language: AppLanguage.English);
            using var checker = UpdateChecker.CreateForTesting(handler);
            using var settings = CreateSettings(localizer, store, checker);

            await settings.AutoCheckOnStartupAsync();

            Assert.Equal(1, handler.Requests);
            Assert.True(store.Load().AutoCheckUpdateDone);
            Assert.Contains("latest", settings.UpdateStatus, StringComparison.OrdinalIgnoreCase);
            Assert.False(settings.IsChecking);

            await settings.AutoCheckOnStartupAsync();
            Assert.Equal(1, handler.Requests);

            var secondHandler = new StubHandler(json);
            using var secondChecker = UpdateChecker.CreateForTesting(secondHandler);
            using var secondSettings = CreateSettings(localizer, store, secondChecker);

            await secondSettings.AutoCheckOnStartupAsync();

            Assert.Equal(0, secondHandler.Requests);
        }

        [AvaloniaFact]
        public async Task AutoCheck_WhenDisabled_DoesNotConnect()
        {
            var store = new SettingsStore(Path.Combine(_root, "auto-check-disabled.json"));
            Assert.True(store.Save(new AppSettings { AutoCheckUpdate = false }));

            var handler = new StubHandler("""{ "tag_name": "v0.0.0" }""");
            var localizer = new Localizer(language: AppLanguage.English);
            using var checker = UpdateChecker.CreateForTesting(handler);
            using var settings = CreateSettings(localizer, store, checker);

            await settings.AutoCheckOnStartupAsync();

            Assert.Equal(0, handler.Requests);
            Assert.Equal(string.Empty, settings.UpdateStatus);
            Assert.False(store.Load().AutoCheckUpdateDone);
        }

        [AvaloniaFact]
        public async Task AutoCheck_Offline_ShowsFailureWithoutHanging()
        {
            var store = new SettingsStore(Path.Combine(_root, "auto-check-offline.json"));
            var localizer = new Localizer(language: AppLanguage.English);
            using var checker = UpdateChecker.CreateForTesting(new FailingHandler());
            using var settings = CreateSettings(localizer, store, checker);

            await settings.AutoCheckOnStartupAsync();

            Assert.False(settings.IsChecking);
            Assert.False(settings.HasUpdate);
            Assert.Contains("Unable to check", settings.UpdateStatus, StringComparison.OrdinalIgnoreCase);
            Assert.True(store.Load().AutoCheckUpdateDone);
        }

        [AvaloniaFact]
        public void AutoCheckCheckbox_PersistsChoice()
        {
            var store = new SettingsStore(Path.Combine(_root, "auto-check-choice.json"));
            var localizer = new Localizer(language: AppLanguage.English);
            using var settings = CreateSettings(localizer, store);

            Assert.True(settings.AutoCheckUpdate);

            settings.AutoCheckUpdate = false;

            Assert.False(store.Load().AutoCheckUpdate);
            using var reloaded = CreateSettings(localizer, store);
            Assert.False(reloaded.AutoCheckUpdate);
        }

        private static string NextMajorVersion(string version)
        {
            var major = int.Parse(version.Split('.')[0], CultureInfo.InvariantCulture) + 1;
            return major.ToString(CultureInfo.InvariantCulture) + ".0.0";
        }
    }
}
