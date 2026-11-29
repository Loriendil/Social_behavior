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
