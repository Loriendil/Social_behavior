using RelationshipCore.Dynamics;
using RelationshipCore.Dynamics.Rules;

namespace RelationshipCore.Tests.Dynamics;

public class DecayRulesTests
{
    [Fact]
    public void Decay_AppliesExponentialFormula()
    {
        var emotions = EmotionVector.Single(EmotionKind.Joy, 1f);

        var decayed = DecayRules.Decay(emotions, deltaTime: 1f);

        FloatAssert.Approximately(MathF.Exp(-0.1f), decayed[EmotionKind.Joy]);
    }

    [Fact]
    public void Decay_AtZeroTime_LeavesEmotionsUnchanged()
    {
        var emotions = EmotionVector.Single(EmotionKind.Joy, 0.5f);

        var decayed = DecayRules.Decay(emotions, deltaTime: 0f);

        FloatAssert.Approximately(0.5f, decayed[EmotionKind.Joy]);
    }

    [Fact]
    public void Merge_TakesComponentwiseMaximum()
    {
        var decayedOld = EmotionVector.Single(EmotionKind.Joy, 0.2f).With(EmotionKind.Fear, 0.6f);
        var trigger = EmotionVector.Single(EmotionKind.Joy, 0.5f).With(EmotionKind.Fear, 0.1f);

        var merged = DecayRules.Merge(decayedOld, trigger);

        FloatAssert.Approximately(0.5f, merged[EmotionKind.Joy]);
        FloatAssert.Approximately(0.6f, merged[EmotionKind.Fear]);
    }

    [Fact]
    public void Decay_ResultUnchanged()
    {
        // Реперный набор: ноль, середина, край [0,1] с положительным, нулевым и отрицательным dt.
        var emotions = EmotionVector.Single(EmotionKind.Joy, 0f)
            .With(EmotionKind.Distress, 0.5f)
            .With(EmotionKind.Fear, 1f);

        float factorFor2 = MathF.Exp(-0.2f);
        var after2 = DecayRules.Decay(emotions, deltaTime: 2f);
        Assert.Equal(0f, after2[EmotionKind.Joy]);
        Assert.Equal(0.5f * factorFor2, after2[EmotionKind.Distress]);
        Assert.Equal(1f * factorFor2, after2[EmotionKind.Fear]);

        var after0 = DecayRules.Decay(emotions, deltaTime: 0f);
        Assert.Equal(0f, after0[EmotionKind.Joy]);
        Assert.Equal(0.5f, after0[EmotionKind.Distress]);
        Assert.Equal(1f, after0[EmotionKind.Fear]);

        float factorForNegative = MathF.Exp(0.1f);
        var afterNegative = DecayRules.Decay(emotions, deltaTime: -1f);
        Assert.Equal(0f, afterNegative[EmotionKind.Joy]);
        Assert.Equal(MathF.Min(0.5f * factorForNegative, 1f), afterNegative[EmotionKind.Distress]);
        Assert.Equal(1f, afterNegative[EmotionKind.Fear]);
    }

    [Fact]
    public void Merge_ResultUnchanged()
    {
        var decayedOld = EmotionVector.Single(EmotionKind.Joy, 0.2f)
            .With(EmotionKind.Fear, 0.6f)
            .With(EmotionKind.Distress, 0f);
        var trigger = EmotionVector.Single(EmotionKind.Joy, 0.5f)
            .With(EmotionKind.Fear, 0.1f)
            .With(EmotionKind.Distress, 0.3f);

        var merged = DecayRules.Merge(decayedOld, trigger);

        Assert.Equal(0.5f, merged[EmotionKind.Joy]);
        Assert.Equal(0.6f, merged[EmotionKind.Fear]);
        Assert.Equal(0.3f, merged[EmotionKind.Distress]);
    }
}
