using RelationshipCore.Dynamics;
using RelationshipCore.Dynamics.Rules;

namespace RelationshipCore.Tests.Dynamics;

/// <summary>
/// Эталонные числа этапа C (TASK_GLM_stageC_fortunes_rev1.md §8.1, итоговая спецификация §5)
/// и adversarial-проверки контракта desirability: четыре квадранта, полицейский, незнакомец,
/// смешанные чувства, чрезмерная кара, шахматы, гладкий ноль, слух, библейские сюжеты,
/// строгое различение null/0f, границы ветви и исключение Fortunes из дельт/личности/составных.
/// </summary>
public class FortunesOfOthersTests
{
    private const int PerceiverId = 1;
    private const int PatientId = 2;
    private const int AgentId = 3;
    private static readonly ActionId Action = new(100);

    /// <summary>
    /// Активный контекст Fortunes: Occurred, пациент — другой NPC, Certainty = 1.
    /// AttitudeSource = Appraisal (L из словаря), Merit — фон из Appraisal.
    /// </summary>
    private static (DesirabilityAssessment Assessment, EmotionVector Stimulus) Evaluate(
        float effect,
        float liking,
        float merit = 0f,
        EventAppraisalOverride @override = default,
        EventStatus status = EventStatus.Occurred,
        float certainty = 1f,
        bool patientIsNpc = true,
        int patientId = PatientId)
    {
        var actions = new ActionDictionary();
        actions.SetEffect(Action, effect);
        var appraisal = new Appraisal();
        appraisal.SetAttitude(patientId, liking);
        appraisal.SetMerit(patientId, merit);
        var evt = new GameEvent(AgentId, Action, patientId, status, certainty);
        var context = new DesirabilityContext(evt, PerceiverId, patientIsNpc, actions, appraisal, appraisal, @override);
        var assessment = EngineDesirabilitySource.Default.Evaluate(in context);
        var stimulus = EmotionRules.ComputeStimulus(in context, EngineDesirabilitySource.Default);
        return (assessment, stimulus);
    }

    [Theory]
    [InlineData(0.6f, 0.8f, 0.6f, EmotionKind.HappyFor, EmotionKind.Joy)]
    [InlineData(0.6f, -0.8f, 0.6f, EmotionKind.SorryFor, EmotionKind.Distress)]
    [InlineData(-0.6f, 0.8f, -0.6f, EmotionKind.Resentment, EmotionKind.Distress)]
    [InlineData(-0.6f, -0.8f, -0.6f, EmotionKind.Schadenfreude, EmotionKind.Joy)]
    public void Quadrants_FortunesAndWellBeing(
        float liking, float effect, float merit, EmotionKind fortunesKind, EmotionKind wellBeingKind)
    {
        // §8.1.1: чистый квадрант — оба канала сонаправлены, конфликта нет:
        // Fortunes = noisyOR(√(|L|·|d|), √(|D|·|d|)) = 0.905641,
        // Well-being = noisyOR((|L|+|d|)/2, √(|D|·|d|)) = 0.907846.
        var (assessment, stimulus) = Evaluate(effect, liking, merit);

        Assert.True(assessment.HasFortunesOfOthers);
        Assert.Equal(MathF.Sign(effect), MathF.Sign(assessment.PresumedOther));
        FloatAssert.Approximately(0.905641f, stimulus[fortunesKind]);
        FloatAssert.Approximately(0.907846f, stimulus[wellBeingKind]);
    }

    [Fact]
    public void PoliceCase_LikingWithoutMerit_SorryForWithOchsDistress()
    {
        // §8.1.2 (эталон burglar.txt): (0.3, −0.9, 0) → SorryFor = √(0.27) = 0.51961524,
        // Distress = (0.3 + 0.9)/2 = 0.6 побитово по Ochs — D = 0, конфликта нет.
        var (_, stimulus) = Evaluate(effect: -0.9f, liking: 0.3f);

        FloatAssert.Approximately(0.51961524f, stimulus[EmotionKind.SorryFor], tolerance: 0.0000001f);
        FloatAssert.Approximately(0.6f, stimulus[EmotionKind.Distress]);
        Assert.Equal(0f, stimulus[EmotionKind.Joy]);
        Assert.Equal(0f, stimulus[EmotionKind.HappyFor]);
    }

    [Fact]
    public void Stranger_DeservednessOnlyChannel_SorryForEqualsDistress()
    {
        // §8.1.3: (0, −0.8, −0.7) — Sorry-for к незнакомцу (OCC-2e, гл. 4, с. 95):
        // L = 0, работает только канал справедливости — √(0.7·0.8) = 0.748331.
        var (assessment, stimulus) = Evaluate(effect: -0.8f, liking: 0f, merit: 0.7f);

        Assert.True(assessment.HasFortunesOfOthers);
        FloatAssert.Approximately(0.748331f, stimulus[EmotionKind.SorryFor]);
        FloatAssert.Approximately(0.748331f, stimulus[EmotionKind.Distress]);
        Assert.Equal(0f, stimulus[EmotionKind.Schadenfreude]);
        Assert.Equal(0f, stimulus[EmotionKind.Joy]);
    }

    [Fact]
    public void MixedFeelings_FriendUnearnedRaise_BothChannelsNotCollapsed()
    {
        // §8.1.4: (0.6, +0.8, −0.6) + praise=−0.6 — HappyFor ослаблен конфликтом
        // (attenuation = 1 − 0.75·0.6 = 0.55), но не схлопнут; Resentment — полный.
        // Сопутствующий Well-being даёт Distress, из которого с Reproach строится Anger.
        var actions = new ActionDictionary();
        actions.SetEffect(Action, 0.8f);
        var appraisal = new Appraisal();
        appraisal.SetAttitude(PatientId, 0.6f);
        appraisal.SetMerit(PatientId, -0.6f);
        appraisal.SetPraise(Action, -0.6f);
        var evt = GameEvent.Occurred(AgentId, Action, PatientId);
        var context = new DesirabilityContext(evt, PerceiverId, patientIsNpc: true, actions, appraisal, appraisal, EventAppraisalOverride.None);

        var stimulus = EmotionRules.ComputeStimulus(in context, EngineDesirabilitySource.Default);

        FloatAssert.Approximately(0.381051f, stimulus[EmotionKind.HappyFor]);
        FloatAssert.Approximately(0.692820f, stimulus[EmotionKind.Resentment]);
        FloatAssert.Approximately(0.385f, stimulus[EmotionKind.Joy]);
        FloatAssert.Approximately(0.692820f, stimulus[EmotionKind.Distress]);
        FloatAssert.Approximately(0.6f, stimulus[EmotionKind.Reproach]);

        // Составная Anger к начальнику (OCC-2e, гл. 5, с. 120): Reproach + Distress —
        // Fortunes в AddCompounds не входят (табл. 7.2), но Distress остаётся Well-being.
        var withCompounds = EmotionRules.AddCompounds(stimulus);
        FloatAssert.Approximately(0.877128f, withCompounds[EmotionKind.Anger]);
    }

    [Fact]
    public void ExcessivePunishment_SchadenfreudeFadesToSorryFor()
    {
        // §8.1.5: (−0.6, −0.95, −1) — чрезмерная кара (OCC-2e, гл. 5, с. 121): конфликт
        // «враг, но не заслужил ТАКОГО» гасит канал симпатии в 0.25 — Schadenfreude 0.188746,
        // SorryFor = Distress = 0.974679.
        var (_, stimulus) = Evaluate(effect: -0.95f, liking: -0.6f, merit: 1f);

        FloatAssert.Approximately(0.188746f, stimulus[EmotionKind.Schadenfreude]);
        FloatAssert.Approximately(0.974679f, stimulus[EmotionKind.SorryFor]);
        FloatAssert.Approximately(0.19375f, stimulus[EmotionKind.Joy]);
        FloatAssert.Approximately(0.974679f, stimulus[EmotionKind.Distress]);
    }

    [Fact]
    public void FriendlyChessBlunder_SchadenfreudeWithoutPity()
    {
        // §8.1.6: (0.5, −0.4, +0.8) — друг ошибся, проигрыш «заслужен» (D=+0.8 из
        // Merit=−0.8): конфликт гасит канал симпатии в 0.4 — чистая Schadenfreude 0.565685,
        // жалость 0.178885.
        var (_, stimulus) = Evaluate(effect: -0.4f, liking: 0.5f, merit: -0.8f);

        FloatAssert.Approximately(0.565685f, stimulus[EmotionKind.Schadenfreude]);
        FloatAssert.Approximately(0.178885f, stimulus[EmotionKind.SorryFor]);
        FloatAssert.Approximately(0.565685f, stimulus[EmotionKind.Joy]);
        FloatAssert.Approximately(0.18f, stimulus[EmotionKind.Distress]);
    }

    [Fact]
    public void AlmostStranger_GeometricMeanHasNoJump()
    {
        // §8.1.7: (0.04, +0.9, 0) — гладкий ноль среднего геометрического: HappyFor =
        // √(0.036) = 0.189737 (без скачка «0 → 0.45» арифметического среднего), Joy = 0.47
        // по прежней формуле Ochs.
        var (_, stimulus) = Evaluate(effect: 0.9f, liking: 0.04f);

        FloatAssert.Approximately(0.189737f, stimulus[EmotionKind.HappyFor]);
        FloatAssert.Approximately(0.47f, stimulus[EmotionKind.Joy]);
    }

    [Fact]
    public void Rumor_CertaintyScalesOnce()
    {
        // §8.1.8: тот же незнакомец, Certainty = 0.6 (слух после одного хопа 0.8 от
        // достоверности 0.75): 0.748331 × 0.6 = 0.448999 — масштаб ровно один раз.
        var (_, stimulus) = Evaluate(effect: -0.8f, liking: 0f, merit: 0.7f, certainty: 0.6f);

        FloatAssert.Approximately(0.448999f, stimulus[EmotionKind.SorryFor]);
        FloatAssert.Approximately(0.448999f, stimulus[EmotionKind.Distress]);
    }

    // ===================== Библейские сюжеты §5.2 (эталонные) =====================

    [Fact]
    public void Absalom_DeservedDeathWithHumanSympathy_ConflictAttenuated()
    {
        // Гибель Авессалома: заслуженная кара (D=+0.6) при человеческой симпатии (L=+0.4),
        // d_other=−1.0. Конфликт: Schadenfreude = √(0.6) = 0.775 доминирует, SorryFor =
        // √(0.4) × (1 − 0.75·0.6) = 0.348 — приглушённый трагический фон.
        var (assessment, stimulus) = Evaluate(
            effect: -1f, liking: 0.4f, @override: new EventAppraisalOverride(deservingness: 0.6f));

        Assert.True(assessment.HasFortunesOfOthers);
        FloatAssert.Approximately(0.775f, stimulus[EmotionKind.Schadenfreude]);
        FloatAssert.Approximately(0.348f, stimulus[EmotionKind.SorryFor]);
    }

    [Fact]
    public void Absalom_Antipathy_NoConflict_PureSchadenfreude()
    {
        // Тот же исход глазами читателя с антипатией (L=−0.4, D=+0.6): каналы сонаправлены,
        // ослабления нет — Schadenfreude = noisyOR(0.632, 0.775) = 0.917, SorryFor = 0.
        var (_, stimulus) = Evaluate(
            effect: -1f, liking: -0.4f, @override: new EventAppraisalOverride(deservingness: 0.6f));

        FloatAssert.Approximately(0.917f, stimulus[EmotionKind.Schadenfreude]);
        Assert.Equal(0f, stimulus[EmotionKind.SorryFor]);
    }

    [Fact]
    public void Absalom_DavidsEyes_NoConflict_PureSorryFor()
    {
        // Глазами Давида (L=+0.8, D=−0.8): незаслуженная гибель сына — SorryFor =
        // noisyOR(0.894, 0.894) = 0.989, Schadenfreude = 0.
        var (_, stimulus) = Evaluate(
            effect: -1f, liking: 0.8f, @override: new EventAppraisalOverride(deservingness: -0.8f));

        FloatAssert.Approximately(0.989f, stimulus[EmotionKind.SorryFor]);
        Assert.Equal(0f, stimulus[EmotionKind.Schadenfreude]);
    }

    [Fact]
    public void Saul_WrongDesirabilityForOther_OverrideReplacesEffect()
    {
        // Падение Саула, ранняя фаза: объективно победа (effect=+0.7), но для ревнивого царя
        // песня — удар (PresumedDesirabilityForOther=−0.8): d_other берётся из override, а
        // не из effect; «переигрывает» — заслуженно (Deservingness=+0.5). Schadenfreude =
        // √(0.5·0.8) = 0.632, SorryFor = √(0.3·0.8) × (1 − 0.75·0.5) = 0.306.
        var (assessment, stimulus) = Evaluate(
            effect: 0.7f, liking: 0.3f,
            @override: new EventAppraisalOverride(deservingness: 0.5f, presumedDesirabilityForOther: -0.8f));

        Assert.True(assessment.HasFortunesOfOthers);
        FloatAssert.Approximately(-0.8f, assessment.PresumedOther);
        FloatAssert.Approximately(0.632f, stimulus[EmotionKind.Schadenfreude]);
        FloatAssert.Approximately(0.306f, stimulus[EmotionKind.SorryFor]);
        FloatAssert.Approximately(0.632f, stimulus[EmotionKind.Joy]);
        FloatAssert.Approximately(0.34375f, stimulus[EmotionKind.Distress]);
    }

    [Fact]
    public void Saul_NeutralLiking_DeservingnessOnly()
    {
        // Нейтральный L=0 при D=+0.5 и d_other=−0.8: чистая Schadenfreude = √(0.5·0.8)
        // = 0.632, SorryFor = 0.
        var (_, stimulus) = Evaluate(
            effect: -0.8f, liking: 0f,
            @override: new EventAppraisalOverride(deservingness: 0.5f, presumedDesirabilityForOther: -0.8f));

        FloatAssert.Approximately(0.632f, stimulus[EmotionKind.Schadenfreude]);
        Assert.Equal(0f, stimulus[EmotionKind.SorryFor]);
    }

    [Fact]
    public void Saul_Finale_ReaderAndDavid()
    {
        // Финал: читатель (L=−0.6, D=+0.7) — Schadenfreude = noisyOR(0.775, 0.837) = 0.963;
        // Давид (L=+0.5, D=−0.5) — SorryFor = noisyOR(0.707, 0.707) = 0.914.
        var (_, readerStimulus) = Evaluate(
            effect: -1f, liking: -0.6f, @override: new EventAppraisalOverride(deservingness: 0.7f));
        FloatAssert.Approximately(0.963f, readerStimulus[EmotionKind.Schadenfreude]);
        Assert.Equal(0f, readerStimulus[EmotionKind.SorryFor]);

        var (_, davidStimulus) = Evaluate(
            effect: -1f, liking: 0.5f, @override: new EventAppraisalOverride(deservingness: -0.5f));
        FloatAssert.Approximately(0.914f, davidStimulus[EmotionKind.SorryFor]);
        Assert.Equal(0f, davidStimulus[EmotionKind.Schadenfreude]);
    }

    // ===================== Границы ветви и различение null/0f =====================

    [Fact]
    public void ExplicitZeroDesirabilityForOther_ZeroesFortunesAndWellBeing()
    {
        // Строгое различение null и 0f: явный 0f — «для другого событие нейтрально»:
        // Fortunes = 0 И сопутствующий Well-being = 0, даже при ненулевых L, Merit, effect.
        var (assessment, stimulus) = Evaluate(
            effect: -0.8f, liking: 0.6f, merit: 0.7f,
            @override: new EventAppraisalOverride(presumedDesirabilityForOther: 0f));

        Assert.False(assessment.HasFortunesOfOthers);
        Assert.Equal(0f, stimulus[EmotionKind.SorryFor]);
        Assert.Equal(0f, stimulus[EmotionKind.Distress]);
        Assert.Equal(0f, stimulus[EmotionKind.Schadenfreude]);
        Assert.Equal(0f, stimulus[EmotionKind.Joy]);
    }

    [Fact]
    public void NullDesirabilityForOtherWithZeroEffect_OchsWellBeingPreserved()
    {
        // d_other == 0 без override — «остальной случай»: прежняя логика Ochs побитово —
        // effect = 0 считается неотрицательным, Joy = avg(|L|, 0), Fortunes — нули.
        var (assessment, stimulus) = Evaluate(effect: 0f, liking: 0.6f, merit: 0.7f);

        Assert.False(assessment.HasFortunesOfOthers);
        FloatAssert.Approximately(0.3f, stimulus[EmotionKind.Joy]);
        Assert.Equal(0f, stimulus[EmotionKind.HappyFor]);
    }

    [Fact]
    public void ExplicitZeroDeservingness_OverridesBackgroundMerit()
    {
        // Явный Deservingness = 0f отменяет фоновый Merit (+0.7): D = 0 → канал
        // справедливости молчит, Well-being побитово совпадает с прежней формулой Ochs
        // (эталон полицейского: SorryFor = √(0.3·0.9), Distress = (0.3+0.9)/2 = 0.6).
        var (assessment, stimulus) = Evaluate(
            effect: -0.9f, liking: 0.3f, merit: 0.7f,
            @override: new EventAppraisalOverride(deservingness: 0f));

        Assert.True(assessment.HasFortunesOfOthers);
        FloatAssert.Approximately(0.51961524f, stimulus[EmotionKind.SorryFor], tolerance: 0.0000001f);
        FloatAssert.Approximately(0.6f, stimulus[EmotionKind.Distress]);
    }

    [Fact]
    public void BackgroundDeservingness_MeritOfGoodPerson_OppositeSignsOfDOther()
    {
        // D = Sign(d_other) × Merit: добропорядочный (Merit=+0.7) при беде (d=−0.8) —
        // не заслужил (D=−0.56), при награде (d=+0.8) — заслужил (D=+0.56).
        var (_, badEvent) = Evaluate(effect: -0.8f, liking: 0f, merit: 0.7f);
        FloatAssert.Approximately(0.748331f, badEvent[EmotionKind.SorryFor]);

        var (_, goodEvent) = Evaluate(effect: 0.8f, liking: 0f, merit: 0.7f);
        FloatAssert.Approximately(0.748331f, goodEvent[EmotionKind.HappyFor]);
    }

    [Fact]
    public void ProspectiveAndDisconfirmed_OtherNpcPatient_NoFortunes()
    {
        // Граница ветви: только Occurred. Prospective/Disconfirmed при пациенте-другом-NPC
        // идут прежней Prospect-логикой — Hope/Fear/Relief/Disappointment, Fortunes — нули.
        var (prospective, prospectiveStimulus) = Evaluate(
            effect: -0.8f, liking: 0.6f, merit: 0.7f, status: EventStatus.Prospective, certainty: 0.5f);
        Assert.False(prospective.HasFortunesOfOthers);
        FloatAssert.Approximately(0.7f * 0.5f, prospectiveStimulus[EmotionKind.Fear]);
        Assert.Equal(0f, prospectiveStimulus[EmotionKind.SorryFor]);

        var (disconfirmed, disconfirmedStimulus) = Evaluate(
            effect: -0.8f, liking: 0.6f, merit: 0.7f, status: EventStatus.Disconfirmed);
        Assert.False(disconfirmed.HasFortunesOfOthers);
        FloatAssert.Approximately(0.7f, disconfirmedStimulus[EmotionKind.Relief]);
        Assert.Equal(0f, disconfirmedStimulus[EmotionKind.SorryFor]);
    }

    [Fact]
    public void SelfPatient_NoFortunes_OchsWellBeing()
    {
        // Пациент == воспринимающий: self-pity вне этапа C — прежняя логика Ochs.
        var actions = new ActionDictionary();
        actions.SetEffect(Action, -0.8f);
        var appraisal = new Appraisal();
        appraisal.SetAttitude(PerceiverId, 0.9f);
        var evt = GameEvent.Occurred(AgentId, Action, PerceiverId);
        var context = new DesirabilityContext(evt, PerceiverId, patientIsNpc: true, actions, appraisal, appraisal, EventAppraisalOverride.None);

        var (assessment, stimulus) = (
            EngineDesirabilitySource.Default.Evaluate(in context),
            EmotionRules.ComputeStimulus(in context, EngineDesirabilitySource.Default));

        Assert.False(assessment.HasFortunesOfOthers);
        FloatAssert.Approximately(0.85f, stimulus[EmotionKind.Distress]);
        Assert.Equal(0f, stimulus[EmotionKind.SorryFor]);
    }

    [Fact]
    public void NonNpcPatient_NoFortunes_OchsWellBeing()
    {
        // Пациент — не-NPC объект: Fortunes нет (независимо от Merit/attitude), Well-being
        // по прежней формуле (attitude из Appraisal).
        var (_, stimulus) = Evaluate(effect: -0.8f, liking: 0.6f, merit: 0.7f, patientIsNpc: false);

        FloatAssert.Approximately(0.7f, stimulus[EmotionKind.Distress]);
        Assert.Equal(0f, stimulus[EmotionKind.SorryFor]);
        Assert.Equal(0f, stimulus[EmotionKind.Schadenfreude]);
    }

    // ===================== Контракт переопределений =====================

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void EventAppraisalOverride_NonFinite_Throws(float value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new EventAppraisalOverride(deservingness: value));
        Assert.Throws<ArgumentOutOfRangeException>(() => new EventAppraisalOverride(presumedDesirabilityForOther: value));
    }

    [Fact]
    public void EventAppraisalOverride_ClampsFiniteValues()
    {
        var clamped = new EventAppraisalOverride(deservingness: 2f, presumedDesirabilityForOther: -5f);
        Assert.Equal(1f, clamped.Deservingness);
        Assert.Equal(-1f, clamped.PresumedDesirabilityForOther);

        // None = default: оба поля null, без конструктора.
        Assert.Null(EventAppraisalOverride.None.Deservingness);
        Assert.Null(EventAppraisalOverride.None.PresumedDesirabilityForOther);
        Assert.Equal(default, EventAppraisalOverride.None);
    }

    // ===================== Исключение из дельт/личности/составных =====================

    [Fact]
    public void FortunesKinds_DoNotAffectSocialRelationDeltas()
    {
        // 7A: четыре типа не входят в EmotionValence — вектор только из Fortunes даёт
        // нулевую дельту отношения.
        var onlyFortunes = EmotionVector.Zero
            .With(EmotionKind.HappyFor, 0.9f)
            .With(EmotionKind.SorryFor, 0.8f)
            .With(EmotionKind.Resentment, 0.7f)
            .With(EmotionKind.Schadenfreude, 0.6f);

        var delta = SocialRelationRules.FromOwnEmotion(onlyFortunes);

        Assert.Equal(0f, delta.Liking);
        Assert.Equal(0f, delta.Dominance);
        Assert.Equal(0f, delta.Solidarity);
    }

    [Fact]
    public void FortunesKinds_NotModulatedByPersonality()
    {
        // До этапа E четыре новых типа не входят в наборы PersonalityRules: экстраверт и
        // нейротик получают те же значения побитово.
        var onlyFortunes = EmotionVector.Zero
            .With(EmotionKind.HappyFor, 0.5f)
            .With(EmotionKind.SorryFor, 0.4f)
            .With(EmotionKind.Resentment, 0.3f)
            .With(EmotionKind.Schadenfreude, 0.2f);

        var extraverted = PersonalityRules.Modulate(new Personality(1f, 0f), onlyFortunes);
        var neurotic = PersonalityRules.Modulate(new Personality(0f, 1f), onlyFortunes);

        Assert.Equal(onlyFortunes, extraverted);
        Assert.Equal(onlyFortunes, neurotic);
    }

    [Fact]
    public void FortunesKinds_ProduceNoCompounds()
    {
        // Табл. 7.2 OCC-2e: составные — строго Attribution + Well-being; вектор только из
        // Fortunes не порождает составных, и CompoundDefinitions не содержит новых типов.
        var onlyFortunes = EmotionVector.Zero
            .With(EmotionKind.HappyFor, 0.9f)
            .With(EmotionKind.SorryFor, 0.9f)
            .With(EmotionKind.Resentment, 0.9f)
            .With(EmotionKind.Schadenfreude, 0.9f);

        var withCompounds = EmotionRules.AddCompounds(onlyFortunes);
        Assert.Equal(onlyFortunes, withCompounds);

        var fortunesKinds = new[]
        {
            EmotionKind.HappyFor, EmotionKind.SorryFor, EmotionKind.Resentment, EmotionKind.Schadenfreude,
        };
        foreach (var (compound, parentA, parentB) in EmotionRules.CompoundDefinitions)
        {
            Assert.DoesNotContain(compound, fortunesKinds);
            Assert.DoesNotContain(parentA, fortunesKinds);
            Assert.DoesNotContain(parentB, fortunesKinds);
        }
    }

    [Fact]
    public void Evaluate_DoesNotAllocate()
    {
        // in-контракт и struct-типы: источник желательности не порождает boxing/аллокаций
        // в куче (бюджет AllocationTests распространяется на этап C).
        var actions = new ActionDictionary();
        actions.SetEffect(Action, -0.8f);
        var appraisal = new Appraisal();
        appraisal.SetAttitude(PatientId, 0.3f);
        appraisal.SetMerit(PatientId, 0.6f);
        var evt = GameEvent.Occurred(AgentId, Action, PatientId);

        // Прогрев JIT.
        var warmup = new DesirabilityContext(evt, PerceiverId, patientIsNpc: true, actions, appraisal, appraisal, EventAppraisalOverride.None);
        _ = EngineDesirabilitySource.Default.Evaluate(in warmup);

        GC.Collect();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            var context = new DesirabilityContext(evt, PerceiverId, patientIsNpc: true, actions, appraisal, appraisal, EventAppraisalOverride.None);
            _ = EngineDesirabilitySource.Default.Evaluate(in context);
        }
        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.True(after == before, $"Evaluate аллоцирует {(after - before) / 1000.0} байт/вызов, ожидался 0 (без boxing).");
    }
}
