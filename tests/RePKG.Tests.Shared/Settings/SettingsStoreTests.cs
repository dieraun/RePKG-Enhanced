// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 设置持久化测试：往返读写、损坏文件容错、语言解析优先级、内存模式不落盘。

using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using RePKG.Shared.Catalog;
using RePKG.Shared.Export;
using RePKG.Shared.Localization;
using RePKG.Shared.Settings;
using RePKG.TestSupport;
using Xunit;

namespace RePKG.Tests.Shared.Settings
{
    public sealed class SettingsStoreTests : IDisposable
    {
        private readonly string _root;

        public SettingsStoreTests()
        {
            _root = SyntheticPkgFactory.CreateWorkDirectory("settings");
        }

        public void Dispose() => SyntheticPkgFactory.TryDeleteDirectory(_root);

        private string SettingsPath => Path.Combine(_root, "settings.json");

        // 设置文件带 // 注释，测试里解析也要跳过注释。
        private static readonly JsonDocumentOptions Lenient = new()
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        [Fact]
        public void Save_WritesReadableCommentsAndStillLoadsBack()
        {
            var store = new SettingsStore(SettingsPath);

            Assert.True(store.Save(new AppSettings { ConversionFrameRate = 45, ConversionOutputDirectory = @"D:\输出" }));

            var text = File.ReadAllText(SettingsPath);

            Assert.Contains("// RePKG-Enhanced 设置文件", text);
            Assert.Contains("// 转换帧率", text);
            Assert.Contains(@"""D:\\输出""", text);

            var loaded = new SettingsStore(SettingsPath).Load();

            Assert.Equal(45, loaded.ConversionFrameRate);
            Assert.Equal(@"D:\输出", loaded.ConversionOutputDirectory);
        }

        [Fact]
        public void Load_HandEditedFileWithCommentsAndTrailingComma_StillWorks()
        {
            File.WriteAllText(
                SettingsPath,
                """
                // 我自己改的
                {
                  "version": 7, // 版本
                  "conversionQuality": 6,
                  "conversionFrameFitMode": "crop",
                }
                """);

            var loaded = new SettingsStore(SettingsPath).Load();

            Assert.Equal(6, loaded.ConversionQuality);
            Assert.Equal("crop", loaded.ConversionFrameFitMode);
        }

        [Fact]
        public void SaveThenLoad_RoundTripsLanguage()
        {
            var store = new SettingsStore(SettingsPath);

            Assert.False(store.Exists);
            Assert.True(store.Save(new AppSettings { Language = AppLanguage.English }));
            Assert.True(store.Exists);

            var loaded = new SettingsStore(SettingsPath).Load();
            Assert.Equal(AppLanguage.English, loaded.Language);
        }

        [Fact]
        public void Load_MissingFileReturnsDefaults()
        {
            var loaded = new SettingsStore(SettingsPath).Load();

            Assert.Equal(AppLanguage.System, loaded.Language);
        }

        [Fact]
        public void Load_CorruptFileReturnsDefaults()
        {
            File.WriteAllText(SettingsPath, "{ this is not json");

            var loaded = new SettingsStore(SettingsPath).Load();

            Assert.Equal(AppLanguage.System, loaded.Language);
        }

        [Fact]
        public void Save_OverwritesPreviousValue()
        {
            var store = new SettingsStore(SettingsPath);

            store.Save(new AppSettings { Language = AppLanguage.Chinese });
            store.Save(new AppSettings { Language = AppLanguage.English });

            Assert.Equal(AppLanguage.English, store.Load().Language);
        }

        [Fact]
        public void InMemory_NeverTouchesDisk()
        {
            var store = SettingsStore.InMemory();

            Assert.False(store.Save(new AppSettings { Language = AppLanguage.Chinese }));
            Assert.False(store.Exists);
            Assert.Equal(AppLanguage.System, store.Load().Language);
        }

        [Fact]
        public void LanguageResolver_PrefersCommandLineThenEnvironmentThenSettingsThenSystem()
        {
            var store = new SettingsStore(SettingsPath);
            store.Save(new AppSettings { Language = AppLanguage.Chinese });

            // InvariantGlobalization 下无法 new CultureInfo("zh-CN")，用 InvariantCulture 代表"系统给了非中文"
            var invariant = CultureInfo.InvariantCulture;

            var fromSettings = LanguageResolver.Resolve(null, store, null, invariant);
            Assert.Equal(AppLanguage.Chinese, fromSettings);

            var fromEnvironment = LanguageResolver.Resolve(null, store, "en", invariant);
            Assert.Equal(AppLanguage.English, fromEnvironment);

            var fromCommandLine = LanguageResolver.Resolve("en", store, "zh", invariant);
            Assert.Equal(AppLanguage.English, fromCommandLine);

            var fromSystem = LanguageResolver.Resolve(null, null, null, invariant);
            Assert.Equal(AppLanguage.English, fromSystem);
        }

        [Fact]
        public void Save_WritesCurrentVersionAndPreviewDefault()
        {
            var store = new SettingsStore(SettingsPath);

            Assert.True(store.Save(new AppSettings()));

            using (var document = JsonDocument.Parse(File.ReadAllText(SettingsPath), Lenient))
            {
                var root = document.RootElement;

                Assert.Equal(SettingsStore.CurrentVersion, root.GetProperty("version").GetInt32());
                Assert.Equal(TexLimits.DefaultMegabytes, root.GetProperty("previewMaxMegabytes").GetInt32());
            }

            Assert.Equal(TexLimits.DefaultMegabytes, store.Load().PreviewMaxMegabytes);
        }

        [Fact]
        public void SaveThenLoad_RoundTripsEntryConcurrency()
        {
            var store = new SettingsStore(SettingsPath);

            store.Save(new AppSettings { EntryConcurrency = 3 });

            Assert.Equal(3, store.Load().EntryConcurrency);
        }

        [Fact]
        public void EntryConcurrency_IsClampedToFour()
        {
            var store = new SettingsStore(SettingsPath);

            store.Save(new AppSettings { EntryConcurrency = 99 });

            Assert.Equal(4, store.Load().EntryConcurrency);
        }

        [Fact]
        public void SaveThenLoad_RoundTripsConversionSettings()
        {
            var store = new SettingsStore(SettingsPath);

            store.Save(new AppSettings
            {
                ConversionQuality = 2,
                ConversionFrameRate = 24,
                ConversionGifDelayMilliseconds = 160,
                ConversionOutputDirectory = @"D:\out"
            });

            var loaded = new SettingsStore(SettingsPath).Load();

            Assert.Equal(2, loaded.ConversionQuality);
            Assert.Equal(24, loaded.ConversionFrameRate);
            Assert.Equal(160, loaded.ConversionGifDelayMilliseconds);
            Assert.Equal(@"D:\out", loaded.ConversionOutputDirectory);
        }

        [Fact]
        public void ConversionSettings_AreClamped()
        {
            var store = new SettingsStore(SettingsPath);

            store.Save(new AppSettings
            {
                ConversionQuality = 9,
                ConversionFrameRate = 999,
                ConversionGifDelayMilliseconds = 1
            });

            var loaded = store.Load();

            Assert.Equal(8, loaded.ConversionQuality);
            Assert.Equal(120, loaded.ConversionFrameRate);
            Assert.Equal(20, loaded.ConversionGifDelayMilliseconds);
        }

        [Fact]
        public void Load_LegacyVersionTwoWithoutPreviewKey_FallsBackToDefault()
        {
            File.WriteAllText(
                SettingsPath,
                """{"version":2,"language":"en","texMaxEntryMegabytes":8192}""");

            var loaded = new SettingsStore(SettingsPath).Load();

            Assert.Equal(TexLimits.DefaultMegabytes, loaded.PreviewMaxMegabytes);
            // CLI 仍允许 8192：设置文件层不按 GUI 硬顶裁剪。
            Assert.Equal(TexLimits.MaximumMegabytes, loaded.TexMaxEntryMegabytes);
        }

        [Fact]
        public void Load_LegacyVersionTwo_ChainsThroughCurrentVersionWithoutLosingValues()
        {
            File.WriteAllText(
                SettingsPath,
                """
                {
                  "version": 2,
                  "language": "en",
                  "defaultSelection": "media",
                  "includeMaterialJson": true,
                  "texMaxEntryMegabytes": 8192,
                  "concurrency": 3,
                  "pngCompressionLevel": 9,
                  "fastMode": true
                }
                """);

            var store = new SettingsStore(SettingsPath);
            var loaded = store.Load();

            Assert.Equal(AppLanguage.English, loaded.Language);
            Assert.Equal(DefaultSelectionMode.Recommended, loaded.DefaultSelection);
            Assert.True(loaded.IncludeMaterialJson);
            Assert.Equal(TexLimits.MaximumMegabytes, loaded.TexMaxEntryMegabytes);
            Assert.Equal(Math.Min(3, Environment.ProcessorCount), loaded.Concurrency);
            Assert.Equal(9, loaded.PngCompressionLevel);
            Assert.True(loaded.FastMode);
            Assert.Equal(TexLimits.DefaultMegabytes, loaded.PreviewMaxMegabytes);
            Assert.Equal(1, loaded.EntryConcurrency);
            Assert.Equal(4, loaded.ConversionQuality);
            Assert.True(loaded.AutoCheckUpdate);
            Assert.False(loaded.AutoCheckUpdateDone);

            Assert.True(store.Save(loaded));
            var reloaded = store.Load();

            Assert.Equal(AppLanguage.English, reloaded.Language);
            Assert.Equal(DefaultSelectionMode.Recommended, reloaded.DefaultSelection);
            Assert.True(reloaded.IncludeMaterialJson);
            Assert.Equal(TexLimits.MaximumMegabytes, reloaded.TexMaxEntryMegabytes);
            Assert.Equal(Math.Min(3, Environment.ProcessorCount), reloaded.Concurrency);
            Assert.Equal(9, reloaded.PngCompressionLevel);
            Assert.True(reloaded.FastMode);
            Assert.True(reloaded.AutoCheckUpdate);

            using var document = JsonDocument.Parse(File.ReadAllText(SettingsPath), Lenient);
            Assert.Equal(SettingsStore.CurrentVersion, document.RootElement.GetProperty("version").GetInt32());
        }

        [Fact]
        public void AutoCheckUpdate_DefaultsToTrue_AndDoneMarkerRoundTrips()
        {
            File.WriteAllText(SettingsPath, """{"version":5,"language":"en"}""");

            var loaded = new SettingsStore(SettingsPath).Load();

            Assert.True(loaded.AutoCheckUpdate);
            Assert.False(loaded.AutoCheckUpdateDone);

            loaded.AutoCheckUpdate = false;
            loaded.AutoCheckUpdateDone = true;
            Assert.True(new SettingsStore(SettingsPath).Save(loaded));

            var reloaded = new SettingsStore(SettingsPath).Load();
            Assert.False(reloaded.AutoCheckUpdate);
            Assert.True(reloaded.AutoCheckUpdateDone);
        }

        [Fact]
        public void Save_ClampsPreviewToGuiMaximum_ButKeepsCliTexLimit()
        {
            var store = new SettingsStore(SettingsPath);

            store.Save(new AppSettings
            {
                PreviewMaxMegabytes = 4096,
                TexMaxEntryMegabytes = TexLimits.MaximumMegabytes
            });

            var loaded = new SettingsStore(SettingsPath).Load();

            Assert.Equal(TexLimits.GuiMaximumMegabytes, loaded.PreviewMaxMegabytes);
            Assert.Equal(TexLimits.MaximumMegabytes, loaded.TexMaxEntryMegabytes);
        }

        [Theory]
        [InlineData(0, 6)]
        [InlineData(1, 4)]
        [InlineData(2, 2)]
        public void Load_LegacyVersionSixQuality_IsRemappedToNineTierScale(int legacy, int expected)
        {
            // v4.1.0 的 3 档：0 高 / 1 中 / 2 低。升到 v7 后同一数值含义变了，必须重映射，
            // 否则老用户选的「高」会变成新的「最低」。
            File.WriteAllText(
                SettingsPath,
                """
                {
                  "version": 6,
                  "conversionQuality": %LEGACY%
                }
                """.Replace("%LEGACY%", legacy.ToString(CultureInfo.InvariantCulture)));

            var loaded = new SettingsStore(SettingsPath).Load();

            Assert.Equal(expected, loaded.ConversionQuality);
        }

        [Fact]
        public void Load_VersionSeven_DoesNotRemapQualityTwice()
        {
            // 已经是 v7 的文件再打开一次，质量不能被迁移链再改一遍。
            File.WriteAllText(
                SettingsPath,
                """
                {
                  "version": 7,
                  "conversionQuality": 2,
                  "conversionFrameFitMode": "crop"
                }
                """);

            var loaded = new SettingsStore(SettingsPath).Load();

            Assert.Equal(2, loaded.ConversionQuality);
            Assert.Equal("crop", loaded.ConversionFrameFitMode);
        }

        [Fact]
        public void Load_UnknownFrameFitMode_FallsBackToPad()
        {
            File.WriteAllText(
                SettingsPath,
                """
                {
                  "version": 7,
                  "conversionFrameFitMode": "Stretch"
                }
                """);

            var loaded = new SettingsStore(SettingsPath).Load();

            Assert.Equal("pad", loaded.ConversionFrameFitMode);
        }

        [Fact]
        public void Load_LegacyVersionThreeWithoutNewKeys_UsesDefaultsAndSavesCurrentVersion()
        {
            // 模拟 v3 时代的 settings.json：没有 4.1 新增的转换键，还带一个已废弃的键。
            File.WriteAllText(
                SettingsPath,
                """
                {
                  "version": 3,
                  "language": "en",
                  "defaultSelection": "media",
                  "concurrency": 3,
                  "removedOption": true
                }
                """);

            var store = new SettingsStore(SettingsPath);
            var loaded = store.Load();

            Assert.Equal(AppLanguage.English, loaded.Language);
            Assert.Equal(DefaultSelectionMode.Recommended, loaded.DefaultSelection);
            Assert.Equal(1000, loaded.ConversionImageHoldMilliseconds);
            Assert.Equal(1, loaded.ConversionLoopCount);
            Assert.Equal(string.Empty, loaded.ConversionVideoEncoder);
            Assert.Equal(4, loaded.ConversionQuality);

            Assert.True(store.Save(loaded));

            using var document = JsonDocument.Parse(File.ReadAllText(SettingsPath), Lenient);
            Assert.Equal(SettingsStore.CurrentVersion, document.RootElement.GetProperty("version").GetInt32());
            Assert.Equal(AppLanguage.English, new SettingsStore(SettingsPath).Load().Language);
        }
    }
}
