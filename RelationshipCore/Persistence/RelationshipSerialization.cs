using System.Text.Json;

namespace RelationshipCore.Persistence;

/// <summary>
/// Публичный API для чтения/записи <see cref="IRelationship"/> через
/// <see cref="RelationshipSerializerRegistry"/>.
/// </summary>
public static class RelationshipSerialization
{
    /// <summary>
    /// Пытается прочитать <see cref="IRelationship"/> из JSON-элемента.
    /// </summary>
    /// <param name="element">JSON-элемент, содержащий дискриминатор "type".</param>
    /// <param name="registry">Реестр сериализаторов.</param>
    /// <param name="result">Распознанное отношение или <c>null</c> при ошибке.</param>
    /// <param name="error">Сообщение об ошибке.</param>
    /// <returns><c>true</c>, если элемент успешно распознан.</returns>
    public static bool TryRead(
        JsonElement element,
        RelationshipSerializerRegistry registry,
        out IRelationship? result,
        out string error)
    {
        ArgumentNullException.ThrowIfNull(registry);

        result = null;

        if (!element.TryGetProperty("type", out var typeProperty))
        {
            error = "Relationship JSON не содержит дискриминатор 'type'.";
            return false;
        }

        var discriminator = typeProperty.GetString();
        if (discriminator is null)
        {
            error = "Дискриминатор 'type' Relationship равен null.";
            return false;
        }

        try
        {
            result = registry.Read(discriminator, element);
            error = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
