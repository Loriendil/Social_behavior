namespace RelationshipCore.Dynamics;

/// <summary>
/// Стимул события вместе с причинами четырёх Fortunes-of-others (подэтап S1, ADR-020):
/// результат <c>EmotionRules.ComputeStimulusDetailed</c>. Причины проходят через
/// <c>PersonalityRules.Modulate → AddCompounds → GateActivation → Merge</c> вместе со
/// стимулом и записываются в <see cref="NpcState.EmotionCauses"/> только когда возникшая
/// компонента строго перебила затухший остаток (ADR-016). Для Well-being, Attribution и
/// Compounds причина остаётся прежней (агент события или null). Struct без аллокаций в куче.
/// </summary>
public readonly struct EmotionStimulusResult
{
    public EmotionStimulusResult(
        EmotionVector stimulus,
        int? happyForCauseId,
        int? sorryForCauseId,
        int? resentmentCauseId,
        int? schadenfreudeCauseId,
        bool attributionActive = false,
        float attributionBase = 0f,
        float attributionModulated = 0f)
    {
        Stimulus = stimulus;
        HappyForCauseId = happyForCauseId;
        SorryForCauseId = sorryForCauseId;
        ResentmentCauseId = resentmentCauseId;
        SchadenfreudeCauseId = schadenfreudeCauseId;
        AttributionActive = attributionActive;
        AttributionBase = attributionBase;
        AttributionModulated = attributionModulated;
    }

    /// <summary>Вектор стимула события (до модуляции личностью и составных).</summary>
    public EmotionVector Stimulus { get; }

    /// <summary>Причина победившего кандидата HappyFor; null — потенциал нулевой.</summary>
    public int? HappyForCauseId { get; }

    /// <summary>Причина победившего кандидата SorryFor; null — потенциал нулевой.</summary>
    public int? SorryForCauseId { get; }

    /// <summary>Причина победившего кандидата Resentment; null — потенциал нулевой.</summary>
    public int? ResentmentCauseId { get; }

    /// <summary>Причина победившего кандидата Schadenfreude; null — потенциал нулевой.</summary>
    public int? SchadenfreudeCauseId { get; }

    /// <summary>
    /// Подэтап S2: ветвь атрибуции фактически активна (praise ≠ 0, статус не Disconfirmed,
    /// Certainty &gt; 0, агент не NoAgent) — там вычислен и применён p_mod. Движок
    /// комбинирует это с собственным выбором роли в <c>RoleModulationTrace.IsApplied</c>.
    /// </summary>
    public bool AttributionActive { get; }

    /// <summary>Подэтап S2: базовая атрибуция p = |praise| активной ветви; 0 при неактивной.</summary>
    public float AttributionBase { get; }

    /// <summary>Подэтап S2: модулированная атрибуция p_mod активной ветви; 0 при неактивной.</summary>
    public float AttributionModulated { get; }
}
