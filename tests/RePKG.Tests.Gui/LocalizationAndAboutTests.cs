// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced 测试）
// 2.0.0 新增：语言切换（立即生效 + 记住选择）、关于窗口信息、更新检查（离线 stub）。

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

            public Task ShowAboutAsync() => Task.CompletedTask;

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

            vm.SetLanguageCommand.Execute("en");

            Assert.Equal(AppLanguage.English, localizer.Resolved);
            Assert.StartsWith("Loaded", vm.UnpackMode.StatusText);
            Assert.Equal("Images", vm.UnpackMode.FilterOptions[1].Name);
            Assert.Equal("en", vm.LanguageSettingValue);

            // 选择被写进 settings.json，下次启动还能读到
            Assert.Equal(AppLanguage.English, store.Load().Language);
        }

        [AvaloniaFact]
        public async Task SetLanguage_ToSystemFollowsDetectedSystemLanguage()
        {
            var localizer = new Localizer(language: AppLanguage.English);
            var vm = new MainWindowViewModel(new FakeDialogs(), localizer, SettingsStore.InMemory(), action => action());
            await vm.UnpackMode.LoadAsync(new[] { CreatePackage(_root) });

            vm.SetLanguageCommand.Execute("system");

            Assert.Equal(AppLanguage.System, localizer.Setting);
            Assert.Equal(SystemLanguage.Detect(), localizer.Resolved);
            Assert.Equal("system", vm.LanguageSettingValue);
        }

        [AvaloniaFact]
        public void About_ShowsVersionAuthorRepositoryAndLicense()
        {
            var localizer = new Localizer(language: AppLanguage.Chinese);
            using var about = new AboutWindowViewModel(localizer);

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
            using var about = new AboutWindowViewModel(localizer);

            var chineseTitle = about.Title;
            localizer.SetLanguage(AppLanguage.English);

            Assert.NotEqual(chineseTitle, about.Title);
            Assert.Equal("About RePKG-Enhanced", about.Title);
            Assert.Equal("Check for updates", about.CheckUpdateText);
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
            using var about = new AboutWindowViewModel(localizer, checker: checker);

            await about.CheckUpdateCommand.ExecuteAsync(null);

            Assert.True(about.HasUpdate);
            Assert.Contains(tag, about.UpdateStatus);
            Assert.True(about.OpenReleaseCommand.CanExecute(null));
        }

        [AvaloniaFact]
        public async Task CheckUpdate_ReportsUpToDateWhenSameVersion()
        {
            var json = $$"""{ "tag_name": "v{{AppInfo.Version}}", "html_url": "https://example.com" }""";

            var localizer = new Localizer(language: AppLanguage.English);
            using var checker = UpdateChecker.CreateForTesting(new StubHandler(json));
            using var about = new AboutWindowViewModel(localizer, checker: checker);

            await about.CheckUpdateCommand.ExecuteAsync(null);

            Assert.False(about.HasUpdate);
            Assert.Contains("latest", about.UpdateStatus, StringComparison.OrdinalIgnoreCase);
        }

        [AvaloniaFact]
        public async Task About_ListsThirdPartyLicensesAndFfmpegSource()
        {
            var opened = new List<string>();
            var localizer = new Localizer(language: AppLanguage.English);
            using var about = new AboutWindowViewModel(localizer, url =>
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
        public async Task AutoCheck_RunsOnceAndPersistsDoneMarker()
        {
            var store = new SettingsStore(Path.Combine(_root, "auto-check.json"));
            var json = $$"""{ "tag_name": "v{{AppInfo.Version}}", "html_url": "https://example.com" }""";
            var handler = new StubHandler(json);
            var localizer = new Localizer(language: AppLanguage.English);
            using var checker = UpdateChecker.CreateForTesting(handler);
            using var about = new AboutWindowViewModel(localizer, checker: checker, settings: store);

            await about.AutoCheckOnStartupAsync();

            Assert.Equal(1, handler.Requests);
            Assert.True(store.Load().AutoCheckUpdateDone);
            Assert.Contains("latest", about.UpdateStatus, StringComparison.OrdinalIgnoreCase);
            Assert.False(about.IsChecking);

            await about.AutoCheckOnStartupAsync();
            Assert.Equal(1, handler.Requests);

            var secondHandler = new StubHandler(json);
            using var secondChecker = UpdateChecker.CreateForTesting(secondHandler);
            using var secondAbout = new AboutWindowViewModel(localizer, checker: secondChecker, settings: store);

            await secondAbout.AutoCheckOnStartupAsync();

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
            using var about = new AboutWindowViewModel(localizer, checker: checker, settings: store);

            await about.AutoCheckOnStartupAsync();

            Assert.Equal(0, handler.Requests);
            Assert.Equal(string.Empty, about.UpdateStatus);
            Assert.False(store.Load().AutoCheckUpdateDone);
        }

        [AvaloniaFact]
        public async Task AutoCheck_Offline_ShowsFailureWithoutHanging()
        {
            var store = new SettingsStore(Path.Combine(_root, "auto-check-offline.json"));
            var localizer = new Localizer(language: AppLanguage.English);
            using var checker = UpdateChecker.CreateForTesting(new FailingHandler());
            using var about = new AboutWindowViewModel(localizer, checker: checker, settings: store);

            await about.AutoCheckOnStartupAsync();

            Assert.False(about.IsChecking);
            Assert.False(about.HasUpdate);
            Assert.Contains("Unable to check", about.UpdateStatus, StringComparison.OrdinalIgnoreCase);
            Assert.True(store.Load().AutoCheckUpdateDone);
        }

        [AvaloniaFact]
        public void AutoCheckCheckbox_PersistsChoice()
        {
            var store = new SettingsStore(Path.Combine(_root, "auto-check-choice.json"));
            var localizer = new Localizer(language: AppLanguage.English);
            using var about = new AboutWindowViewModel(localizer, settings: store);

            Assert.True(about.AutoCheckUpdate);

            about.AutoCheckUpdate = false;

            Assert.False(store.Load().AutoCheckUpdate);
            using var reloaded = new AboutWindowViewModel(localizer, settings: store);
            Assert.False(reloaded.AutoCheckUpdate);
        }

        private static string NextMajorVersion(string version)
        {
            var major = int.Parse(version.Split('.')[0], CultureInfo.InvariantCulture) + 1;
            return major.ToString(CultureInfo.InvariantCulture) + ".0.0";
        }

        [AvaloniaFact]
        public async Task CheckUpdate_ReportsFailureWithoutThrowing()
        {
            var localizer = new Localizer(language: AppLanguage.English);
            using var checker = UpdateChecker.CreateForTesting(new FailingHandler());
            using var about = new AboutWindowViewModel(localizer, checker: checker);

            await about.CheckUpdateCommand.ExecuteAsync(null);

            Assert.False(about.HasUpdate);
            Assert.False(string.IsNullOrWhiteSpace(about.UpdateStatus));
        }

        private sealed class FailingHandler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => throw new HttpRequestException("no network");
        }
    }
}
