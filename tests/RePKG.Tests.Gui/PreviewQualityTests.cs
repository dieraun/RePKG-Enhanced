using System.Collections.Generic;
using RePKG.Application.Texture.Decoding;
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
    public void Auto_PicksLargestFittingLevelButNeverBlurrierThanMedium()
    {
        // A3：800x600 能装下的最大级别是 688x344（下标 3），但自适应不得比中质量更糊，
        // 中质量是下标 2（1376x688），所以最终选 2。
        Assert.Equal(2, MipmapSelectionPolicy.ChooseIndex(Levels, PreviewQualityMode.Auto, 800, 600));
    }

    [Fact]
    public void Auto_NeverGoesBlurrierThanMediumWhenNothingFits()
    {
        // A3：连最小级别都装不下时也不能退成「超快速」，最多退到中质量。
        Assert.Equal(2, MipmapSelectionPolicy.ChooseIndex(Levels, PreviewQualityMode.Auto, 120, 120));
    }

    [Fact]
    public void FixedTiers_MapToLargestMiddleAndSmallest()
    {
        Assert.Equal(0, MipmapSelectionPolicy.ChooseIndex(Levels, PreviewQualityMode.High, 800, 600));
        Assert.Equal(2, MipmapSelectionPolicy.ChooseIndex(Levels, PreviewQualityMode.Medium, 800, 600));
        Assert.Equal(4, MipmapSelectionPolicy.ChooseIndex(Levels, PreviewQualityMode.Fast, 800, 600));
    }

    [Fact]
    public void FixedTiers_IgnoreViewport()
    {
        Assert.Equal(4, MipmapSelectionPolicy.ChooseIndex(Levels, PreviewQualityMode.Fast, 0, 0));
        Assert.Equal(0, MipmapSelectionPolicy.ChooseIndex(Levels, PreviewQualityMode.Auto, 0, 0));
    }

    [Theory]
    [InlineData("auto", PreviewQualityMode.Auto)]
    [InlineData("HIGH", PreviewQualityMode.High)]
    [InlineData(" medium ", PreviewQualityMode.Medium)]
    [InlineData("fast", PreviewQualityMode.Fast)]
    // A3：缺失或非法值兜底为高质量（默认档位）。
    [InlineData("bogus", PreviewQualityMode.High)]
    [InlineData(null, PreviewQualityMode.High)]
    public void Parse_NormalizesSettingValue(string? value, PreviewQualityMode expected)
    {
        Assert.Equal(expected, MipmapSelectionPolicy.Parse(value));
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
            Assert.Equal(mode, MipmapSelectionPolicy.Parse(MipmapSelectionPolicy.ToSettingValue(mode)));
        }
    }

    [Fact]
    public void MaxDimensionForMode_ScalesOnlyLowerTiers()
    {
        Assert.Equal(0, MipmapSelectionPolicy.MaxDimensionForMode(PreviewQualityMode.Auto, 800, 600));
        Assert.Equal(0, MipmapSelectionPolicy.MaxDimensionForMode(PreviewQualityMode.High, 800, 600));
        Assert.Equal(1600, MipmapSelectionPolicy.MaxDimensionForMode(PreviewQualityMode.Medium, 800, 600));
        Assert.Equal(800, MipmapSelectionPolicy.MaxDimensionForMode(PreviewQualityMode.Fast, 800, 600));
    }
}
