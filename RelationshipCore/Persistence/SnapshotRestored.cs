using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Simulation;

namespace RelationshipCore.Persistence;

/// <summary>
/// Результат восстановления снапшота: полностью связанные объекты ядра,
/// готовые к продолжению симуляции.
/// </summary>
/// <param name="Graph">Восстановленный граф с рёбрами и узлами.</param>
/// <param name="Actions">Восстановленный словарь действий.</param>
/// <param name="Engine">Восстановленный движок, связанный с <paramref name="Graph"/> и <paramref name="Actions"/>.</param>
/// <param name="Events">События сценария, восстановленные из снапшота (пустой список, если отсутствуют).</param>
public sealed record SnapshotRestored(
    DeepGraph Graph,
    ActionDictionary Actions,
    SocialDynamicsEngine Engine,
    IReadOnlyList<EventSnapshot> Events);
