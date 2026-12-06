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
        int? schadenfreudeCauseId)
    {
        Stimulus = stimulus;
        HappyForCauseId = happyForCauseId;
        SorryForCauseId = sorryForCauseId;
        ResentmentCauseId = resentmentCauseId;
        SchadenfreudeCauseId = schadenfreudeCauseId;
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
}
