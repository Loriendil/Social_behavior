using System.Runtime.CompilerServices;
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

    /// <summary>
    /// Реестр по умолчанию с зарегистрированными SocialRelation, MemberRelationship, ActionKnowledge.
    /// Статический синглтон: переиспользуется между вызовами сериализации, чтобы кэш конвертеров
    /// <see cref="System.Text.Json"/> не пересоздавался (E4-P5). Не вызывайте на нём
    /// <see cref="Register{T}"/> — для пользовательских типов создайте собственный экземпляр.
    /// </summary>
    public static RelationshipSerializerRegistry Default { get; } = new();

    public RelationshipSerializerRegistry()
    {
        Register<SocialRelation>("SocialRelation", new SocialRelationSerializer());
        Register<MemberRelationship>("Member", new MemberRelationshipSerializer());
        Register<ActionKnowledge>("ActionKnowledge", new ActionKnowledgeSerializer());
        Register<MembershipBelief>("MembershipBelief", new MembershipBeliefSerializer());
    }

    /// <summary>
    /// Кэш опций сериализации для этого реестра (E4-P5). System.Text.Json кэширует метаданные
    /// типов внутри JsonSerializerOptions, поэтому переиспользование одного экземпляра options
    /// — документированная рекомендация; создание нового на каждый Serialize/Deserialize — антипаттерн.
    /// Кэшируется по флагу WriteIndented (Serialize использует indent, Deserialize — нет).
    /// Кэш строится ленивым и НЕ инвалидируется при <see cref="Register{T}"/> после первого
    /// использования: регистрация после первой сборки опций отвергается исключением (Г6).
    /// </summary>
    private JsonSerializerOptions? _optionsIndented;
    private JsonSerializerOptions? _optionsFlat;

    private bool _frozen;

    internal JsonSerializerOptions BuildJsonOptions(bool writeIndented)
    {
        // Безусловно в начале, а не только при фактическом построении, чтобы второй вызов
        // не снимал заморозку (Г6).
        _frozen = true;
        ref var slot = ref (writeIndented ? ref _optionsIndented : ref _optionsFlat);
        if (slot is null)
        {
            var options = new JsonSerializerOptions { WriteIndented = writeIndented };
            options.Converters.Add(new EdgeSnapshotJsonConverter(this));
            options.Converters.Add(new RelationshipJsonConverter(this));
            slot = options;
        }

        return slot;
    }

    /// <summary>
    /// Регистрирует сериализатор для типа <typeparamref name="T"/> под дискриминатором <paramref name="discriminator"/>.
    /// </summary>
    /// <exception cref="ArgumentException">Если дискриминатор или тип уже зарегистрированы.</exception>
    /// <exception cref="InvalidOperationException">Если реестр уже использован для сериализации (Г6).</exception>
    public void Register<T>(string discriminator, IRelationshipSerializer<T> serializer) where T : IRelationship
    {
        if (_frozen)
        {
            throw new InvalidOperationException(
                "Реестр уже использован для сериализации: кэш JsonSerializerOptions построен " +
                "и не инвалидируется. Регистрируйте типы до первого вызова сериализации.");
        }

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
            // Граница файла (§10.5 TASK_implementation_state_integrity_rev1.md): повреждённое
            // значение не должно молча клампиться конструктором SocialRelation — отклоняем его
            // с явной ошибкой до создания объекта.
            float liking = ReadDimension(element, "liking", -1f, 1f);
            float dominance = ReadDimension(element, "dominance", -1f, 1f);
            float familiarity = ReadDimension(element, "familiarity", 0f, 1f);
            float solidarity = ReadDimension(element, "solidarity", 0f, 1f);
            return new SocialRelation(liking, dominance, familiarity, solidarity);
        }

        private static float ReadDimension(JsonElement element, string name, float min, float max)
        {
            float value = element.GetProperty(name).GetSingle();
            if (!float.IsFinite(value) || value < min || value > max)
            {
                throw new System.IO.InvalidDataException(
                    $"Некорректный снапшот: SocialRelation.{name} = {value} вне [{min}..{max}] или не конечно.");
            }

            return value;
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
            writer.WriteNumber("actionId", relationship.ActionValue);
            writer.WriteNumber("patientId", relationship.PatientId);
        }
    }

    /// <summary>
    /// Сериализатор субъективного убеждения о членстве (снапшот v13, ADR-020): обязательное
    /// булево поле isMember — отсутствие поля или не-булево значение отклоняется как
    /// повреждённый файл, а не молчаливое умолчание (граница файла, по образцу
    /// SocialRelationSerializer.ReadDimension).
    /// </summary>
    private sealed class MembershipBeliefSerializer : IRelationshipSerializer<MembershipBelief>
    {
        public MembershipBelief Read(JsonElement element)
        {
            if (!element.TryGetProperty("isMember", out var isMember) ||
                (isMember.ValueKind is not JsonValueKind.True and not JsonValueKind.False))
            {
                throw new System.IO.InvalidDataException(
                    "Некорректный снапшот: MembershipBelief требует обязательное булево поле \"isMember\".");
            }

            return new MembershipBelief(isMember.GetBoolean());
        }

        public void WritePayload(Utf8JsonWriter writer, MembershipBelief relationship, JsonSerializerOptions options)
        {
            writer.WriteBoolean("isMember", relationship.IsMember);
        }
    }
}
