using System.Text.Json;
using RelationshipCore.Dynamics;
using RelationshipCore.Persistence;

namespace RelationshipCore.Tests;

/// <summary>
/// Тестовый тип relationship, который описывает действие и умеет превращаться в событие Ochs.
/// Используется в тестах слухов для проверки стыковки с моделью Ochs через Occurred + certainty.
/// </summary>
internal sealed class ActionCarryingRelationship : IRelationship, IActionCarrying
{
    public ActionCarryingRelationship(int agentId, ActionId action, int patientId)
    {
        AgentId = agentId;
        Action = action;
        PatientId = patientId;
    }

    public int AgentId { get; }

    public ActionId Action { get; }

    public int PatientId { get; }

    public GameEvent? ToEvent(float certainty) =>
        new GameEvent(AgentId, Action, PatientId, EventStatus.Occurred, certainty);

    public bool Matches(IRelationship other) =>
        other is ActionCarryingRelationship r &&
        r.AgentId == AgentId &&
        r.Action.Value == Action.Value &&
        r.PatientId == PatientId;

    internal sealed class Serializer : IRelationshipSerializer<ActionCarryingRelationship>
    {
        public ActionCarryingRelationship Read(JsonElement element) =>
            new ActionCarryingRelationship(
                element.GetProperty("agentId").GetInt32(),
                new ActionId(element.GetProperty("actionId").GetInt32()),
                element.GetProperty("patientId").GetInt32());

        public void WritePayload(Utf8JsonWriter writer, ActionCarryingRelationship relationship, JsonSerializerOptions options)
        {
            writer.WriteNumber("agentId", relationship.AgentId);
            writer.WriteNumber("actionId", relationship.Action.Value);
            writer.WriteNumber("patientId", relationship.PatientId);
        }
    }
}
