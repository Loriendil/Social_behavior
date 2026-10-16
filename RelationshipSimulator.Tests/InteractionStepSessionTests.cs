using RelationshipCore.Dynamics;
using RelationshipCore.Persistence;

namespace RelationshipSimulator.Tests;

/// <summary>
/// Граница шага на уровне сессии (ADR-015): группировка по времени и две фазы; перестановка
/// равновременных шагов (в т.ч. при save/load) не меняет результат (пункт F аудита).
/// </summary>
public class InteractionStepSessionTests
{
    private static SimulationSession CreateSession()
    {
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            new[] { new ActionConfig(1, -0.9f) },
            new[] { new AttitudeConfig(1, 1, 0.9f), new AttitudeConfig(2, 2, 0.9f) },
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());
        return session;
    }

    // Два восприятия момента t=0 (Distress у обоих) и наблюдение 1→2 тем же моментом.
    private static EventRow[] BuildRows(bool observationFirst)
    {
        var event1 = new EventRow { PerceiverId = 1, AgentId = GameEvent.NoAgent, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 0f };
        var event2 = new EventRow { PerceiverId = 2, AgentId = GameEvent.NoAgent, ActionId = 1, PatientId = 2, Status = EventStatus.Occurred, Time = 0f };
        var observation = new EventRow { Kind = StepKind.Observation, PerceiverId = 1, PatientId = 2, Time = 0f };
        return observationFirst
            ? new[] { observation, event2, event1 }
            : new[] { event1, event2, observation };
    }

    private static string RunAndCapture(EventRow[] rows)
    {
        var session = CreateSession();
        var result = session.RunScenario(rows, reset: true);
        Assert.True(result.Success);
        return SnapshotJson.Serialize(SnapshotMapper.Capture(session.Engine));
    }

    [Fact]
    public void RunScenario_SameMomentPhases_OrderIndependent()
    {
        // Наблюдение читает выражение собеседника ПОСЛЕ его событий того же момента:
        // порядок между персонажами внутри момента не влияет на итоговое состояние.
        string jsonA = RunAndCapture(BuildRows(observationFirst: false));
        string jsonB = RunAndCapture(BuildRows(observationFirst: true));

        Assert.Equal(jsonA, jsonB);
    }

    [Fact]
    public void SaveLoad_WithSimultaneousSteps_ReproducesState()
    {
        // Пункт F аудита: прогон и сохранение/восстановление с равновременными шагами дают
        // одинаковое состояние; перестановка равновременных шагов при save/load безвредна.
        var rows = BuildRows(observationFirst: false);
        string jsonOriginal = RunAndCapture(rows);

        // Снапшот с событиями: Capture сортирует их (ThenBy), переставляя равновременные шаги.
        var session = CreateSession();
        Assert.True(session.RunScenario(rows, reset: true).Success);
        var eventSnapshots = rows
            .Select(e => new EventSnapshot(e.PerceiverId, e.AgentId, e.ActionId, e.PatientId, e.Dc, e.Time, e.Status, e.Certainty, e.Kind))
            .ToList();
        var snapshot = SnapshotJson.Deserialize(SnapshotJson.Serialize(SnapshotMapper.Capture(session.Engine, eventSnapshots)));

        // 1. Сохранение/восстановление воспроизводит состояние прогона.
        var restored = SnapshotMapper.Restore(snapshot);
        string jsonRestored = SnapshotJson.Serialize(SnapshotMapper.Capture(restored.Engine));
        Assert.Equal(jsonOriginal, jsonRestored);

        // 2. Повторный прогон восстановленных (возможно, переставленных Capture'ом) событий
        // с того же начального конфига даёт то же состояние.
        var replayed = CreateSession();
        var replayRows = restored.Events.Select(e => new EventRow
        {
            PerceiverId = e.PerceiverId,
            AgentId = e.AgentId,
            ActionId = e.ActionId,
            PatientId = e.PatientId,
            Time = e.Time,
            Status = e.Status,
            Certainty = e.Certainty,
            Kind = e.Kind,
        }).ToArray();
        Assert.True(replayed.RunScenario(replayRows, reset: true).Success);
        string jsonReplayed = SnapshotJson.Serialize(SnapshotMapper.Capture(replayed.Engine));
        Assert.Equal(jsonOriginal, jsonReplayed);
    }
}
