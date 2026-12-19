using System;
using System.IO;
using System.Text;
using Avalonia.Headless.XUnit;
using RePKG.Gui.Localization;
using RePKG.Gui.Services;
using RePKG.Shared.Localization;
using RePKG.TestSupport;
using Xunit;

namespace RePKG.Tests.Gui
{
    /// <summary>Phase 1：PreviewService.LoadTex 用同一可 seek 流完成探测、解码/封面；每次预览只打开条目流一次。</summary>
    public sealed class RefactorPhase1Tests
    {
        private static Localizer CreateLocalizer()
        {
            var localizer = new Localizer(language: AppLanguage.Chinese);
            GuiCatalogKeys.Ensure(localizer.Catalog);
            return localizer;
        }

        [AvaloniaFact]
        public void PreviewTex_StaticAndVideo_OpenEntryStreamExactlyOnce()
        {
            var localizer = CreateLocalizer();
            var pixels = new byte[4 * 4 * 4];
            for (var i = 0; i < pixels.Length; i++) pixels[i] = (byte)(i * 13 + 7);
            var staticTex = SyntheticTexFactory.CreateRaw(4, 4, pixels);

            var opens = 0;
            var image = PreviewService.LoadTexForTests(
                () => { opens++; return new MemoryStream(staticTex, writable: false); },
                localizer);

            Assert.Equal(1, opens);
            Assert.NotNull(image.ImageBytes);
            Assert.Null(image.Note);

            var payload = new byte[64];
            payload[3] = (byte)payload.Length;
            Encoding.ASCII.GetBytes("ftypisom").CopyTo(payload, 4);
            var videoTex = SyntheticTexFactory.CreateVideoTexture(16, 16, payload);

            opens = 0;
            var video = PreviewService.LoadTexForTests(
                () => { opens++; return new MemoryStream(videoTex, writable: false); },
                localizer);

            Assert.Equal(1, opens);
            // 假载荷无法解首帧时退回视频贴图提示；无论封面是否成功，都不得为探测/封面再次 open。
            Assert.NotNull(video.Note);
        }
    }
}
