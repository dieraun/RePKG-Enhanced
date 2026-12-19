using System;
using RePKG.Application.Texture;
using RePKG.Application.Texture.Decoding;
using RePKG.Gui.Localization;
using RePKG.Gui.Services;
using RePKG.Shared.Diagnostics;
using RePKG.Shared.Localization;
using Xunit;

namespace RePKG.Tests.Gui
{
    /// <summary>Phase 3：每个 TexErrorCode 对应独立原因且中英文都有解释文案；预算常量统一口径。</summary>
    public sealed class RefactorPhase3Tests
    {
        private static Localizer CreateLocalizer(AppLanguage language)
        {
            var localizer = new Localizer(language: language);
            GuiCatalogKeys.Ensure(localizer.Catalog);
            return localizer;
        }

        [Fact]
        public void EveryErrorReason_HasLocalizedExplanationInChineseAndEnglish()
        {
            var zh = CreateLocalizer(AppLanguage.Chinese);
            var en = CreateLocalizer(AppLanguage.English);
            foreach (ErrorReason reason in Enum.GetValues<ErrorReason>())
            {
                var key = "gui.why." + ErrorExplainer.ToKey(reason);
                Assert.NotEqual(key, zh.Get(key));
                Assert.NotEqual(key, en.Get(key));
                Assert.NotEqual(zh.Get(key), en.Get(key));
            }

            foreach (var code in Enum.GetValues<TexErrorCode>())
            {
                var key = "gui.why." + ErrorExplainer.ToKey(ErrorExplainer.ForTexError(code));
                Assert.NotEqual("gui.why.unknown", key);
                Assert.NotEqual(key, zh.Get(key));
            }
        }

        [Fact]
        public void PreviewAndMediaBudgets_UseSharedTexDecodeBudgetValues()
        {
            const long mib = 1024L * 1024L;
            Assert.Equal(512 * mib, TexDecodeBudget.PreviewDecodeBytes);
            Assert.Equal(512 * mib, TexDecodeBudget.MediaPreviewMaxBytes);
            Assert.Equal(TimeSpan.FromSeconds(30), TexDecodeBudget.MediaPreviewTimeout);
            Assert.Equal(TexDecodeBudget.PreviewDecodeBytes, PreviewService.PreviewDecodeBudgetBytes);
            Assert.Equal(TexDecodeBudget.MediaPreviewMaxBytes, PreviewService.MaxMediaBytes);
            Assert.Equal(TexDecodeBudget.MediaPreviewTimeout, PreviewService.MediaTimeout);
        }
    }
}
