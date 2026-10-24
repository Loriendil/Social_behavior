using System.Text.Json;

namespace RelationshipCore.Persistence;

/// <summary>
/// Сериализация и десериализация <see cref="SimulationSnapshot"/> в JSON.
/// Использует только <see cref="System.Text.Json"/>; внешние пакеты не требуются.
/// </summary>
public static class SnapshotJson
{
    /// <summary>Текущая поддерживаемая версия формата снапшота.</summary>
    public const int CurrentVersion = SnapshotMapper.CurrentVersion;

    /// <summary>Сериализует снапшот в JSON с использованием реестра по умолчанию.</summary>
    public static string Serialize(SimulationSnapshot snapshot) => Serialize(snapshot, RelationshipSerializerRegistry.Default);

    /// <summary>
    /// Сериализует снапшот в JSON с использованием заданного реестра сериализаторов Relationship.
    /// Нужен, если снапшот содержит пользовательские типы <see cref="IRelationship"/>.
    /// </summary>
    public static string Serialize(SimulationSnapshot snapshot, RelationshipSerializerRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(registry);

        // Опции кэшируются по реестру (E4-P5) — System.Text.Json переиспользует кэш метаданных типов.
        var options = registry.BuildJsonOptions(writeIndented: true);
        return JsonSerializer.Serialize(snapshot, options);
    }

    /// <summary>Сериализует снапшот и записывает в файл.</summary>
    public static void SerializeToFile(SimulationSnapshot snapshot, string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        File.WriteAllText(path, Serialize(snapshot));
    }

    /// <summary>
    /// Сериализует снапшот с заданным реестром и записывает в файл.
    /// </summary>
    public static void SerializeToFile(SimulationSnapshot snapshot, string path, RelationshipSerializerRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(path);
        File.WriteAllText(path, Serialize(snapshot, registry));
    }

    /// <summary>Десериализует снапшот из JSON с использованием реестра по умолчанию.</summary>
    public static SimulationSnapshot Deserialize(string json) => Deserialize(json, RelationshipSerializerRegistry.Default);

    /// <summary>
    /// Десериализует снапшот из JSON с использованием заданного реестра сериализаторов Relationship.
    /// </summary>
    public static SimulationSnapshot Deserialize(string json, RelationshipSerializerRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(registry);

        // Опции кэшируются по реестру (E4-P5).
        var options = registry.BuildJsonOptions(writeIndented: false);
        var snapshot = JsonSerializer.Deserialize<SimulationSnapshot>(json, options);
        if (snapshot is null)
        {
            throw new JsonException("Десериализация вернула null.");
        }

        if (snapshot.Version < 1 || snapshot.Version > CurrentVersion)
        {
            throw new NotSupportedException(
                $"Версия снапшота {snapshot.Version} не поддерживается. Поддерживаемые версии: 1..{CurrentVersion}.");
        }

        // Явная валидация структуры и диапазонов (§10): до Restore, понятными сообщениями
        // с секцией и индексом записи, а не NRE/LINQ-падением в глубине восстановления.
        SnapshotValidator.Validate(snapshot);

        return snapshot;
    }

    /// <summary>Читает снапшот из файла.</summary>
    public static SimulationSnapshot DeserializeFromFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Deserialize(File.ReadAllText(path));
    }

    /// <summary>Читает снапшот из файла с заданным реестром.</summary>
    public static SimulationSnapshot DeserializeFromFile(string path, RelationshipSerializerRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Deserialize(File.ReadAllText(path), registry);
    }
}
