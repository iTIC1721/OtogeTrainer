using OtogeTrainer.Core.Playback;
using Xunit;

namespace OtogeTrainer.Core.Tests;

public sealed class SeekLeadInRulesTests
{
    [Theory]
    [InlineData("mov,mp4,m4a,3gp,3g2,mj2", 60.0)]
    [InlineData("mkv", 30.0)]
    [InlineData(null, 60.0)]
    public void 목차가_있는_형식은_앞당기지_않는다(string? format, double? fps)
        => Assert.Equal(0, SeekLeadInRules.For(format, fps));

    [Theory]
    [InlineData(60.0)]
    [InlineData(59.94)]
    [InlineData(30.0)]
    [InlineData(29.97)]
    [InlineData(null)]
    public void TS_는_기본_키프레임_간격보다_앞에서_시작한다(double? fps)
        => Assert.True(SeekLeadInRules.For("mpegts", fps) > 250 / (fps ?? 30));

    [Theory]
    [InlineData(240.0, 5)]
    [InlineData(5.0, 15)]
    [InlineData(0.0, 10)]
    public void 너무_짧거나_길지_않다(double fps, double expected)
        => Assert.Equal(expected, SeekLeadInRules.For("mpegts", fps));
}
