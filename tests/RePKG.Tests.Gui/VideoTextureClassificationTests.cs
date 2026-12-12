// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced 测试）
// G1 回归：视频贴图 TEX 必须归入「视频」，不得出现在「图片」筛选下；转换分类保持一致。

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using RePKG.Core.Texture;
using RePKG.Gui.Localization;
using RePKG.Gui.Services;
using RePKG.Gui.ViewModels;
using RePKG.Shared.Localization;
using RePKG.Shared.Settings;
using RePKG.TestSupport;
using Xunit;

namespace RePKG.Tests.Gui
{
    public sealed class VideoTextureClassificationTests : IDisposable
    {
        private readonly string _root;

        public VideoTextureClassificationTests()
        {
            _root = SyntheticPkgFactory.CreateWorkDirectory("gui-videotex");
        }

        public void Dispose() => SyntheticPkgFactory.TryDeleteDirectory(_root);

        private sealed class FakeDialogs : IDialogService
        {
            public Task<IReadOnlyList<string>> PickPackagesAsync() => Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());

            public Task<IReadOnlyList<string>> PickFilesAsync(string title, IReadOnlyList<string> patterns, bool allowMultiple = true)
                => Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());

            public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);

            public void RevealInFileManager(string path)
            {
            }

            public Task OpenExternalAsync(string url) => Task.CompletedTask;

            public Task ShowAboutAsync() => Task.CompletedTask;

            public Task<PackageConflictChoice> ResolvePackageConflictAsync(string proposedName, string existingDirectory)
                => Task.FromResult(PackageConflictChoice.NewFolder);

            public Task<bool> ConfirmCompatibilityModeAsync() => Task.FromResult(false);
        }

        private static Localizer CreateLocalizer()
        {
            var localizer = new Localizer(language: AppLanguage.Chinese);
            GuiCatalogKeys.Ensure(localizer.Catalog);
            return localizer;
        }

        private static byte[] CreateTex(TexFlags flags)
            => SyntheticTexFactory.CreateRaw(4, 4, new byte[4 * 4 * 4], flags: flags);

        [Fact]
        public async Task PreviewFilter_ClassifiesVideoTextureAsVideoAndHidesItFromImages()
        {
            var package = Path.Combine(_root, "video-tex.pkg");
            SyntheticPkgFactory.CreateFromFiles(package, new Dictionary<string, byte[]>
            {
                ["materials/video.tex"] = CreateTex(TexFlags.IsVideoTexture),
                ["materials/plain.tex"] = CreateTex(TexFlags.None),
                ["materials/scene.json"] = "{}"u8.ToArray()
            });

            var vm = new MainWindowViewModel(new FakeDialogs(), CreateLocalizer(), SettingsStore.InMemory(), action => action());
            await vm.PreviewMode.LoadAsync(new[] { package });

            var entries = vm.PreviewMode.SelectedPackage!.Entries;
            Assert.Equal(EntryKind.Video, entries.Single(e => e.FullPath == "materials/video.tex").Kind);
            Assert.Equal(EntryKind.Image, entries.Single(e => e.FullPath == "materials/plain.tex").Kind);

            vm.PreviewMode.SelectedFilter = vm.PreviewMode.FilterOptions.Single(option => option.Kind == EntryKind.Video);
            Assert.Equal(new[] { "materials/video.tex" }, vm.PreviewMode.VisibleEntries.Select(e => e.FullPath).ToArray());

            vm.PreviewMode.SelectedFilter = vm.PreviewMode.FilterOptions.Single(option => option.Kind == EntryKind.Image);
            Assert.Equal(new[] { "materials/plain.tex" }, vm.PreviewMode.VisibleEntries.Select(e => e.FullPath).ToArray());
        }

        [Fact]
        public void ConvertMode_ClassifiesVideoTextureAsVideoInsteadOfImage()
        {
            var videoTex = Path.Combine(_root, "video.tex");
            var plainTex = Path.Combine(_root, "plain.tex");
            File.WriteAllBytes(videoTex, CreateTex(TexFlags.IsVideoTexture));
            File.WriteAllBytes(plainTex, CreateTex(TexFlags.None));

            var vm = new ConvertModeViewModel(new FakeDialogs(), CreateLocalizer(), SettingsStore.InMemory(), action => action());

            Assert.Equal(1, vm.AddPaths(new[] { videoTex }));
            Assert.Equal(ConvertItemKind.Video, vm.Items.Single().Kind);

            Assert.Equal(0, vm.AddPaths(new[] { plainTex }));
        }
    }
}
