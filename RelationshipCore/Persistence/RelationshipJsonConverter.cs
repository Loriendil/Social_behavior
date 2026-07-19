using System.Text.Json;
using System.Text.Json.Serialization;

namespace RelationshipCore.Persistence;

/// <summary>
/// JsonConverter для <see cref="IRelationship"/> через <see cref="RelationshipSerializerRegistry"/>.
/// Каждый Relationship сериализуется как объект с дискриминатором "type".
/// </summary>
internal sealed class RelationshipJsonConverter : JsonConverter<IRelationship>
{
    private readonly RelationshipSerializerRegistry _registry;

    public RelationshipJsonConverter(RelationshipSerializerRegistry registry)
    {
        _registry = registry;
    }

    public override IRelationship Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var element = document.RootElement.Clone();

        if (!element.TryGetProperty("type", out var typeProperty))
        {
            throw new JsonException("Relationship JSON не содержит дискриминатор 'type'.");
        }

        var discriminator = typeProperty.GetString();
        if (discriminator is null)
        {
            throw new JsonException("Дискриминатор 'type' Relationship равен null.");
        }

        return _registry.Read(discriminator, element);
    }

    public override void Write(Utf8JsonWriter writer, IRelationship value, JsonSerializerOptions options)
    {
        _registry.Write(writer, value, options);
    }
}
