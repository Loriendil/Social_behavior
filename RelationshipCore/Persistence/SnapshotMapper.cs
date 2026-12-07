using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Groups;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;

namespace RelationshipCore.Persistence;

/// <summary>
/// Создаёт <see cref="SimulationSnapshot"/> из живого движка и восстанавливает
/// связанные объекты ядра из снапшота.
/// </summary>
public static class SnapshotMapper
{
    /// <summary>
    /// Текущая версия формата снапшота. Версия 14 (подэтап S2 «Роли и Incongruity»,
    /// ADR-021): <see cref="NpcSnapshot"/> получил <c>roles</c> — социальные роли NPC,
    /// <see cref="SimulationSnapshot"/> — секцию <c>roleExpectations</c> (разделяемые
    /// нормы <c>RoleExpectationTable</c>), <see cref="EventSnapshot"/> — контекстную
    /// <c>activeAgentRole</c> шага события. Сортировка событий дополнена связкой
    /// <c>ThenBy(ActiveAgentRole, OrdinalIgnoreCase).ThenBy(ActiveAgentRole, Ordinal)</c>
    /// для детерминизма при ролях, различающихся регистром. Снапшоты версий 1–13 с этими
    /// полями отклоняются <see cref="SnapshotValidator"/> как данные, противоречащие своей
    /// версии; чтение v1–v13 — с пустыми ролями/ожиданиями и ActiveAgentRole = null.
    /// Версия 13 (подэтап S1 «O'Connor-синергия», ADR-020):
    /// новых СЕКЦИЙ нет — регистрируется сериализатор субъективного убеждения о членстве
    /// <c>MembershipBelief</c> (дискриминатор <c>"MembershipBelief"</c>, обязательное булево
    /// <c>isMember</c>); дискриминатор <c>"Member"</c> объективного MemberRelationship
    /// сохраняется. Миграция v1–v12 → v13 при Restore: косвенные MemberRelationship
    /// (from ≠ owner) в edges и старые слухи о MemberRelationship читаются как
    /// MembershipBelief(true); прямые MemberRelationship остаются объективными; BelievedNotMember
    /// миграцией не создаётся. Снапшоты версий 1–12 с MembershipBelief отклоняются
    /// <see cref="SnapshotValidator"/> как данные, противоречащие своей версии.
    /// Версия 12 (этап C, ADR-019): <see cref="NpcSnapshot"/> получил <c>merits</c> —
    /// фоновую заслуженность сущностей (<c>Appraisal.Merit</c>), а
    /// <see cref="EventSnapshot"/> — контекстные переопределения <c>deservingness</c> и
    /// <c>presumedDesirabilityForOther</c> шага события. Снапшоты версий 1–11 с этими полями
    /// отклоняются <see cref="SnapshotValidator"/> как данные, противоречащие своей версии;
    /// чтение v1–v11 — с пустыми merits и null-переопределениями.
    /// Версия 11 (TASK_cleanup_pre_stageC_rev1.md, §2.3):
    /// <c>maxRumorsPerNpc</c> — лимит хранилища слухов движка, и <c>expressionFilter</c> у
    /// NPC (типизированный фильтр выражения, см. ExpressionFilterSnapshot). Миграция версий
    /// 1–10: лимит = 256, фильтр отсутствует.
    /// Версия 10 (этап B, ADR-018): новых СЕКЦИЙ нет — не-NPC узлы и attitude к ним
    /// сериализуются с первых версий, а шаг сценария <see cref="StepKind.ObjectPerception"/>
    /// (встреча/фокус на объекте) появился именно в этой версии: снапшоты версий 1–9 с таким
    /// шагом отклоняются <see cref="SnapshotValidator"/> как данные, противоречащие своей
    /// версии (ворота по образцу <c>version &lt; 5 &amp;&amp; kind != Event</c>).
    /// Версия 9 (TASK_implementation_state_integrity_rev1.md, §9):
    /// <see cref="EdgeSnapshot"/> получил <c>initial</c> — неизменное начальное значение
    /// ребра истории (<see cref="HistoryEdge.InitialRelationship"/>), не вытесняемое кольцевым
    /// буфером, — и <c>maxHistory</c> — фактическую границу окна истории. Миграция версий 1–8:
    /// начальное значение = самая старая доступная запись истории, maxHistory = 1024.
    /// Версия 8 (ADR-016): <see cref="NpcSnapshot"/> получил
    /// <c>emotionCauses</c> — покомпонентная причина эмоции (EntityId агента либо null по типам
    /// <see cref="EmotionKind"/>). Версии 1–7 поля не содержат и читаются как «все причины
    /// неизвестны» (массив причин остаётся заполненным null).
    /// Версия 7 (R6-A1): новых полей нет, но секция <c>rumors</c> содержит и знание из первых
    /// рук (записи очевидцев событий с <c>sourceId == ownerId</c> и <c>certainty == 1</c>).
    /// </summary>
    public const int CurrentVersion = 14;

    /// <summary>
    /// Захватывает полное состояние <paramref name="engine"/> в сериализуемый снапшот.
    /// Узлы, рёбра, NPC и действия упорядочены для детерминированного JSON-вывода.
    /// </summary>
    /// <param name="events">События сценария из UI; если не заданы — в снапшот не записываются.</param>
    public static SimulationSnapshot Capture(SocialDynamicsEngine engine, IReadOnlyList<EventSnapshot>? events = null)
    {
        ArgumentNullException.ThrowIfNull(engine);

        var graph = engine.Graph;

        var nodeIds = graph.Nodes
            .Select(n => n.EntityId)
            .OrderBy(id => id)
            .ToList();

        if (nodeIds.Contains(GameEvent.NoAgent) || nodeIds.Contains(GameEvent.UnknownAgent))
        {
            throw new InvalidOperationException(
                "Служебные идентификаторы NoAgent/UnknownAgent не должны попадать в узлы графа.");
        }

        var edges = graph.Nodes
            .SelectMany(owner => graph.GetEdges(owner).Select(edge => (Owner: owner, Edge: edge)))
            .Select(x => ToEdgeSnapshot(x.Owner.EntityId, x.Edge))
            .OrderBy(e => e.OwnerId)
            .ThenBy(e => e.FromId)
            .ThenBy(e => e.ToId)
            .ThenBy(e => e.IsHistory ? 1 : 0)
            .ThenBy(e => e.Relationships.Count > 0 ? e.Relationships[0].GetType().FullName : string.Empty)
            // Детерминированный порядок при нескольких знаниях одного типа на паре
            // (разные ActionKnowledge одной пары, ключ знания §6).
            .ThenBy(e => e.Relationships.Count > 0 && e.Relationships[0] is ActionKnowledge action ? action.ActionValue : 0)
            .ToList();

        var npcs = engine.GetNpcsOrdered()
            .Select(ToNpcSnapshot)
            .OrderBy(n => n.EntityId)
            .ToList();

        var actions = engine.Actions.ToEffectsSnapshot()
            .Select(kv => new ActionSnapshot(kv.Key, kv.Value))
            .OrderBy(a => a.ActionId)
            .ToList();

        var rumors = engine.GetAllRumors()
            .SelectMany(kv => kv.Value.Select(item => ToRumorSnapshot(kv.Key, item)))
            .OrderBy(r => r.OwnerId)
            .ThenBy(r => r.FromId)
            .ThenBy(r => r.ToId)
            .ThenBy(r => r.Time)
            .ThenBy(r => r.SourceId)
            .ThenBy(r => r.Certainty)
            // Детерминированный порядок при нескольких знаниях одной пары (ключ знания §6).
            .ThenBy(r => r.Relationship is ActionKnowledge action ? action.ActionValue : 0)
            .ToList();

        var orderedEvents = events
            ?.Select(NormalizeEventSnapshot)
            .OrderBy(e => e.Time)
            .ThenBy(e => e.PerceiverId)
            .ThenBy(e => e.AgentId)
            .ThenBy(e => e.ActionId)
            .ThenBy(e => e.PatientId)
            .ThenBy(e => e.Dc)
            // Полный ключ детерминизма событий (C11 аудита): kind, status, certainty.
            .ThenBy(e => e.Kind)
            .ThenBy(e => e.Status)
            .ThenBy(e => e.Certainty)
            // Этап C: контекстные переопределения замыкают ключ детерминизма —
            // события, различающиеся только override, получают стабильный порядок.
            .ThenBy(e => e.Deservingness)
            .ThenBy(e => e.PresumedDesirabilityForOther)
            // Подэтап S2 (R3): контекстная роль агента замыкает ключ дальше —
            // «Police»/«police» получают стабильный порядок (Ordinal tie-break).
            .ThenBy(e => e.ActiveAgentRole, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.ActiveAgentRole, StringComparer.Ordinal)
            .ToList();

        // Подэтап S2: разделяемые ролевые нормы движка — детерминированный порядок
        // по (OrdinalIgnoreCase роли, actionId); внешние источники ожиданий —
        // исполняемые сервисы и не сериализуются.
        var roleExpectations = engine.RoleExpectations.ToSnapshot()
            .Select(e => new RoleExpectationSnapshot(e.Role, e.ActionId, e.Expectedness))
            .ToList();

        return new SimulationSnapshot(
            CurrentVersion, nodeIds, edges, npcs, actions, rumors, orderedEvents, engine.Thresholds,
            engine.MaxRumorsPerNpc, roleExpectations);
    }

    /// <summary>
    /// Восстанавливает связанные объекты ядра из <paramref name="snapshot"/>.
    /// На каждый EntityId создаётся ровно один экземпляр <see cref="Node"/>;
    /// все рёбра ссылаются на эти общие экземпляры.
    /// <paramref name="desirabilitySource"/> — пользовательский источник желательности
    /// (этап C) для восстановленного движка; null — стандартный
    /// <see cref="EngineDesirabilitySource.Default"/>. Сам источник — исполняемый сервис и
    /// в снапшот не сериализуется.
    /// <paramref name="customRoleExpectationSource"/> — пользовательский источник ролевых
    /// ожиданий (подэтап S2); null — встроенная таблица восстановленного движка (никогда
    /// не таблица прежнего движка — утечка ссылки исключена). В снапшот не сериализуется.
    /// </summary>
    /// <remarks>
    /// Снапшот сначала проходит явную валидацию (§10
    /// TASK_implementation_state_integrity_rev1.md — структура, дубли, диапазоны, версионные
    /// ворота). Валидация НЕ требует консистентности между реестром NPC и узлами графа:
    /// восстановление симметрично захвату — если в исходном состоянии NPC был зарегистрирован,
    /// но узла в графе не было (или наоборот), так и остаётся.
    /// </remarks>
    public static SnapshotRestored Restore(
        SimulationSnapshot snapshot,
        IDesirabilitySource? desirabilitySource = null,
        IRoleExpectationSource? customRoleExpectationSource = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        // Валидация и здесь, а не только в SnapshotJson.Deserialize: снапшот может быть
        // построен в коде, минуя десериализацию (§10 — проверка до создания состояния).
        SnapshotValidator.Validate(snapshot);

        var graph = new DeepGraph();
        var nodes = snapshot.NodeIds.ToDictionary(id => id, id => new Node(id));
        foreach (var node in nodes.Values.OrderBy(n => n.EntityId))
        {
            graph.AddNode(node);
        }

        foreach (var edgeSnapshot in snapshot.Edges)
        {
            var owner = ResolveNode(nodes, edgeSnapshot.OwnerId, nameof(edgeSnapshot.OwnerId));
            var from = ResolveNode(nodes, edgeSnapshot.FromId, nameof(edgeSnapshot.FromId));
            var to = ResolveNode(nodes, edgeSnapshot.ToId, nameof(edgeSnapshot.ToId));

            IEdge edge;
            if (edgeSnapshot.IsHistory)
            {
                if (edgeSnapshot.Relationships.Count == 0)
                {
                    throw new InvalidOperationException(
                        $"HistoryEdge ({edgeSnapshot.OwnerId}: {edgeSnapshot.FromId} -> {edgeSnapshot.ToId}) не содержит истории.");
                }

                // Версия 9 хранит неизменное начальное значение и границу окна явно.
                // Миграция версий 1–8: начальное = самая старая доступная запись истории,
                // граница окна — умолчание 1024 (§9 TASK_implementation_state_integrity_rev1.md).
                var initial = edgeSnapshot.Initial ?? edgeSnapshot.Relationships[0];
                int maxHistory = edgeSnapshot.MaxHistory ?? 1024;
                if (maxHistory < edgeSnapshot.Relationships.Count)
                {
                    throw new InvalidOperationException(
                        $"HistoryEdge ({edgeSnapshot.OwnerId}: {edgeSnapshot.FromId} -> {edgeSnapshot.ToId}): " +
                        $"maxHistory={maxHistory} меньше числа записей истории ({edgeSnapshot.Relationships.Count}).");
                }

                edge = new HistoryEdge(from, to, edgeSnapshot.Relationships[0])
                {
                    MaxHistory = maxHistory,
                    InitialRelationship = initial,
                };
                for (int i = 1; i < edgeSnapshot.Relationships.Count; i++)
                {
                    edge.Relationship = edgeSnapshot.Relationships[i];
                }
            }
            else
            {
                if (edgeSnapshot.Relationships.Count != 1)
                {
                    throw new InvalidOperationException(
                        $"Edge ({edgeSnapshot.OwnerId}: {edgeSnapshot.FromId} -> {edgeSnapshot.ToId}) должен содержать ровно один Relationship.");
                }

                // Снапшот v13 / миграция v1–v12 (ADR-020, спецификация S1 §5.4): косвенный
                // MemberRelationship — объективное членство ЧУЖОГО узла, хранившееся у
                // владельца, — читается теперь как субъективное убеждение BelievedMember;
                // прямое (from == owner) остаётся объективным. BelievedNotMember миграцией
                // не создаётся (старый формат не выражал отрицания).
                var relationship = edgeSnapshot.Relationships[0];
                if (snapshot.Version < 13 &&
                    relationship is MemberRelationship &&
                    edgeSnapshot.FromId != edgeSnapshot.OwnerId)
                {
                    relationship = new MembershipBelief(isMember: true);
                }

                // Все рёбра SocialRelation ведут историю (ADR-011). Файлы, сохранённые до включения
                // истории, содержат isHistory: false и одно значение; оно становится нулевой позицией
                // истории восстановленного ребра. Флаг в файле после этого только информационный:
                // на форму восстановленного графа он не влияет. Рёбра знания (ActionKnowledge и прочие)
                // истории не ведут и восстанавливаются обычным Edge.
                edge = relationship is SocialRelation
                    ? new HistoryEdge(from, to, relationship)
                    : new Edge(from, to, relationship);
            }

            graph.AddEdge(owner, edge);
        }

        var actions = new ActionDictionary();
        foreach (var action in snapshot.Actions)
        {
            actions.SetEffect(new ActionId(action.ActionId), action.Effect);
        }

        var engine = new SocialDynamicsEngine(graph, actions);
        if (snapshot.Version >= 3 && snapshot.Thresholds is not null)
        {
            engine.Thresholds = snapshot.Thresholds;
        }

        // Этап C: источник желательности — исполняемый сервис, в снапшоте его нет;
        // восстановленный движок получает переданный (или стандартный — умолчание движка).
        if (desirabilitySource is not null)
        {
            engine.DesirabilitySource = desirabilitySource;
        }

        // Подэтап S2: внешний источник ролевых ожиданий — тот же контракт исполняемого
        // сервиса; null оставляет движок на собственной встроенной таблице (восстановленной
        // из roleExpectations ниже) — не на таблице какого-либо прежнего движка.
        if (customRoleExpectationSource is not null)
        {
            engine.CustomRoleExpectationSource = customRoleExpectationSource;
        }

        // Снапшот v11: лимит слухов движка; в версиях 1–10 поля нет — умолчание 256.
        if (snapshot.MaxRumorsPerNpc is int maxRumors)
        {
            engine.MaxRumorsPerNpc = maxRumors;
        }

        // Снапшот v14 (подэтап S2): разделяемые ролевые нормы движка. Версии 1–13 секции
        // не содержат — читаются как «норм нет». Ссылочную целостность actionId с
        // snapshot.Actions не проверяем: ActionDictionary разреженный, чисто атрибутивные
        // действия без записи в нём валидны (спецификация S2 §4.2, отказ от R2).
        if (snapshot.RoleExpectations is not null)
        {
            foreach (var expectation in snapshot.RoleExpectations)
            {
                engine.RoleExpectations.SetExpectedness(expectation.Role, new ActionId(expectation.ActionId), expectation.Expectedness);
            }
        }

        foreach (var npc in snapshot.Npcs.OrderBy(n => n.EntityId))
        {
            var state = engine.RegisterNpc(npc.EntityId, new Personality(npc.Extraversion, npc.Neuroticism));
            state.Emotions = ToEmotionVector(npc.Emotions);
            state.LastUpdateTime = npc.LastUpdateTime;

            if (snapshot.Version >= 8 && npc.EmotionCauses is not null)
            {
                if (npc.EmotionCauses.Count != EmotionVector.Count)
                {
                    throw new ArgumentException(
                        $"Ожидался массив из {EmotionVector.Count} причин эмоций, получено {npc.EmotionCauses.Count}.",
                        nameof(npc.EmotionCauses));
                }

                for (int i = 0; i < EmotionVector.Count; i++)
                {
                    state.EmotionCauses[i] = npc.EmotionCauses[i];
                }
            }
            // Версии 1–7 массива причин не содержат: читаются как «все причины неизвестны»
            // (массив NpcState.EmotionCauses остаётся заполненным null, ADR-016).

            foreach (var attitude in npc.Attitudes)
            {
                state.Appraisal.SetAttitude(attitude.TargetEntityId, attitude.Value);
            }

            foreach (var praise in npc.Praises)
            {
                state.Appraisal.SetPraise(new ActionId(praise.ActionId), praise.Value);
            }

            // Снапшот v12 (этап C): фоновая заслуженность сущностей. Версии 1–11 поля не
            // содержат — читаются как «нет оценок заслуженности» (GetMerit = 0).
            if (snapshot.Version >= 12 && npc.Merits is not null)
            {
                foreach (var merit in npc.Merits)
                {
                    state.Appraisal.SetMerit(merit.TargetEntityId, merit.Value);
                }
            }

            // Снапшот v11: фильтр выражения NPC (типизированный, встроенные семейства).
            if (npc.ExpressionFilter is not null)
            {
                state.ExpressionFilter = RestoreExpressionFilter(npc.ExpressionFilter);
            }

            // Снапшот v14 (подэтап S2): социальные роли NPC. Версии 1–13 поля не содержат —
            // читаются как «ролей нет». AddRole нормализует и идемпотентен; дубли/пустые
            // строки уже отклонены валидацией.
            if (snapshot.Version >= 14 && npc.Roles is not null)
            {
                foreach (var role in npc.Roles)
                {
                    state.AddRole(role);
                }
            }
        }

        if (snapshot.Version >= 2 && snapshot.Rumors is not null)
        {
            var rumors = snapshot.Rumors
                .GroupBy(r => r.OwnerId)
                .ToDictionary(g => g.Key, g => g.Select(r => ToKnowledgeItem(r, migrateLegacyMembership: snapshot.Version < 13)).ToList());
            engine.RestoreRumors(rumors);
        }

        IReadOnlyList<EventSnapshot> events = snapshot.Version >= 2 && snapshot.Events is not null
            ? snapshot.Events
                .Select(e => snapshot.Version < 5 ? NormalizeEventSnapshot(e) : e)
                .OrderBy(e => e.Time)
                .ThenBy(e => e.PerceiverId)
                .ThenBy(e => e.AgentId)
                .ThenBy(e => e.ActionId)
                .ThenBy(e => e.PatientId)
                .ThenBy(e => e.Dc)
                // Полный ключ детерминизма событий (C11 аудита): kind, status, certainty.
                .ThenBy(e => e.Kind)
                .ThenBy(e => e.Status)
                .ThenBy(e => e.Certainty)
                // Этап C: контекстные переопределения замыкают ключ (симметрично Capture).
                .ThenBy(e => e.Deservingness)
                .ThenBy(e => e.PresumedDesirabilityForOther)
                // Подэтап S2 (R3): контекстная роль агента — симметрично Capture.
                .ThenBy(e => e.ActiveAgentRole, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.ActiveAgentRole, StringComparer.Ordinal)
                .ToList()
            : Array.Empty<EventSnapshot>();

        return new SnapshotRestored(graph, actions, engine, events);
    }

    private static EventSnapshot NormalizeEventSnapshot(EventSnapshot e)
    {
        // Старые EventSnapshot создавались только от Dc (status по умолчанию Occurred,
        // certainty = 1). Если Dc не соответствует Occurred, восстанавливаем статус из Dc.
        // Этап C: контекстные переопределения переносятся в нормализованную запись без потерь.
        // Подэтап S2: ActiveAgentRole переносится той же гарантией (спецификация §4.1).
        if (e.Status == EventStatus.Occurred && e.Certainty == 1f && MathF.Abs(e.Dc - 1f) > 1e-6f)
        {
            var (status, certainty) = GameEvent.MapLegacyDc(e.Dc);
            // Единая формула Dc — GameEvent.ComputeDc (Hunyuan: дублирование в 4 местах).
            return new EventSnapshot(
                e.PerceiverId, e.AgentId, e.ActionId, e.PatientId,
                GameEvent.ComputeDc(status, certainty), e.Time, status, certainty, e.Kind,
                e.Deservingness, e.PresumedDesirabilityForOther, e.ActiveAgentRole);
        }

        return new EventSnapshot(
            e.PerceiverId, e.AgentId, e.ActionId, e.PatientId,
            GameEvent.ComputeDc(e.Status, e.Certainty), e.Time, e.Status, e.Certainty, e.Kind,
            e.Deservingness, e.PresumedDesirabilityForOther, e.ActiveAgentRole);
    }

    private static RumorSnapshot ToRumorSnapshot(int ownerId, KnowledgeItem item) =>
        new RumorSnapshot(
            ownerId,
            item.FromId,
            item.ToId,
            item.Relationship,
            item.Certainty,
            item.SourceId,
            item.Time);

    private static KnowledgeItem ToKnowledgeItem(RumorSnapshot snapshot, bool migrateLegacyMembership)
    {
        // Миграция v1–v12 (ADR-020, S1 §5.4): старый слух о MemberRelationship мог выражать
        // только «состоит» — он становится убеждением BelievedMember с сохранением всех
        // метаданных слуха и владельца. BelievedNotMember миграцией не создаётся.
        var relationship = snapshot.Relationship;
        if (migrateLegacyMembership && relationship is MemberRelationship)
        {
            relationship = new MembershipBelief(isMember: true);
        }

        return new KnowledgeItem(
            snapshot.FromId,
            snapshot.ToId,
            relationship,
            snapshot.Certainty,
            snapshot.SourceId,
            snapshot.Time);
    }

    private static EdgeSnapshot ToEdgeSnapshot(int ownerId, IEdge edge)
    {
        IReadOnlyList<IRelationship> relationships;
        bool isHistory;
        IRelationship? initial;
        int? maxHistory;

        if (edge is HistoryEdge historyEdge)
        {
            isHistory = true;
            relationships = historyEdge.History.ToList();
            // Начальное значение и граница окна (версия 9): начальное не вытесняется кольцевым
            // буфером и обязано пережить round-trip, даже если оно уже вышло из окна истории.
            initial = historyEdge.InitialRelationship;
            maxHistory = historyEdge.MaxHistory;
        }
        else
        {
            isHistory = false;
            relationships = new[] { edge.Relationship };
            initial = null;
            maxHistory = null;
        }

        return new EdgeSnapshot(
            ownerId,
            edge.From.EntityId,
            edge.To.EntityId,
            isHistory,
            relationships,
            initial,
            maxHistory);
    }

    private static NpcSnapshot ToNpcSnapshot(NpcState state)
    {
        var emotions = new float[EmotionVector.Count];
        var causes = new int?[EmotionVector.Count];
        for (int i = 0; i < EmotionVector.Count; i++)
        {
            emotions[i] = state.Emotions[(EmotionKind)i];
            causes[i] = state.EmotionCauses[i];
        }

        return new NpcSnapshot(
            state.EntityId,
            state.Personality.Extraversion,
            state.Personality.Neuroticism,
            emotions,
            state.LastUpdateTime,
            state.Appraisal.ToAttitudesSnapshot()
                .Select(kv => new AttitudeSnapshot(kv.Key, kv.Value))
                .OrderBy(a => a.TargetEntityId)
                .ToList(),
            state.Appraisal.ToPraisesSnapshot()
                .Select(kv => new PraiseSnapshot(kv.Key, kv.Value))
                .OrderBy(p => p.ActionId)
                .ToList(),
            causes,
            CaptureExpressionFilter(state.ExpressionFilter),
            // Этап C: фоновая заслуженность, детерминированный порядок по targetEntityId.
            state.Appraisal.ToMeritsSnapshot()
                .Select(kv => new MeritSnapshot(kv.Key, kv.Value))
                .OrderBy(m => m.TargetEntityId)
                .ToList(),
            // Подэтап S2: роли NPC, отсортированные OrdinalIgnoreCase (полный tie-break —
            // Ordinal; множество ролей регистронезависимо уникально, стадия защитная).
            state.ToRolesSnapshot());
    }

    private static EmotionVector ToEmotionVector(IReadOnlyList<float> values)
    {
        // Версии 1-5 хранили 10 эмоций, версии 6-7 — 24. Индексы 0..9 в обоих форматах означают
        // одно и то же (append-only порядок EmotionKind), поэтому миграция данных не нужна:
        // недостающие компоненты добираются нулями. В частности, индексы 7 и 9 в старых файлах —
        // это те же эмоции, что теперь называются SelfReproach и Reproach (позиции сохранены
        // при переименовании на этапе A, TASK_occ24_stageA_rev5.md).
        const int LegacyCount = 10;
        if (values.Count != EmotionVector.Count && values.Count != LegacyCount)
        {
            throw new ArgumentException(
                $"Ожидался массив из {EmotionVector.Count} или {LegacyCount} эмоций, получено {values.Count}.",
                nameof(values));
        }

        var buffer = new float[EmotionVector.Count];
        for (int i = 0; i < values.Count; i++)
        {
            buffer[i] = values[i];
        }

        return EmotionVector.FromBuffer(buffer);
    }

    /// <summary>
    /// Сериализует фильтр выражения NPC (снапшот v11). Поддерживаются только встроенные
    /// семейства Suppress/Mask; пользовательский подкласс <see cref="ExpressionFilter"/>
    /// при захвате — понятная ошибка, а не молчаливая потеря состояния.
    /// </summary>
    private static ExpressionFilterSnapshot? CaptureExpressionFilter(ExpressionFilter? filter) =>
        filter switch
        {
            null => null,
            SuppressExpressionFilter suppress => new ExpressionFilterSnapshot(
                "suppress", Kinds: suppress.Kinds.Select(k => (int)k).ToList()),
            MaskExpressionFilter mask => new ExpressionFilterSnapshot(
                "mask", Hidden: (int)mask.Hidden, Shown: (int)mask.Shown, Intensity: mask.Intensity),
            _ => throw new InvalidOperationException(
                $"Тип фильтра выражения {filter.GetType().Name} не поддерживается снапшотом; " +
                "используйте встроенные ExpressionFilters.Suppress/Mask."),
        };

    private static ExpressionFilter RestoreExpressionFilter(ExpressionFilterSnapshot snapshot) =>
        snapshot.Kind switch
        {
            "suppress" => ExpressionFilters.Suppress(snapshot.Kinds!.Select(k => (EmotionKind)k).ToArray()),
            "mask" => ExpressionFilters.Mask((EmotionKind)snapshot.Hidden!.Value, (EmotionKind)snapshot.Shown!.Value, snapshot.Intensity!.Value),
            _ => throw new InvalidOperationException($"Неизвестный вид фильтра выражения «{snapshot.Kind}»."),
        };

    private static Node ResolveNode(Dictionary<int, Node> nodes, int entityId, string role)
    {
        if (!nodes.TryGetValue(entityId, out var node))
        {
            throw new InvalidOperationException(
                $"Ребро ссылается на {role}={entityId}, но такой узел отсутствует в снапшоте.");
        }

        return node;
    }
}
