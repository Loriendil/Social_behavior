using RelationshipCore.Dynamics;
using RelationshipCore.Dynamics.Rules;

namespace RelationshipCore.Tests.Dynamics;

public class EmotionRulesTests
{
    private const int PerceiverId = 1;
    private const int AgentId = 2;
    private const int PatientId = 3;
    private static readonly ActionId Action = new(100);

    [Theory]
    [InlineData(0.6f, 0.4f, EmotionKind.Joy)]
    [InlineData(0.6f, -0.4f, EmotionKind.Distress)]
    public void ComputeStimulus_Eyewitness_TriggersJoyOrDistress(float effect, float attitude, EmotionKind expectedKind)
    {
        var (actions, appraisal) = BuildDictionaries(effect, attitude);
        var evt = new GameEvent(AgentId, Action, PatientId, dc: 1f);

        var stimulus = ComputeStimulus(evt, actions, appraisal);

        float expectedIntensity = (MathF.Abs(attitude) + MathF.Abs(effect)) / 2f;
        FloatAssert.Approximately(expectedIntensity, stimulus[expectedKind]);
    }

    [Theory]
    [InlineData(0.6f, 0.4f, EmotionKind.Hope)]
    [InlineData(0.6f, -0.4f, EmotionKind.Fear)]
    public void ComputeStimulus_ExpectedEvent_TriggersHopeOrFearScaledByDc(float effect, float attitude, EmotionKind expectedKind)
    {
        var (actions, appraisal) = BuildDictionaries(effect, attitude);
        var evt = new GameEvent(AgentId, Action, PatientId, dc: 0.5f);

        var stimulus = ComputeStimulus(evt, actions, appraisal);

        float expectedIntensity = (MathF.Abs(attitude) + MathF.Abs(effect)) / 2f * 0.5f;
        FloatAssert.Approximately(expectedIntensity, stimulus[expectedKind]);
    }

    [Theory]
    [InlineData(0.6f, 0.4f, EmotionKind.Disappointment)]
    [InlineData(0.6f, -0.4f, EmotionKind.Relief)]
    public void ComputeStimulus_ExpectedEventDidNotHappen_TriggersDisappointmentOrRelief(float effect, float attitude, EmotionKind expectedKind)
    {
        var (actions, appraisal) = BuildDictionaries(effect, attitude);
        var evt = new GameEvent(AgentId, Action, PatientId, dc: 0f);

        var stimulus = ComputeStimulus(evt, actions, appraisal);

        float expectedIntensity = (MathF.Abs(attitude) + MathF.Abs(effect)) / 2f;
        FloatAssert.Approximately(expectedIntensity, stimulus[expectedKind]);
    }

    [Theory]
    [InlineData(0f, 0.4f, EmotionKind.Joy)]
    [InlineData(0f, -0.4f, EmotionKind.Distress)]
    public void ComputeStimulus_ZeroEffect_StillCountsAsNonNegativeForDesirability(float effect, float attitude, EmotionKind expectedKind)
    {
        // Рис. 2: ветка триггера использует "effect >= 0", а не "effect > 0" — effect == 0
        // должен по-прежнему давать эмоцию (в паре со знаком attitude), а не гасить желательность в 0.
        var (actions, appraisal) = BuildDictionaries(effect, attitude);
        var evt = new GameEvent(AgentId, Action, PatientId, dc: 1f);

        var stimulus = ComputeStimulus(evt, actions, appraisal);

        Assert.True(stimulus[expectedKind] > 0f);
    }

    [Fact]
    public void ComputeStimulus_NeutralAttitude_TriggersNoDesirabilityEmotion()
    {
        var (actions, appraisal) = BuildDictionaries(effect: 0.6f, attitude: 0f);
        var evt = new GameEvent(AgentId, Action, PatientId, dc: 1f);

        var stimulus = ComputeStimulus(evt, actions, appraisal);

        Assert.Equal(0f, stimulus[EmotionKind.Joy]);
        Assert.Equal(0f, stimulus[EmotionKind.Distress]);
        Assert.Equal(0f, stimulus[EmotionKind.Hope]);
        Assert.Equal(0f, stimulus[EmotionKind.Fear]);
    }

    [Theory]
    [InlineData(true, 0.7f, EmotionKind.Pride)]
    [InlineData(true, -0.7f, EmotionKind.SelfReproach)]
    [InlineData(false, 0.7f, EmotionKind.Admiration)]
    [InlineData(false, -0.7f, EmotionKind.Reproach)]
    public void ComputeStimulus_Praise_TriggersPrideSelfReproachAdmirationOrReproach(bool perceiverIsAgent, float praise, EmotionKind expectedKind)
    {
        var actions = new ActionDictionary();
        var appraisal = new Appraisal();
        appraisal.SetPraise(Action, praise);

        int agentId = perceiverIsAgent ? PerceiverId : AgentId;
        var evt = new GameEvent(agentId, Action, PatientId, dc: 1f);

        var stimulus = ComputeStimulus(evt, actions, appraisal);

        FloatAssert.Approximately(MathF.Abs(praise), stimulus[expectedKind]);
    }

    [Fact]
    public void ComputeStimulus_NoAgent_NoAttributionEmotions()
    {
        // Astra I: NoAgent (∅) — действия агента нет, атрибуции быть не может.
        var actions = new ActionDictionary();
        var appraisal = new Appraisal();
        appraisal.SetPraise(Action, -0.7f);

        var stimulus = ComputeStimulus(new GameEvent(GameEvent.NoAgent, Action, PatientId, dc: 1f), actions, appraisal);

        Assert.Equal(EmotionVector.Zero, stimulus);
    }

    [Fact]
    public void ComputeStimulus_UnknownAgent_AllowsAttribution()
    {
        // П5 аудита (TASK_audit_fixes_pre_stageC_rev1.md): UnknownAgent (⊥) — агент есть,
        // но неизвестен. Моральная оценка чужого действия законна: Reproach и составная
        // Anger порождаются (OCC-2e, гл. 7, с. 154).
        var actions = new ActionDictionary();
        var appraisal = new Appraisal();
        appraisal.SetPraise(Action, -0.7f);

        var stimulus = ComputeStimulus(new GameEvent(GameEvent.UnknownAgent, Action, PatientId, dc: 1f), actions, appraisal);

        FloatAssert.Approximately(0.7f, stimulus[EmotionKind.Reproach]);
    }

    [Theory]
    [InlineData(1f, 0.7f)]
    [InlineData(0.5f, 0.35f)]
    public void ComputeStimulus_Praise_ScalesWithDc(float dc, float expectedIntensity)
    {
        var actions = new ActionDictionary();
        var appraisal = new Appraisal();
        appraisal.SetPraise(Action, 0.7f);
        var evt = new GameEvent(PerceiverId, Action, PatientId, dc: dc);

        var stimulus = ComputeStimulus(evt, actions, appraisal);

        FloatAssert.Approximately(expectedIntensity, stimulus[EmotionKind.Pride]);
    }

    [Fact]
    public void ComputeStimulus_Praise_ZeroDc_NoAttributionEmotion()
    {
        // dc=0 означает, что ожидаемое событие не произошло; похвальное/постыдное действие
        // совершено не было, поэтому attribution-эмоции (pride/self-reproach/admiration/reproach) не
        // порождаются — в отличие от relief/disappointment, которые идут по ветке desirability.
        var actions = new ActionDictionary();
        var appraisal = new Appraisal();
        appraisal.SetPraise(Action, 0.7f);
        var evt = new GameEvent(PerceiverId, Action, PatientId, dc: 0f);

        var stimulus = ComputeStimulus(evt, actions, appraisal);

        Assert.Equal(0f, stimulus[EmotionKind.Pride]);
        Assert.Equal(0f, stimulus[EmotionKind.SelfReproach]);
        Assert.Equal(0f, stimulus[EmotionKind.Admiration]);
        Assert.Equal(0f, stimulus[EmotionKind.Reproach]);
    }

    [Theory]
    [InlineData(EventStatus.Occurred, 1f, 1f)]
    [InlineData(EventStatus.Prospective, 0.5f, 0.5f)]
    [InlineData(EventStatus.Disconfirmed, 0f, 0f)]
    public void GameEvent_StatusToDc_Mapping(EventStatus status, float certainty, float expectedDc)
    {
        var evt = new GameEvent(AgentId, Action, PatientId, status, certainty);

        Assert.Equal(status, evt.Status);
        Assert.Equal(certainty, evt.Certainty, precision: 5);
        Assert.Equal(expectedDc, evt.Dc, precision: 5);
    }

    [Theory]
    [InlineData(1f, EventStatus.Occurred, 1f)]
    [InlineData(0.5f, EventStatus.Prospective, 0.5f)]
    [InlineData(0f, EventStatus.Disconfirmed, 0f)]
    public void GameEvent_LegacyDcConstructor_MapsToExpectedStatus(float dc, EventStatus expectedStatus, float expectedCertainty)
    {
#pragma warning disable CS0618
        var evt = new GameEvent(AgentId, Action, PatientId, dc);
#pragma warning restore CS0618

        Assert.Equal(expectedStatus, evt.Status);
        Assert.Equal(expectedCertainty, evt.Certainty, precision: 5);
    }

    [Fact]
    public void ComputeStimulus_Disconfirmed_IntensityNotScaledByCertainty()
    {
        // R4-C4: единый множитель интенсивности не должен обнулять relief/disappointment —
        // у Disconfirmed certainty по определению 0, а интенсивность определяется силой
        // несбывшегося ожидания.
        var (actions, appraisal) = BuildDictionaries(effect: -0.6f, attitude: 0.4f);
        var evt = GameEvent.Disconfirmed(AgentId, Action, PatientId);

        var stimulus = ComputeStimulus(evt, actions, appraisal);

        // Нежелательное событие не произошло → relief с полной интенсивностью, без множителя 0.
        float expectedIntensity = (0.4f + 0.6f) / 2f;
        FloatAssert.Approximately(expectedIntensity, stimulus[EmotionKind.Relief]);
    }

    [Fact]
    public void ComputeStimulus_OccurredWithPartialCertainty_ScalesIntensity()
    {
        // R4-C4: свершившееся событие, в котором воспринимающий не уверен (слух), даёт
        // distress, ослабленное certainty — в отличие от hope/fear это эмоция о факте.
        var (actions, appraisal) = BuildDictionaries(effect: -0.6f, attitude: 0.4f);
        var evt = new GameEvent(AgentId, Action, PatientId, EventStatus.Occurred, certainty: 0.5f);

        var stimulus = ComputeStimulus(evt, actions, appraisal);

        float expectedIntensity = (0.4f + 0.6f) / 2f * 0.5f;
        FloatAssert.Approximately(expectedIntensity, stimulus[EmotionKind.Distress]);
        Assert.Equal(0f, stimulus[EmotionKind.Fear], precision: 5);
    }

    [Fact]
    public void EmotionRules_BranchesByStatusNotFloatComparison()
    {
        // Prospective с certainty=0 — это ещё не "не произошло", поэтому не должно давать
        // relief/disappointment. Старое поведение сравнивало float dc==0 и дало бы relief.
        var (actions, appraisal) = BuildDictionaries(effect: -0.6f, attitude: 0.4f);
        var evt = new GameEvent(AgentId, Action, PatientId, EventStatus.Prospective, certainty: 0f);

        var stimulus = ComputeStimulus(evt, actions, appraisal);

        Assert.Equal(0f, stimulus[EmotionKind.Relief], precision: 5);
        Assert.Equal(0f, stimulus[EmotionKind.Disappointment], precision: 5);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1.5f)]
    public void GameEvent_Occurred_ZeroCertainty_Throws(float certainty)
    {
        // Свершившееся событие с нулевой (или выходящей за (0,1]) уверенностью — ошибка
        // вызывающего: иначе Dc вернёт 1, а praise-ветка EmotionRules молча отвалится.
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new GameEvent(AgentId, Action, PatientId, EventStatus.Occurred, certainty));
    }

    [Fact]
    public void GameEvent_Disconfirmed_IgnoresPassedCertainty()
    {
        // Несбывшееся ожидание не имеет уверенности: переданное значение игнорируется.
        var evt = new GameEvent(AgentId, Action, PatientId, EventStatus.Disconfirmed, certainty: 0.7f);

        Assert.Equal(EventStatus.Disconfirmed, evt.Status);
        Assert.Equal(0f, evt.Certainty, precision: 5);
        Assert.Equal(0f, evt.Dc, precision: 5);
    }

    [Theory]
    [InlineData(1.5f, 1f)]
    [InlineData(-0.5f, 0f)]
    [InlineData(0.5f, 0.5f)]
    public void GameEvent_Prospective_ClampsCertainty(float certainty, float expected)
    {
        var evt = new GameEvent(AgentId, Action, PatientId, EventStatus.Prospective, certainty);

        Assert.Equal(expected, evt.Certainty, precision: 5);
    }

    // ===================== Составные: noisy-OR (ADR-010, ред. 2026-09-30) =====================

    [Fact]
    public void AddCompounds_NoisyOr_DependsOnBothParentsAndIsNotWeakerThanEither()
    {
        var parents = EmotionVector.Zero.With(EmotionKind.Reproach, 0.7f).With(EmotionKind.Distress, 0.85f);

        var compound = EmotionRules.AddCompounds(parents);

        // noisy-OR(0.7, 0.85) = 0.7 + 0.85 − 0.7·0.85 = 0.955: не среднее 0.775 и не слабее
        // сильнейшего родителя (свойство min·(1 − max) ≥ 0).
        FloatAssert.Approximately(0.955f, compound[EmotionKind.Anger]);
        Assert.True(compound[EmotionKind.Anger] >= 0.85f);
    }

    [Fact]
    public void AddCompounds_OnlyOneParentPresent_NoCompound()
    {
        // Перенесённый страж (ADR-010, ред. 2026-09-30; ADR-013, п. 4): «составная > 0 ⇒ оба
        // родительских потенциала > 0» проверяется на ВЫХОДЕ AddCompounds, а не на состоянии
        // после гейта возникновения. Для каждой из четырёх составных.
        foreach (var (compound, parentA, parentB) in EmotionRules.CompoundDefinitions)
        {
            var onlyA = EmotionRules.AddCompounds(EmotionVector.Zero.With(parentA, 0.7f));
            var onlyB = EmotionRules.AddCompounds(EmotionVector.Zero.With(parentB, 0.7f));
            Assert.Equal(0f, onlyA[compound]);
            Assert.Equal(0f, onlyB[compound]);

            var both = EmotionRules.AddCompounds(EmotionVector.Zero.With(parentA, 0.7f).With(parentB, 0.7f));
            Assert.True(both[compound] > 0f);
            Assert.True(both[parentA] > 0f);
            Assert.True(both[parentB] > 0f);
        }
    }

    [Theory]
    [InlineData(1f, 1f)]
    [InlineData(0.9f, 0.95f)]
    [InlineData(0.684f, 0.684f)]
    public void AddCompounds_NoisyOr_NeverExceedsOneWithoutClamp(float p1, float p2)
    {
        // 1 − noisy-OR = (1 − p1)(1 − p2) ≥ 0: формула сама держится в [0,1], кламп не нужен.
        var both = EmotionRules.AddCompounds(
            EmotionVector.Zero.With(EmotionKind.Reproach, p1).With(EmotionKind.Distress, p2));

        FloatAssert.Approximately(p1 + p2 - p1 * p2, both[EmotionKind.Anger]);
        Assert.True(both[EmotionKind.Anger] <= 1f);
    }

    [Fact]
    public void AddCompounds_NoisyOr_IncreasesWithEitherParent()
    {
        float baseline = CompoundAnger(0.4f, 0.5f);

        Assert.True(CompoundAnger(0.5f, 0.5f) > baseline);
        Assert.True(CompoundAnger(0.4f, 0.6f) > baseline);

        static float CompoundAnger(float reproach, float distress) =>
            EmotionRules.AddCompounds(
                EmotionVector.Zero.With(EmotionKind.Reproach, reproach).With(EmotionKind.Distress, distress))[EmotionKind.Anger];
    }

    private static (ActionDictionary Actions, Appraisal Appraisal) BuildDictionaries(float effect, float attitude)
    {
        var actions = new ActionDictionary();
        actions.SetEffect(Action, effect);

        var appraisal = new Appraisal();
        appraisal.SetAttitude(PatientId, attitude);

        return (actions, appraisal);
    }

    /// <summary>
    /// Единая точка вызова новой сигнатуры ComputeStimulus (этап C, ADR-019): PatientIsNpc
    /// задаётся ФАКТИЧЕСКИ — пациент в этих тестах нигде не регистрируется как NPC,
    /// поэтому false, и события идут прежней Well-being/Prospect-логикой Ochs.
    /// </summary>
    private static EmotionVector ComputeStimulus(GameEvent evt, ActionDictionary actions, Appraisal appraisal) =>
        EmotionRules.ComputeStimulus(
            new DesirabilityContext(evt, PerceiverId, patientIsNpc: false, actions, appraisal, appraisal, EventAppraisalOverride.None),
            EngineDesirabilitySource.Default);
    [Fact]
    public void ComputeStimulus_DoesNotAllocateExcessively()
    {
        // Событие, порождающее две эмоции (desirability + praise): раньше это были два
        // последовательных With = две аллокации float[10]; теперь один Builder-буфер.
        // Фиксируем верхнюю границу аллокаций потока (E4-P2 пункт 3): запас 400 байт
        // покрывает один float[10] (~52 байта) + сопутствующие мелочи JIT/boxing, но
        // точно не две полных копии вектора.
        var (actions, appraisal) = BuildDictionaries(effect: 0.8f, attitude: 0.9f);
        appraisal.SetPraise(Action, 0.7f);
        var evt = GameEvent.Occurred(AgentId, Action, PatientId);

        // Прогрев JIT, чтобы первый вызов не внёс шум компиляции в замер.
        ComputeStimulus(evt, actions, appraisal);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            ComputeStimulus(evt, actions, appraisal);
        }
        long after = GC.GetAllocatedBytesForCurrentThread();

        long perCall = (after - before) / 100;
        Assert.True(perCall < 400L, $"ComputeStimulus аллоцирует {perCall} байт/вызов, ожидалось < 400 (один буфер вместо двух).");
    }
}
