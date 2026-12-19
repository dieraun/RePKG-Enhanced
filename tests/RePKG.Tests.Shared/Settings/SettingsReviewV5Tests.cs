using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using RePKG.Shared.Catalog;
using RePKG.Shared.Export;
using RePKG.Shared.Localization;
using RePKG.Shared.Settings;
using Xunit;

namespace RePKG.Tests.Shared.Settings
{
    /// <summary>v5.0.0 审查修复回归：AppSettings.Clone 全属性、Save/Load 全属性、非对象 JSON 启动安全。</summary>
    public sealed class SettingsReviewV5Tests : IDisposable
    {
        private readonly string _dir;

        public SettingsReviewV5Tests()
        {
            _dir = Path.Combine(Path.GetTempPath(), "repkg-settings-v5-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_dir))
                    Directory.Delete(_dir, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        private static List<PropertyInfo> WritableProperties()
            => typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(property => property.CanRead && property.CanWrite)
                .OrderBy(property => property.Name, StringComparer.Ordinal)
                .ToList();

        private static object CreateNonDefault(Type type, object? defaultValue, string propertyName)
        {
            if (type == typeof(bool))
                return !(bool)defaultValue!;

            if (type == typeof(int))
                return (int)defaultValue! + 7;

            if (type == typeof(double))
                return (double)defaultValue! + 11.5d;

            if (type == typeof(string))
            {
                var text = (string?)defaultValue ?? string.Empty;
                return string.IsNullOrEmpty(text) ? "custom-value" : text + "-custom";
            }

            if (type == typeof(List<string>))
                return new List<string> { "D:\\custom-one", "D:\\custom-two" };

            if (type.IsEnum)
            {
                foreach (var candidate in Enum.GetValues(type))
                {
                    if (!Equals(candidate, defaultValue))
                        return candidate!;
                }
            }

            throw new InvalidOperationException(
                "AppSettings 新增了属性 " + propertyName + "（类型 " + type.Name + "）：请同步更新克隆/往返测试。");
        }

        private static void AssertPropertyValuesEqual(object expected, object actual)
        {
            foreach (var property in WritableProperties())
            {
                var left = property.GetValue(expected);
                var right = property.GetValue(actual);

                if (left is IEnumerable leftSequence && left is not string)
                {
                    Assert.Equal(leftSequence.Cast<object?>(), ((IEnumerable)right!).Cast<object?>());
                }
                else
                {
                    Assert.True(Equals(left, right),
                        property.Name + " 不一致：期望 " + (left ?? "null") + "，实际 " + (right ?? "null"));
                }
            }
        }

        [Fact]
        public void Clone_CopiesEveryPublicWritableProperty_WhenAllAreNonDefault()
        {
            var defaults = new AppSettings();
            var source = new AppSettings();
            var properties = WritableProperties();

            Assert.Contains(properties, property => property.Name == nameof(AppSettings.ConversionFrameFitMode));

            foreach (var property in properties)
            {
                var original = property.GetValue(defaults);
                var nonDefault = CreateNonDefault(property.PropertyType, original, property.Name);
                property.SetValue(source, nonDefault);
            }

            var clone = source.Clone();

            AssertPropertyValuesEqual(source, clone);
            // 防御性拷贝：修改克隆的 RecentDirectories 不影响原对象。
            clone.RecentDirectories.Clear();
            Assert.NotEmpty(source.RecentDirectories);

            // 直接点名 B2 的最小复现，避免反射辅助本身掩盖问题。
            var crop = new AppSettings { ConversionFrameFitMode = "crop" }.Clone();
            Assert.Equal("crop", crop.ConversionFrameFitMode);
        }

        [Fact]
        public void SaveThenLoad_RoundTripsEveryPublicWritableProperty()
        {
            var path = Path.Combine(_dir, "roundtrip", "settings.json");
            var store = new SettingsStore(path);
            var source = new AppSettings
            {
                Language = AppLanguage.English,
                DefaultSelection = DefaultSelectionMode.Media,
                IncludeMaterialJson = true,
                TexMaxEntryMegabytes = 512,
                PreviewMaxMegabytes = 256,
                PreviewQualityMode = "auto",
                Concurrency = Math.Min(2, Math.Max(1, Environment.ProcessorCount)),
                EntryConcurrency = 2,
                CopyBufferMegabytes = 4,
                PngCompressionLevel = 9,
                ConversionQuality = 7,
                ConversionFrameFitMode = "crop",
                ConversionFrameRate = 60,
                ConversionGifDelayMilliseconds = 80,
                ConversionImageHoldMilliseconds = 250,
                ConversionLoopCount = 3,
                ConversionVideoEncoder = "libopenh264",
                ConversionCompatibilityMode = true,
                ConversionOutputDirectory = Path.Combine(_dir, "convert-out"),
                AutoCheckUpdate = false,
                AutoCheckUpdateDone = true,
                FastMode = true,
                ComposeMp4 = true,
                PackagePaneWidth = 333.5,
                EntryPaneWidth = 700.5,
                PreviewPaneWidth = 444.5,
                RecentDirectories = new List<string> { "D:\\alpha", "D:\\beta" }
            };

            var expected = source.Clone().Normalize();

            Assert.True(store.Save(source), "保存设置应成功");
            var loaded = store.Load();

            AssertPropertyValuesEqual(expected, loaded);
            Assert.Equal("crop", loaded.ConversionFrameFitMode);
        }

        [Theory]
        [InlineData("[]")]
        [InlineData("null")]
        [InlineData("\"x\"")]
        [InlineData("123")]
        [InlineData("true")]
        [InlineData("{}")]
        public void Load_LegalJsonThatIsNotAConfigurationObject_FallsBackToDefaults(string json)
        {
            var path = Path.Combine(_dir, "non-object-" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(path, json);

            var loaded = new SettingsStore(path).Load();

            var defaults = new AppSettings();
            AssertPropertyValuesEqual(defaults, loaded);
        }
    }
}
