namespace RelationshipSimulator;

/// <summary>
/// Пункт общего выпадающего списка целей (этап B, ветвь Attraction) — по образцу
/// <see cref="AgentOption"/>: NPC или объект (не-NPC узел графа). Список используется
/// колонками «Цель» (<c>AttitudeGrid.TargetEntityId</c>) и «Пациент»/«Объект»
/// (<c>EventGrid.PatientId</c>, <c>RumorGrid.PatientId</c>); объекты помечаются
/// суффиксом «(объект)». В отличие от списка агентов специальных значений
/// <see cref="RelationshipCore.Dynamics.GameEvent.NoAgent"/> /
/// <see cref="RelationshipCore.Dynamics.GameEvent.UnknownAgent"/> здесь нет:
/// цель attitude и пациент события/знания — всегда конкретная сущность графа.
/// </summary>
public sealed record TargetOption(int Id, string Display);
