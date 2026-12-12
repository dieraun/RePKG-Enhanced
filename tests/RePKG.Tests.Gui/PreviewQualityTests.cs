using RePKG.Gui.Services;
using Xunit;

namespace RePKG.Tests.Gui;

public sealed class PreviewQualityTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 4096)]
    [InlineData(2, 2048)]
    [InlineData(-1, 0)]
    [InlineData(7, 0)]
    public void MaxDimensionForQuality_MapsTiersAndFallsBackToOriginal(int quality, int expected)
    {
        Assert.Equal(expected, PreviewService.MaxDimensionForQuality(quality));
    }
}
