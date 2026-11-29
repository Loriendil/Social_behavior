namespace RelationshipCore.Dynamics;

/// <summary>
/// Событие: кортеж ⟨agent, action, patient, status, certainty⟩ (раздел IV статьи Ochs).
/// <see cref="Dc"/> сохраняется как вычисляемое свойство для обратной совместимости:
/// Occurred → 1, Prospective → Certainty, Disconfirmed → 0.
/// </summary>
public readonly struct GameEvent
{
    /// <summary>Действие не требует агента («Боб мёртв») — ∅ в статье, раздел III-A-3.</summary>
    public const int NoAgent = int.MinValue;

    /// <summary>Воспринимающий не знает, кто совершил действие («кто-то украл сокровище») — ⊥.</summary>
    public const int UnknownAgent = int.MinValue + 1;

    /// <summary>
    /// Конструктор от legacy <paramref name="dc"/>. Сохранён для совместимости со старым
    /// кодом и снапшотами; новый код должен использовать явный статус через
    /// <see cref="Occurred"/>, <see cref="Prospective"/> или <see cref="Disconfirmed"/>.
    /// Конечный dc вне [0,1] клампится; нефинитный (NaN, ±∞) отклоняется
    /// ArgumentOutOfRangeException (§5.2 TASK_implementation_state_integrity_rev1.md).
    /// </summary>
    public GameEvent(int agentId, ActionId action, int patientId, float dc)
    {
        if (!float.IsFinite(dc))
        {
            throw new ArgumentOutOfRangeException(nameof(dc), dc, "Достоверность должна быть конечным числом.");
        }

        AgentId = agentId;
        Action = action;
        PatientId = patientId;
        (Status, Certainty) = MapLegacyDc(dc);
    }

    /// <summary>
    /// Конструктор с явным статусом. Статус и уверенность согласованы:
    /// <see cref="EventStatus.Disconfirmed"/> — <see cref="Certainty"/> принудительно 0
    /// (переданное значение игнорируется); <see cref="EventStatus.Occurred"/> — уверенность
    /// обязана быть в (0, 1], иначе <see cref="ArgumentOutOfRangeException"/>;
    /// <see cref="EventStatus.Prospective"/> — клампится в [0, 1].
    /// Нефинитная уверенность (NaN, ±∞) отклоняется ArgumentOutOfRangeException при любом
    /// статусе (§5.2 TASK_implementation_state_integrity_rev1.md).
    /// </summary>
    public GameEvent(int agentId, ActionId action, int patientId, EventStatus status, float certainty)
    {
        if (status != EventStatus.Disconfirmed && !float.IsFinite(certainty))
        {
            throw new ArgumentOutOfRangeException(
                nameof(certainty), certainty, "Уверенность должна быть конечным числом (NaN и ±∞ недопустимы).");
        }

        AgentId = agentId;
        Action = action;
        PatientId = patientId;
        Status = status;
        Certainty = status switch
        {
            EventStatus.Disconfirmed => 0f,
            EventStatus.Occurred => certainty is > 0f and <= 1f
                ? certainty
                : throw new ArgumentOutOfRangeException(
                    nameof(certainty), certainty,
                    "Свершившееся событие (Occurred) требует уверенность в (0, 1]; 0 — это Disconfirmed."),
            _ => Math.Clamp(certainty, 0f, 1f),
        };
    }

    public int AgentId { get; }

    public ActionId Action { get; }

    public int PatientId { get; }

    /// <summary>Статус события (Occurred / Prospective / Disconfirmed).</summary>
    public EventStatus Status { get; }

    /// <summary>
    /// Уверенность воспринимающего. Для <see cref="EventStatus.Prospective"/> — уверенность
    /// в том, что событие произойдёт; для <see cref="EventStatus.Occurred"/> — уверенность
    /// в свершившемся факте (масштабирует интенсивность joy/distress, см. EmotionRules);
    /// для <see cref="EventStatus.Disconfirmed"/> всегда 0.
    /// </summary>
    public float Certainty { get; }

    /// <summary>
    /// Вычисляемая достоверность: Occurred → 1 (независимо от <see cref="Certainty"/>),
    /// Prospective → Certainty, Disconfirmed → 0. Свойство совместимости со старым форматом
    /// ⟨agent, action, patient, dc⟩; в новой логике оно НЕ должно использоваться —
    /// работайте через <see cref="Status"/> + <see cref="Certainty"/>.
    /// </summary>
    public float Dc => ComputeDc(Status, Certainty);

    /// <summary>
    /// Та же формула статически (единая точка вычисления Dc — Hunyuan: раньше логика
    /// дублировалась в GameEvent, EventRow и SnapshotMapper.NormalizeEventSnapshot).
    /// </summary>
    public static float ComputeDc(EventStatus status, float certainty) => status switch
    {
        EventStatus.Occurred => 1f,
        EventStatus.Prospective => certainty,
        EventStatus.Disconfirmed => 0f,
        _ => 0f,
    };

    /// <summary>
    /// <c>true</c>, если агент идентифицирован (не <see cref="NoAgent"/> и не <see cref="UnknownAgent"/>).
    /// </summary>
    public bool HasIdentifiedAgent => AgentId != NoAgent && AgentId != UnknownAgent;

    /// <summary>Событие свершилось.</summary>
    public static GameEvent Occurred(int agentId, ActionId action, int patientId) =>
        new(agentId, action, patientId, EventStatus.Occurred, 1f);

    /// <summary>Событие ожидается с уверенностью <paramref name="certainty"/> ∈ (0,1).</summary>
    public static GameEvent Prospective(int agentId, ActionId action, int patientId, float certainty) =>
        new(agentId, action, patientId, EventStatus.Prospective, certainty);

    /// <summary>Ожидавшееся событие не произошло.</summary>
    public static GameEvent Disconfirmed(int agentId, ActionId action, int patientId) =>
        new(agentId, action, patientId, EventStatus.Disconfirmed, 0f);

    internal static (EventStatus Status, float Certainty) MapLegacyDc(float dc)
    {
        float clamped = Math.Clamp(dc, 0f, 1f);
        return clamped switch
        {
            <= 0f => (EventStatus.Disconfirmed, 0f),
            >= 1f => (EventStatus.Occurred, 1f),
            _ => (EventStatus.Prospective, clamped),
        };
    }
}
