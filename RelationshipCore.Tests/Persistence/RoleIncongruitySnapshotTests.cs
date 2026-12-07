using System.IO;
using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Persistence;

/// <summary>
/// Снапшот v14 (подэтап S2, ADR-021, TASK_GLM_role_incongruity_s2.md §8.4): round-trip
/// ролей NPC, секции roleExpectations и activeAgentRole шага; детерминизм сортировки
/// событий «Police»/«police» (Ordinal tie-break, R3); чисто атрибутивное действие без
/// записи в ActionDictionary (отказ от ссылочной проверки R2); чтение v1–v13 с пустыми
/// ролями/ожиданиями; версионные ворота и валидация новых секций.
/// </summary>
public class RoleIncongruitySnapshotTests
{
    private static SocialDynamicsEngine CreateEngine()
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);
        foreach (var id in new[] { 1, 2, 3 })
        {
            graph.AddNode(new Node(id));
            engine.RegisterNpc(id);
        }

        return engine;
    }

    [Fact]
    public void RoundTrip_RolesExpectationsAndActiveAgentRole_Preserved()
    {
        var engine = CreateEngine();
        engine.GetState(1).AddRole(" Police "); // нормализация Trim на захвате
        engine.GetState(1).AddRole("father");
        engine.GetState(2).AddRole("boxer");
        engine.RoleExpectations.SetExpectedness("police", new ActionId(4), -0.8f);
        engine.RoleExpectations.SetExpectedness("father", new ActionId(5), 0.9f);

        var step = new EventSnapshot(
            PerceiverId: 1, AgentId: 2, ActionId: 4, PatientId: 3, Dc: 1f, Time: 0f,
            Status: EventStatus.Occurred, Certainty: 1f, Kind: StepKind.Event,
            ActiveAgentRole: "police");

        var snapshot = SnapshotMapper.Capture(engine, new[] { step });

        Assert.Equal(14, snapshot.Version);
        // Сортировка ролей OrdinalIgnoreCase: «father» < «Police» (f < p).
        Assert.Equal(new[] { "father", "Police" }, snapshot.Npcs.Single(n => n.EntityId == 1).Roles);
        Assert.Equal(new[] { "boxer" }, snapshot.Npcs.Single(n => n.EntityId == 2).Roles);
        // Сортировка секции: (OrdinalIgnoreCase роли, actionId).
        Assert.Equal(
            new[] { ("father", 5), ("police", 4) }.Select(e => (e.Item1, e.Item2)),
            snapshot.RoleExpectations!.Select(e => (e.Role, e.ActionId)));

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(SnapshotJson.Serialize(snapshot)));

        Assert.True(restored.Engine.GetState(1).HasRole("police"));
        Assert.True(restored.Engine.GetState(1).HasRole("FATHER"));
        Assert.Equal(new[] { "father", "Police" }, restored.Engine.GetState(1).ToRolesSnapshot());
        Assert.True(restored.Engine.GetState(2).HasRole("boxer"));
        Assert.Equal(-0.8f, restored.Engine.RoleExpectations.GetExpectedness("POLICE ", new ActionId(4)), precision: 5);
        Assert.Equal(0.9f, restored.Engine.RoleExpectations.GetExpectedness("father", new ActionId(5)), precision: 5);
        var restoredStep = Assert.Single(restored.Events!);
        Assert.Equal("police", restoredStep.ActiveAgentRole);
    }

    [Fact]
    public void Capture_EventSorting_DeterministicByActiveAgentRoleCase()
    {
        // R3: события, различающиеся ТОЛЬКО регистром роли, получают стабильный порядок
        // независимо от порядка ввода — OrdinalIgnoreCase, затем Ordinal («Police» < «police»).
        var engine = CreateEngine();
        var lower = new EventSnapshot(1, 2, 4, 3, 1f, 0f, ActiveAgentRole: "police");
        var upper = new EventSnapshot(1, 2, 4, 3, 1f, 0f, ActiveAgentRole: "Police");

        var direct = SnapshotMapper.Capture(engine, new[] { upper, lower }).Events!;
        var reversed = SnapshotMapper.Capture(engine, new[] { lower, upper }).Events!;

        Assert.Equal(new[] { "Police", "police" }, direct.Select(e => e.ActiveAgentRole));
        Assert.Equal(new[] { "Police", "police" }, reversed.Select(e => e.ActiveAgentRole));
    }

    [Fact]
    public void RoundTrip_PurelyAttributiveAction_NoActionDictionaryEntryRequired()
    {
        // R2 (отказ от ссылочной проверки): ожидание на действии, которого НЕТ в
        // ActionDictionary, валидно и переживает round-trip; фиктивная запись effect=0
        // не создаётся. ActionDictionary — разреженный словарь эффектов, не реестр действий.
        var engine = CreateEngine();
        engine.RoleExpectations.SetExpectedness("police", new ActionId(7), -0.8f);
        Assert.Equal(0f, engine.Actions.GetEffect(new ActionId(7)));

        var snapshot = SnapshotMapper.Capture(engine);
        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(SnapshotJson.Serialize(snapshot)));

        Assert.Equal(-0.8f, restored.Engine.RoleExpectations.GetExpectedness("police", new ActionId(7)), precision: 5);
        Assert.Equal(0f, restored.Actions.GetEffect(new ActionId(7)));
    }

    [Fact]
    public void Restore_V13Snapshot_EmptyRolesExpectationsAndNullRole()
    {
        // v1–v13 читаются без миграции: отсутствующие поля → пустые роли/ожидания,
        // ActiveAgentRole = null. Фикстура v13 строится снятием полей версии 14 (§10.8).
        var engine = CreateEngine();
        engine.GetState(1).AddRole("police");
        engine.RoleExpectations.SetExpectedness("police", new ActionId(4), -0.8f);
        var step = new EventSnapshot(1, 2, 4, 3, 1f, 0f, ActiveAgentRole: "police");
        var current = SnapshotMapper.Capture(engine, new[] { step });

        var legacy = current with
        {
            Version = 13,
            Npcs = current.Npcs.Select(n => n with { Roles = null }).ToList(),
            RoleExpectations = null,
            Events = current.Events!.Select(e => e with { ActiveAgentRole = null }).ToList(),
        };

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(SnapshotJson.Serialize(legacy)));

        Assert.Empty(restored.Engine.GetState(1).ToRolesSnapshot());
        Assert.Equal(0f, restored.Engine.RoleExpectations.GetExpectedness("police", new ActionId(4)));
        Assert.Null(Assert.Single(restored.Events!).ActiveAgentRole);
    }

    [Fact]
    public void Restore_CustomRoleExpectationSource_PassedToEngine()
    {
        // Внешний источник — исполняемый сервис: передаётся параметром Restore, а не данными.
        var engine = CreateEngine();
        var snapshot = SnapshotMapper.Capture(engine);
        var json = SnapshotJson.Serialize(snapshot);
        var custom = new ConstRoleSource();

        var restoredDefault = SnapshotMapper.Restore(SnapshotJson.Deserialize(json));
        Assert.Null(restoredDefault.Engine.CustomRoleExpectationSource);
        Assert.Same(restoredDefault.Engine.RoleExpectations, restoredDefault.Engine.RoleExpectations);

        var restoredCustom = SnapshotMapper.Restore(SnapshotJson.Deserialize(json), null, custom);
        Assert.Same(custom, restoredCustom.Engine.CustomRoleExpectationSource);
    }

    private sealed class ConstRoleSource : IRoleExpectationSource
    {
        public float GetExpectedness(int perceiverId, string role, ActionId action) => -0.8f;
    }

    // ===================== Версионные ворота v1–v13 =====================

    [Fact]
    public void Validate_RolesInV13_Rejected()
    {
        var snapshot = LegacyV13Snapshot(npc =>
            npc with { Roles = new[] { "police" } });
        var ex = Assert.Throws<InvalidDataException>(() => SnapshotMapper.Restore(snapshot));
        Assert.Contains("roles", ex.Message);
        Assert.Contains("версией 13", ex.Message);
    }

    [Fact]
    public void Validate_RoleExpectationsInV13_Rejected()
    {
        var snapshot = LegacyV13Snapshot(npc => npc,
            roleExpectations: new[] { new RoleExpectationSnapshot("police", 4, -0.8f) });
        var ex = Assert.Throws<InvalidDataException>(() => SnapshotMapper.Restore(snapshot));
        Assert.Contains("roleExpectations", ex.Message);
    }

    [Fact]
    public void Validate_ActiveAgentRoleInV13_Rejected()
    {
        var snapshot = LegacyV13Snapshot(
            npc => npc,
            events: new[] { new EventSnapshot(1, 2, 4, 3, 1f, 0f, ActiveAgentRole: "police") });
        var ex = Assert.Throws<InvalidDataException>(() => SnapshotMapper.Restore(snapshot));
        Assert.Contains("activeAgentRole", ex.Message);
    }

    private static SimulationSnapshot LegacyV13Snapshot(
        Func<NpcSnapshot, NpcSnapshot> npcTransform,
        IReadOnlyList<RoleExpectationSnapshot>? roleExpectations = null,
        IReadOnlyList<EventSnapshot>? events = null)
    {
        var emotions = new float[EmotionVector.Count];
        var npc = new NpcSnapshot(
            1, 0f, 0f, emotions, 0f,
            Array.Empty<AttitudeSnapshot>(), Array.Empty<PraiseSnapshot>());
        return new SimulationSnapshot(
            13,
            new[] { 1 },
            Array.Empty<EdgeSnapshot>(),
            new[] { npcTransform(npc) },
            Array.Empty<ActionSnapshot>(),
            null,
            events,
            RoleExpectations: roleExpectations);
    }

    // ===================== Валидация структуры =====================

    [Fact]
    public void Validate_RoleList_NullElement_Rejected()
    {
        var snapshot = V14Snapshot(new[] { (string?)null });
        var ex = Assert.Throws<InvalidDataException>(() => SnapshotMapper.Restore(snapshot));
        Assert.Contains("null-элемент", ex.Message);
    }

    [Fact]
    public void Validate_RoleList_EmptyOrWhitespace_Rejected()
    {
        foreach (var role in new[] { "", "   " })
        {
            var snapshot = V14Snapshot(new[] { role });
            var ex = Assert.Throws<InvalidDataException>(() => SnapshotMapper.Restore(snapshot));
            Assert.Contains("пустая или пробельная роль", ex.Message);
        }
    }

    [Fact]
    public void Validate_RoleList_CaseInsensitiveDuplicate_Rejected()
    {
        var snapshot = V14Snapshot(new[] { "Police", "police " });
        var ex = Assert.Throws<InvalidDataException>(() => SnapshotMapper.Restore(snapshot));
        Assert.Contains("дублирующаяся роль", ex.Message);
    }

    private static SimulationSnapshot V14Snapshot(IReadOnlyList<string?> roles)
    {
        var emotions = new float[EmotionVector.Count];
        var npc = new NpcSnapshot(
            1, 0f, 0f, emotions, 0f,
            Array.Empty<AttitudeSnapshot>(), Array.Empty<PraiseSnapshot>(),
            Roles: roles!);
        return new SimulationSnapshot(
            14,
            new[] { 1 },
            Array.Empty<EdgeSnapshot>(),
            new[] { npc },
            Array.Empty<ActionSnapshot>(),
            null);
    }

    [Fact]
    public void Validate_Expectation_NullOrEmptyRole_Rejected()
    {
        var nullRole = new SimulationSnapshot(
            14, new[] { 1 }, Array.Empty<EdgeSnapshot>(),
            new NpcSnapshot[] { V14Npc() },
            Array.Empty<ActionSnapshot>(), null,
            RoleExpectations: new[] { new RoleExpectationSnapshot(null!, 4, -0.8f) });
        var exNull = Assert.Throws<InvalidDataException>(() => SnapshotMapper.Restore(nullRole));
        Assert.Contains("роль отсутствует", exNull.Message);

        foreach (var role in new[] { "", "   " })
        {
            var snapshot = new SimulationSnapshot(
                14, new[] { 1 }, Array.Empty<EdgeSnapshot>(),
                new NpcSnapshot[] { V14Npc() },
                Array.Empty<ActionSnapshot>(), null,
                RoleExpectations: new[] { new RoleExpectationSnapshot(role, 4, -0.8f) });
            var ex = Assert.Throws<InvalidDataException>(() => SnapshotMapper.Restore(snapshot));
            Assert.Contains("роль пуста", ex.Message);
        }
    }

    [Fact]
    public void Validate_Expectation_NonFiniteOrOutOfRange_Rejected()
    {
        // NaN не читается из JSON — снапшот строится в коде; Restore валидирует сам.
        var nan = ExpectationSnapshot(float.NaN);
        var exNan = Assert.Throws<InvalidDataException>(() => SnapshotMapper.Restore(nan));
        Assert.Contains("expectedness", exNan.Message);

        foreach (var value in new[] { -1.5f, 1.5f, float.PositiveInfinity })
        {
            var snapshot = ExpectationSnapshot(value);
            var ex = Assert.Throws<InvalidDataException>(() => SnapshotMapper.Restore(snapshot));
            Assert.Contains("expectedness", ex.Message);
        }
    }

    [Fact]
    public void Validate_Expectation_CaseInsensitiveDuplicatePair_Rejected()
    {
        var snapshot = new SimulationSnapshot(
            14, new[] { 1 }, Array.Empty<EdgeSnapshot>(),
            new NpcSnapshot[] { V14Npc() },
            Array.Empty<ActionSnapshot>(), null,
            RoleExpectations: new[]
            {
                new RoleExpectationSnapshot("Police", 4, -0.8f),
                new RoleExpectationSnapshot("police", 4, 0.6f),
            });
        var ex = Assert.Throws<InvalidDataException>(() => SnapshotMapper.Restore(snapshot));
        Assert.Contains("дублирующаяся пара", ex.Message);
    }

    [Fact]
    public void Validate_Expectation_TrimmedCaseInsensitiveDuplicatePair_Rejected()
    {
        // Дефект, найденный приёмкой 7806473 (TASK_GLM_role_incongruity_s2_snapshot_trim_fix.md
        // §3.1): «Police» и «police » различны ДО нормализации, но Restore пропускает роль
        // через NormalizeRoleName → Trim, и обе записи неизбежно схлопываются в один ключ
        // таблицы — последнее значение молча перезаписывает первое. Снапшот с такой парой
        // обязан отклоняться ДО создания состояния (инвариант §3.2).
        var snapshot = new SimulationSnapshot(
            14, new[] { 1 }, Array.Empty<EdgeSnapshot>(),
            new NpcSnapshot[] { V14Npc() },
            Array.Empty<ActionSnapshot>(), null,
            RoleExpectations: new[]
            {
                new RoleExpectationSnapshot("Police", 4, -0.8f),
                new RoleExpectationSnapshot("police ", 4, 0.6f),
            });

        var ex = Assert.Throws<InvalidDataException>(() => SnapshotMapper.Restore(snapshot));
        Assert.Contains("roleExpectations", ex.Message);
        Assert.Contains("дублирующаяся пара", ex.Message);
    }

    private static SimulationSnapshot ExpectationSnapshot(float expectedness) => new(
        14, new[] { 1 }, Array.Empty<EdgeSnapshot>(),
        new NpcSnapshot[] { V14Npc() },
        Array.Empty<ActionSnapshot>(), null,
        RoleExpectations: new[] { new RoleExpectationSnapshot("police", 4, expectedness) });

    private static NpcSnapshot V14Npc() => new(
        1, 0f, 0f, new float[EmotionVector.Count], 0f,
        Array.Empty<AttitudeSnapshot>(), Array.Empty<PraiseSnapshot>());

    [Fact]
    public void Validate_Event_EmptyOrWhitespaceRole_Rejected()
    {
        foreach (var role in new[] { "", "   " })
        {
            var snapshot = new SimulationSnapshot(
                14, new[] { 1, 2, 3 }, Array.Empty<EdgeSnapshot>(),
                new NpcSnapshot[] { V14Npc() },
                Array.Empty<ActionSnapshot>(), null,
                new[] { new EventSnapshot(1, 2, 4, 3, 1f, 0f, ActiveAgentRole: role) });
            var ex = Assert.Throws<InvalidDataException>(() => SnapshotMapper.Restore(snapshot));
            Assert.Contains("activeAgentRole пуста", ex.Message);
        }
    }

    [Fact]
    public void Validate_Event_RoleOnNonEventStep_Rejected()
    {
        var snapshot = new SimulationSnapshot(
            14, new[] { 1, 2 }, Array.Empty<EdgeSnapshot>(),
            new NpcSnapshot[] { V14Npc() },
            Array.Empty<ActionSnapshot>(), null,
            new[]
            {
                new EventSnapshot(1, 2, 4, 1, 1f, 0f, Kind: StepKind.Observation, ActiveAgentRole: "police"),
            });
        var ex = Assert.Throws<InvalidDataException>(() => SnapshotMapper.Restore(snapshot));
        Assert.Contains("только у шага Event", ex.Message);
    }
}
