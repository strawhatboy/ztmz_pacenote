using System.Globalization;
using Xunit;
using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public class VoiceCoverageTests
{
    [Theory]
    [InlineData(1f, 0f, 0f, .5f)]
    [InlineData(0f, 1f, 0f, .3f)]
    [InlineData(0f, 0f, 1f, .2f)]
    [InlineData(.5409f, .5265f, .5507f, .53854f)]
    public void WeightsCumulativeLevels(float simple, float normal, float complex, float expected) =>
        Assert.Equal(expected, new VoiceCoverage(simple, normal, complex).Ratio, 6);

    [Fact]
    public void OnlyCompletePackagesDisplayOneHundredPercent()
    {
        var partial = new VoiceCoverage(1f, 1f, .99999f);
        Assert.False(partial.IsComplete);
        Assert.Equal(99.9m.ToString(CultureInfo.CurrentCulture) + "%", partial.Percent);
        Assert.Equal(99.99m.ToString(CultureInfo.CurrentCulture) + "%", partial.ComplexPercent);
        var complete = new VoiceCoverage(1f, 1f, 1f);
        Assert.True(complete.IsComplete);
        Assert.Equal("100%", complete.Percent);
    }

    [Fact]
    public void HandlesInvalidCatalogValuesAndVerySmallPercentages()
    {
        var invalid = new VoiceCoverage(-1, float.NaN, float.PositiveInfinity);
        Assert.Equal("0%", invalid.Percent);
        Assert.False(invalid.IsComplete);
        Assert.Equal(new VoiceCoverage(1, 0, 0), new VoiceCoverage(2, 0, 0));
        Assert.StartsWith("<", new VoiceCoverage(0, 0, .00001f).Percent);
    }
}
