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
    public void PreviewQuality_RoundTripsAndClampsToKnownTiers()
    {
        var path = Path.Combine(_root, "settings.json");
        var store = new SettingsStore(path);

        Assert.True(store.Save(new AppSettings {PreviewQuality = 9}));
        Assert.Equal(2, store.Load().PreviewQuality);
        Assert.Contains("\"previewQuality\"", File.ReadAllText(path));

        Assert.True(store.Save(new AppSettings {PreviewQuality = 1}));
        Assert.Equal(1, store.Load().PreviewQuality);
    }
}
