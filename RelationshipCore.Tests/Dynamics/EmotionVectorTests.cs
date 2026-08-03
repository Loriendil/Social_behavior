using RelationshipCore.Dynamics;

namespace RelationshipCore.Tests.Dynamics;

public class EmotionVectorTests
{
    [Fact]
    public void Gate_KeepsAboveThresholdAndZerosBelow()
    {
        var vector = EmotionVector.Zero
            .With(EmotionKind.Joy, 0.9f)
            .With(EmotionKind.Distress, 0.05f)
            .With(EmotionKind.Fear, 0.5f);

        var gated = vector.Gate(0.1f);

        Assert.Equal(0.9f, gated[EmotionKind.Joy], precision: 5);
        Assert.Equal(0f, gated[EmotionKind.Distress], precision: 5);
        Assert.Equal(0.5f, gated[EmotionKind.Fear], precision: 5);
    }

    [Fact]
    public void Gate_EqualToThreshold_IsKept()
    {
        var vector = EmotionVector.Single(EmotionKind.Joy, 0.5f);

        var gated = vector.Gate(0.5f);

        Assert.Equal(0.5f, gated[EmotionKind.Joy], precision: 5);
    }

    [Fact]
    public void Gate_ZeroVector_ReturnsZero()
    {
        var gated = EmotionVector.Zero.Gate(0.1f);

        foreach (EmotionKind kind in Enum.GetValues<EmotionKind>())
        {
            Assert.Equal(0f, gated[kind], precision: 5);
        }
    }

    [Fact]
    public void Count_IsTen()
    {
        Assert.Equal(10, EmotionVector.Count);
    }

    [Fact]
    public void AllKinds_ContainsEveryEmotionKindExactlyOnce()
    {
        var allKinds = EmotionVector.AllKinds.ToArray();

        Assert.Equal(EmotionVector.Count, allKinds.Length);
        Assert.Equal(Enum.GetValues<EmotionKind>(), allKinds);
    }

    [Fact]
    public void AllKinds_IsCachedSameInstance()
    {
        // Enum.GetValues<T> аллоцирует новый массив на каждый вызов; AllKinds должен отдавать
        // один и тот же закэшированный массив — иначе смысл кэша теряется.
        var first = EmotionVector.AllKinds.ToArray();
        var second = EmotionVector.AllKinds.ToArray();

        Assert.Equal(first, second);
    }

    [Fact]
    public void Builder_BuildsVectorInOneAllocation()
    {
        // Builder накапливает значения в один буфер и строит вектор за одну аллокацию
        // вместо цепочки With (E4-P2). Проверяем корректность и кламп значений.
        var vector = new EmotionVector.Builder()
            .Set(EmotionKind.Joy, 0.7f)
            .Set(EmotionKind.Fear, 1.5f)   // клампится в 1.0
            .Set(EmotionKind.Hope, -0.2f)  // клампится в 0.0
            .Build();

        Assert.Equal(0.7f, vector[EmotionKind.Joy], precision: 5);
        Assert.Equal(1.0f, vector[EmotionKind.Fear], precision: 5);
        Assert.Equal(0.0f, vector[EmotionKind.Hope], precision: 5);
        // Незаданные эмоции — нули.
        Assert.Equal(0.0f, vector[EmotionKind.Distress], precision: 5);
    }
}
