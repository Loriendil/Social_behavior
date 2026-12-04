using RelationshipCore.Dynamics.Rules;

namespace RelationshipCore.Dynamics;

/// <summary>
/// Контекстные переопределения оценки одного события (этап C, ADR-019): заслуженность
/// исхода для пациента и предполагаемая желательность события для другого. Оба поля —
/// локальные переменные интенсивности OCC-2e (гл. 4): субъективная оценка воспринимающего
/// в момент события, а не хранимое состояние.
/// <paramref name="deservingness"/> — override переменной Deservingness: при null работает
/// фоновый расчёт <c>Sign(d_other) × Appraisal.Merit(patient)</c>; явный <c>0f</c> —
/// действующий ноль, обнуляющий заслуженность даже при ненулевом Merit.
/// <paramref name="presumedDesirabilityForOther"/> — override переменной
/// Desirability-for-other: при null используется <c>ActionDictionary.GetEffect</c> как
/// проектное приближение [П]; явный <c>0f</c> — осознанная нейтральность события для
/// другого: обнуляет и Fortunes-of-others, и сопутствующий им Well-being.
/// Строгое различение <see langword="null"/> и явного <c>0f</c> — часть контракта.
/// </summary>
public readonly struct EventAppraisalOverride
{
    /// <summary>
    /// Конечные значения клампятся в [-1,1]; нефинитные (NaN, ±∞) отклоняются
    /// <see cref="ArgumentOutOfRangeException"/> (политика чисел проекта, §5.2
    /// TASK_implementation_state_integrity_rev1.md). null проходит без изменений.
    /// </summary>
    public EventAppraisalOverride(float? deservingness = null, float? presumedDesirabilityForOther = null)
    {
        Deservingness = Normalize(deservingness);
        PresumedDesirabilityForOther = Normalize(presumedDesirabilityForOther);
    }

    /// <summary>Заслуженность исхода пациентом ∈ [-1,1]: &gt;0 — заслужил, &lt;0 — не заслужил; null — авто по Merit.</summary>
    public float? Deservingness { get; }

    /// <summary>Предполагаемая желательность события для пациента ∈ [-1,1]; null — авто по effect действия.</summary>
    public float? PresumedDesirabilityForOther { get; }

    /// <summary>Отсутствие переопределений — значение по умолчанию, безопасное без конструктора.</summary>
    public static EventAppraisalOverride None => default;

    private static float? Normalize(float? value) => value.HasValue ? ClampSigned(value.Value) : null;

    private static float ClampSigned(float v)
    {
        if (!float.IsFinite(v))
        {
            throw new ArgumentOutOfRangeException(nameof(v), v, "Переопределение должно быть конечным числом (NaN и ±∞ недопустимы).");
        }

        return Math.Clamp(v, -1f, 1f);
    }
}

/// <summary>
/// Контекст оценки желательности одного события для одного воспринимающего (этап C):
/// передаёт живые зависимости без захвата ссылки на экземпляр
/// <see cref="Simulation.SocialDynamicsEngine"/> — источник желательности получает всё
/// необходимое явно и потому переживает пересоздание движка. <see cref="PatientIsNpc"/> —
/// ФАКТИЧЕСКИЙ факт реестра (движок передаёт <c>_npcs.ContainsKey(patientId)</c>), а не
/// предположение вызывающего.
/// </summary>
public readonly struct DesirabilityContext
{
    public DesirabilityContext(
        GameEvent @event,
        int perceiverId,
        bool patientIsNpc,
        ActionDictionary actions,
        IAttitudeSource attitudeSource,
        Appraisal perceiverAppraisal,
        EventAppraisalOverride @override)
    {
        Event = @event;
        PerceiverId = perceiverId;
        PatientIsNpc = patientIsNpc;
        Actions = actions;
        AttitudeSource = attitudeSource;
        PerceiverAppraisal = perceiverAppraisal;
        Override = @override;
    }

    /// <summary>Оцениваемое событие.</summary>
    public GameEvent Event { get; }

    /// <summary>Воспринимающий, от чьего имени идёт оценка.</summary>
    public int PerceiverId { get; }

    /// <summary>Пациент события — зарегистрированный NPC (фактический факт реестра движка).</summary>
    public bool PatientIsNpc { get; }

    /// <summary>Объективный словарь действий (effect действия — приближение d_other [П]).</summary>
    public ActionDictionary Actions { get; }

    /// <summary>Источник attitude воспринимающего (для NPC — SocialRelation.Liking ребра).</summary>
    public IAttitudeSource AttitudeSource { get; }

    /// <summary>Субъективные оценки воспринимающего (praise, Merit).</summary>
    public Appraisal PerceiverAppraisal { get; }

    /// <summary>Контекстные переопределения события; <see cref="EventAppraisalOverride.None"/> — без них.</summary>
    public EventAppraisalOverride Override { get; }
}

/// <summary>
/// Оценка желательности события (этап C, ADR-019): два униполярных канала
/// desirability-for-self (сопутствующий Well-being, OCC-2e гл. 5, с. 112, сноска 3) и
/// четыре потенциала Fortunes-of-others. Каналы неотрицательны и независимы — смешанные
/// чувства (HappyFor + Resentment, Joy + Distress) допускаются и не схлопываются
/// (OCC-2e, гл. 3, с. 64; гл. 5, с. 118). <see cref="PresumedOther"/> — фактическая
/// желательность для другого, по знаку которой выбирается тип Fortunes (табл. 5.2):
/// d_other &gt; 0 → HappyFor/Resentment, d_other &lt; 0 → Schadenfreude/SorryFor.
/// </summary>
public readonly struct DesirabilityAssessment
{
    public DesirabilityAssessment(
        float wellBeingPositive,
        float wellBeingNegative,
        float presumedOther,
        float fortunesPositive,
        float fortunesNegative,
        bool hasFortunesOfOthers)
    {
        WellBeingPositive = wellBeingPositive;
        WellBeingNegative = wellBeingNegative;
        PresumedOther = presumedOther;
        FortunesPositive = fortunesPositive;
        FortunesNegative = fortunesNegative;
        HasFortunesOfOthers = hasFortunesOfOthers;
    }

    /// <summary>Положительный канал desirability-for-self → Joy/Hope/Disappointment по статусу.</summary>
    public float WellBeingPositive { get; }

    /// <summary>Отрицательный канал desirability-for-self → Distress/Fear/Relief по статусу.</summary>
    public float WellBeingNegative { get; }

    /// <summary>Фактическая предполагаемая желательность для другого (d_other); знак задаёт типы Fortunes.</summary>
    public float PresumedOther { get; }

    /// <summary>Положительный Fortunes-потенциал → HappyFor (d_other &gt; 0) или Schadenfreude (d_other &lt; 0).</summary>
    public float FortunesPositive { get; }

    /// <summary>Отрицательный Fortunes-потенциал → Resentment (d_other &gt; 0) или SorryFor (d_other &lt; 0).</summary>
    public float FortunesNegative { get; }

    /// <summary>Активен ли случай Fortunes-of-others (Occurred + другой NPC + d_other ≠ 0).</summary>
    public bool HasFortunesOfOthers { get; }
}

/// <summary>
/// Точка расширения модели желательности (этап C, ADR-019): единая оценка
/// desirability-for-self и Fortunes-of-others вынесена за интерфейс, чтобы сторонние
/// игровые BDI/GOAP-движки могли подставить собственную теорию желательности, не трогая
/// остальной конвейер (Modulate → AddCompounds → GateActivation → Merge).
/// </summary>
public interface IDesirabilitySource
{
    /// <summary>Оценивает желательность события для воспринимающего. Чистая операция без аллокаций в куче.</summary>
    DesirabilityAssessment Evaluate(in DesirabilityContext context);
}

/// <summary>
/// Стандартный источник желательности (этап C, ADR-019): согласованная модель
/// TASK_GLM_stageC_fortunes_rev1.md §5 — ветвь Fortunes-of-others при
/// «Occurred + пациент — другой зарегистрированный NPC + d_other ≠ 0» и побитово прежняя
/// Well-being/Prospect-логика Ochs во всех остальных случаях. Stateless-синглтон
/// <see cref="Default"/>: не хранит ни состояния, ни ссылки на движок — всё необходимое
/// приходит <see cref="DesirabilityContext"/>, поэтому пересоздание движка его не
/// инвалидирует.
/// </summary>
public sealed class EngineDesirabilitySource : IDesirabilitySource
{
    /// <summary>Единственный экземпляр; источник не имеет состояния.</summary>
    public static EngineDesirabilitySource Default { get; } = new();

    private EngineDesirabilitySource()
    {
    }

    public DesirabilityAssessment Evaluate(in DesirabilityContext context)
    {
        var evt = context.Event;

        // Граница ветви (§5.1): Occurred + пациент — ДРУГОЙ зарегистрированный NPC.
        // Self, не-NPC объект, Prospective и Disconfirmed идут прежней логикой Ochs.
        bool otherNpcCase =
            evt.Status == EventStatus.Occurred &&
            evt.PatientId != context.PerceiverId &&
            context.PatientIsNpc;

        // d_other: явное переопределение или объективный эффект действия [П]
        // (субъективность desirability-for-other — возможная ошибка наблюдателя, OCC-2e гл. 4).
        float? explicitOther = context.Override.PresumedDesirabilityForOther;

        // Явный 0f при активном случае — осознанная нейтральность события для другого:
        // Fortunes и сопутствующий Well-being обнуляются (строгое различение null и 0f).
        if (otherNpcCase && explicitOther == 0f)
        {
            return default;
        }

        float dOther = explicitOther ?? context.Actions.GetEffect(evt.Action);

        // Ненулевой d_other открывает ветвь Fortunes; d_other == 0 без override — «остальной
        // случай»: Well-being работает по прежней формуле Ochs (effect == 0 считается
        // неотрицательным), Fortunes — нули.
        if (otherNpcCase && dOther != 0f)
        {
            return EvaluateFortunesCase(in context, dOther);
        }

        return EvaluateWellBeingCase(in context);
    }

    /// <summary>
    /// Ветвь Fortunes-of-others (§5.2–5.3): два униполярных канала — симпатия (знак L
    /// относительно знака d_other) и справедливость (знак D) — с магнитудами [П]: среднее
    /// геометрическое √(|x|·|d_other|) для Fortunes (гладкость в нуле: почти незнакомый не
    /// даёт скачка 0 → 0.45) и среднее арифметическое для Well-being (побитовая
    /// совместимость с формулой Ochs при D == 0). Конфликт знаков каналов ослабляет канал
    /// симпатии в обоих представлениях одинаково (Н2), чтобы Fortunes и Well-being
    /// согласованно проходили порог.
    /// </summary>
    private static DesirabilityAssessment EvaluateFortunesCase(in DesirabilityContext context, float dOther)
    {
        var evt = context.Event;

        // L: диспозиционная симпатия к пациенту (для NPC — SocialRelation.Liking ребра, OCC-2e гл. 4).
        float liking = context.AttitudeSource.GetAttitude(evt.PatientId);

        // D: заслуженность исхода — переопределение или фоновая добропорядочность пациента:
        // добропорядочному (Merit > 0) хорошее — заслужено (D > 0 при d_other > 0), плохое —
        // не заслужено (D < 0 при d_other < 0); у дурного — наоборот. Явный 0f перекрывает Merit.
        float deservingness = context.Override.Deservingness
            ?? MathF.Sign(dOther) * context.PerceiverAppraisal.GetMerit(evt.PatientId);

        // Occurred ⇒ Certainty ∈ (0,1]; масштаб применяется ровно один раз (слухи — тем же путём).
        float scale = evt.Certainty;

        float signL = liking == 0f ? 0f : MathF.Sign(liking) * MathF.Sign(dOther);
        float signD = deservingness == 0f ? 0f : MathF.Sign(deservingness);

        float magnitudeFortunes = MathF.Sqrt(MathF.Abs(liking) * MathF.Abs(dOther));
        float magnitudeWellBeing = (MathF.Abs(liking) + MathF.Abs(dOther)) / 2f;
        float magnitudeDeserving = MathF.Sqrt(MathF.Abs(deservingness) * MathF.Abs(dOther));

        // Н2: конфликт «симпатия против справедливости» (друг получает незаслуженное, враг —
        // заслуженное) ослабляет канал симпатии пропорционально |D| в ОБОИХ представлениях.
        if (liking != 0f && deservingness != 0f && signL != signD)
        {
            float attenuation = 1f - EmotionRules.ConflictAttenuation * MathF.Abs(deservingness);
            magnitudeFortunes *= attenuation;
            magnitudeWellBeing *= attenuation;
        }

        float fortunesPositive = EmotionRules.NoisyOr(
            signL > 0f ? magnitudeFortunes : 0f,
            signD > 0f ? magnitudeDeserving : 0f) * scale;
        float fortunesNegative = EmotionRules.NoisyOr(
            signL < 0f ? magnitudeFortunes : 0f,
            signD < 0f ? magnitudeDeserving : 0f) * scale;
        float wellBeingPositive = EmotionRules.NoisyOr(
            signL > 0f ? magnitudeWellBeing : 0f,
            signD > 0f ? magnitudeDeserving : 0f) * scale;
        float wellBeingNegative = EmotionRules.NoisyOr(
            signL < 0f ? magnitudeWellBeing : 0f,
            signD < 0f ? magnitudeDeserving : 0f) * scale;

        return new DesirabilityAssessment(
            wellBeingPositive, wellBeingNegative, dOther, fortunesPositive, fortunesNegative, true);
    }

    /// <summary>
    /// Прежняя Well-being/Prospect-логика Ochs, побитово: attitude ≠ 0 → интенсивность
    /// avg(|attitude|, |effect|), знак — sign(effect ≥ 0)·sign(attitude), масштаб —
    /// Certainty (Disconfirmed: без масштаба, сила несбывшегося ожидания). Self, объекты,
    /// Prospective/Disconfirmed и d_other == 0 без override приходят сюда.
    /// </summary>
    private static DesirabilityAssessment EvaluateWellBeingCase(in DesirabilityContext context)
    {
        var evt = context.Event;
        float effect = context.Actions.GetEffect(evt.Action);
        float attitude = context.AttitudeSource.GetAttitude(evt.PatientId);
        float scale = evt.Status == EventStatus.Disconfirmed ? 1f : evt.Certainty;

        if (attitude == 0f)
        {
            return default;
        }

        // effect = 0 считается «положительным» наравне с effect > 0 (рис. 2 Ochs) — это НЕ
        // обычный знак (sign(0) = 0), поэтому сравнение явное.
        float effectSign = effect >= 0f ? 1f : -1f;
        float attitudeSign = attitude > 0f ? 1f : -1f;
        float desirability = effectSign * attitudeSign;
        float intensity = (MathF.Abs(attitude) + MathF.Abs(effect)) / 2f * scale;

        return desirability > 0f
            ? new DesirabilityAssessment(intensity, 0f, effect, 0f, 0f, false)
            : new DesirabilityAssessment(0f, intensity, effect, 0f, 0f, false);
    }
}
