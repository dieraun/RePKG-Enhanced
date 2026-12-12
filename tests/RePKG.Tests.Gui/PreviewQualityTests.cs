using System.Collections.Generic;
using RePKG.Gui.Services;
using Xunit;

namespace RePKG.Tests.Gui;

public sealed class PreviewQualityTests
{
    private static readonly PreviewMipmapSize[] Levels =
    {
        new(5504, 2752),
        new(2752, 1376),
        new(1376, 688),
        new(688, 344),
        new(344, 172)
    };

    [Fact]
    public void Auto_PicksLargestLevelWithinOneAndHalfTimesViewport()
    {
        // 800x600 的 1.5 倍是 1200x900：1376x688 超宽被排除，应选 688x344。
        Assert.Equal(3, PreviewMipmapPlanner.ChooseIndex(Levels, PreviewQualityMode.Auto, 800, 600));
    }

    [Fact]
    public void Auto_FallsBackToSmallestLevelWhenNoneFits()
    {
        Assert.Equal(Levels.Length - 1,
            PreviewMipmapPlanner.ChooseIndex(Levels, PreviewQualityMode.Auto, 120, 120));
    }

    [Fact]
    public void FixedTiers_MapToLargestMiddleAndSmallest()
    {
        Assert.Equal(0, PreviewMipmapPlanner.ChooseIndex(Levels, PreviewQualityMode.High, 800, 600));
        Assert.Equal(2, PreviewMipmapPlanner.ChooseIndex(Levels, PreviewQualityMode.Medium, 800, 600));
        Assert.Equal(4, PreviewMipmapPlanner.ChooseIndex(Levels, PreviewQualityMode.Fast, 800, 600));
    }

    [Fact]
    public void FixedTiers_IgnoreViewport()
    {
        Assert.Equal(4, PreviewMipmapPlanner.ChooseIndex(Levels, PreviewQualityMode.Fast, 0, 0));
        Assert.Equal(0, PreviewMipmapPlanner.ChooseIndex(Levels, PreviewQualityMode.Auto, 0, 0));
    }

    [Theory]
    [InlineData("auto", PreviewQualityMode.Auto)]
    [InlineData("HIGH", PreviewQualityMode.High)]
    [InlineData(" medium ", PreviewQualityMode.Medium)]
    [InlineData("fast", PreviewQualityMode.Fast)]
    [InlineData("bogus", PreviewQualityMode.Auto)]
    [InlineData(null, PreviewQualityMode.Auto)]
    public void Parse_NormalizesSettingValue(string? value, PreviewQualityMode expected)
    {
        Assert.Equal(expected, PreviewMipmapPlanner.Parse(value));
    }

    [Fact]
    public void ToSettingValue_RoundTripsEveryTier()
    {
        foreach (var mode in new[]
                 {
                     PreviewQualityMode.Auto, PreviewQualityMode.High, PreviewQualityMode.Medium,
                     PreviewQualityMode.Fast
                 })
        {
            Assert.Equal(mode, PreviewMipmapPlanner.Parse(PreviewMipmapPlanner.ToSettingValue(mode)));
        }
    }

    [Fact]
    public void MaxDimensionForMode_ScalesOnlyLowerTiers()
    {
        Assert.Equal(0, PreviewMipmapPlanner.MaxDimensionForMode(PreviewQualityMode.Auto, 800, 600));
        Assert.Equal(0, PreviewMipmapPlanner.MaxDimensionForMode(PreviewQualityMode.High, 800, 600));
        Assert.Equal(1600, PreviewMipmapPlanner.MaxDimensionForMode(PreviewQualityMode.Medium, 800, 600));
        Assert.Equal(800, PreviewMipmapPlanner.MaxDimensionForMode(PreviewQualityMode.Fast, 800, 600));
    }
}
