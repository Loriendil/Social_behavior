using RelationshipCore.Dynamics;
using RelationshipCore.Dynamics.Rules;
using RelationshipCore.Learning;

namespace RelationshipCore.Tests.Dynamics;

/// <summary>
/// Нефинитные значения (NaN, ±∞) на публичных границах ядра (§5.2
/// TASK_implementation_state_integrity_rev1.md): отклоняются ArgumentOutOfRangeException
/// с именем параметра; конечные значения вне диапазона по-прежнему клампятся.
/// </summary>
public class NonFiniteGuardTests
{
    public static TheoryData<float> NonFinite => new()
    {
        float.NaN,
        float.PositiveInfinity,
        float.NegativeInfinity,
    };

    [Theory]
    [MemberData(nameof(NonFinite))]
    public void EmotionVector_Single_RejectsNonFinite(float value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => EmotionVector.Single(EmotionKind.Joy, value));

    [Theory]
    [MemberData(nameof(NonFinite))]
    public void EmotionVector_With_RejectsNonFinite(float value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => EmotionVector.Zero.With(EmotionKind.Joy, value));

    [Theory]
    [MemberData(nameof(NonFinite))]
    public void EmotionVector_BuilderSet_RejectsNonFinite(float value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new EmotionVector.Builder().Set(EmotionKind.Joy, value));

    [Theory]
    [MemberData(nameof(NonFinite))]
    public void EmotionVector_Gate_RejectsNonFiniteThreshold(float value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => EmotionVector.Zero.Gate(value));

    [Theory]
    [MemberData(nameof(NonFinite))]
    public void Personality_RejectsNonFinite(float value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new Personality(value, 0f));

    [Theory]
    [MemberData(nameof(NonFinite))]
    public void SocialRelation_RejectsNonFinite(float value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new SocialRelation(value, 0f, 0f, 0f));

    [Theory]
    [MemberData(nameof(NonFinite))]
    public void GameEvent_LegacyDc_RejectsNonFinite(float value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new GameEvent(1, new ActionId(1), 2, value));

    [Theory]
    [MemberData(nameof(NonFinite))]
    public void GameEvent_Prospective_RejectsNonFiniteCertainty(float value) =>
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new GameEvent(1, new ActionId(1), 2, EventStatus.Prospective, value));

    [Theory]
    [MemberData(nameof(NonFinite))]
    public void EmotionThresholds_RejectNonFinite(float value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new EmotionThresholds(activation: value));

    [Theory]
    [MemberData(nameof(NonFinite))]
    public void ActionDictionary_SetEffect_RejectsNonFinite(float value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new ActionDictionary().SetEffect(new ActionId(1), value));

    [Theory]
    [MemberData(nameof(NonFinite))]
    public void Appraisal_SetAttitude_RejectsNonFinite(float value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new Appraisal().SetAttitude(1, value));

    [Theory]
    [MemberData(nameof(NonFinite))]
    public void Appraisal_SetPraise_RejectsNonFinite(float value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new Appraisal().SetPraise(new ActionId(1), value));

    [Theory]
    [MemberData(nameof(NonFinite))]
    public void KnowledgeItem_RejectsNonFiniteCertainty(float value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new KnowledgeItem(1, 2, SocialRelation.Neutral, value, sourceId: 1, time: 0f));

    [Theory]
    [MemberData(nameof(NonFinite))]
    public void KnowledgeItem_RejectsNonFiniteTime(float value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new KnowledgeItem(1, 2, SocialRelation.Neutral, certainty: 1f, sourceId: 1, time: value));

    [Theory]
    [MemberData(nameof(NonFinite))]
    public void RumorParameters_RejectNonFinite(float value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new RumorParameters { HopDecay = value });

    [Theory]
    [MemberData(nameof(NonFinite))]
    public void Decay_RejectsNonFiniteDeltaTime(float value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => DecayRules.Decay(EmotionVector.Zero, value));

    [Theory]
    [MemberData(nameof(NonFinite))]
    public void Decay_RejectsNonFiniteDecayRate(float value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => DecayRules.Decay(EmotionVector.Zero, 1f, value));

    [Fact]
    public void FiniteOutOfRange_StillClamped_AsBefore()
    {
        // Существующая политика clamp для конечных значений не изменена (§5.2.3).
        Assert.Equal(1f, EmotionVector.Single(EmotionKind.Joy, 5f)[EmotionKind.Joy]);
        Assert.Equal(1f, new SocialRelation(5f, 0f, 0f, 0f).Liking);
        Assert.Equal(1f, new Personality(5f, -5f).Extraversion);
        Assert.Equal(-1f, new Personality(5f, -5f).Neuroticism);
        Assert.Equal(1f, new EmotionThresholds(activation: 5f).Activation);

        var actions = new ActionDictionary();
        actions.SetEffect(new ActionId(1), 5f);
        Assert.Equal(1f, actions.GetEffect(new ActionId(1)));
    }

    [Fact]
    public void GameEvent_Occurred_ZeroCertainty_Throws()
    {
        // Контракт не ослаблен (§5.1.1): Occurred требует (0,1], ноль — это Disconfirmed.
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new GameEvent(1, new ActionId(1), 2, EventStatus.Occurred, 0f));
    }
}
