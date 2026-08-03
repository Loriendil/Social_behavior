namespace RelationshipCore.Dynamics;

/// <summary>
/// Мост «отношение — действие»: позволяет слуху, описывающему действие, порождать
/// событие модели Ochs ⟨agent, action, patient, dc⟩. Реализуют только прикладные
/// типы relationship, обозначающие действия; <see cref="SocialRelation"/>, будучи
/// отношением, этот интерфейс не реализует.
/// </summary>
public interface IActionCarrying
{
    /// <summary>
    /// Преобразует отношение-действие в событие. <paramref name="dc"/> передаётся извне
    /// (например, certainty слуха). Момент симуляции не входит в событие — время задаёт
    /// вызывающая сторона при <c>Perceive(perceiverId, evt, time)</c>, поэтому тут его нет (E4-K10).
    /// </summary>
    GameEvent? ToEvent(float dc);
}
