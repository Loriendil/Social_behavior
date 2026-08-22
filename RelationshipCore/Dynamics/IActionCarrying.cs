namespace RelationshipCore.Dynamics;

/// <summary>
/// Мост «отношение — действие»: позволяет слуху, описывающему совершённое действие, порождать
/// событие модели Ochs ⟨agent, action, patient, Occurred, certainty⟩. Реализуют только прикладные
/// типы relationship, обозначающие действия; <see cref="SocialRelation"/>, будучи
/// отношением, этот интерфейс не реализует.
/// </summary>
public interface IActionCarrying
{
    /// <summary>
    /// Преобразует отношение-действие в событие со статусом <see cref="EventStatus.Occurred"/>:
    /// знание описывает совершённое действие, а <paramref name="certainty"/> передаётся извне
    /// (уверенность слуха) и выражает неуверенность воспринимающего в свершившемся факте.
    /// Момент симуляции не входит в событие — время задаёт вызывающая сторона при
    /// <c>Perceive(perceiverId, evt, time)</c>, поэтому тут его нет (E4-K10).
    /// </summary>
    GameEvent? ToEvent(float certainty);
}
