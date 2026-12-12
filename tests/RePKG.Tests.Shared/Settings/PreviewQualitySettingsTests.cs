using System;
using System.IO;
using RePKG.Shared.Settings;
using Xunit;

namespace RePKG.Tests.Shared.Settings;

public sealed class PreviewQualitySettingsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(),
        "repkg-preview-quality-" + Guid.NewGuid().ToString("N"));

    public PreviewQualitySettingsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void PreviewQualityMode_RoundTripsAndRejectsUnknownValues()
    {
        var path = Path.Combine(_root, "settings.json");
        var store = new SettingsStore(path);

        Assert.True(store.Save(new AppSettings {PreviewQualityMode = "fast"}));
        Assert.Equal("fast", store.Load().PreviewQualityMode);
        Assert.Contains("\"previewQualityMode\"", File.ReadAllText(path));

        // A3：非法值兜底改为高质量（默认档位），不再是自适应。
        Assert.True(store.Save(new AppSettings {PreviewQualityMode = "Bogus"}));
        Assert.Equal("high", store.Load().PreviewQualityMode);

        // 显式写 auto 仍要原样保留，不能被兜底逻辑改写。
        Assert.True(store.Save(new AppSettings {PreviewQualityMode = "auto"}));
        Assert.Equal("auto", store.Load().PreviewQualityMode);
    }

    [Fact]
    public void LegacyIntegerPreviewQualityKey_IsIgnoredAndFallsBackToHigh()
    {
        var path = Path.Combine(_root, "settings.json");
        File.WriteAllText(path, """
        {
          "version": 6,
          "previewQuality": 2,
          "language": "zh"
        }
        """);

        var loaded = new SettingsStore(path).Load();

        // A3：旧的 int 三档键不再识别，缺失键走默认值 high。
        Assert.Equal("high", loaded.PreviewQualityMode);
    }
}
