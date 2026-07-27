using System.Text.Json;
using RelationshipCore.Dynamics;
using RelationshipCore.Groups;

namespace RelationshipCore.Persistence;

/// <summary>
/// Реестр сериализаторов для <see cref="IRelationship"/>.
/// По умолчанию знает о <see cref="SocialRelation"/>, <see cref="MemberRelationship"/>
/// и <see cref="ActionKnowledge"/>;
/// вызывающая сторона может зарегистрировать собственные реализации <see cref="IRelationship"/>
/// для round-trip через JSON.
/// </summary>
public sealed class RelationshipSerializerRegistry
{
    private readonly Dictionary<string, Handler> _handlers = new();
    private readonly Dictionary<Type, string> _discriminators = new();

    public RelationshipSerializerRegistry()
    {
        Register<SocialRelation>("SocialRelation", new SocialRelationSerializer());
        Register<MemberRelationship>("Member", new MemberRelationshipSerializer());
        Register<ActionKnowledge>("ActionKnowledge", new ActionKnowledgeSerializer());
    }

    /// <summary>
    /// Регистрирует сериализатор для типа <typeparamref name="T"/> под дискриминатором <paramref name="discriminator"/>.
    /// </summary>
    /// <exception cref="ArgumentException">Если дискриминатор или тип уже зарегистрированы.</exception>
    public void Register<T>(string discriminator, IRelationshipSerializer<T> serializer) where T : IRelationship
    {
        ArgumentNullException.ThrowIfNull(discriminator);
        ArgumentNullException.ThrowIfNull(serializer);

        if (_handlers.ContainsKey(discriminator))
        {
            throw new ArgumentException($"Дискриминатор '{discriminator}' уже зарегистрирован.", nameof(discriminator));
        }

        var type = typeof(T);
        if (_discriminators.ContainsKey(type))
        {
            throw new ArgumentException($"Тип {type.Name} уже зарегистрирован.", nameof(serializer));
        }

        _handlers[discriminator] = new Handler(
            element => serializer.Read(element),
            (writer, relationship, options) => serializer.WritePayload(writer, (T)relationship, options));
        _discriminators[type] = discriminator;
    }

    internal IRelationship Read(string discriminator, JsonElement element)
    {
        if (!_handlers.TryGetValue(discriminator, out var handler))
        {
            throw new NotSupportedException($"Неизвестный тип Relationship '{discriminator}'.");
        }

        return handler.Read(element);
    }

    internal void Write(Utf8JsonWriter writer, IRelationship relationship, JsonSerializerOptions options)
    {
        var type = relationship.GetType();
        if (!_discriminators.TryGetValue(type, out var discriminator))
        {
            throw new NotSupportedException(
                $"Тип Relationship {type.FullName} не зарегистрирован в реестре сериализаторов.");
        }

        writer.WriteStartObject();
        writer.WriteString("type", discriminator);
        _handlers[discriminator].WritePayload(writer, relationship, options);
        writer.WriteEndObject();
    }

    private sealed record Handler(
        Func<JsonElement, IRelationship> Read,
        Action<Utf8JsonWriter, IRelationship, JsonSerializerOptions> WritePayload);

    private sealed class SocialRelationSerializer : IRelationshipSerializer<SocialRelation>
    {
        public SocialRelation Read(JsonElement element)
        {
            return new SocialRelation(
                element.GetProperty("liking").GetSingle(),
                element.GetProperty("dominance").GetSingle(),
                element.GetProperty("familiarity").GetSingle(),
                element.GetProperty("solidarity").GetSingle());
        }

        public void WritePayload(Utf8JsonWriter writer, SocialRelation relationship, JsonSerializerOptions options)
        {
            writer.WriteNumber("liking", relationship.Liking);
            writer.WriteNumber("dominance", relationship.Dominance);
            writer.WriteNumber("familiarity", relationship.Familiarity);
            writer.WriteNumber("solidarity", relationship.Solidarity);
        }
    }

    private sealed class MemberRelationshipSerializer : IRelationshipSerializer<MemberRelationship>
    {
        public MemberRelationship Read(JsonElement element) => MemberRelationship.Instance;

        public void WritePayload(Utf8JsonWriter writer, MemberRelationship relationship, JsonSerializerOptions options)
        {
            // MemberRelationship — маркер-тип без полезной нагрузки.
        }
    }

    private sealed class ActionKnowledgeSerializer : IRelationshipSerializer<ActionKnowledge>
    {
        public ActionKnowledge Read(JsonElement element) =>
            new ActionKnowledge(
                element.GetProperty("agentId").GetInt32(),
                element.GetProperty("actionId").GetInt32(),
                element.GetProperty("patientId").GetInt32());

        public void WritePayload(Utf8JsonWriter writer, ActionKnowledge relationship, JsonSerializerOptions options)
        {
            writer.WriteNumber("agentId", relationship.AgentId);
            writer.WriteNumber("actionId", relationship.ActionId);
            writer.WriteNumber("patientId", relationship.PatientId);
        }
    }
}
