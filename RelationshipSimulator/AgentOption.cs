namespace RelationshipSimulator;

/// <summary>
/// Пункт выпадающего списка агента события/слуха: числовой EntityId или специальное
/// значение <see cref="RelationshipCore.Dynamics.GameEvent.NoAgent"/> /
/// <see cref="RelationshipCore.Dynamics.GameEvent.UnknownAgent"/>.
/// </summary>
public sealed record AgentOption(int Id, string Display);
