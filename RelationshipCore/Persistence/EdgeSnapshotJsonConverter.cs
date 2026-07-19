using System.Text.Json;
using System.Text.Json.Serialization;

namespace RelationshipCore.Persistence;

/// <summary>
/// JsonConverter для <see cref="EdgeSnapshot"/>.
/// Нужен, чтобы при неизвестном дискриминаторе Relationship сообщить координаты ребра
/// (owner, from, to) вместе с именем типа.
/// </summary>
internal sealed class EdgeSnapshotJsonConverter : JsonConverter<EdgeSnapshot>
{
    private readonly RelationshipSerializerRegistry _registry;

    public EdgeSnapshotJsonConverter(RelationshipSerializerRegistry registry)
    {
        _registry = registry;
    }

    public override EdgeSnapshot Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var element = document.RootElement.Clone();

        var ownerId = element.GetProperty("ownerId").GetInt32();
        var fromId = element.GetProperty("fromId").GetInt32();
        var toId = element.GetProperty("toId").GetInt32();
        var isHistory = element.GetProperty("isHistory").GetBoolean();

        var relationships = new List<IRelationship>();
        foreach (var relationshipElement in element.GetProperty("relationships").EnumerateArray())
        {
            relationships.Add(ReadRelationship(relationshipElement, ownerId, fromId, toId));
        }

        return new EdgeSnapshot(ownerId, fromId, toId, isHistory, relationships);
    }

    public override void Write(Utf8JsonWriter writer, EdgeSnapshot value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteNumber("ownerId", value.OwnerId);
        writer.WriteNumber("fromId", value.FromId);
        writer.WriteNumber("toId", value.ToId);
        writer.WriteBoolean("isHistory", value.IsHistory);
        writer.WritePropertyName("relationships");
        writer.WriteStartArray();
        foreach (var relationship in value.Relationships)
        {
            _registry.Write(writer, relationship, options);
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private IRelationship ReadRelationship(JsonElement element, int ownerId, int fromId, int toId)
    {
        if (!element.TryGetProperty("type", out var typeProperty))
        {
            throw new JsonException(
                $"Relationship в ребре (owner={ownerId}, from={fromId}, to={toId}) не содержит дискриминатор 'type'.");
        }

        var discriminator = typeProperty.GetString();
        if (discriminator is null)
        {
            throw new JsonException(
                $"Дискриминатор 'type' в ребре (owner={ownerId}, from={fromId}, to={toId}) равен null.");
        }

        try
        {
            return _registry.Read(discriminator, element);
        }
        catch (NotSupportedException ex)
        {
            throw new NotSupportedException(
                $"Неизвестный тип Relationship '{discriminator}' в ребре (owner={ownerId}, from={fromId}, to={toId}).",
                ex);
        }
    }
}
