using RelationshipCore.Dynamics;

namespace RelationshipCore.Tests.Dynamics;

/// <summary>FloatRange (Hunyuan B4, TASK_cleanup_pre_stageC_rev1.md §2.5): страж контракта диапазона.</summary>
public class FloatRangeTests
{
    [Fact]
    public void Constructor_MinGreaterThanMax_Throws()
    {
        Assert.Throws<ArgumentException>(() => new FloatRange(0.5f, -0.5f));
    }

    [Theory]
    [InlineData(float.NaN, 1f)]
    [InlineData(0f, float.NaN)]
    [InlineData(float.NegativeInfinity, 1f)]
    [InlineData(0f, float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity, float.PositiveInfinity)]
    public void Constructor_NonFiniteBoundary_Throws(float min, float max)
    {
        // C10 аудита: NaN и ±∞ отклоняются до сравнения границ, а не проходят молча.
        Assert.Throws<ArgumentOutOfRangeException>(() => new FloatRange(min, max));
    }

    [Fact]
    public void Constructor_ValidRange_Works()
    {
        var range = new FloatRange(-0.5f, 0.5f);
        Assert.True(range.Contains(0f));
        Assert.False(range.Contains(0.6f));
    }

    [Fact]
    public void AtMost_SignedRange_IncludesNegatives_DocumentedTrap()
    {
        // Документированная ловушка: AtMost = [-1, max] — для измерений [0,1]
        // (familiarity/solidarity) не применять. Тест фиксирует текущую семантику,
        // чтобы будущая правка знака была осознанной.
        var range = FloatRange.AtMost(0.5f);
        Assert.True(range.Contains(-0.9f));
        Assert.False(range.Contains(0.6f));
    }
}
