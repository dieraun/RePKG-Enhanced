using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using RePKG.Application.Texture.Decoding;
using RePKG.Gui.Localization;
using RePKG.Gui.Services;
using RePKG.Gui.ViewModels;
using RePKG.Gui.Views;
using RePKG.Shared;
using RePKG.Shared.Catalog;
using RePKG.Shared.Export;
using RePKG.Shared.Localization;
using RePKG.Shared.Paths;
using RePKG.Shared.Settings;
using RePKG.Shared.Updates;
using RePKG.TestSupport;
using SkiaSharp;
using Xunit;

namespace RePKG.Tests.Gui
{
    /// <summary>v5.0.0 审查修复的 GUI 回归：B4/B5/B6/B8/B13/B14/B16、O1/O3/O4/O5/O7。</summary>
    public sealed class ReviewV5GuiTests : IDisposable
    {
        private readonly string _root;

        public ReviewV5GuiTests()
        {
            _root = SyntheticPkgFactory.CreateWorkDirectory("v5-review-gui");
        }

        public void Dispose() => SyntheticPkgFactory.TryDeleteDirectory(_root);

        private sealed class FakeDialogs : IDialogService
        {
            public IReadOnlyList<string> Packages { get; set; } = Array.Empty<string>();
            public IReadOnlyList<string> Files { get; set; } = Array.Empty<string>();
            public string? Folder { get; set; }
            public List<string> Revealed { get; } = new();
            public List<(string ProposedName, string ExistingDirectory)> ConflictRequests { get; } = new();
            public PackageConflictChoice ConflictChoice { get; set; } = PackageConflictChoice.NewFolder;
            public bool CompatibilityConfirmation { get; set; }
            public Func<Task<bool>>? CompatibilityHandler { get; set; }
            public int CompatibilityConfirmCalls { get; private set; }

            public Task<IReadOnlyList<string>> PickPackagesAsync() => Task.FromResult(Packages);
            public Task<IReadOnlyList<string>> PickFilesAsync(string title, IReadOnlyList<string> patterns, bool allowMultiple = true) => Task.FromResult(Files);
            public Task<string?> PickFolderAsync(string title) => Task.FromResult(Folder);
            public void RevealInFileManager(string path) => Revealed.Add(path);
            public Task OpenExternalAsync(string url) => Task.CompletedTask;

            public Task<PackageConflictChoice> ResolvePackageConflictAsync(string proposedName, string existingDirectory)
            {
                ConflictRequests.Add((proposedName, existingDirectory));
                return Task.FromResult(ConflictChoice);
            }

            public Task<bool> ConfirmCompatibilityModeAsync()
            {
                CompatibilityConfirmCalls++;
                return CompatibilityHandler != null ? CompatibilityHandler() : Task.FromResult(CompatibilityConfirmation);
            }
        }

        private static Localizer CreateLocalizer(AppLanguage language = AppLanguage.Chinese)
        {
            var localizer = new Localizer(language: language);
            GuiCatalogKeys.Ensure(localizer.Catalog);
            return localizer;
        }

        private string CreatePackage(string name, params (string Path, byte[] Bytes)[] entries)
        {
            var path = Path.Combine(_root, name);
            SyntheticPkgFactory.CreateFromFiles(path, entries.ToDictionary(e => e.Path, e => e.Bytes));
            return path;
        }

        private static async Task WaitForPreviewAsync(PreviewModeViewModel vm)
        {
            for (var i = 0; i < 250; i++)
            {
                if (vm.PreviewImage != null || vm.PreviewText != null || vm.PreviewNote != null)
                    return;

                await Task.Delay(20);
            }

            Assert.Fail("预览在 5 秒内没有完成");
        }

        private static async Task WaitUntilAsync(Func<bool> condition, string message)
        {
            for (var i = 0; i < 150; i++)
            {
                if (condition())
                    return;

                await Task.Delay(20);
            }

            Assert.Fail(message);
        }

        private static UnpackModeViewModel CreateUnpack(FakeDialogs dialogs, SettingsStore? store = null, Localizer? localizer = null, Action<Action>? post = null)
            => new UnpackModeViewModel(
                dialogs,
                localizer ?? CreateLocalizer(),
                store ?? SettingsStore.InMemory(),
                isNewUser: false,
                post ?? (action => action()));

        // ---------- B4：条目/包级/批量勾选都要刷新摘要胶囊与导出按钮 ----------

        [AvaloniaFact]
        public async Task Unpack_DefaultNone_EntrySelectionUpdatesSummaryAndExportCommand()
        {
            var store = new SettingsStore(Path.Combine(_root, "none-settings.json"));
            Assert.True(store.Save(new AppSettings { DefaultSelection = DefaultSelectionMode.None }));
            var pkg = CreatePackage("select.pkg", ("a.bin", new byte[] { 1 }), ("b.bin", new byte[] { 2 }));

            using var vm = CreateUnpack(new FakeDialogs(), store);
            await vm.LoadAsync(new[] { pkg });

            var package = Assert.Single(vm.Packages);
            Assert.Equal(DefaultSelectionMode.None, vm.SelectedDefaultSelection.Mode);
            Assert.Equal(0, package.SelectedCount);
            Assert.Equal("已选 0 / 2 项", vm.SelectedSummaryText);
            Assert.False(vm.ExportCommand.CanExecute(null));

            package.Entries.Single(e => e.FullPath == "a.bin").IsSelected = true;

            Assert.Equal(1, package.SelectedCount);
            Assert.Equal("已选 1 / 2 项", vm.SelectedSummaryText);
            Assert.True(vm.ExportCommand.CanExecute(null));

            package.Entries.Single(e => e.FullPath == "b.bin").IsSelected = true;
            Assert.Equal("已选 2 / 2 项", vm.SelectedSummaryText);

            // 包级三态复选框
            package.IsSelected = false;
            Assert.Equal("已选 0 / 2 项", vm.SelectedSummaryText);
            Assert.False(vm.ExportCommand.CanExecute(null));

            package.IsSelected = true;
            Assert.Equal("已选 2 / 2 项", vm.SelectedSummaryText);
            Assert.True(vm.ExportCommand.CanExecute(null));

            // 可见条目全选 / 全不选 / 反选批量路径
            vm.SelectNoneCommand.Execute(null);
            Assert.Equal("已选 0 / 2 项", vm.SelectedSummaryText);
            Assert.False(vm.ExportCommand.CanExecute(null));

            vm.SelectAllCommand.Execute(null);
            Assert.Equal("已选 2 / 2 项", vm.SelectedSummaryText);
            Assert.True(vm.ExportCommand.CanExecute(null));

            vm.InvertSelectionCommand.Execute(null);
            Assert.Equal("已选 0 / 2 项", vm.SelectedSummaryText);
            Assert.False(vm.ExportCommand.CanExecute(null));

            // 摘要也必须随语言切换（不再是硬编码中文/英文三元式）。
            vm.SelectAllCommand.Execute(null);
            var english = CreateLocalizer(AppLanguage.English);
            using var englishVm = CreateUnpack(new FakeDialogs(), SettingsStore.InMemory(), english);
            await englishVm.LoadAsync(new[] { pkg });
            englishVm.Packages[0].Entries[0].IsSelected = false;
            englishVm.Packages[0].Entries[1].IsSelected = false;
            Assert.Equal("0 / 2 selected", englishVm.SelectedSummaryText);
            englishVm.Packages[0].Entries[0].IsSelected = true;
            Assert.Equal("1 / 2 selected", englishVm.SelectedSummaryText);
            englishVm.RefreshLanguage();
            Assert.Equal("1 / 2 selected", englishVm.SelectedSummaryText);
            Assert.Contains("concurrency", englishVm.OptionsSummaryText);
        }

        // ---------- B5 / B12：不可信标题的冲突路径必须净化且覆盖不能逃逸 ----------

        [AvaloniaFact]
        public async Task Unpack_DotDotTitle_UsesSanitizedConflictPath_AndOverwriteStaysInsideOutput()
        {
            const string title = "..\\..\\escape";
            var pkg = CreatePackage("evil-title.pkg",
                ("project.json", Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new Dictionary<string, string> { ["title"] = title }))),
                ("a.bin", new byte[] { 1, 2, 3 }));

            var output = Path.Combine(_root, "malicious", "out");
            Directory.CreateDirectory(output);
            var outside = Path.GetFullPath(Path.Combine(output, "..", "..", "escape"));
            Directory.CreateDirectory(outside);
            File.WriteAllText(Path.Combine(outside, "sentinel.txt"), "untouched");

            var resolvedBase = PackageOutputPlanner.ResolvePackageBaseDirectory(pkg, output, title);
            var outputFull = Path.GetFullPath(output);
            Assert.NotEqual(Path.GetFullPath(outside), resolvedBase);
            Assert.StartsWith(outputFull + Path.DirectorySeparatorChar, resolvedBase, StringComparison.OrdinalIgnoreCase);

            Directory.CreateDirectory(resolvedBase);
            File.WriteAllText(Path.Combine(resolvedBase, "sentinel.txt"), "old-content");

            var dialogs = new FakeDialogs { ConflictChoice = PackageConflictChoice.Overwrite };
            using var vm = CreateUnpack(dialogs);
            await vm.LoadAsync(new[] { pkg });
            vm.OutputDirectory = output;
            vm.ConvertTex = false;
            vm.WriteManifest = false;

            await vm.ExportCommand.ExecuteAsync(null);

            var request = Assert.Single(dialogs.ConflictRequests);
            Assert.Equal(Path.GetFileName(resolvedBase), request.ProposedName);
            Assert.Equal(resolvedBase, request.ExistingDirectory);
            Assert.True(File.Exists(Path.Combine(resolvedBase, "a.bin")), "覆盖应写入净化后的输出目录内");
            Assert.Equal("untouched", File.ReadAllText(Path.Combine(outside, "sentinel.txt")));
            Assert.False(File.Exists(Path.Combine(outside, "a.bin")));
            Assert.False(File.Exists(Path.Combine(_root, "escape", "a.bin")));
        }

        [AvaloniaFact]
        public async Task Unpack_ReservedDeviceTitle_ExportsIntoPrefixedDirectoryWithoutThrowing()
        {
            var pkg = CreatePackage("device-title.pkg",
                ("project.json", "{\"title\":\"CON\"}"u8.ToArray()),
                ("a.bin", new byte[] { 7, 8 }));

            var output = Path.Combine(_root, "reserved-out");
            var dialogs = new FakeDialogs();
            using var vm = CreateUnpack(dialogs);
            await vm.LoadAsync(new[] { pkg });
            vm.OutputDirectory = output;
            vm.ConvertTex = false;
            vm.WriteManifest = false;

            await vm.ExportCommand.ExecuteAsync(null);

            Assert.Empty(dialogs.ConflictRequests);
            Assert.True(File.Exists(Path.Combine(output, "_CON", "a.bin")));
            Assert.Contains("完成", vm.StatusText);
        }

        // ---------- B6 / O7：切语言保留选中与缓存，Details 用新语言重算 ----------

        [AvaloniaFact]
        public async Task Preview_LanguageSwitch_KeepsSelectedEntryAndReusesLanguageNeutralCache()
        {
            var tex = SyntheticTexFactory.CreateRaw(1, 1, new byte[] { 10, 20, 30, 255 });
            var pkg = CreatePackage("language-preview.pkg",
                ("materials/a.tex", tex),
                ("note.txt", "hello"u8.ToArray()));
            var localizer = CreateLocalizer(AppLanguage.Chinese);
            using var vm = new PreviewModeViewModel(new FakeDialogs(), localizer, action => action());
            await vm.LoadAsync(new[] { pkg });

            var materials = vm.TreeNodes.Single().Children.Single(node => node.Name == "materials");
            vm.SelectedNode = materials;
            var image = vm.VisibleEntries.Single(e => e.FullPath == "materials/a.tex");
            vm.SelectedEntry = image;
            await WaitForPreviewAsync(vm);

            Assert.NotNull(vm.PreviewImage);
            var firstBytes = vm.PreviewImageBytes;
            Assert.NotNull(firstBytes);
            Assert.Equal(1, vm.PreviewCacheMisses);
            Assert.Equal(0, vm.PreviewCacheHits);
            Assert.Equal(1, vm.PreviewCacheEntries);
            Assert.NotNull(vm.PreviewDetails);
            Assert.Contains("贴图", vm.PreviewDetails);

            localizer.SetLanguage(AppLanguage.English);
            vm.RefreshLanguage();

            Assert.Equal(AppLanguage.English, localizer.Resolved);
            Assert.Same(image, vm.SelectedEntry);
            Assert.Equal("materials", vm.SelectedNode?.FullPath);
            Assert.Same(firstBytes, vm.PreviewImageBytes);
            Assert.NotNull(vm.PreviewImage);
            Assert.Equal(1, vm.PreviewCacheHits);
            Assert.Equal(1, vm.PreviewCacheMisses);
            Assert.Equal(1, vm.PreviewCacheEntries);
            Assert.NotNull(vm.PreviewDetails);
            Assert.Contains("Texture", vm.PreviewDetails);
            Assert.DoesNotContain("贴图", vm.PreviewDetails);
        }

        [Fact]
        public void PreviewCache_RejectedOversizedValue_KeepsExistingEntry()
        {
            var cache = new PreviewCache(budgetBytes: 100);
            var key = new PreviewCacheKey(
                new object(), new object(), "a.png", false, 123, 456, 1024,
                PreviewQualityMode.High, 0, 0);
            var original = new PreviewData(imageBytes: new byte[60]);

            Assert.True(cache.Add(key, original));
            Assert.Equal(1, cache.Count);
            Assert.Equal(60, cache.Bytes);

            var oversized = new PreviewData(imageBytes: new byte[101]);
            Assert.False(cache.Add(key, oversized));
            Assert.Equal(1, cache.Count);
            Assert.Equal(60, cache.Bytes);
            Assert.True(cache.TryGet(key, out var kept));
            Assert.Same(original, kept);

            var replacement = new PreviewData(imageBytes: new byte[80]);
            Assert.True(cache.Add(key, replacement));
            Assert.Equal(1, cache.Count);
            Assert.Equal(80, cache.Bytes);
            Assert.True(cache.TryGet(key, out var updated));
            Assert.Same(replacement, updated);

            Assert.False(cache.Add(key, new PreviewData()));
            Assert.Equal(1, cache.Count);
            Assert.Equal(80, cache.Bytes);
        }

        // ---------- B8：Views/*.axaml 无直接中文；主题名与摘要随语言本地化 ----------

        private static string FindRepositoryRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);

            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "RePKG-Enhanced.slnx")))
                    return directory.FullName;

                directory = directory.Parent;
            }

            throw new DirectoryNotFoundException("找不到仓库根目录（RePKG-Enhanced.slnx）");
        }

        [Fact]
        public void ViewsXaml_HasNoDirectCjkTextInDisplayAttributes()
        {
            var views = Path.Combine(FindRepositoryRoot(), "src", "RePKG.Gui", "Views");
            var files = Directory.GetFiles(views, "*.axaml");
            Assert.NotEmpty(files);

            var checkedAttributes = new HashSet<string>(StringComparer.Ordinal)
            {
                "Text", "Content", "PlaceholderText", "Watermark", "ToolTip.Tip"
            };
            var offenders = new List<string>();

            foreach (var file in files)
            {
                var document = XDocument.Parse(File.ReadAllText(file));

                foreach (var element in document.Descendants())
                {
                    foreach (var attribute in element.Attributes())
                    {
                        if (!checkedAttributes.Contains(attribute.Name.LocalName))
                            continue;

                        if (Regex.IsMatch(attribute.Value, "[\u3400-\u9fff]"))
                            offenders.Add(Path.GetFileName(file) + ": <" + element.Name.LocalName + " " + attribute.Name.LocalName + "=\"" + attribute.Value + "\">");
                    }
                }
            }

            Assert.True(offenders.Count == 0, "发现硬编码中文界面文案：\n" + string.Join("\n", offenders));
        }

        [AvaloniaFact]
        public async Task Shell_ThemeAndSummaryFollowLanguage_AndOnlyRelevantNotificationsFire()
        {
            var app = global::Avalonia.Application.Current!;
            var previous = app.RequestedThemeVariant;

            try
            {
                GuiTheme.Apply("dark");
                var localizer = CreateLocalizer(AppLanguage.Chinese);
                using var shell = new MainWindowViewModel(new FakeDialogs(), localizer, SettingsStore.InMemory(), action => action());
                var version = shell.VersionText;

                var zhTheme = shell.ThemeDisplayName;
                Assert.Contains(zhTheme, new[] { "石墨深廊", "纸素画廊" });
                Assert.Equal("0 个包 · 0 项 · " + version + " · " + zhTheme, shell.SummaryText);

                localizer.SetLanguage(AppLanguage.English);

                var enTheme = shell.ThemeDisplayName;
                Assert.Contains(enTheme, new[] { "Graphite Gallery", "Paper Gallery" });
                Assert.Equal("0 package(s) · 0 item(s) · " + version + " · " + enTheme, shell.SummaryText);
                Assert.False(Regex.IsMatch(shell.SummaryText, "[\u3400-\u9fff]"), "英文摘要不应混入中文：" + shell.SummaryText);

                var pkg = CreatePackage("summary.pkg", ("a.bin", new byte[] { 1 }), ("b.bin", new byte[] { 2 }));
                await shell.PreviewMode.LoadAsync(new[] { pkg });

                var previewPackage = Assert.Single(shell.PreviewMode.Packages);
                Assert.Contains("1 package(s) · 2 item(s)", shell.SummaryText);

                previewPackage.Entries[0].IsSelected = false;
                Assert.Equal(1, previewPackage.SelectedCount);
                Assert.Contains("1 package(s) · 1 item(s)", shell.SummaryText);

                // O4：预览内容/详情刷新不能连带触发摘要与状态栏重算；真正的忙碌状态变化仍要冒泡。
                shell.SelectedTabIndex = 0;
                var observed = new List<string?>();
                shell.PropertyChanged += (_, args) => observed.Add(args.PropertyName);

                shell.PreviewMode.PreviewDetails = "noise";
                Assert.DoesNotContain(nameof(MainWindowViewModel.SummaryText), observed);
                Assert.DoesNotContain(nameof(MainWindowViewModel.ActiveStatusText), observed);
                Assert.DoesNotContain(nameof(MainWindowViewModel.StatusKind), observed);

                observed.Clear();
                shell.PreviewMode.IsPreviewLoading = true;
                Assert.Contains(nameof(MainWindowViewModel.StatusKind), observed);
                Assert.Contains(nameof(MainWindowViewModel.StatusIsBusy), observed);
                Assert.DoesNotContain(nameof(MainWindowViewModel.SummaryText), observed);
                shell.PreviewMode.IsPreviewLoading = false;
            }
            finally
            {
                app.RequestedThemeVariant = previous;
            }
        }

        // ---------- B14：设置页释放 UpdateChecker 及其 HttpClient/handler ----------

        private sealed class TrackingHandler : HttpMessageHandler
        {
            public int Requests;
            public int DisposeCount;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Interlocked.Increment(ref Requests);
                var response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "{\"tag_name\":\"v5.0.0\",\"html_url\":\"https://example.invalid/releases/v5.0.0\",\"body\":\"notes\",\"published_at\":\"2026-12-19T00:00:00Z\"}",
                        Encoding.UTF8, "application/json")
                };
                return Task.FromResult(response);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                    Interlocked.Increment(ref DisposeCount);
                base.Dispose(disposing);
            }
        }

        [Fact]
        public async Task SettingsDispose_ReleasesUpdateCheckerAndOwnedHttpHandler()
        {
            var handler = new TrackingHandler();
            var vm = new SettingsViewModel(
                CreateLocalizer(AppLanguage.English),
                SettingsStore.InMemory(),
                checkerFactory: () => UpdateChecker.CreateForTesting(handler, "https://example.invalid/latest"));

            await vm.CheckUpdateCommand.ExecuteAsync(null);

            Assert.Equal(1, Volatile.Read(ref handler.Requests));
            Assert.Equal(0, Volatile.Read(ref handler.DisposeCount));

            vm.Dispose();
            Assert.Equal(1, Volatile.Read(ref handler.DisposeCount));

            // 幂等：再次释放不应访问已为空的 _checker。
            vm.Dispose();
            Assert.Equal(1, Volatile.Read(ref handler.DisposeCount));
        }

        // ---------- B16：兼容模式确认单飞、可回滚、异常不外泄 ----------

        [Fact]
        public async Task Convert_CompatibilityConfirmation_IsSingleFlight_AndPersistsOnlyAfterApproval()
        {
            var store = new SettingsStore(Path.Combine(_root, "compat-settings.json"));
            var dialogs = new FakeDialogs();
            var approval = new TaskCompletionSource<bool>();
            dialogs.CompatibilityHandler = () => approval.Task;
            var queued = new Queue<Action>();
            using var vm = new ConvertModeViewModel(dialogs, CreateLocalizer(), store, action => queued.Enqueue(action));

            vm.CompatibilityMode = true;
            Assert.Single(queued);
            Assert.Equal(0, dialogs.CompatibilityConfirmCalls);

            queued.Dequeue()();
            Assert.Equal(1, dialogs.CompatibilityConfirmCalls);
            Assert.False(vm.CompatibilityMode);

            // 确认进行中再次拨开：立即回退，不排队第二个确认。
            vm.CompatibilityMode = true;
            Assert.False(vm.CompatibilityMode);
            Assert.Empty(queued);
            Assert.Equal(1, dialogs.CompatibilityConfirmCalls);

            approval.SetResult(true);

            await WaitUntilAsync(() => vm.CompatibilityMode, "确认通过后开关应真正打开");
            Assert.Equal(1, dialogs.CompatibilityConfirmCalls);
            Assert.True(store.Load().ConversionCompatibilityMode);
        }

        [Fact]
        public void Convert_CompatibilityToggleOffBeforeQueuedConfirmation_CancelsWithoutDialog()
        {
            var store = new SettingsStore(Path.Combine(_root, "compat-cancel-settings.json"));
            var dialogs = new FakeDialogs();
            var queued = new Queue<Action>();
            using var vm = new ConvertModeViewModel(dialogs, CreateLocalizer(), store, action => queued.Enqueue(action));

            vm.CompatibilityMode = true;
            vm.CompatibilityMode = false;
            vm.CompatibilityMode = true; // 仍在确认中：忽略并回退
            Assert.False(vm.CompatibilityMode);
            Assert.Single(queued);

            queued.Dequeue()();

            Assert.Equal(0, dialogs.CompatibilityConfirmCalls);
            Assert.False(vm.CompatibilityMode);
            Assert.False(store.Load().ConversionCompatibilityMode);
        }

        [Fact]
        public void Convert_CompatibilityConfirmationException_RollsBackAndShowsStatus()
        {
            var store = new SettingsStore(Path.Combine(_root, "compat-error-settings.json"));
            var dialogs = new FakeDialogs { CompatibilityHandler = () => throw new InvalidOperationException("dialog exploded") };
            using var vm = new ConvertModeViewModel(dialogs, CreateLocalizer(), store, action => action());

            vm.CompatibilityMode = true;

            Assert.False(vm.CompatibilityMode);
            Assert.Contains("dialog exploded", vm.StatusText);
            Assert.False(store.Load().ConversionCompatibilityMode);
        }

        [Fact]
        public void Convert_RefreshLanguage_UpdatesComputedQualityRunButtonAndFormatHint()
        {
            var localizer = CreateLocalizer(AppLanguage.Chinese);
            using var vm = new ConvertModeViewModel(new FakeDialogs(), localizer, SettingsStore.InMemory(), action => action());

            Assert.Contains("图片", vm.RunButtonText);
            Assert.Contains("帧", vm.SelectedFormatHint);

            var changed = new List<string?>();
            vm.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

            localizer.SetLanguage(AppLanguage.English);
            vm.RefreshLanguage();

            Assert.Contains(nameof(ConvertModeViewModel.QualityText), changed);
            Assert.Contains(nameof(ConvertModeViewModel.RunButtonText), changed);
            Assert.Contains(nameof(ConvertModeViewModel.SelectedFormatHint), changed);
            Assert.Equal("Balanced", vm.QualityText);
            Assert.Equal("Images → MP4 (source.mp4)", vm.RunButtonText);
            Assert.StartsWith("Encode image frames as an MP4 video", vm.SelectedFormatHint);

            foreach (var text in new[] { vm.QualityText, vm.RunButtonText, vm.SelectedFormatHint })
                Assert.False(Regex.IsMatch(text, "[\u3400-\u9fff]"), "英文转换页不应残留中文：" + text);

            vm.SelectedFormatIndex = 0;
            Assert.Equal("Images → JPG (0001.jpg)", vm.RunButtonText);
            Assert.StartsWith("Write image frames as a JPG sequence", vm.SelectedFormatHint);
        }

        // ---------- B7：多包并发失败明细与迟到 UI 回调 ----------

        [AvaloniaFact]
        public async Task Unpack_MultiplePackagesWithBadTex_ReportEveryFailedEntryEvenWhenPostedCallbacksAreDelayed()
        {
            var paths = new List<string>();

            for (var i = 0; i < 4; i++)
            {
                paths.Add(CreatePackage("bad-tex-" + i + ".pkg",
                    ("materials/bad-" + i + ".tex", new byte[] { 1, 2, 3, 4 })));
            }

            // 模拟真实 Dispatcher.Post：回调排队，不保证在 Task.WhenAll 续体之前执行。
            var posted = new ConcurrentQueue<Action>();
            using var vm = CreateUnpack(new FakeDialogs(), post: action => posted.Enqueue(action));
            await vm.LoadAsync(paths);
            vm.OutputDirectory = Path.Combine(_root, "bad-tex-out");
            vm.ConvertTex = true;
            vm.WriteManifest = false;

            await vm.ExportCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(20));

            // B7：最终结算不能依赖尚未执行的 Posted 回调；此刻队列里可能还有迟到的进度/任务通知。
            Assert.True(vm.HasFailedEntries, "4 个坏 TEX 的失败明细必须全部结算");
            Assert.Equal(4, vm.FailedEntries.Count);
            Assert.Equal(
                Enumerable.Range(0, 4).Select(i => "materials/bad-" + i + ".tex").OrderBy(x => x).ToArray(),
                vm.FailedEntries.Select(entry => entry.FullPath).OrderBy(x => x).ToArray());
            Assert.All(vm.FailedEntries, entry => Assert.False(string.IsNullOrWhiteSpace(entry.Error)));

            var settledProgress = vm.ProgressText;
            var settledStatus = vm.StatusText;
            Assert.Contains("失败 4", settledStatus);
            Assert.Contains("4", settledProgress);

            // 再清空迟到回调：不得把完成态文案改回“正在导出 xxx”。
            while (posted.TryDequeue(out var callback))
                callback();

            Assert.Equal(settledProgress, vm.ProgressText);
            Assert.Equal(settledStatus, vm.StatusText);
            Assert.Equal(4, vm.FailedEntries.Count);
            Assert.False(vm.IsExporting);
        }

        [AvaloniaFact]
        public async Task Unpack_PauseThenResume_ContinuesExportAndCompletes()
        {
            var entries = Enumerable.Range(0, 28)
                .Select(i => ("bulk/chunk-" + i.ToString("D2") + ".bin", new byte[512 * 1024]))
                .ToArray();
            var pkg = CreatePackage("pause.pkg", entries);
            var output = Path.Combine(_root, "pause-out");
            using var vm = CreateUnpack(new FakeDialogs());
            await vm.LoadAsync(new[] { pkg });
            vm.OutputDirectory = output;
            vm.ConvertTex = false;
            vm.WriteManifest = false;
            vm.FastMode = true;

            var export = vm.ExportCommand.ExecuteAsync(null);
            Assert.True(vm.IsExporting);
            Assert.True(vm.PauseCommand.CanExecute(null));

            vm.PauseCommand.Execute(null);
            Assert.True(vm.IsPaused);
            Assert.Equal("已暂停（在条目边界生效）。", vm.StatusText);
            await Task.Delay(120);

            vm.ResumeCommand.Execute(null);
            Assert.False(vm.IsPaused);
            Assert.Equal("已继续。", vm.StatusText);

            await export.WaitAsync(TimeSpan.FromSeconds(30));

            Assert.False(vm.IsExporting);
            Assert.Contains("完成", vm.StatusText);
            Assert.True(Directory.Exists(output));
            Assert.Empty(Directory.GetFiles(output, "*.tmp", SearchOption.AllDirectories));
            var exported = Directory.GetFiles(output, "*.bin", SearchOption.AllDirectories);
            Assert.True(exported.Length > 0, "恢复后应至少已完成部分条目并最终写出产物");
        }

        // ---------- B13：目录枚举容错 / 失败可见 ----------

        [Fact]
        public void CollectPackages_Recursive_FindsNestedPackagesInStableOrder_AndSkipsReparsePoints()
        {
            var enumerationRoot = Path.Combine(_root, "enum-root");
            var nested = Path.Combine(enumerationRoot, "nested");
            var empty = Path.Combine(enumerationRoot, "empty");
            Directory.CreateDirectory(nested);
            Directory.CreateDirectory(empty);
            File.WriteAllBytes(Path.Combine(enumerationRoot, "b.pkg"), new byte[] { 1 });
            File.WriteAllBytes(Path.Combine(enumerationRoot, "a.pkg"), new byte[] { 1 });
            File.WriteAllBytes(Path.Combine(nested, "c.pkg"), new byte[] { 1 });
            File.WriteAllText(Path.Combine(nested, "ignore.txt"), "x");

            Assert.Equal(new[] { Path.Combine(enumerationRoot, "a.pkg"), Path.Combine(enumerationRoot, "b.pkg") },
                PackageModeViewModel.CollectPackages(enumerationRoot, recursive: false).Select(Path.GetFullPath));

            var link = Path.Combine(enumerationRoot, "loop");
            try
            {
                Directory.CreateSymbolicLink(link, enumerationRoot);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
            {
                Assert.Skip("当前环境不允许创建符号链接，无法验证重解析点跳过：" + ex.Message);
            }

            // loop 指回根目录：若跟随重解析点会成环/重复；必须被跳过并正常返回真实 pkg。
            var recursive = PackageModeViewModel.CollectPackages(enumerationRoot, recursive: true).Select(Path.GetFullPath).ToList();
            Assert.Equal(new[]
            {
                Path.Combine(enumerationRoot, "a.pkg"),
                Path.Combine(enumerationRoot, "b.pkg"),
                Path.Combine(nested, "c.pkg")
            }, recursive);
        }

        [AvaloniaFact]
        public async Task AddFolder_MissingFolder_ReportsReadFailureInsteadOfThrowing()
        {
            var dialogs = new FakeDialogs { Folder = Path.Combine(_root, "does-not-exist") };
            using var vm = CreateUnpack(dialogs);

            await vm.AddFolderCommand.ExecuteAsync(null);

            Assert.Contains("读取失败", vm.StatusText);
            Assert.Empty(vm.Packages);
        }

        [AvaloniaFact]
        public async Task DragDropFailure_IsReportedToActiveModeStatusBar()
        {
            using var shell = new MainWindowViewModel(new FakeDialogs(), CreateLocalizer(), SettingsStore.InMemory(), action => action());
            shell.SelectedTabIndex = 1;

            shell.ReportDropFailure(new UnauthorizedAccessException("access denied for dropped path"));

            Assert.Contains("读取失败", shell.UnpackMode.StatusText);
            Assert.Contains("access denied for dropped path", shell.UnpackMode.StatusText);
            await Task.CompletedTask;
        }

        [AvaloniaFact]
        public async Task EnvironmentRows_English_HaveNoChineseComponentNamesOrFontDetails()
        {
            using var vm = new EnvironmentCheckViewModel(CreateLocalizer(AppLanguage.English));
            await vm.RefreshCompletion;

            Assert.Equal(8, vm.Rows.Count);
            Assert.Contains(vm.Rows, row => row.Name.StartsWith("FFmpeg shared libraries", StringComparison.Ordinal));
            Assert.All(vm.Rows, row => Assert.False(Regex.IsMatch(row.Name, "[\u3400-\u9fff]"), "组件名不应含中文：" + row.Name));

            foreach (var fontRow in vm.Rows.Where(row => row.Name is "Inter" or "Source Han Sans SC"))
            {
                Assert.False(Regex.IsMatch(fontRow.Detail, "[\u3400-\u9fff]"), "字体状态应本地化为英文：" + fontRow.Detail);
                Assert.Contains(fontRow.Detail, new[] { "Font registered", "Not registered" });
            }
        }

        // ---------- O1：棋盘格 16×16 平铺位图与缓存 ----------

        [AvaloniaFact]
        public void CheckerImage_TileBitmapBakesAlternatingPattern_AndBrushUsesTileMode()
        {
            var first = Color.FromRgb(0xE6, 0xE0, 0xD3);
            var second = Color.FromRgb(0xDB, 0xD4, 0xC4);
            using var bitmap = CheckerImage.CreateCheckerTile(first, second);

            Assert.Equal(16, bitmap.PixelSize.Width);
            Assert.Equal(16, bitmap.PixelSize.Height);

            using var buffer = bitmap.Lock();
            byte[] Pixel(int x, int y)
            {
                var bytes = new byte[4];
                Marshal.Copy(buffer.Address + y * buffer.RowBytes + x * 4, bytes, 0, 4);
                return bytes;
            }

            var bgraFirst = new byte[] { first.B, first.G, first.R, first.A };
            var bgraSecond = new byte[] { second.B, second.G, second.R, second.A };

            Assert.Equal(bgraFirst, Pixel(0, 0));
            Assert.Equal(bgraSecond, Pixel(8, 0));
            Assert.Equal(bgraSecond, Pixel(0, 8));
            Assert.Equal(bgraFirst, Pixel(8, 8));
            Assert.Equal(bgraFirst, Pixel(15, 15));
            Assert.Equal(bgraSecond, Pixel(15, 7));
            Assert.Equal(bgraSecond, Pixel(7, 15));

            var control = new CheckerImage();
            var brush = Assert.IsType<ImageBrush>(control.GetTileBrush(first, second));
            Assert.Equal(TileMode.Tile, brush.TileMode);
            Assert.Same(brush, control.GetTileBrush(first, second));
            Assert.NotSame(brush, control.GetTileBrush(second, first));
        }

        // ---------- O3：搜索防抖 ----------

        [AvaloniaFact]
        public async Task Unpack_SearchText_RapidTypingDebounces_ThenFiltersOnce()
        {
            var pkg = CreatePackage("search.pkg",
                ("alpha.txt", new byte[] { 1 }),
                ("alpine.txt", new byte[] { 2 }),
                ("beta.bin", new byte[] { 3 }));
            using var vm = CreateUnpack(new FakeDialogs());
            await vm.LoadAsync(new[] { pkg });
            Assert.Equal(3, vm.VisibleEntries.Count);

            vm.SearchText = "a";
            vm.SearchText = "al";
            vm.SearchText = "alp";
            vm.SearchText = "alpha";

            // 还在防抖窗口内：不能每敲一键就全量重建。
            Assert.Equal(3, vm.VisibleEntries.Count);

            await WaitUntilAsync(() => vm.VisibleEntries.Count == 1, "防抖结束后应只显示 alpha.txt");
            Assert.Equal("alpha.txt", Assert.Single(vm.VisibleEntries).FullPath);

            vm.SearchText = string.Empty;
            await WaitUntilAsync(() => vm.VisibleEntries.Count == 3, "清空搜索后应恢复全部可见条目");
        }

        // ---------- O5：并行加载后仍按输入顺序回填 ----------

        [AvaloniaFact]
        public async Task Unpack_LoadAsync_ManyPackages_PreservesInputOrder()
        {
            var paths = new List<string>();

            for (var i = 0; i < 12; i++)
            {
                var entries = Enumerable.Range(0, (i % 4) + 1)
                    .Select(j => ("dir" + j + "/entry" + j + ".bin", new byte[] { (byte)(i + j) }))
                    .ToArray();
                paths.Add(CreatePackage("parallel-load-" + i.ToString("D2") + ".pkg", entries));
            }

            using var vm = CreateUnpack(new FakeDialogs());
            await vm.LoadAsync(paths);

            Assert.Equal(paths.Select(Path.GetFullPath), vm.Packages.Select(package => package.Path));
            Assert.Equal(12, vm.Packages.Count);
            Assert.Contains("已加载 12 个包", vm.StatusText);
            Assert.Same(vm.Packages[0], vm.SelectedPackage);
        }
    }
}
