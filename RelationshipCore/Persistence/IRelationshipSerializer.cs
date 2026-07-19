using System.Text.Json;

namespace RelationshipCore.Persistence;

/// <summary>
/// Сериализатор/десериализатор одного конкретного типа <see cref="IRelationship"/>.
/// Дискриминатор задаётся в <see cref="RelationshipSerializerRegistry.Register{T}"/>
/// отдельно от полезной нагрузки.
/// </summary>
/// <typeparam name="T">Тип Relationship, который умеет сериализовать реализация.</typeparam>
public interface IRelationshipSerializer<T> where T : IRelationship
{
    /// <summary>
    /// Считывает Relationship из JSON-элемента. Дискриминатор "type" уже присутствует
    /// в элементе, но обычно не нужен — полезная нагрузка в остальных свойствах.
    /// </summary>
    T Read(JsonElement element);

    /// <summary>
    /// Записывает полезную нагрузку Relationship (без обёртки "type" — её добавляет реестр).
    /// </summary>
    void WritePayload(Utf8JsonWriter writer, T relationship, JsonSerializerOptions options);
}
