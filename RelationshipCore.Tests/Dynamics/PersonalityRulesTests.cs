using RelationshipCore.Dynamics;
using RelationshipCore.Dynamics.Rules;

namespace RelationshipCore.Tests.Dynamics;

public class PersonalityRulesTests
{
    [Fact]
    public void Modulate_NeutralPersonality_LeavesStimulusUnchanged()
    {
        var stimulus = EmotionVector.Single(EmotionKind.Joy, 0.4f);

        var modulated = PersonalityRules.Modulate(Personality.Neutral, stimulus);

        FloatAssert.Approximately(0.4f, modulated[EmotionKind.Joy]);
    }

    [Fact]
    public void Modulate_MaxExtraversion_AmplifiesJoyByHalf()
    {
        var stimulus = EmotionVector.Single(EmotionKind.Joy, 0.4f);
        var personality = new Personality(extraversion: 1f, neuroticism: 0f);

        var modulated = PersonalityRules.Modulate(personality, stimulus);

        FloatAssert.Approximately(0.6f, modulated[EmotionKind.Joy]);
    }

    [Fact]
    public void Modulate_MinExtraversion_DampensJoyByHalf()
    {
        var stimulus = EmotionVector.Single(EmotionKind.Joy, 0.4f);
        var personality = new Personality(extraversion: -1f, neuroticism: 0f);

        var modulated = PersonalityRules.Modulate(personality, stimulus);

        FloatAssert.Approximately(0.2f, modulated[EmotionKind.Joy]);
    }

    [Fact]
    public void Modulate_MaxNeuroticism_AmplifiesDistressByHalf()
    {
        var stimulus = EmotionVector.Single(EmotionKind.Distress, 0.4f);
        var personality = new Personality(extraversion: 0f, neuroticism: 1f);

        var modulated = PersonalityRules.Modulate(personality, stimulus);

        FloatAssert.Approximately(0.6f, modulated[EmotionKind.Distress]);
    }

    [Fact]
    public void Modulate_DoesNotAffectAdmirationOrReproach()
    {
        var stimulus = EmotionVector.Single(EmotionKind.Admiration, 0.5f).With(EmotionKind.Reproach, 0.5f);
        var personality = new Personality(extraversion: 1f, neuroticism: 1f);

        var modulated = PersonalityRules.Modulate(personality, stimulus);

        FloatAssert.Approximately(0.5f, modulated[EmotionKind.Admiration]);
        FloatAssert.Approximately(0.5f, modulated[EmotionKind.Reproach]);
    }

    [Fact]
    public void Modulate_ClampsAtOne()
    {
        var stimulus = EmotionVector.Single(EmotionKind.Joy, 0.9f);
        var personality = new Personality(extraversion: 1f, neuroticism: 0f);

        var modulated = PersonalityRules.Modulate(personality, stimulus);

        Assert.Equal(1f, modulated[EmotionKind.Joy]);
    }

    [Fact]
    public void Modulate_ResultUnchanged()
    {
        // Реперный набор: extraversion/neuroticism на краях и в середине, эмоции из обоих наборов и независимые.
        var stimulus = EmotionVector.Single(EmotionKind.Joy, 0.4f)
            .With(EmotionKind.Distress, 0.4f)
            .With(EmotionKind.Admiration, 0.5f);

        var maxTraits = new Personality(extraversion: 1f, neuroticism: 1f);
        var maxModulated = PersonalityRules.Modulate(maxTraits, stimulus);
        Assert.Equal(0.6f, maxModulated[EmotionKind.Joy]);
        Assert.Equal(0.6f, maxModulated[EmotionKind.Distress]);
        Assert.Equal(0.5f, maxModulated[EmotionKind.Admiration]);

        var minTraits = new Personality(extraversion: -1f, neuroticism: -1f);
        var minModulated = PersonalityRules.Modulate(minTraits, stimulus);
        Assert.Equal(0.2f, minModulated[EmotionKind.Joy]);
        Assert.Equal(0.2f, minModulated[EmotionKind.Distress]);
        Assert.Equal(0.5f, minModulated[EmotionKind.Admiration]);

        var neutral = Personality.Neutral;
        var neutralModulated = PersonalityRules.Modulate(neutral, stimulus);
        Assert.Equal(0.4f, neutralModulated[EmotionKind.Joy]);
        Assert.Equal(0.4f, neutralModulated[EmotionKind.Distress]);
        Assert.Equal(0.5f, neutralModulated[EmotionKind.Admiration]);
    }
}
