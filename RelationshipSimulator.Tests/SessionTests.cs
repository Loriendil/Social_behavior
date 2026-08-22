using System.IO;
using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;
using RelationshipSimulator;

namespace RelationshipSimulator.Tests;

/// <summary>
/// Unit-тесты SimulationSession без STA-потока и без рефлексии (E7-T3): сессия — обычный класс,
/// тестируется напрямую. Покрывает AddNpc/RemoveNpc, RunScenario/Reset, Save/Load, E6-W3.
/// </summary>
public class SessionTests
{
    [Fact]
    public void AddNpc_ReturnsIncrementingIds_RegistersInEngineAndGraph()
    {
        var session = new SimulationSession();

        int id1 = session.AddNpc();
        int id2 = session.AddNpc();

        Assert.Equal(1, id1);
        Assert.Equal(2, id2);
        Assert.NotNull(session.Engine.GetState(1));
        Assert.NotNull(session.Engine.GetState(2));
        Assert.NotNull(session.Graph.GetNode(1));
        Assert.NotNull(session.Graph.GetNode(2));
    }

    [Fact]
    public void RemoveNpc_RemovesFromEngineAndGraph()
    {
        var session = new SimulationSession();
        int id = session.AddNpc();

        bool removed = session.RemoveNpc(id);

        Assert.True(removed);
        Assert.Throws<InvalidOperationException>(() => session.Engine.GetState(id));
        Assert.Null(session.Graph.GetNode(id));
    }

    [Fact]
    public void AddNpc_AfterLoadWithNonNpcNodes_DoesNotReuseExistingNode()
    {
        // E6-W3: после загрузки снапшота с не-NPC узлом (id 5), AddNpc не должен выдать id 5
        // и не должен молча унаследовать чужой узел. Счётчик id считается по ВСЕМ узлам графа.
        var session = new SimulationSession();
        session.AddNpc(); // id 1 (NPC)
        // Симулируем загрузку снапшота, где есть не-NPC узел с id 2.
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);
        engine.RegisterNpc(1);
        graph.AddNode(new Node(1));
        graph.AddNode(new Node(2)); // не-NPC узел (нет NpcState)
        var snapshot = RelationshipCore.Persistence.SnapshotMapper.Capture(engine);
        var restored = RelationshipCore.Persistence.SnapshotMapper.Restore(snapshot);

        session.ApplyRestored(restored, snapshot, path: null);

        // Следующий AddNpc должен выдать id 3 (макс NodeIds=2 → +1), а не 2 (макс Npcs=1 → +1).
        int newId = session.AddNpc();
        Assert.Equal(3, newId);
        // Узел 2 остаётся не-NPC, не перезаписан новым NPC.
        Assert.NotNull(session.Graph.GetNode(2));
        Assert.True(session.Engine.TryGetState(3, out _));
    }

    [Fact]
    public void RunScenario_Reset_ProducesIdenticalState()
    {
        // E1-W4: идемпотентный повторный запуск с reset даёт идентичное состояние.
        var session = new SimulationSession();
        session.AddNpc();
        session.AddNpc();
        session.AddAction();
        session.Actions.SetEffect(new ActionId(1), -0.8f);
        session.Engine.GetState(1).Appraisal.SetAttitude(1, 0.9f);
        // Конфигурируем _lastConfig через ResetPreservingConfig, чтобы reset-прогон откатился к нему.
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            new[] { new ActionConfig(1, -0.8f) },
            new[] { new AttitudeConfig(1, 1, 0.9f) },
            Array.Empty<PraiseConfig>());

        var events = new[]
        {
            new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 0f },
        };

        var first = session.RunScenario(events, reset: true);
        float liking1 = GetLiking(session.Engine, session.Graph, 1, 2);

        var second = session.RunScenario(events, reset: true);
        float liking2 = GetLiking(session.Engine, session.Graph, 1, 2);

        Assert.True(first.Success);
        Assert.True(second.Success);
        Assert.Equal(liking1, liking2, precision: 5);
    }

    [Fact]
    public async Task LoadFromAsync_CorruptJson_LeavesSessionUnchanged()
    {
        // E5-W5: при ошибке загрузки состояние Session не меняется.
        var session = new SimulationSession();
        session.AddNpc();
        int beforeCount = session.Engine.RegisteredNpcIds.Count;

        using var tempFile = new TempFile();
        await File.WriteAllTextAsync(tempFile.Path, "{ это не JSON }");

        var result = await session.LoadFromAsync(tempFile.Path);

        Assert.False(result.Success);
        Assert.Equal(beforeCount, session.Engine.RegisteredNpcIds.Count);
    }

    [Fact]
    public async Task SaveToAsync_LoadFromAsync_RoundTrip()
    {
        var session = new SimulationSession();
        session.AddNpc();
        session.AddAction();
        session.Actions.SetEffect(new ActionId(1), 0.5f);

        using var tempFile = new TempFile();
        await session.SaveToAsync(tempFile.Path, Array.Empty<EventRow>());

        var loaded = new SimulationSession();
        var result = await loaded.LoadFromAsync(tempFile.Path);

        Assert.True(result.Success);
        Assert.Single(loaded.Engine.RegisteredNpcIds);
        Assert.Equal(0.5f, loaded.Actions.GetEffect(new ActionId(1)), precision: 5);
    }

    private static float GetLiking(SocialDynamicsEngine engine, DeepGraph graph, int from, int to)
    {
        var fromNode = graph.GetNode(from);
        var toNode = graph.GetNode(to);
        if (fromNode is null || toNode is null)
        {
            return 0f;
        }

        return graph.GetEdge<SocialRelation>(fromNode, toNode)?.Relationship is SocialRelation rel
            ? rel.Liking
            : 0f;
    }

    private sealed class TempFile : IDisposable
    {
        public string Path { get; }
        public TempFile() => Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), System.IO.Path.GetRandomFileName() + ".json");
        public void Dispose()
        {
            try { if (File.Exists(Path)) File.Delete(Path); } catch { /* игнор */ }
        }
    }
}
