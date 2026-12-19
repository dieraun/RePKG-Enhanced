// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 主窗口视图模型的无头测试：加载 → 勾选/三态 → 筛选 → 导出 → 暂停/取消。

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using RePKG.Application.Texture.Decoding;
using RePKG.Gui.Localization;
using RePKG.Gui.Services;
using RePKG.Gui.ViewModels;
using RePKG.Shared.Catalog;
using RePKG.Shared.Conversion;
using RePKG.Shared.Export;
using RePKG.Muxing;
using RePKG.Shared.Localization;
using RePKG.Shared.Settings;
using RePKG.TestSupport;
using SkiaSharp;
using Xunit;

namespace RePKG.Tests.Gui
{
    public sealed class MainWindowViewModelTests : IDisposable
    {
        private readonly string _root;

        public MainWindowViewModelTests()
        {
            _root = SyntheticPkgFactory.CreateWorkDirectory("gui");
        }

        public void Dispose() => SyntheticPkgFactory.TryDeleteDirectory(_root);

        /// <summary>测试用对话框：不弹窗，直接返回预置结果。</summary>
        private sealed class FakeDialogs : IDialogService
        {
            public IReadOnlyList<string> Packages { get; set; } = Array.Empty<string>();

            public string? Folder { get; set; }

            public List<string> Revealed { get; } = new();

            public IReadOnlyList<string> Files { get; set; } = Array.Empty<string>();

            public Task<IReadOnlyList<string>> PickPackagesAsync() => Task.FromResult(Packages);

            public Task<IReadOnlyList<string>> PickFilesAsync(string title, IReadOnlyList<string> patterns, bool allowMultiple = true) => Task.FromResult(Files);

            public Task<string?> PickFolderAsync(string title) => Task.FromResult(Folder);

            public void RevealInFileManager(string path) => Revealed.Add(path);

            public Task OpenExternalAsync(string url) => Task.CompletedTask;

            public Task ShowAboutAsync()
            {
                AboutShown++;

                return Task.CompletedTask;
            }

            public int AboutShown { get; private set; }

            public PackageConflictChoice ConflictChoice { get; set; } = PackageConflictChoice.NewFolder;

            /// <summary>每次弹出「目录已存在」预检都记一条，用来断言"同批次撞名不该弹窗"。</summary>
            public List<string> ConflictRequests { get; } = new();

            public Task<PackageConflictChoice> ResolvePackageConflictAsync(string proposedName, string existingDirectory)
            {
                ConflictRequests.Add(proposedName);
                return Task.FromResult(ConflictChoice);
            }

            public bool CompatibilityConfirmation { get; set; }

            public Task<bool> ConfirmCompatibilityModeAsync() => Task.FromResult(CompatibilityConfirmation);
        }

        private string CreatePackage(string name, params (string Path, byte[] Bytes)[] entries)
        {
            var path = Path.Combine(_root, name);
            SyntheticPkgFactory.CreateFromFiles(path, entries.ToDictionary(e => e.Path, e => e.Bytes));

            return path;
        }

        private static Localizer CreateGuiLocalizer()
        {
            var localizer = new Localizer(language: AppLanguage.Chinese);
            GuiCatalogKeys.Ensure(localizer.Catalog);
            return localizer;
        }

        private UnpackModeViewModel CreateViewModel(out FakeDialogs dialogs)
        {
            dialogs = new FakeDialogs();

            // post 同步执行，避免测试里等 Dispatcher；语言固定为中文，
            // 让断言不依赖跑测试的机器 culture（默认 System 在英文机器上会解析成 English）。
            return new UnpackModeViewModel(
                dialogs,
                new Localizer(language: AppLanguage.Chinese),
                SettingsStore.InMemory(),
                isNewUser: false,
                action => action());
        }

        [Fact]
        public void PreviewLimit_PersistsIndependentlyFromUnpackLimit()
        {
            var store = new SettingsStore(Path.Combine(_root, "preview-settings.json"));
            var vm = new PreviewModeViewModel(
                new FakeDialogs(),
                new Localizer(language: AppLanguage.Chinese),
                store,
                action => action());

            vm.PreviewMaxMegabytes = 512;

            Assert.Equal(512, store.Load().PreviewMaxMegabytes);

            vm.PreviewMaxMegabytes = 4096;

            Assert.Equal(TexLimits.GuiMaximumMegabytes, store.Load().PreviewMaxMegabytes);
            Assert.Equal(TexLimits.DefaultMegabytes, store.Load().TexMaxEntryMegabytes);
        }

        [AvaloniaFact]
        public async Task SwitchingTabs_KeepsEachModesOwnPackages()
        {
            var vm = new MainWindowViewModel(new FakeDialogs(), new Localizer(language: AppLanguage.Chinese), SettingsStore.InMemory(), action => action());
            var package = CreatePackage("tab.pkg", ("textures/a.png", new byte[] { 1, 2, 3 }));

            await vm.UnpackMode.LoadAsync(new[] { package });
            vm.SelectedTabIndex = 0;

            Assert.Single(vm.UnpackMode.Packages);
            Assert.Empty(vm.PreviewMode.Packages);

            await vm.PreviewMode.LoadAsync(new[] { package });
            vm.SelectedTabIndex = 1;

            Assert.Single(vm.UnpackMode.Packages);
            Assert.Single(vm.PreviewMode.Packages);
        }

        [AvaloniaFact]
        public void NewUser_DefaultsToRecommendedWithoutPersisting()
        {
            var settingsPath = Path.Combine(_root, "settings.json");
            var store = new SettingsStore(settingsPath);
            using var vm = new UnpackModeViewModel(
                new FakeDialogs(),
                new Localizer(language: AppLanguage.Chinese),
                store,
                isNewUser: true,
                action => action());

            Assert.Equal(DefaultSelectionMode.Recommended, vm.SelectedDefaultSelection.Mode);
            Assert.False(File.Exists(settingsPath));

            // 改其它设置会写 settings，但不得把「推荐」写回 defaultSelection
            vm.PngCompressionLevel = 9;
            Assert.True(File.Exists(settingsPath));
            Assert.Equal(DefaultSelectionMode.All, store.Load().DefaultSelection);

            // 只有用户亲自改档位才写回规范值
            vm.SelectedDefaultSelection = vm.DefaultSelectionOptions.Single(option => option.Mode == DefaultSelectionMode.Media);
            Assert.Equal(DefaultSelectionMode.Media, store.Load().DefaultSelection);
            Assert.Contains("media-only", File.ReadAllText(settingsPath));
        }

        [AvaloniaFact]
        public async Task LoadAsync_PopulatesPackagesAndEntries()
        {
            var package = CreatePackage(
                "demo.pkg",
                ("project.json", "{\"title\":\"My Wallpaper\"}"u8.ToArray()),
                ("materials/quad.tex", new byte[] { 1, 2, 3 }),
                ("scene/bg.mp4", new byte[] { 4, 5, 6, 7 }));

            var vm = CreateViewModel(out _);
            await vm.LoadAsync(new[] { package });

            Assert.Single(vm.Packages);

            var loaded = vm.Packages[0];
            Assert.Equal("My Wallpaper", loaded.Title);
            Assert.Equal(3, loaded.EntryCount);
            Assert.True(vm.HasPackages);
            Assert.Same(loaded, vm.SelectedPackage);
            Assert.Equal(3, vm.VisibleEntries.Count);
        }

        [AvaloniaFact]
        public async Task LoadAsync_DeduplicatesAndSkipsCorruptPackages()
        {
            var good = CreatePackage("good.pkg", ("a.bin", new byte[] { 1 }));

            var broken = Path.Combine(_root, "broken.pkg");
            File.WriteAllBytes(broken, "not a package"u8.ToArray());

            var vm = CreateViewModel(out _);
            await vm.LoadAsync(new[] { good, good, broken });

            Assert.Single(vm.Packages);
            Assert.Contains("1", vm.StatusText);
        }

        [AvaloniaFact]
        public async Task Filter_HidesEntriesOfOtherKinds()
        {
            var package = CreatePackage(
                "kinds.pkg",
                ("img/tex.tex", new byte[] { 1 }),
                ("img/photo.png", new byte[] { 2 }),
                ("text/readme.txt", new byte[] { 3 }),
                ("video/movie.mp4", new byte[] { 4 }),
                ("blob.bin", new byte[] { 5 }));

            var vm = CreateViewModel(out _);
            await vm.LoadAsync(new[] { package });

            Assert.Equal(5, vm.VisibleEntries.Count);

            var image = vm.FilterOptions.Single(f => f.Name == "图片");
            vm.SelectedFilter = image;
            Assert.Equal(new[] { "img/photo.png", "img/tex.tex" }, vm.VisibleEntries.Select(e => e.FullPath).OrderBy(p => p));

            var text = vm.FilterOptions.Single(f => f.Name == "文本");
            vm.SelectedFilter = text;
            Assert.Equal(new[] { "text/readme.txt" }, vm.VisibleEntries.Select(e => e.FullPath));

            var video = vm.FilterOptions.Single(f => f.Name == "视频");
            vm.SelectedFilter = video;
            Assert.Equal(new[] { "video/movie.mp4" }, vm.VisibleEntries.Select(e => e.FullPath));

            var other = vm.FilterOptions.Single(f => f.Name == "其它");
            vm.SelectedFilter = other;
            Assert.Equal(new[] { "blob.bin" }, vm.VisibleEntries.Select(e => e.FullPath));

            vm.SelectedFilter = vm.FilterOptions[0];
            Assert.Equal(5, vm.VisibleEntries.Count);
        }

        [AvaloniaFact]
        public async Task Selection_PropagatesBetweenPackageAndEntries()
        {
            var package = CreatePackage(
                "sel.pkg",
                ("a.bin", new byte[] { 1 }),
                ("b.bin", new byte[] { 2 }));

            var vm = CreateViewModel(out _);
            await vm.LoadAsync(new[] { package });

            var pkg = vm.Packages[0];
            Assert.True(pkg.IsSelected);
            Assert.All(pkg.Entries, entry => Assert.True(entry.IsSelected));

            // 取消一个条目 → 包头变三态
            pkg.Entries[0].IsSelected = false;
            Assert.Null(pkg.IsSelected);

            // 再取消一个 → 包头全不选
            pkg.Entries[1].IsSelected = false;
            Assert.False(pkg.IsSelected);

            // 点包头勾上 → 全部条目被勾上
            pkg.IsSelected = true;
            Assert.All(pkg.Entries, entry => Assert.True(entry.IsSelected));
            Assert.Equal(2, pkg.SelectedCount);

            // 命令：全不选 / 全选 / 反选
            vm.SelectNoneCommand.Execute(null);
            Assert.All(pkg.Entries, entry => Assert.False(entry.IsSelected));

            vm.SelectAllCommand.Execute(null);
            Assert.All(pkg.Entries, entry => Assert.True(entry.IsSelected));

            vm.InvertSelectionCommand.Execute(null);
            Assert.All(pkg.Entries, entry => Assert.False(entry.IsSelected));
        }

        [AvaloniaFact]
        public async Task Export_WritesOnlySelectedEntriesIntoPerPackageFolder()
        {
            var package = CreatePackage(
                "export.pkg",
                ("a.bin", "aaa"u8.ToArray()),
                ("b.bin", "bbb"u8.ToArray()),
                ("c.bin", "ccc"u8.ToArray()));

            var vm = CreateViewModel(out var dialogs);
            await vm.LoadAsync(new[] { package });

            var output = Path.Combine(_root, "out");
            vm.OutputDirectory = output;
            vm.ConvertTex = false;

            var pkg = vm.Packages[0];
            pkg.Entries.Single(e => e.FullPath == "b.bin").IsSelected = false;

            await vm.ExportCommand.ExecuteAsync(null);

            var packageFolder = Path.Combine(output, "export");
            Assert.True(File.Exists(Path.Combine(packageFolder, "a.bin")));
            Assert.False(File.Exists(Path.Combine(packageFolder, "b.bin")));
            Assert.True(File.Exists(Path.Combine(packageFolder, "c.bin")));
            Assert.Equal("aaa", File.ReadAllText(Path.Combine(packageFolder, "a.bin")));
            Assert.Contains("完成", vm.StatusText);

            // 打开输出目录走对话框服务，不直接起进程
            vm.RevealOutputCommand.Execute(null);
            dialogs.Revealed.Clear();
        }

        [AvaloniaFact]
        public async Task Export_TwoPackagesWithSameNameGoToSeparateFolders()
        {
            // 两个都叫 scene.pkg、内容不同、时间戳相同：必须各自一个目录，
            // 不能都写进 <输出>/scene 的 materials 里（贴图与 txt 会互相盖掉）。
            var firstFolder = Path.Combine(_root, "pkg-a");
            var secondFolder = Path.Combine(_root, "pkg-b");
            Directory.CreateDirectory(firstFolder);
            Directory.CreateDirectory(secondFolder);

            var first = Path.Combine(firstFolder, "scene.pkg");
            var second = Path.Combine(secondFolder, "scene.pkg");
            SyntheticPkgFactory.CreateFromFiles(first, new Dictionary<string, byte[]>
            {
                ["materials/scene/a.txt"] = "a"u8.ToArray()
            });
            SyntheticPkgFactory.CreateFromFiles(second, new Dictionary<string, byte[]>
            {
                ["materials/scene/b.txt"] = "b"u8.ToArray()
            });
            File.SetLastWriteTimeUtc(second, File.GetLastWriteTimeUtc(first));

            var vm = CreateViewModel(out var dialogs);
            await vm.LoadAsync(new[] { first, second });

            var output = Path.Combine(_root, "multi-out");
            vm.OutputDirectory = output;
            vm.ConvertTex = false;

            await vm.ExportCommand.ExecuteAsync(null);

            Assert.Empty(dialogs.ConflictRequests);
            Assert.True(File.Exists(Path.Combine(output, "scene", "materials", "scene", "a.txt")));
            Assert.True(File.Exists(Path.Combine(output, "scene (2)", "materials", "scene", "b.txt")));
        }

        [AvaloniaFact]
        public async Task Export_CancelOnConflictSkipsPackageWithoutThrowing()
        {
            var package = CreatePackage("conflict.pkg", ("a.bin", "aaa"u8.ToArray()));
            var vm = CreateViewModel(out var dialogs);
            await vm.LoadAsync(new[] { package });

            var output = Path.Combine(_root, "conflict-out");
            vm.OutputDirectory = output;
            vm.ConvertTex = false;
            dialogs.ConflictChoice = PackageConflictChoice.Cancel;

            // 目录已存在但没有指纹：来源不明，按 T1 规则先问用户。
            Directory.CreateDirectory(Path.Combine(output, "conflict"));

            await vm.ExportCommand.ExecuteAsync(null);

            Assert.False(Directory.Exists(Path.Combine(output, "conflict (2)")));
            Assert.True(vm.HasFailedEntries);
            Assert.Equal(
                ExportStatus.Skipped,
                Assert.Single(vm.FailedEntries).Status);
        }

        [AvaloniaFact]
        public async Task Export_ConvertsTexAndWritesJson()
        {
            var tex = SyntheticTexFactory.CreateRaw(2, 2, new byte[]
            {
                255, 0, 0, 255, 0, 255, 0, 255,
                0, 0, 255, 255, 255, 255, 255, 255
            });

            var package = CreatePackage("tex.pkg", ("materials/quad.tex", tex));

            var vm = CreateViewModel(out _);
            await vm.LoadAsync(new[] { package });

            vm.OutputDirectory = Path.Combine(_root, "texout");
            vm.ConvertTex = true;
            vm.WriteTexInfo = true;

            await vm.ExportCommand.ExecuteAsync(null);

            var folder = Path.Combine(vm.OutputDirectory, "tex", "materials");
            Assert.True(File.Exists(Path.Combine(folder, "quad.png")));
            Assert.True(File.Exists(Path.Combine(folder, "quad.json")));

            var png = File.ReadAllBytes(Path.Combine(folder, "quad.png"));
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png.Take(4).ToArray());
        }

        [AvaloniaFact]
        public async Task Export_WritesManifestWhenEnabled()
        {
            var package = CreatePackage("manifest.pkg", ("a.bin", new byte[] { 1, 2 }));

            var vm = CreateViewModel(out _);
            await vm.LoadAsync(new[] { package });

            vm.OutputDirectory = Path.Combine(_root, "manifestout");
            vm.ConvertTex = false;
            vm.WriteManifest = true;

            await vm.ExportCommand.ExecuteAsync(null);

            var manifest = Path.Combine(vm.OutputDirectory, "manifest", "manifest.json");
            Assert.True(File.Exists(manifest));

            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifest));
            Assert.Equal(1, document.RootElement.GetProperty("entryCount").GetInt32());
        }

        [AvaloniaFact]
        public async Task Cancel_StopsExportAndLeavesNoTemporaryFiles()
        {
            // 条目足够多，才有一段时间窗可以取消（太小的包在取消前就已导出完）
            var entries = Enumerable.Range(0, 24)
                .Select(i => ("big/chunk-" + i.ToString("D2") + ".bin", new byte[512 * 1024]))
                .ToArray();

            var package = CreatePackage("big.pkg", entries);

            var vm = CreateViewModel(out _);
            await vm.LoadAsync(new[] { package });

            vm.OutputDirectory = Path.Combine(_root, "cancelout");
            vm.ConvertTex = false;
            vm.WriteManifest = false;

            var export = vm.ExportCommand.ExecuteAsync(null);

            Assert.True(vm.IsExporting);
            Assert.True(vm.CancelCommand.CanExecute(null));

            vm.CancelCommand.Execute(null);

            await export;

            Assert.False(vm.IsExporting);
            Assert.Contains("取消", vm.StatusText);

            if (Directory.Exists(vm.OutputDirectory))
            {
                Assert.Empty(Directory.GetFiles(vm.OutputDirectory, "*.tmp", SearchOption.AllDirectories));
            }
        }

        [AvaloniaFact]
        public async Task RemoveAndClear_UpdateCollections()
        {
            var first = CreatePackage("one.pkg", ("a.bin", new byte[] { 1 }));
            var second = CreatePackage("two.pkg", ("b.bin", new byte[] { 2 }));

            var vm = CreateViewModel(out _);
            await vm.LoadAsync(new[] { first, second });
            Assert.Equal(2, vm.Packages.Count);

            vm.SelectedPackage = vm.Packages[0];
            vm.RemovePackageCommand.Execute(null);
            Assert.Single(vm.Packages);
            Assert.Equal("two.pkg", vm.Packages[0].FileName);

            vm.ClearPackagesCommand.Execute(null);
            Assert.Empty(vm.Packages);
            Assert.Empty(vm.VisibleEntries);
            Assert.Null(vm.SelectedPackage);
        }

        [AvaloniaFact]
        public async Task AddFolderCommand_UsesDialogAndRecursionSetting()
        {
            var nested = Path.Combine(_root, "nested");
            Directory.CreateDirectory(nested);
            CreatePackage("top.pkg", ("a.bin", new byte[] { 1 }));

            var moved = Path.Combine(_root, "top.pkg");
            File.Move(moved, Path.Combine(nested, "deep.pkg"));

            var vm = CreateViewModel(out var dialogs);
            dialogs.Folder = _root;

            vm.Recursive = false;
            await vm.AddFolderCommand.ExecuteAsync(null);
            Assert.Empty(vm.Packages);

            vm.Recursive = true;
            await vm.AddFolderCommand.ExecuteAsync(null);
            Assert.Single(vm.Packages);
        }

        /// <summary>预览是 fire-and-forget（OnSelectedEntryChanged 里 `_ = LoadPreviewAsync(...)`），测试里轮询等待。</summary>
        private static async Task WaitForPreviewAsync(PreviewModeViewModel vm)
        {
            for (var i = 0; i < 200; i++)
            {
                if (vm.PreviewImage != null || vm.PreviewText != null || vm.PreviewNote != null)
                    return;

                await Task.Delay(20);
            }

            Assert.Fail("预览在 4 秒内没有完成");
        }


        [AvaloniaFact]
        public void Convert_AddPaths_ClassifiesKeepsOrderAndReportsIssues()
        {
            var root = Path.Combine(_root, "convert-input");
            Directory.CreateDirectory(root);
            var first = WritePng(Path.Combine(root, "b.png"), 8, 8);
            var second = WritePng(Path.Combine(root, "a.png"), 8, 8);
            var video = Path.Combine(root, "clip.mp4");
            var audio = Path.Combine(root, "bgm.ogg");
            var mp3 = Path.Combine(root, "voice.mp3");
            var text = Path.Combine(root, "note.txt");
            File.WriteAllBytes(video, new byte[] { 1 });
            File.WriteAllBytes(audio, new byte[] { 2 });
            File.WriteAllBytes(mp3, new byte[] { 3 });
            File.WriteAllText(text, "x");
            var missing = Path.Combine(root, "missing.png");

            var vm = new ConvertModeViewModel(new FakeDialogs(), CreateGuiLocalizer(), SettingsStore.InMemory(), action => action());

            var added = vm.AddPaths(new[] { first, video, second, audio, mp3, text, missing });

            Assert.Equal(5, added);
            Assert.Equal(new[] { "b.png", "clip.mp4", "a.png", "bgm.ogg", "voice.mp3" }, vm.Items.Select(i => i.FileName));
            Assert.Equal(new[] { 1, 2, 3, 4, 5 }, vm.Items.Select(i => i.Index));
            Assert.Equal(2, vm.ImageCount);
            Assert.Equal(1, vm.VideoCount);
            Assert.Equal(2, vm.AudioCount);
            Assert.Equal(2, vm.Issues.Count);
            Assert.Contains(vm.Issues, issue => issue.Contains("note.txt"));
            Assert.Contains(vm.Issues, issue => issue.Contains("missing.png"));
            Assert.True(vm.CanConvertImages);
            Assert.True(vm.CanMp4WithAudio);

            vm.MoveItem(second, 0);

            Assert.Equal(new[] { "a.png", "b.png", "clip.mp4", "bgm.ogg", "voice.mp3" }, vm.Items.Select(i => i.FileName));
            Assert.Equal(new[] { 1, 2, 3, 4, 5 }, vm.Items.Select(i => i.Index));
        }

        [AvaloniaFact]
        public async Task Convert_WithoutOutput_ReportsInvalidOutput()
        {
            var png = WritePng(Path.Combine(_root, "one.png"), 8, 8);
            var vm = new ConvertModeViewModel(new FakeDialogs(), CreateGuiLocalizer(), SettingsStore.InMemory(), action => action());
            vm.AddPaths(new[] { png });

            await vm.ImagesToJpegCommand.ExecuteAsync(null);

            Assert.False(vm.HasResult);
            Assert.Contains(vm.Issues, issue => issue.Contains("请先选择输出目录"));
        }

        [AvaloniaFact]
        public async Task Convert_ImagesToJpeg_WritesNumberedFiles()
        {
            var output = Path.Combine(_root, "convert-out");
            var first = WritePng(Path.Combine(_root, "one.png"), 8, 8);
            var second = WritePng(Path.Combine(_root, "two.png"), 8, 8);
            var vm = new ConvertModeViewModel(new FakeDialogs(), CreateGuiLocalizer(), SettingsStore.InMemory(), action => action());
            vm.OutputDirectory = output;
            vm.AddPaths(new[] { first, second });

            await vm.ImagesToJpegCommand.ExecuteAsync(null);

            Assert.True(vm.HasResult);
            Assert.Empty(vm.Issues);
            Assert.Contains("2", vm.ResultText);
            var batch = Path.Combine(output, "one-frames-jpg");
            Assert.True(File.Exists(Path.Combine(batch, "0001.jpg")));
            Assert.True(File.Exists(Path.Combine(batch, "0002.jpg")));
        }

        [AvaloniaFact]
        public void Convert_CompatibilityMode_DeclinedStaysOffAndIsNotPersisted()
        {
            var settingsPath = Path.Combine(_root, "compat-declined.json");
            var store = new SettingsStore(settingsPath);
            var dialogs = new FakeDialogs { CompatibilityConfirmation = false };
            var vm = new ConvertModeViewModel(dialogs, CreateGuiLocalizer(), store, action => action());

            vm.CompatibilityMode = true;

            Assert.False(vm.CompatibilityMode);
            Assert.False(store.Load().ConversionCompatibilityMode);
        }

        [AvaloniaFact]
        public void Convert_CompatibilityMode_ConfirmedTurnsOnAndPersists()
        {
            var settingsPath = Path.Combine(_root, "compat-confirmed.json");
            var store = new SettingsStore(settingsPath);
            var dialogs = new FakeDialogs { CompatibilityConfirmation = true };
            var vm = new ConvertModeViewModel(dialogs, CreateGuiLocalizer(), store, action => action());

            vm.CompatibilityMode = true;

            Assert.True(vm.CompatibilityMode);
            Assert.True(store.Load().ConversionCompatibilityMode);
        }

        private static string WritePng(string path, int width, int height)
        {
            using var bitmap = new SKBitmap(width, height);
            bitmap.Erase(SKColors.Red);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = File.Create(path);
            data.SaveTo(stream);
            return path;
        }

        [AvaloniaFact]
        public async Task Preview_ShowsTextAndImage()
        {
            var tex = SyntheticTexFactory.CreateRaw(1, 1, new byte[] { 10, 20, 30, 255 });

            var package = CreatePackage(
                "preview.pkg",
                ("note.txt", "hello"u8.ToArray()),
                ("pic.tex", tex));

            var vm = new PreviewModeViewModel(new FakeDialogs(), new Localizer(language: AppLanguage.Chinese), action => action());
            await vm.LoadAsync(new[] { package });

            var text = vm.VisibleEntries.Single(e => e.FullPath == "note.txt");
            vm.SelectedEntry = text;
            await WaitForPreviewAsync(vm);

            Assert.Equal("hello", vm.PreviewText);
            Assert.Null(vm.PreviewImage);

            var image = vm.VisibleEntries.Single(e => e.FullPath == "pic.tex");
            vm.SelectedEntry = image;
            await WaitForPreviewAsync(vm);

            Assert.NotNull(vm.PreviewImage);
            Assert.Null(vm.PreviewText);
        }

        [AvaloniaFact]
        public async Task Preview_RevisitingEntryReusesBoundedCacheByParametersAndFileStamp()
        {
            var texA = SyntheticTexFactory.CreateRaw(1, 1, new byte[] { 10, 20, 30, 255 });
            var texB = SyntheticTexFactory.CreateRaw(1, 1, new byte[] { 200, 30, 10, 255 });
            var package = CreatePackage("cache-preview.pkg", ("a.tex", texA), ("b.tex", texB));
            var vm = new PreviewModeViewModel(new FakeDialogs(), new Localizer(language: AppLanguage.Chinese), action => action());
            await vm.LoadAsync(new[] { package });

            var a = vm.VisibleEntries.Single(e => e.FullPath == "a.tex");
            var b = vm.VisibleEntries.Single(e => e.FullPath == "b.tex");

            vm.SelectedEntry = a;
            await WaitForPreviewAsync(vm);
            var firstBytes = vm.PreviewImageBytes;
            Assert.NotNull(firstBytes);
            Assert.Equal(1, vm.PreviewCacheMisses);
            Assert.Equal(1, vm.PreviewCacheEntries);

            vm.SelectedEntry = b;
            await WaitForPreviewAsync(vm);
            Assert.Equal(2, vm.PreviewCacheMisses);
            Assert.Equal(2, vm.PreviewCacheEntries);
            Assert.NotNull(vm.PreviewImage);

            // A → B → A：第三次只从缓存取同一份不可变字节并重新构造当前 UI 位图，不再解包/解码。
            vm.SelectedEntry = a;
            await WaitForPreviewAsync(vm);
            Assert.Equal(1, vm.PreviewCacheHits);
            Assert.Equal(2, vm.PreviewCacheMisses);
            Assert.Same(firstBytes, vm.PreviewImageBytes);
            Assert.NotNull(vm.PreviewImage);

            // 换质量档是不同缓存键，必须重新计算；之后切回原档仍可命中。
            vm.PreviewQualityModeIndex = (int)PreviewQualityMode.Fast;
            await WaitForPreviewAsync(vm);
            Assert.Equal(3, vm.PreviewCacheMisses);
            Assert.Equal(3, vm.PreviewCacheEntries);
        }

        [AvaloniaFact]
        public async Task PreviewTree_PinsMaterialsAndSounds_AndFiltersByNode()
        {
            var tex = SyntheticTexFactory.CreateRaw(1, 1, new byte[] { 10, 20, 30, 255 });
            var package = CreatePackage(
                "tree.pkg",
                ("materials/a.tex", tex),
                ("materials/sub/b.tex", tex),
                ("sounds/a.ogg", new byte[] { 1, 2, 3 }),
                ("scene/c.mp4", new byte[] { 1, 2, 3 }),
                ("root.txt", "root"u8.ToArray()));

            var vm = new PreviewModeViewModel(new FakeDialogs(), new Localizer(language: AppLanguage.Chinese), action => action());
            await vm.LoadAsync(new[] { package });

            var root = Assert.Single(vm.TreeNodes);
            Assert.Equal(new[] { "materials", "sounds", "scene" }, root.Children.Select(c => c.Name));

            var materials = root.Children[0];
            var sounds = root.Children[1];

            Assert.True(materials.IsExpanded);
            Assert.True(sounds.IsExpanded);
            Assert.False(root.Children[2].IsExpanded);
            Assert.Equal(5, vm.VisibleEntries.Count);

            vm.SelectedNode = materials;
            Assert.Equal(
                new[] { "materials/a.tex", "materials/sub/b.tex" },
                vm.VisibleEntries.Select(e => e.FullPath).OrderBy(p => p, StringComparer.Ordinal));

            var sub = Assert.Single(materials.Children);
            Assert.Equal("materials/sub", sub.FullPath);

            vm.SelectedNode = sub;
            Assert.Equal("materials/sub/b.tex", Assert.Single(vm.VisibleEntries).FullPath);

            vm.SelectedNode = root;
            Assert.Equal(5, vm.VisibleEntries.Count);
        }

        [AvaloniaFact]
        public async Task PreviewTree_DoesNotFabricateMaterialsOrSounds()
        {
            var tex = SyntheticTexFactory.CreateRaw(1, 1, new byte[] { 1, 2, 3, 255 });
            var package = CreatePackage(
                "flat.pkg",
                ("readme.txt", "hi"u8.ToArray()),
                ("textures/a.tex", tex));

            var vm = new PreviewModeViewModel(new FakeDialogs(), new Localizer(language: AppLanguage.Chinese), action => action());
            await vm.LoadAsync(new[] { package });

            var root = Assert.Single(vm.TreeNodes);
            var only = Assert.Single(root.Children);
            Assert.Equal("textures", only.Name);
        }

        [AvaloniaFact]
        public async Task Preview_NonTexOverLimit_ShowsInfoWithoutBitmap()
        {
            var path = Path.Combine(_root, "big-image.pkg");
            SyntheticPkgFactory.Create(path, new[] { new SyntheticPkgFactory.EntrySpec("big.png", 33L * 1024 * 1024) });

            var vm = new PreviewModeViewModel(new FakeDialogs(), CreateGuiLocalizer(), action => action());
            vm.PreviewMaxMegabytes = 32;
            await vm.LoadAsync(new[] { path });

            vm.SelectedEntry = Assert.Single(vm.VisibleEntries);
            await WaitForPreviewAsync(vm);

            Assert.Null(vm.PreviewImage);
            Assert.NotNull(vm.PreviewNote);
            Assert.Contains("超过预览上限", vm.PreviewNote);
        }

        [AvaloniaFact]
        public async Task Preview_TexOverLimit_DowngradesToSmallerMipmap()
        {
            var level0 = new byte[33L * 1024 * 1024];
            var level1 = new byte[64 * 64 * 4];
            var tex = SyntheticTexFactory.CreateMultiMipmapRaw(new[]
            {
                new SyntheticTexFactory.MipmapSpec(128, 128, level0),
                new SyntheticTexFactory.MipmapSpec(64, 64, level1)
            });

            var package = CreatePackage("downgrade.pkg", ("materials/big.tex", tex));

            var vm = new PreviewModeViewModel(new FakeDialogs(), CreateGuiLocalizer(), action => action());
            vm.PreviewMaxMegabytes = 32;
            await vm.LoadAsync(new[] { package });

            vm.SelectedEntry = Assert.Single(vm.VisibleEntries);
            await WaitForPreviewAsync(vm);

            Assert.NotNull(vm.PreviewImage);
            Assert.Null(vm.PreviewNote);
            Assert.NotNull(vm.PreviewDetails);
            Assert.Contains("降级", vm.PreviewDetails);
            Assert.Contains("64×64", vm.PreviewDetails);
        }

        [AvaloniaFact]
        public async Task Preview_TexOverDecodeBudget_ShowsBudgetNote()
        {
            // 12000×12000 RGBA 约 549 MB，超过 512 MB 预览解码预算；这里只声明尺寸，不分配像素。
            var tex = SyntheticTexFactory.CreateRaw(12000, 12000, new byte[] { 1, 2, 3, 4 });
            var package = CreatePackage("budget.pkg", ("materials/huge.tex", tex));

            var vm = new PreviewModeViewModel(new FakeDialogs(), CreateGuiLocalizer(), action => action());
            await vm.LoadAsync(new[] { package });

            vm.SelectedEntry = Assert.Single(vm.VisibleEntries);
            await WaitForPreviewAsync(vm);

            Assert.Null(vm.PreviewImage);
            Assert.NotNull(vm.PreviewNote);
            Assert.Contains("内存预算", vm.PreviewNote);
        }

        [AvaloniaFact]
        public async Task Preview_Binary_ShowsFirst64Bytes()
        {
            var bytes = Enumerable.Range(0, 80).Select(i => (byte) i).ToArray();
            var package = CreatePackage("blob.pkg", ("blob.bin", bytes));

            var vm = new PreviewModeViewModel(new FakeDialogs(), CreateGuiLocalizer(), action => action());
            await vm.LoadAsync(new[] { package });

            vm.SelectedEntry = Assert.Single(vm.VisibleEntries);
            await WaitForPreviewAsync(vm);

            Assert.NotNull(vm.PreviewText);
            Assert.StartsWith("0000", vm.PreviewText);
            Assert.Contains("3F", vm.PreviewText);
            Assert.DoesNotContain("4F", vm.PreviewText);
            Assert.NotNull(vm.PreviewDetails);
            Assert.Contains("64 字节", vm.PreviewDetails);
        }

        [Fact]
        public void Preview_MediaBudgetConstants_MatchSpec()
        {
            Assert.Equal(512L * 1024 * 1024, PreviewService.MaxMediaBytes);
            Assert.Equal(30d, PreviewService.MediaTimeout.TotalSeconds);
        }

        [AvaloniaFact]
        public async Task Preview_DroppedSingleFile_LoadsAsVirtualPackage()
        {
            var png = WritePng(Path.Combine(_root, "standalone.png"), 8, 8);

            var vm = new PreviewModeViewModel(new FakeDialogs(), CreateGuiLocalizer(), action => action());

            await vm.HandleDroppedAsync(new[] { png });

            var package = Assert.Single(vm.Packages);
            Assert.True(package.IsStandalone);
            Assert.Equal("独立文件", package.PathText);
            Assert.Equal("standalone.png", Assert.Single(vm.VisibleEntries).FullPath);
            Assert.False(vm.HasVideoCover);

            await WaitForPreviewAsync(vm);

            Assert.NotNull(vm.PreviewImage);
            Assert.Null(vm.PreviewText);

            vm.Dispose();
        }

        [AvaloniaFact]
        public async Task Preview_StandaloneVideo_ShowsCoverAndExportsFirstFrame()
        {
            Assert.SkipUnless(Mp4Composer.IsAvailable, "本机没有 av*.dll，跳过视频预览用例。");

            var frames = Path.Combine(_root, "video-frames");
            Directory.CreateDirectory(frames);
            var frame = WritePng(Path.Combine(frames, "a.png"), 16, 16);
            var output = Path.Combine(_root, "video-out");

            var result = ConversionEngine.ImagesToMp4(new[] { frame }, Array.Empty<string>(), output,
                30, Mp4EncodeQuality.Balanced, 1000, 1);
            Assert.True(result.Success, result.Detail);
            var video = result.OutputPath!;

            var vm = new PreviewModeViewModel(new FakeDialogs(), CreateGuiLocalizer(), action => action());
            await vm.LoadSingleFileAsync(video);
            await WaitForPreviewAsync(vm);

            Assert.True(vm.HasVideoCover, vm.PreviewNote ?? vm.PreviewText ?? "no note");
            Assert.True(vm.CanExportFirstFrame);
            Assert.NotNull(vm.PreviewImage);
            Assert.NotNull(vm.PreviewDetails);

            var exported = Path.ChangeExtension(video, ".png");

            Assert.False(File.Exists(exported));

            await vm.ExportFirstFrameCommand.ExecuteAsync(null);

            Assert.True(File.Exists(exported));
            Assert.Contains("首帧已导出", vm.PreviewNote);

            vm.Dispose();
        }
    }
}
