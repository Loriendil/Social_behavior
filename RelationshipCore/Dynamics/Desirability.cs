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
/// <paramref name="activeAgentRole"/> (подэтап S2, ADR-021) — контекстный выбор роли
/// агента (OCC-2e гл. 4, с. 94): наблюдатель рассматривает действие агента от имени
/// указанной роли, и ожидаемость считается только по ней (<c>Origin = Explicit</c>),
/// без автоматического перебора A2. Работает при нескольких ролях агента, при ошибочной
/// атрибуции роли и при <c>UnknownAgent</c> («неизвестный в полицейской форме»); при
/// <c>NoAgent</c> атрибуции нет и роль игнорируется. Нормализуется <c>Trim()</c>;
/// пустая/пробельная не-null строка отклоняется — null и пустая строка НЕ эквивалентны
/// (пустая — ошибка ввода, а не «нет роли»).
/// </summary>
public readonly struct EventAppraisalOverride
{
    /// <summary>
    /// Конечные значения клампятся в [-1,1]; нефинитные (NaN, ±∞) отклоняются
    /// <see cref="ArgumentOutOfRangeException"/> (политика чисел проекта, §5.2
    /// TASK_implementation_state_integrity_rev1.md). null проходит без изменений.
    /// </summary>
    public EventAppraisalOverride(
        float? deservingness = null,
        float? presumedDesirabilityForOther = null,
        string? activeAgentRole = null)
    {
        Deservingness = Normalize(deservingness);
        PresumedDesirabilityForOther = Normalize(presumedDesirabilityForOther);
        ActiveAgentRole = NormalizeRole(activeAgentRole);
    }

    /// <summary>Заслуженность исхода пациентом ∈ [-1,1]: &gt;0 — заслужил, &lt;0 — не заслужил; null — авто по Merit.</summary>
    public float? Deservingness { get; }

    /// <summary>Предполагаемая желательность события для пациента ∈ [-1,1]; null — авто по effect действия.</summary>
    public float? PresumedDesirabilityForOther { get; }

    /// <summary>
    /// Контекстная роль агента (подэтап S2): ожидаемость действия оценивается только по
    /// ней; null — автоматический перебор ролей зарегистрированного агента (A2).
    /// Хранится после <c>Trim()</c> — существующая ссылка вызывающего, без новой строки.
    /// </summary>
    public string? ActiveAgentRole { get; }

    /// <summary>Отсутствие переопределений — значение по умолчанию, безопасное без конструктора.</summary>
    public static EventAppraisalOverride None => default;

    private static float? Normalize(float? value) => value.HasValue ? ClampSigned(value.Value) : null;

    private static string? NormalizeRole(string? role)
    {
        if (role is null)
        {
            return null;
        }

        var trimmed = role.Trim();
        if (trimmed.Length == 0)
        {
            throw new ArgumentException(
                "ActiveAgentRole не может быть пустой или пробельной строкой; отсутствие роли задаётся null.",
                nameof(role));
        }

        return trimmed;
    }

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
/// Подэтап S1 (ADR-020): <see cref="IndirectBeliefSource"/> открывает ветви косвенных
/// Fortunes-of-others (убеждения воспринимающего об отношениях третьих лиц к пациенту);
/// <see cref="CognitiveUnitStrength"/> — предвычисленная движком сила когнитивной единицы
/// «формальное Я» для Pride/SelfReproach (0 — единица не активна). Подэтап S2 (ADR-021):
/// <see cref="RoleExpectedness"/> — предвычисленная движком ожидаемость действия по
/// выбранной роли (явная или победившая в A2). Все новые параметры имеют умолчания
/// (null/0/0), сохраняющие прежние вызовы.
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
        EventAppraisalOverride @override,
        IIndirectBeliefSource? indirectBeliefSource = null,
        float cognitiveUnitStrength = 0f,
        float roleExpectedness = 0f)
    {
        if (!float.IsFinite(cognitiveUnitStrength) || cognitiveUnitStrength is < 0f or > 1f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(cognitiveUnitStrength), cognitiveUnitStrength,
                "Сила когнитивной единицы должна быть конечной и в [0,1].");
        }

        if (!float.IsFinite(roleExpectedness) || roleExpectedness is < -1f or > 1f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(roleExpectedness), roleExpectedness,
                "Ожидаемость роли должна быть конечной и в [-1,1].");
        }

        Event = @event;
        PerceiverId = perceiverId;
        PatientIsNpc = patientIsNpc;
        Actions = actions;
        AttitudeSource = attitudeSource;
        PerceiverAppraisal = perceiverAppraisal;
        Override = @override;
        IndirectBeliefSource = indirectBeliefSource;
        CognitiveUnitStrength = cognitiveUnitStrength;
        RoleExpectedness = roleExpectedness;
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

    /// <summary>
    /// Источник косвенных убеждений воспринимающего (подэтап S1): его рёбра (прямые и
    /// косвенные) и реестр NPC. null — косвенные кандидаты Fortunes не вычисляются
    /// (прежний контракт этапа C для пользовательских источников без агрегации).
    /// </summary>
    public IIndirectBeliefSource? IndirectBeliefSource { get; }

    /// <summary>
    /// Сила когнитивной единицы «формальное Я» ∈ [0,1] (подэтап S1, «Strength of cognitive
    /// unit», OCC-2e гл. 4, с. 91–93): предвычислена движком по общим группам
    /// (прямое объективное <see cref="Groups.MemberRelationship"/> + косвенное
    /// <see cref="Groups.MembershipBelief"/>(true) об агенте) и solidarities; 0 — единица
    /// не активна. Нефинитные значения и значения вне [0,1] отклоняются конструктором.
    /// </summary>
    public float CognitiveUnitStrength { get; }

    /// <summary>
    /// Ожидаемость действия агента по выбранной роли ∈ [-1,1] (подэтап S2, локальная
    /// переменная incongruity, OCC-2e гл. 4, с. 93–94; гл. 7, с. 160): предвычислена
    /// движком — явная <c>ActiveAgentRole</c> переопределения (Origin = Explicit) либо
    /// победившая роль автоматического перебора A2 по ролям зарегистрированного агента;
    /// 0 — ожидания нет, ветви Attribution работают побитово как в S1. Значение уже
    /// нормализовано (<see cref="RoleExpectations.NormalizeExpectedness"/>); нефинитные
    /// и вне [-1,1] отклоняются конструктором как защита границы.
    /// </summary>
    public float RoleExpectedness { get; }
}

/// <summary>
/// Источник косвенных убеждений воспринимающего для ветви Fortunes-of-others (подэтап S1,
/// ADR-020): живые зависимости движка, передаваемые <see cref="DesirabilityContext"/> без
/// захвата ссылки на экземпляр движка в stateless-синглтон
/// <see cref="EngineDesirabilitySource.Default"/>. Движок подключает собственный адаптер
/// на каждое восприятие (по образцу <see cref="IAttitudeSource"/>).
/// </summary>
public interface IIndirectBeliefSource
{
    /// <summary>Все рёбра, хранящиеся у воспринимающего (прямые и косвенные).</summary>
    IReadOnlyList<IEdge> GetPerceiverEdges(int perceiverId);

    /// <summary>Зарегистрирован ли <paramref name="entityId"/> как NPC в реестре движка.</summary>
    bool IsRegisteredNpc(int entityId);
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
/// Агрегированная оценка желательности всего события (подэтап S1, ADR-020): результат
/// конкуренции прямого кандидата (пациент) и всех косвенных (третьи лица, о которых у
/// воспринимающего есть убеждения об их отношении к пациенту) — по каждому из четырёх
/// типов Fortunes независимо, с детерминированным tie-break по меньшему EntityId.
/// Сопутствующий Well-being агрегируется отдельно максимумами каналов.
/// Каждый ненулевой потенциал обязан иметь непустую причину победившего кандидата —
/// отсутствие причины при ненулевом потенциале есть нарушение внутреннего инварианта.
/// </summary>
public readonly struct AggregatedDesirabilityAssessment
{
    public AggregatedDesirabilityAssessment(
        float wellBeingPositive,
        float wellBeingNegative,
        float happyForPotential,
        float sorryForPotential,
        float resentmentPotential,
        float schadenfreudePotential,
        int? happyForCauseId,
        int? sorryForCauseId,
        int? resentmentCauseId,
        int? schadenfreudeCauseId)
    {
        WellBeingPositive = wellBeingPositive;
        WellBeingNegative = wellBeingNegative;
        HappyForPotential = happyForPotential;
        SorryForPotential = sorryForPotential;
        ResentmentPotential = resentmentPotential;
        SchadenfreudePotential = schadenfreudePotential;
        HappyForCauseId = happyForCauseId;
        SorryForCauseId = sorryForCauseId;
        ResentmentCauseId = resentmentCauseId;
        SchadenfreudeCauseId = schadenfreudeCauseId;
    }

    /// <summary>Максимум положительных каналов Well-being всех кандидатов → Joy/Hope/Disappointment.</summary>
    public float WellBeingPositive { get; }

    /// <summary>Максимум отрицательных каналов Well-being всех кандидатов → Distress/Fear/Relief.</summary>
    public float WellBeingNegative { get; }

    /// <summary>Победивший потенциал HappyFor (прямой или косвенный кандидат).</summary>
    public float HappyForPotential { get; }

    /// <summary>Победивший потенциал SorryFor.</summary>
    public float SorryForPotential { get; }

    /// <summary>Победивший потенциал Resentment.</summary>
    public float ResentmentPotential { get; }

    /// <summary>Победивший потенциал Schadenfreude.</summary>
    public float SchadenfreudePotential { get; }

    /// <summary>Причина победившего кандидата HappyFor; null допустим только при нулевом потенциале.</summary>
    public int? HappyForCauseId { get; }

    /// <summary>Причина победившего кандидата SorryFor; null допустим только при нулевом потенциале.</summary>
    public int? SorryForCauseId { get; }

    /// <summary>Причина победившего кандидата Resentment; null допустим только при нулевом потенциале.</summary>
    public int? ResentmentCauseId { get; }

    /// <summary>Причина победившего кандидата Schadenfreude; null допустим только при нулевом потенциале.</summary>
    public int? SchadenfreudeCauseId { get; }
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
/// Агрегированный источник желательности (подэтап S1, ADR-020): как <see cref="IDesirabilitySource"/>,
/// но с причинами четырёх Fortunes-типов — по одному на каждый победивший (прямой или
/// косвенный) кандидат. <see cref="EngineDesirabilitySource.Default"/> реализует этот
/// интерфейс; источник, реализующий только <see cref="IDesirabilitySource"/>, обрабатывается
/// прежним путём без повторного вычисления косвенных кандидатов.
/// </summary>
public interface IAggregatedDesirabilitySource : IDesirabilitySource
{
    /// <summary>Агрегированная оценка события с причинами победивших кандидатов. Без аллокаций в куче.</summary>
    AggregatedDesirabilityAssessment EvaluateAggregated(in DesirabilityContext context);
}

/// <summary>
/// Стандартный источник желательности (этап C, ADR-019): согласованная модель
/// TASK_GLM_stageC_fortunes_rev1.md §5 — ветвь Fortunes-of-others при
/// «Occurred + пациент — другой зарегистрированный NPC + d_other ≠ 0» и побитово прежняя
/// Well-being/Prospect-логика Ochs во всех остальных случаях. Stateless-синглтон
/// <see cref="Default"/>: не хранит ни состояния, ни ссылки на движок — всё необходимое
/// приходит <see cref="DesirabilityContext"/> (источник косвенных убеждений и сила
/// когнитивной единицы — адаптеры движка, создаваемые на каждое восприятие), поэтому
/// пересоздание движка его не инвалидирует.
/// Подэтап S1 (ADR-020): реализует <see cref="IAggregatedDesirabilitySource"/> —
/// <see cref="EvaluateAggregated"/> конкурирует прямой кандидат (пациент) с косвенными
/// (третьи лица, о отношении которых к пациенту у воспринимающего есть убеждения) по
/// каждому Fortunes-типу независимо, с tie-break по меньшему EntityId; явный
/// PresumedDesirabilityForOther = 0 обнуляет только прямого кандидата и НЕ прекращает
/// поиск косвенных.
/// </summary>
public sealed class EngineDesirabilitySource : IDesirabilitySource, IAggregatedDesirabilitySource
{
    /// <summary>Единственный экземпляр; источник не имеет состояния.</summary>
    public static EngineDesirabilitySource Default { get; } = new();

    private EngineDesirabilitySource()
    {
    }

    public DesirabilityAssessment Evaluate(in DesirabilityContext context)
    {
        return EvaluateDirectCandidate(in context);
    }

    public AggregatedDesirabilityAssessment EvaluateAggregated(in DesirabilityContext context)
    {
        var evt = context.Event;

        // Прямой кандидат — прежний контракт этапа C (включая обнуление явным 0f);
        // ранний выход здесь запрещён: обнуление касается ТОЛЬКО прямого кандидата.
        var direct = EvaluateDirectCandidate(in context);

        // Распределить прямой вклад по четырём типам (причина — сам пациент; возможен
        // только при активном прямом случае: пациент — другой NPC).
        float happyFor = 0f, sorryFor = 0f, resentment = 0f, schadenfreude = 0f;
        int? happyForCause = null, sorryForCause = null, resentmentCause = null, schadenfreudeCause = null;
        if (direct.HasFortunesOfOthers)
        {
            if (direct.PresumedOther > 0f)
            {
                happyFor = direct.FortunesPositive;
                happyForCause = direct.FortunesPositive > 0f ? evt.PatientId : null;
                resentment = direct.FortunesNegative;
                resentmentCause = direct.FortunesNegative > 0f ? evt.PatientId : null;
            }
            else if (direct.PresumedOther < 0f)
            {
                schadenfreude = direct.FortunesPositive;
                schadenfreudeCause = direct.FortunesPositive > 0f ? evt.PatientId : null;
                sorryFor = direct.FortunesNegative;
                sorryForCause = direct.FortunesNegative > 0f ? evt.PatientId : null;
            }
        }

        float wellBeingPositive = direct.WellBeingPositive;
        float wellBeingNegative = direct.WellBeingNegative;

        // Косвенные кандидаты (подэтап S1): Occurred + ненулевой объективный effect +
        // доступный источник убеждений. Override прямого кандидета НЕ влияет на косвенных:
        // d_other кандидата считается от effect действия, заслуженность — от фонового Merit
        // третьего лица (спецификация S1 §2.3–2.4).
        if (evt.Status == EventStatus.Occurred && context.IndirectBeliefSource is not null)
        {
            float effect = context.Actions.GetEffect(evt.Action);
            if (effect != 0f)
            {
                foreach (var edge in context.IndirectBeliefSource.GetPerceiverEdges(context.PerceiverId))
                {
                    // Отбор кандидатов (спецификация S1 §2.2): косвенное ребро воспринимающего
                    // об отношении ДРУГОГО узла именно к пациенту; автор отношения — не сам
                    // воспринимающий и не пациент; отношение содержит симпатию; автор — NPC.
                    if (edge.From.EntityId == context.PerceiverId ||
                        edge.To.EntityId != evt.PatientId ||
                        edge.From.EntityId == evt.PatientId ||
                        edge.Relationship is not SocialRelation indirectRelation ||
                        indirectRelation.Liking == 0f)
                    {
                        continue;
                    }

                    int candidateId = edge.From.EntityId;
                    if (!context.IndirectBeliefSource.IsRegisteredNpc(candidateId))
                    {
                        continue;
                    }

                    // d_other кандидата [П]: знак отношения третьего лица к пациенту относительно
                    // знака effect, магнитуда — среднее геометрическое (гладкость в нуле, единообразно
                    // с 6B этапа C: liking<0 и effect<0 → d_other>0 — «муж-тиран», OCC-2e, с. 86).
                    float presumedOther = MathF.Sign(indirectRelation.Liking) * MathF.Sign(effect)
                        * MathF.Sqrt(MathF.Abs(indirectRelation.Liking) * MathF.Abs(effect));

                    float candidateLiking = context.AttitudeSource.GetAttitude(candidateId);
                    float candidateDeservingness = MathF.Sign(presumedOther) * context.PerceiverAppraisal.GetMerit(candidateId);

                    var channels = EvaluateChannels(
                        presumedOther, candidateLiking, candidateDeservingness, evt.Certainty);

                    wellBeingPositive = MathF.Max(wellBeingPositive, channels.WellBeingPositive);
                    wellBeingNegative = MathF.Max(wellBeingNegative, channels.WellBeingNegative);

                    // Конкуренция за тип (по знаку d_other кандидата — табл. 5.2 OCC-2e):
                    // побеждает строго больший потенциал, при равенстве — меньший EntityId.
                    float positivePotential, negativePotential;
                    int? positiveCause, negativeCause;
                    if (presumedOther > 0f)
                    {
                        positivePotential = happyFor;
                        positiveCause = happyForCause;
                        negativePotential = resentment;
                        negativeCause = resentmentCause;
                    }
                    else
                    {
                        positivePotential = schadenfreude;
                        positiveCause = schadenfreudeCause;
                        negativePotential = sorryFor;
                        negativeCause = sorryForCause;
                    }

                    ConsiderCandidate(channels.FortunesPositive, candidateId, ref positivePotential, ref positiveCause);
                    ConsiderCandidate(channels.FortunesNegative, candidateId, ref negativePotential, ref negativeCause);

                    if (presumedOther > 0f)
                    {
                        happyFor = positivePotential;
                        happyForCause = positiveCause;
                        resentment = negativePotential;
                        resentmentCause = negativeCause;
                    }
                    else
                    {
                        schadenfreude = positivePotential;
                        schadenfreudeCause = positiveCause;
                        sorryFor = negativePotential;
                        sorryForCause = negativeCause;
                    }
                }
            }
        }

        // Внутренний инвариант (спецификация S1 §3.3): каждый ненулевой Fortunes-потенциал
        // обязан иметь причину победившего кандидата; тихий fallback на пациента запрещён.
        VerifyCauseInvariant(happyFor, happyForCause, nameof(AggregatedDesirabilityAssessment.HappyForPotential));
        VerifyCauseInvariant(sorryFor, sorryForCause, nameof(AggregatedDesirabilityAssessment.SorryForPotential));
        VerifyCauseInvariant(resentment, resentmentCause, nameof(AggregatedDesirabilityAssessment.ResentmentPotential));
        VerifyCauseInvariant(schadenfreude, schadenfreudeCause, nameof(AggregatedDesirabilityAssessment.SchadenfreudePotential));

        return new AggregatedDesirabilityAssessment(
            wellBeingPositive, wellBeingNegative,
            happyFor, sorryFor, resentment, schadenfreude,
            happyForCause, sorryForCause, resentmentCause, schadenfreudeCause);
    }

    /// <summary>
    /// Конкуренция кандидата за тип: строго больший потенциал побеждает; при строгом
    /// равенстве — меньший EntityId (результат не зависит от порядка рёбер в графе).
    /// </summary>
    private static void ConsiderCandidate(float potential, int candidateId, ref float best, ref int? cause)
    {
        if (potential > 0f && (best < potential || (best == potential && (cause is null || candidateId < cause))))
        {
            best = potential;
            cause = candidateId;
        }
    }

    private static void VerifyCauseInvariant(float potential, int? cause, string propertyName)
    {
        if (potential > 0f && cause is null)
        {
            throw new InvalidOperationException(
                $"Ненулевой потенциал {propertyName} = {potential} не имеет причины победившего кандидата — " +
                "нарушение внутреннего инварианта агрегированного источника желательности (S1 §3.3).");
        }
    }

    /// <summary>
    /// Прямой кандидат события — прежняя модель этапа C (ADR-019): активный случай
    /// «Occurred + другой NPC» с d_other из override/effect (явный 0f обнуляет кандидата
    /// целиком), иначе — побитово прежняя Well-being/Prospect-логика Ochs.
    /// </summary>
    private static DesirabilityAssessment EvaluateDirectCandidate(in DesirabilityContext context)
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
        // Fortunes и сопутствующий Well-being ПРЯМОГО кандидата обнуляются (строгое
        // различение null и 0f). Косвенные кандидаты (S1) здесь НЕ отсекаются.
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

        var channels = EvaluateChannels(dOther, liking, deservingness, scale);

        return new DesirabilityAssessment(
            channels.WellBeingPositive, channels.WellBeingNegative, dOther,
            channels.FortunesPositive, channels.FortunesNegative, true);
    }

    /// <summary>
    /// Общие каналы двух униполярных групп (этап C 6B + Н2 + 3A; переиспользуются подэтапом
    /// S1 для косвенных кандидатов): симпатия (L относительно d_other) и справедливость (D),
    /// магнитуды — среднее геометрическое для Fortunes и арифметическое для Well-being,
    /// конкурентное ослабление при конфликте знаков, объединение сонаправленных noisy-OR,
    /// однократное масштабирование.
    /// </summary>
    private static (float FortunesPositive, float FortunesNegative, float WellBeingPositive, float WellBeingNegative)
        EvaluateChannels(float dOther, float liking, float deservingness, float scale)
    {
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

        return (fortunesPositive, fortunesNegative, wellBeingPositive, wellBeingNegative);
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
