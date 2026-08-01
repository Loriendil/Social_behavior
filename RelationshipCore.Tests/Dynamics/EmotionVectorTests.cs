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
}
