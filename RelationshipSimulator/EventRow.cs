using RelationshipCore.Dynamics;
using RelationshipCore.Persistence;

namespace RelationshipSimulator;

/// <summary>
/// Строка DataGrid для одного шага сценария — прямое соответствие вызову
/// <see cref="RelationshipCore.Simulation.SocialDynamicsEngine.Perceive(int, GameEvent, float)"/>.
/// Обычный POCO: значения читаются только в момент запуска сценария, живой реактивности не нужно.
/// </summary>
public sealed class EventRow
{
    /// <summary>Тип шага сценария (E6-W10).</summary>
    public StepKind Kind { get; set; } = StepKind.Event;

    public int PerceiverId { get; set; }

    public int AgentId { get; set; }

    public int ActionId { get; set; }

    public int PatientId { get; set; }

    /// <summary>Статус события: свершилось / ожидается / не произошло.</summary>
    public EventStatus Status { get; set; } = EventStatus.Occurred;

    /// <summary>
    /// Уверенность в событии при статусе <see cref="EventStatus.Prospective"/>; для остальных
    /// статусов не используется, но сохраняется для удобства редактирования.
    /// </summary>
    public float Certainty { get; set; } = 1f;

    /// <summary>
    /// Вычисляемая достоверность для совместимости с движком: Occurred → 1,
    /// Prospective → Certainty, Disconfirmed → 0.
    /// </summary>
    public float Dc => Status switch
    {
        EventStatus.Occurred => 1f,
        EventStatus.Prospective => Certainty,
        EventStatus.Disconfirmed => 0f,
        _ => 1f,
    };

    public float Time { get; set; }
}
