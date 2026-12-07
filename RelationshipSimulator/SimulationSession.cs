using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using RelationshipCore;
using RelationshipCore.Dynamics;
using RelationshipCore.Dynamics.Rules;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Groups;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;
using StepKind = RelationshipCore.Persistence.StepKind;

namespace RelationshipSimulator;

/// <summary>
/// Не-WPF класс, инкапсулирующий модельную часть симуляции: граф, движок, словарь действий,
/// сэмплы эмоций, сериализацию снапшота и идентификаторы. Не ссылается на System.Windows,
/// OxyPlot, MSAGL, Microsoft.Win32 — поэтому тестируется как обычный unit-класс без STA-потока
/// и без рефлексии (E5-W1). MainWindow становится тонким code-behindом: обработчик → вызов
/// Session → обновление UI-коллекций.
/// </summary>
public sealed class SimulationSession
{
    public DeepGraph Graph { get; private set; }
    public ActionDictionary Actions { get; private set; }
    public SocialDynamicsEngine Engine { get; private set; }

    private readonly List<EmotionSample> _emotionSamples = new();
    private readonly List<EventRow> _lastEvents = new();
    // При удалении NPC не откатывается — удалённый id не перевыдаём (см. E6-W3).
    private int _nextEntityId = 1;
    private int _nextActionId = 1;

    /// <summary>Путь последнего сохранённого/загруженного файла; null — новая симуляция.</summary>
    public string? CurrentFilePath { get; internal set; }

    /// <summary>
    /// Последний применённый конфиг таблиц (NPC/действия/attitudes/praises). При RunScenario(reset=true)
    /// Session откатывается к нему, пересоздавая движок — это и есть «идемпотентный запуск сценария»
    /// без передачи конфигов в сам RunScenario (сигнатура задания принимает только events + reset).
    /// </summary>
    private SessionConfig _lastConfig = SessionConfig.Empty;

    /// <summary>
    /// Baseline для replay графика (§7.2 TASK_implementation_state_integrity_rev1.md):
    /// null — replay строится из конфигурации таблиц (<see cref="_lastConfig"/>); не-null —
    /// из восстановленного снапшота загрузки. <see cref="_lastEvents"/> тогда содержит только
    /// события, применённые после загрузки, и не выдумывает недоступную предысторию.
    /// </summary>
    private SimulationSnapshot? _replayBaseline;

    private IDesirabilitySource _desirabilitySource = EngineDesirabilitySource.Default;

    /// <summary>
    /// Пользовательский источник оценки желательности (этап C, ADR-019). Пробрасывается во
    /// ВСЕ движки, которые создаёт сессия (текущий, рабочий атомарный RunScenario, reset,
    /// загрузка, replay из снапшота, движок из конфига), поэтому замена движка не оставляет
    /// источник привязанным к выброшенному экземпляру. Установка немедленно применяется и к
    /// текущему движку. null отклоняется. Сам источник — исполняемый сервис и в снапшот не
    /// сериализуется: после загрузки он остаётся тем, что задал вызывающий.
    /// </summary>
    public IDesirabilitySource DesirabilitySource
    {
        get => _desirabilitySource;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _desirabilitySource = value;
            Engine.DesirabilitySource = value;
        }
    }

    private IRoleExpectationSource? _customRoleExpectationSource;

    /// <summary>
    /// Пользовательский источник ролевых ожиданий (подэтап S2, ADR-021): null (умолчание) —
    /// встроенная таблица <c>Engine.RoleExpectations</c> АКТУАЛЬНОГО движка (ссылка на таблицу
    /// выброшенного движка не утечёт — пересоздание движка создаёт новую таблицу, содержимое
    /// пересоздаётся из конфига). Пробрасывается во ВСЕ движки, создаваемые сессией
    /// (RunScenario, Reset, загрузка, replay — спецификация S2 §4.3), установка немедленно
    /// применяется и к текущему движку. Исполняемый сервис: в снапшот не сериализуется —
    /// после загрузки остаётся тем, что задал вызывающий.
    /// </summary>
    public IRoleExpectationSource? CustomRoleExpectationSource
    {
        get => _customRoleExpectationSource;
        set
        {
            _customRoleExpectationSource = value;
            Engine.CustomRoleExpectationSource = value;
        }
    }

    public SimulationSession()
    {
        Graph = new DeepGraph();
        Actions = new ActionDictionary();
        Engine = new SocialDynamicsEngine(Graph, Actions)
        {
            DesirabilitySource = _desirabilitySource,
        };
    }

    /// <summary>
    /// Добавляет NPC со следующим свободным EntityId; возвращает присвоенный id. AddNodeOrThrow
    /// (E4-K5) — если EntityId случайно занят (напр., не-NPC узлом после загрузки), бросает
    /// ArgumentException вместо молчаливого наследования чужого узла (E6-W3).
    /// Порядок операций — без rollback (A-02): сначала узел в граф, затем регистрация NPC,
    /// и только после обеих операций — продвижение _nextEntityId. Единственная операция,
    /// способная бросить (коллизия id), идёт первой, до любых мутаций: сессия остаётся
    /// неизменной (реестр движка, граф и счётчик id), и после освобождения id повторный
    /// AddNpc выдаёт его же.
    /// </summary>
    public int AddNpc()
    {
        int entityId = _nextEntityId;
        Graph.AddNodeOrThrow(new Node(entityId)); // без узла Perceive бросит исключение
        Engine.RegisterNpc(entityId);
        _nextEntityId = entityId + 1;
        return entityId;
    }

    /// <summary>
    /// Удаляет NPC из движка и графа (каскад рёбер — в Engine.RemoveNpc) и вычищает его из
    /// последнего конфига (включая связанные attitudes, praises и начальные отношения), чтобы
    /// RunScenario(reset: true) не воскрешал удалённого персонажа. UI-коллекции чистит окно.
    /// </summary>
    public bool RemoveNpc(int entityId)
    {
        bool removed = Engine.RemoveNpc(entityId);
        if (removed)
        {
            _lastConfig = _lastConfig with
            {
                Npcs = _lastConfig.Npcs.Where(n => n.EntityId != entityId).ToList(),
                Attitudes = _lastConfig.Attitudes
                    .Where(a => a.OwnerId != entityId && a.TargetEntityId != entityId).ToList(),
                Praises = _lastConfig.Praises.Where(p => p.OwnerId != entityId).ToList(),
                InitialRelations = _lastConfig.InitialRelations
                    .Where(r => r.FromId != entityId && r.ToId != entityId)
                    .ToList(),
                // Этап C: заслуженность удалённого (в обе стороны) не воскрешается reset-прогоном.
                Merits = (_lastConfig.Merits ?? Array.Empty<MeritConfig>())
                    .Where(m => m.OwnerId != entityId && m.TargetEntityId != entityId)
                    .ToList(),
                // Подэтап S2: роли удаляются вместе с NpcState (RemoveNpc движка); конфиг
                // чистим тем же правилом — роли удалённого не воскрешаются reset-прогоном.
                NpcRoles = (_lastConfig.NpcRoles ?? Array.Empty<NpcRoleConfig>())
                    .Where(r => r.NpcId != entityId)
                    .ToList(),
                // UI-контракты S1/S2 (§5.3 п.5): чистим ВСЕ пять возможных ссылок новых
                // конфигов (субъект/группа; владелец/from/to) — reset не воскрешает
                // ссылки на удалённый узел.
                ObjectiveMemberships = (_lastConfig.ObjectiveMemberships ?? Array.Empty<ObjectiveMembershipConfig>())
                    .Where(m => m.SubjectId != entityId && m.GroupId != entityId)
                    .ToList(),
                IndirectRelations = (_lastConfig.IndirectRelations ?? Array.Empty<IndirectRelationConfig>())
                    .Where(r => r.OwnerId != entityId && r.FromId != entityId && r.ToId != entityId)
                    .ToList(),
                // UI-контракты §5.4 п.5: baseline убеждений чистится по всем четырём
                // ролям (владелец, субъект, группа, источник) — знания не воскрешаются.
                MembershipBeliefSeed = (_lastConfig.MembershipBeliefSeed ?? Array.Empty<(int OwnerId, KnowledgeItem Item)>())
                    .Where(s => s.OwnerId != entityId && s.Item.FromId != entityId && s.Item.ToId != entityId && s.Item.SourceId != entityId)
                    .ToList(),
            };
        }

        return removed;
    }

    /// <summary>
    /// Добавляет объект (не-NPC узел графа: предмет, локация — ветвь Attraction этапа B)
    /// со следующим свободным EntityId; возвращает присвоенный id. Узел добавляется БЕЗ
    /// регистрации в движке: у объекта нет состояния модели (личность, эмоции, оценки) —
    /// есть только узел, к которому NPC могут испытывать attitude. Идентификаторы делят
    /// единое пространство с NPC и не перевыдаются после удаления. Порядок без rollback —
    /// как в <see cref="AddNpc"/> (A-02): узел первым, продвижение счётчика последним.
    /// </summary>
    public int AddObject()
    {
        int entityId = _nextEntityId;
        Graph.AddNodeOrThrow(new Node(entityId));
        _nextEntityId = entityId + 1;
        return entityId;
    }

    /// <summary>
    /// Удаляет объект из движка и графа (каскад — по образцу <see cref="RemoveNpc"/>: у
    /// остальных владельцев удаляются рёбра и записи знаний, где объект участвует) и
    /// вычищает его из последнего конфига, чтобы RunScenario(reset: true) не воскрешал
    /// удалённый объект. Идентификатор не перевыдаётся. Возвращает false, если узла нет.
    /// </summary>
    public bool RemoveObject(int entityId)
    {
        bool removed = Engine.RemoveObject(entityId);
        if (removed)
        {
            _lastConfig = _lastConfig with
            {
                Objects = (_lastConfig.Objects ?? Array.Empty<int>())
                    .Where(id => id != entityId)
                    .ToList(),
                // C6 аудита: записи attitude к удалённому объекту тоже вычищаем —
                // иначе они воскресли бы при следующем reset-прогоне. Этап C: сюда же —
                // заслуженность (Merits) к удалённой сущности.
                Attitudes = _lastConfig.Attitudes
                    .Where(a => a.TargetEntityId != entityId)
                    .ToList(),
                Merits = (_lastConfig.Merits ?? Array.Empty<MeritConfig>())
                    .Where(m => m.TargetEntityId != entityId)
                    .ToList(),
                // UI-контракты S1/S2 (§5.3 п.6): то же полное правило, что у RemoveNpc —
                // все пять ссылок новых конфигов и все четыре роли baseline убеждений.
                ObjectiveMemberships = (_lastConfig.ObjectiveMemberships ?? Array.Empty<ObjectiveMembershipConfig>())
                    .Where(m => m.SubjectId != entityId && m.GroupId != entityId)
                    .ToList(),
                IndirectRelations = (_lastConfig.IndirectRelations ?? Array.Empty<IndirectRelationConfig>())
                    .Where(r => r.OwnerId != entityId && r.FromId != entityId && r.ToId != entityId)
                    .ToList(),
                MembershipBeliefSeed = (_lastConfig.MembershipBeliefSeed ?? Array.Empty<(int OwnerId, KnowledgeItem Item)>())
                    .Where(s => s.OwnerId != entityId && s.Item.FromId != entityId && s.Item.ToId != entityId && s.Item.SourceId != entityId)
                    .ToList(),
            };
        }

        return removed;
    }

    /// <summary>Идентификаторы всех не-NPC узлов графа (объектов) в порядке возрастания.</summary>
    public IReadOnlyList<int> Objects =>
        Graph.Nodes
            .Select(node => node.EntityId)
            .Where(id => !Engine.TryGetState(id, out _))
            .OrderBy(id => id)
            .ToList();

    /// <summary>Добавляет действие со следующим свободным ActionId (effect=0); возвращает id.</summary>
    public int AddAction()
    {
        int actionId = _nextActionId++;
        Actions.SetEffect(new ActionId(actionId), 0f);
        return actionId;
    }

    /// <summary>Удаляет действие из словаря, живых оценок NPC и последнего конфига (включая praises на него).</summary>
    public bool RemoveAction(int actionId)
    {
        var id = new ActionId(actionId);
        bool removed = Actions.Remove(id);
        if (removed)
        {
            foreach (var state in Engine.GetNpcsOrdered())
            {
                state.Appraisal.RemovePraise(id);
            }

            _lastConfig = _lastConfig with
            {
                Actions = _lastConfig.Actions.Where(a => a.ActionId != actionId).ToList(),
                Praises = _lastConfig.Praises.Where(p => p.ActionId != actionId).ToList(),
            };
        }

        // Подэтап S2 (спецификация §4.3): каскад ролевых ожиданий действия — независимо от
        // наличия записи в ActionDictionary (словарь разреженный: чисто атрибутивное
        // действие без записи в нём валидно), но только если ожидания фактически удалились.
        if (Engine.RoleExpectations.RemoveAction(id) > 0)
        {
            _lastConfig = _lastConfig with
            {
                RoleExpectations = (_lastConfig.RoleExpectations ?? Array.Empty<RoleExpectationConfig>())
                    .Where(e => e.ActionId != actionId)
                    .ToList(),
            };
        }

        return removed;
    }

    /// <summary>
    /// Добавляет социальную роль NPC (подэтап S2): синхронно обновляет живой движок и
    /// <c>_lastConfig</c>, чтобы роль переживала RunScenario(reset:true) и Replay. Роль
    /// нормализуется ядром (Trim); повторное добавление в любом регистре — идемпотентный
    /// no-op. Ошибки не скрываются: незарегистрированный NPC — InvalidOperationException,
    /// null/пустая/пробельная роль — ArgumentException.
    /// </summary>
    public void AddNpcRole(int npcId, string role)
    {
        Engine.GetState(npcId).AddRole(role);

        // Конфиг хранит нормализованное ядром написание; дубликат (регистронезависимый) не добавляем.
        var normalized = role.Trim();
        bool exists = (_lastConfig.NpcRoles ?? Array.Empty<NpcRoleConfig>())
            .Any(r => r.NpcId == npcId && string.Equals(r.Role, normalized, StringComparison.OrdinalIgnoreCase));
        if (!exists)
        {
            _lastConfig = _lastConfig with
            {
                NpcRoles = (_lastConfig.NpcRoles ?? Array.Empty<NpcRoleConfig>())
                    .Append(new NpcRoleConfig(npcId, normalized))
                    .ToList(),
            };
        }
    }

    /// <summary>
    /// Удаляет социальную роль NPC (подэтап S2): синхронно чистит живой движок и
    /// <c>_lastConfig</c>. Возвращает false, если роли не было или NPC не зарегистрирован;
    /// null/пустая/пробельная роль — ArgumentException.
    /// </summary>
    public bool RemoveNpcRole(int npcId, string role)
    {
        if (!Engine.TryGetState(npcId, out var state))
        {
            return false;
        }

        if (!state.RemoveRole(role))
        {
            return false;
        }

        var normalized = role.Trim();
        _lastConfig = _lastConfig with
        {
            NpcRoles = (_lastConfig.NpcRoles ?? Array.Empty<NpcRoleConfig>())
                .Where(r => !(r.NpcId == npcId && string.Equals(r.Role, normalized, StringComparison.OrdinalIgnoreCase)))
                .ToList(),
        };

        return true;
    }

    /// <summary>
    /// Задаёт ролевое ожидание — разделяемую норму ожидаемости действия для носителя роли
    /// (подэтап S2): синхронно обновляет живой движок и <c>_lastConfig</c>. Валидация и
    /// кламп значения — в ядре (RoleExpectationTable.SetExpectedness: null/пустая роль —
    /// ArgumentException, NaN/±∞ — ArgumentOutOfRangeException, конечное клампится в [-1,1]).
    /// </summary>
    public void SetRoleExpectedness(string role, int actionId, float expectedness)
    {
        Engine.RoleExpectations.SetExpectedness(role, new ActionId(actionId), expectedness);

        var normalized = role.Trim();
        var updated = new RoleExpectationConfig(normalized, actionId, Engine.RoleExpectations.GetExpectedness(normalized, new ActionId(actionId)));
        var rest = (_lastConfig.RoleExpectations ?? Array.Empty<RoleExpectationConfig>())
            .Where(e => !(e.ActionId == actionId && string.Equals(e.Role, normalized, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        rest.Add(updated);
        _lastConfig = _lastConfig with { RoleExpectations = rest };
    }

    /// <summary>
    /// Удаляет ролевое ожидание (подэтап S2): синхронно чистит живой движок и
    /// <c>_lastConfig</c>. Возвращает false, если нормы не было.
    /// </summary>
    public bool RemoveRoleExpectedness(string role, int actionId)
    {
        if (!Engine.RoleExpectations.RemoveExpectedness(role, new ActionId(actionId)))
        {
            return false;
        }

        var normalized = role.Trim();
        _lastConfig = _lastConfig with
        {
            RoleExpectations = (_lastConfig.RoleExpectations ?? Array.Empty<RoleExpectationConfig>())
                .Where(e => !(e.ActionId == actionId && string.Equals(e.Role, normalized, StringComparison.OrdinalIgnoreCase)))
                .ToList(),
        };

        return true;
    }

    // ============ UI-контракты S1/S2: членства и косвенные отношения (§5.3) ============

    /// <summary>
    /// Задаёт/убирает ОБЪЕКТИВНОЕ членство субъекта в группе (UI-контракты S1/S2,
    /// ADR-020 решение 4): upsert прямого ребра `subject --MemberRelationship--> group`,
    /// хранящегося у самого субъекта, и одной записи конфигурации — следующий Reset и
    /// replay воспроизводят то же состояние. НЕ создаёт и НЕ удаляет `MembershipBelief`,
    /// прямые/косвенные `SocialRelation` и записи хранилища слухов: объективное
    /// членство, субъективное убеждение и социальное отношение — независимые данные.
    /// `isMember = false` при отсутствии членства — успешный идемпотентный no-op.
    /// Ошибки не скрываются: служебный id — ArgumentException, отсутствие узла —
    /// InvalidOperationException.
    /// </summary>
    public void SetObjectiveMembership(int subjectId, int groupId, bool isMember)
    {
        var subject = ValidateLiveNode("SetObjectiveMembership", nameof(subjectId), subjectId);
        var group = ValidateLiveNode("SetObjectiveMembership", nameof(groupId), groupId);

        if (isMember)
        {
            Graph.AddEdge(subject, new Edge(subject, group, MemberRelationship.Instance));
            _lastConfig = _lastConfig with
            {
                ObjectiveMemberships = (_lastConfig.ObjectiveMemberships ?? Array.Empty<ObjectiveMembershipConfig>())
                    .Where(m => !(m.SubjectId == subjectId && m.GroupId == groupId))
                    .Append(new ObjectiveMembershipConfig(subjectId, groupId))
                    .ToList(),
            };
        }
        else
        {
            // Удаляется ТОЛЬКО прямое объективное ребро у субъекта и его конфиг-запись.
            var edge = Graph.GetNodeEdge(subject, subject, group, typeof(MemberRelationship));
            if (edge is not null)
            {
                Graph.RemoveEdge(subject, edge);
            }

            _lastConfig = _lastConfig with
            {
                ObjectiveMemberships = (_lastConfig.ObjectiveMemberships ?? Array.Empty<ObjectiveMembershipConfig>())
                    .Where(m => !(m.SubjectId == subjectId && m.GroupId == groupId))
                    .ToList(),
            };
        }
    }

    /// <summary>
    /// Задаёт КОСВЕННОЕ отношение `from --SocialRelation--> to`, хранящееся у владельца
    /// `owner` (UI-контракты S1/S2): представление владельца об отношении двух других
    /// узлов. Прямое отношение `from → to` НЕ создаётся; `ownerId == fromId` запрещён.
    /// Значения конфигурации берутся из фактически принятого <paramref name="relation"/>
    /// (его конструктор уже нормализовал: кламп конечных, отказ NaN/±∞). Повторный
    /// вызов — идемпотентный upsert (одно ребро, одна конфиг-запись).
    /// </summary>
    public void SetIndirectRelation(int ownerId, int fromId, int toId, SocialRelation relation)
    {
        ArgumentNullException.ThrowIfNull(relation);
        var owner = ValidateLiveNode("SetIndirectRelation", nameof(ownerId), ownerId);
        var from = ValidateLiveNode("SetIndirectRelation", nameof(fromId), fromId);
        var to = ValidateLiveNode("SetIndirectRelation", nameof(toId), toId);
        ThrowIfOwnerIsFrom("SetIndirectRelation", ownerId, fromId);

        Graph.AddEdge(owner, new Edge(from, to, relation));

        _lastConfig = _lastConfig with
        {
            IndirectRelations = (_lastConfig.IndirectRelations ?? Array.Empty<IndirectRelationConfig>())
                .Where(r => !(r.OwnerId == ownerId && r.FromId == fromId && r.ToId == toId))
                .Append(new IndirectRelationConfig(ownerId, fromId, toId, relation.Liking, relation.Dominance, relation.Familiarity, relation.Solidarity))
                .ToList(),
        };
    }

    /// <summary>
    /// Удаляет КОСВЕННОЕ отношение `from --SocialRelation--> to` у владельца
    /// <paramref name="ownerId"/> — строго адресованный тип ребра: прямое отношение,
    /// <c>MemberRelationship</c>, <c>MembershipBelief</c> и другие типы между той же
    /// парой не трогаются. Возвращает true, если ребро существовало и удалено; false —
    /// при отсутствии (запись конфигурации при этом тоже убирается: Reset не должен
    /// воскрешать удалённое ребро).
    /// </summary>
    public bool RemoveIndirectRelation(int ownerId, int fromId, int toId)
    {
        var owner = ValidateLiveNode("RemoveIndirectRelation", nameof(ownerId), ownerId);
        var from = ValidateLiveNode("RemoveIndirectRelation", nameof(fromId), fromId);
        var to = ValidateLiveNode("RemoveIndirectRelation", nameof(toId), toId);
        ThrowIfOwnerIsFrom("RemoveIndirectRelation", ownerId, fromId);

        var edge = Graph.GetNodeEdge(owner, from, to, typeof(SocialRelation));
        bool removed = edge is not null;
        if (edge is not null)
        {
            Graph.RemoveEdge(owner, edge);
        }

        // Конфиг чистится и при отсутствии ребра: обнаруженная запись без живого ребра
        // не должна воскрешать отношение при следующем Reset.
        _lastConfig = _lastConfig with
        {
            IndirectRelations = (_lastConfig.IndirectRelations ?? Array.Empty<IndirectRelationConfig>())
                .Where(r => !(r.OwnerId == ownerId && r.FromId == fromId && r.ToId == toId))
                .ToList(),
        };

        return removed;
    }

    /// <summary>Служебные идентификаторы (NoAgent/UnknownAgent) запрещены во всех полях новых записей.</summary>
    private static void ThrowIfSpecialId(string recordName, string fieldName, int id)
    {
        if (id is GameEvent.NoAgent or GameEvent.UnknownAgent)
        {
            throw new ArgumentException(
                $"{recordName}: {fieldName}={id} — служебный идентификатор (NoAgent/UnknownAgent) запрещён.",
                fieldName);
        }
    }

    /// <summary>Косвенное ребро хранится у владельца, отличного от автора отношения.</summary>
    private static void ThrowIfOwnerIsFrom(string operation, int ownerId, int fromId)
    {
        if (ownerId == fromId)
        {
            throw new ArgumentException(
                $"{operation}: OwnerId={ownerId} совпадает с FromId — косвенное ребро хранится у владельца, отличного от автора отношения; прямое отношение задаётся InitialRelationConfig/SetInitialRelation.",
                nameof(ownerId));
        }
    }

    /// <summary>Проверяет узел живого графа: служебный id — ArgumentException, отсутствие узла — InvalidOperationException.</summary>
    private INode ValidateLiveNode(string operation, string fieldName, int id)
    {
        ThrowIfSpecialId(operation, fieldName, id);
        var node = Graph.GetNode(id);
        if (node is null)
        {
            throw new InvalidOperationException(
                $"{operation}: {fieldName}={id} отсутствует в графе — запись не может быть создана.");
        }

        return node;
    }

    /// <summary>
    /// Валидация списка объективных членств конфигурации (§5.2 п.6) — ДО изменения
    /// живого состояния: все идентификаторы обязаны ссылаться на узлы нового конфига
    /// (NPC + объекты); служебные id запрещены. Сообщение содержит тип записи, индекс
    /// и некорректное поле.
    /// </summary>
    private static void ValidateObjectiveMembershipList(
        IReadOnlyList<ObjectiveMembershipConfig>? memberships,
        HashSet<int> newNodeIds)
    {
        if (memberships is null)
        {
            return;
        }

        for (int i = 0; i < memberships.Count; i++)
        {
            var membership = memberships[i];
            ThrowIfSpecialId($"ObjectiveMemberships[{i}]", nameof(membership.SubjectId), membership.SubjectId);
            ThrowIfSpecialId($"ObjectiveMemberships[{i}]", nameof(membership.GroupId), membership.GroupId);

            if (!newNodeIds.Contains(membership.SubjectId))
            {
                throw new InvalidOperationException(
                    $"ObjectiveMemberships[{i}]: SubjectId={membership.SubjectId} отсутствует в новой конфигурации (NPC/объекты) — запись не может быть восстановлена.");
            }

            if (!newNodeIds.Contains(membership.GroupId))
            {
                throw new InvalidOperationException(
                    $"ObjectiveMemberships[{i}]: GroupId={membership.GroupId} отсутствует в новой конфигурации (NPC/объекты) — запись не может быть восстановлена.");
            }
        }
    }

    /// <summary>
    /// Валидация списка косвенных отношений конфигурации (§5.2 п.6) — ДО изменения
    /// живого состояния. Помимо идентификаторов значения четырёх измерений проходят
    /// существующий конструктор <see cref="SocialRelation"/> (кламп конечных, отказ
    /// NaN/±∞): нормализация в сессии не дублируется, а ошибка значений случается
    /// до замены Graph/Engine. Возвращает пары «конфиг — сконструированное отношение»
    /// для переиспользования при применении.
    /// </summary>
    private static List<(IndirectRelationConfig Config, SocialRelation Relation)> ValidateIndirectRelationList(
        IReadOnlyList<IndirectRelationConfig>? relations,
        HashSet<int> newNodeIds)
    {
        if (relations is null)
        {
            return new List<(IndirectRelationConfig, SocialRelation)>();
        }

        var validated = new List<(IndirectRelationConfig Config, SocialRelation Relation)>(relations.Count);
        for (int i = 0; i < relations.Count; i++)
        {
            var config = relations[i];
            ThrowIfSpecialId($"IndirectRelations[{i}]", nameof(config.OwnerId), config.OwnerId);
            ThrowIfSpecialId($"IndirectRelations[{i}]", nameof(config.FromId), config.FromId);
            ThrowIfSpecialId($"IndirectRelations[{i}]", nameof(config.ToId), config.ToId);
            if (config.OwnerId == config.FromId)
            {
                throw new ArgumentException(
                    $"IndirectRelations[{i}]: OwnerId={config.OwnerId} совпадает с FromId — косвенное ребро хранится у владельца, отличного от автора отношения.",
                    nameof(relations));
            }

            if (!newNodeIds.Contains(config.OwnerId))
            {
                throw new InvalidOperationException(
                    $"IndirectRelations[{i}]: OwnerId={config.OwnerId} отсутствует в новой конфигурации (NPC/объекты) — запись не может быть восстановлена.");
            }

            if (!newNodeIds.Contains(config.FromId))
            {
                throw new InvalidOperationException(
                    $"IndirectRelations[{i}]: FromId={config.FromId} отсутствует в новой конфигурации (NPC/объекты) — запись не может быть восстановлена.");
            }

            if (!newNodeIds.Contains(config.ToId))
            {
                throw new InvalidOperationException(
                    $"IndirectRelations[{i}]: ToId={config.ToId} отсутствует в новой конфигурации (NPC/объекты) — запись не может быть восстановлена.");
            }

            var relation = new SocialRelation(config.Liking, config.Dominance, config.Familiarity, config.Solidarity);
            validated.Add((config, relation));
        }

        return validated;
    }

    /// <summary>
    /// Закладывает знание напрямую в хранилище NPC, минуя правило владения при передаче.
    /// Нужен как точка входа в цепочку слухов: RelayAndPerceive требует, чтобы источник уже
    /// владел знанием (см. ADR-006), а иначе первая передача невозможна в принципе.
    /// Соответствует персонажу, который знает нечто из первых рук.
    /// Возвращает false, если владелец не зарегистрирован или знание не принято
    /// (принятие внутри ReceiveRumor — по доверию и весу знания, как при обычном приёме).
    /// </summary>
    public bool SeedKnowledge(int ownerId, KnowledgeItem item, float time)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (Graph.GetNode(ownerId) is null)
        {
            return false;
        }

        return Engine.ReceiveRumor(ownerId, item, time);
    }

    /// <summary>
    /// Передаёт слух от источника получателю (Engine.RelayAndPerceive) и возвращает фактически
    /// принятую уверенность из хранилища получателя, чтобы UI не пересчитывал деградацию сам
    /// (R5-B1: единственное вычисление правила хопа остаётся в ядре). resultingCertainty —
    /// null, если передача не состоялась или слух отвергнут.
    /// </summary>
    public bool RelayRumor(int sourceId, int listenerId, KnowledgeItem item, float time,
        out bool accepted, out float? resultingCertainty)
    {
        bool relayOk = Engine.RelayAndPerceive(sourceId, listenerId, item, time, out accepted, new RumorParameters());
        resultingCertainty = null;
        if (relayOk && accepted)
        {
            // Поиск по полному ключу знания (§6): при нескольких действиях одной пары
            // certainty читается у записи о ТОМ факте, который передавался.
            var key = item.GetKey();
            resultingCertainty = Engine.RumorsOf(listenerId)
                .FirstOrDefault(r => r.GetKey() == key)
                ?.Certainty;
        }

        return relayOk;
    }

    /// <summary>
    /// Пересоздаёт граф/движок/словарь, заполняя их конфигурацией таблиц, и запоминает её как
    /// последний применённый конфиг (основа для RunScenario(reset=true)). Сэмплы эмоций чистятся.
    /// Baseline replay возвращается к конфигурации таблиц (§7.2.1): загруженный ранее снапшот
    /// больше не является отправной точкой графика.
    /// Объекты (не-NPC узлы, этап B) передаются списком идентификаторов и пересоздаются
    /// обычными узлами графа — без регистрации в движке; аддитивный параметр с умолчанием
    /// «пусто», существующие вызовы не меняются. Merits (этап C) — аддитивный параметр
    /// после objects с тем же умолчанием. Роли NPC и ролевые ожидания (подэтап S2) —
    /// аддитивные параметры после merits: конфигурационные данные сценария, пересоздаются
    /// СТРОГО из переданного конфига (сбор ролей из живого движка не используется —
    /// спецификация S2 §4.3); роли применяются только к NPC нового конфига, ожидания —
    /// в таблицу нового движка. Внешний источник ожиданий переносится тем же правилом,
    /// что и источник желательности (C7/этап C).
    /// Объективные членства и косвенные отношения (UI-контракты S1/S2, ADR-020) —
    /// аддитивные параметры после ожиданий: прямые рёбра MEMBER у субъекта и косвенные
    /// SocialRelation у владельца (owner != from). Новые списки проверяются ЦЕЛИКОМ до
    /// изменения живого состояния: неизвестные узлы — InvalidOperationException,
    /// служебные id и ownerId == fromId — ArgumentException, значения — существующим
    /// конструктором SocialRelation (кламп конечных, отказ NaN/±∞); при ошибке новых
    /// списков Graph/Engine/Actions/_lastConfig не заменяются. Собранные совместимые
    /// MembershipBelief фиксируются как baseline знаний конфигурации
    /// (MembershipBeliefSeed) — единый baseline живого reset и replay из табличного
    /// конфига (UI-контракты §5.4).
    /// </summary>
    public void ResetPreservingConfig(
        IReadOnlyList<NpcConfig> npcs,
        IReadOnlyList<ActionConfig> actions,
        IReadOnlyList<AttitudeConfig> attitudes,
        IReadOnlyList<PraiseConfig> praises,
        IReadOnlyList<InitialRelationConfig> initialRelations,
        IReadOnlyList<int>? objects = null,
        IReadOnlyList<MeritConfig>? merits = null,
        IReadOnlyList<NpcRoleConfig>? npcRoles = null,
        IReadOnlyList<RoleExpectationConfig>? roleExpectations = null,
        IReadOnlyList<ObjectiveMembershipConfig>? objectiveMemberships = null,
        IReadOnlyList<IndirectRelationConfig>? indirectRelations = null)
    {
        // C7 аудита: параметры движка (не таблиц) переносим с текущего движка —
        // Thresholds, MaxRumorsPerNpc и ExpressionFilter Reset не должен стирать.
        // Этап C: источник желательности переносится тем же правилом (ADR-019).
        var thresholds = Engine.Thresholds;
        int maxRumorsPerNpc = Engine.MaxRumorsPerNpc;
        var filters = Engine.GetNpcsOrdered().ToDictionary(n => n.EntityId, n => n.ExpressionFilter);

        // S1 reset_fix (TASK_GLM_oconnor_synergy_s1_reset_fix.md §2.1): убеждения о
        // членстве переживают reset. До пересоздания собираем совместимые записи:
        // владелец обязан быть NPC нового конфига, а субъект, группа и источник —
        // существовать в восстанавливаемом состоянии (узлы нового графа — это NPC
        // конфига плюс объекты). Воскрешать удалённых сущностей reset не должен
        // (спецификация §2.1.6): несовместимые записи отбрасываются осознанно —
        // поведение покрыто тестом Reset_DropsIncompatibleBeliefs_ResurrectingForbidden.
        // Certainty <= 0 не переносится: ReceiveRumor такие записи отвергает по
        // контракту ядра, перезасеять их после reset невозможно.
        var objectIds = objects ?? Array.Empty<int>();
        var newNodeIds = new HashSet<int>(objectIds);
        foreach (var npc in npcs)
        {
            newNodeIds.Add(npc.EntityId);
        }

        var membershipBeliefs = new List<(int OwnerId, KnowledgeItem Item)>();
        foreach (int ownerId in Engine.RegisteredNpcIds)
        {
            if (!newNodeIds.Contains(ownerId))
            {
                continue; // владелец не восстанавливается — запись не сохранить без воскрешения
            }

            foreach (var item in Engine.RumorsOf(ownerId))
            {
                if (item.Relationship is MembershipBelief &&
                    item.Certainty > 0f &&
                    newNodeIds.Contains(item.FromId) &&
                    newNodeIds.Contains(item.ToId) &&
                    newNodeIds.Contains(item.SourceId))
                {
                    membershipBeliefs.Add((ownerId, item));
                }
            }
        }

        // UI-контракты S1/S2 (§5.2): новые списки проверяются ЦЕЛИКОМ до изменения
        // живого состояния. Идентификаторы обязаны ссылаться на узлы нового конфига;
        // служебные id и ownerId == fromId запрещены; значения четырёх измерений
        // проходят существующий конструктор SocialRelation (кламп конечных, отказ
        // NaN/±∞) — нормализация в сессии не дублируется. Отношения конструируются
        // заранее и переиспользуются при применении: ошибка значений также случается
        // ДО замены Graph/Engine/Actions. Политика пропуска несовместимых СТАРЫХ
        // записей (attitudes/praises/etc.) не меняется — строгость касается новых списков.
        ValidateObjectiveMembershipList(objectiveMemberships, newNodeIds);
        var indirectRelationsToApply = ValidateIndirectRelationList(indirectRelations, newNodeIds);

        Graph = new DeepGraph();
        Actions = new ActionDictionary();
        Engine = new SocialDynamicsEngine(Graph, Actions)
        {
            Thresholds = thresholds,
            MaxRumorsPerNpc = maxRumorsPerNpc,
            DesirabilitySource = _desirabilitySource,
            // Подэтап S2: внешний источник ожиданий — тем же правилом, что и источник
            // желательности; null = встроенная таблица ЭТОГО нового движка (не прежнего).
            CustomRoleExpectationSource = _customRoleExpectationSource,
        };
        _emotionSamples.Clear();
        _lastEvents.Clear();
        _replayBaseline = null;

        var npcIds = new HashSet<int>();
        foreach (var npc in npcs)
        {
            var state = Engine.RegisterNpc(npc.EntityId);
            state.Personality = new Personality(npc.Extraversion, npc.Neuroticism);
            if (filters.TryGetValue(npc.EntityId, out var filter))
            {
                state.ExpressionFilter = filter;
            }

            Graph.AddNodeOrThrow(new Node(npc.EntityId));
            npcIds.Add(npc.EntityId);
        }

        // Объекты — узлы без NpcState: attitude к ним задаётся таблицей «Субъективные оценки»,
        // встреча с ними — шагом ObjectPerception. Конфликт id с NPC — ошибка конфигурации
        // (AddNodeOrThrow), а не молчаливое переиспользование чужого узла (E4-K5/E6-W3).
        foreach (int objectId in objectIds)
        {
            Graph.AddNodeOrThrow(new Node(objectId));
        }

        foreach (var action in actions)
        {
            Actions.SetEffect(new ActionId(action.ActionId), action.Effect);
        }

        foreach (var attitude in attitudes)
        {
            if (!npcIds.Contains(attitude.OwnerId))
            {
                continue; // владелец отсутствует в таблице персонажей — восстановить некуда
            }

            Engine.GetState(attitude.OwnerId).Appraisal.SetAttitude(attitude.TargetEntityId, attitude.Value);
        }

        foreach (var praise in praises)
        {
            if (!npcIds.Contains(praise.OwnerId))
            {
                continue;
            }

            Engine.GetState(praise.OwnerId).Appraisal.SetPraise(new ActionId(praise.ActionId), praise.Value);
        }

        // Этап C: фоновая заслуженность (Merits) — из Deservingness выводится фоновая
        // оценка при событиях без контекстного переопределения.
        foreach (var merit in merits ?? Array.Empty<MeritConfig>())
        {
            if (!npcIds.Contains(merit.OwnerId))
            {
                continue;
            }

            Engine.GetState(merit.OwnerId).Appraisal.SetMerit(merit.TargetEntityId, merit.Value);
        }

        foreach (var relation in initialRelations)
        {
            if (!npcIds.Contains(relation.FromId) || !npcIds.Contains(relation.ToId) || relation.FromId == relation.ToId)
            {
                continue;
            }

            Engine.SetInitialRelation(
                relation.FromId,
                relation.ToId,
                new SocialRelation(relation.Liking, relation.Dominance, relation.Familiarity, relation.Solidarity));
        }

        // UI-контракты S1/S2 (§5.2): объективные членства — прямые рёбра MEMBER у самого
        // субъекта (не KnowMembership и не косвенное ребро); косвенные отношения — рёбра
        // from → to, хранящиеся у владельца (owner != from), без создания прямого
        // отношения from → to. Повторные записи схлопываются существующим upsert
        // DeepGraph по (owner, from, to, тип) — дублей после Reset не возникает.
        // Порядок не мешает переносу MembershipBelief ниже: узлы уже созданы.
        foreach (var membership in objectiveMemberships ?? Array.Empty<ObjectiveMembershipConfig>())
        {
            var subject = Graph.GetNode(membership.SubjectId)!;
            var group = Graph.GetNode(membership.GroupId)!;
            Graph.AddEdge(subject, new Edge(subject, group, MemberRelationship.Instance));
        }

        foreach (var (relationConfig, relationValue) in indirectRelationsToApply)
        {
            var owner = Graph.GetNode(relationConfig.OwnerId)!;
            Graph.AddEdge(
                owner,
                new Edge(Graph.GetNode(relationConfig.FromId)!, Graph.GetNode(relationConfig.ToId)!, relationValue));
        }

        // S1 reset_fix §2.1.4–5: перезасеять убеждения о членстве поверх конфигурации.
        // SeedKnowledge = ReceiveRumor на свежий движок: конкуренции нет (хранилище
        // пусто), запись принимается безусловно, метаданные Certainty/SourceId/Time
        // переносятся как есть — последующая конкуренция доверия, ретрансляция и
        // вытеснение работают с теми же данными, что и до reset. Один ключ знания
        // у одного владельца в старом движке существует максимум в одном экземпляре,
        // поэтому дублей ребро/запись здесь возникнуть не может.
        foreach (var (ownerId, item) in membershipBeliefs)
        {
            SeedKnowledge(ownerId, item, item.Time);
        }

        // Подэтап S2 (спецификация §4.3): роли и ожидания пересоздаются строго из
        // переданного конфига поверх конфигурации таблиц. Роли применяются только к
        // NPC нового конфига (запись для отсутствующего NPC тихо пропускается — по образцу
        // attitudes/praises); AddRole нормализует и идемпотентен, дублей не возникает.
        foreach (var roleEntry in npcRoles ?? Array.Empty<NpcRoleConfig>())
        {
            if (!npcIds.Contains(roleEntry.NpcId))
            {
                continue; // владелец отсутствует в таблице персонажей — роль восстановить некуда
            }

            Engine.GetState(roleEntry.NpcId).AddRole(roleEntry.Role);
        }

        // Ролевые ожидания — разделяемые нормы нового движка; SetExpectedness валидирует
        // и клампит повторно (значения конфига уже нормальны — операция идемпотентна).
        foreach (var expectation in roleExpectations ?? Array.Empty<RoleExpectationConfig>())
        {
            Engine.RoleExpectations.SetExpectedness(
                expectation.Role, new ActionId(expectation.ActionId), expectation.Expectedness);
        }

        // UI-контракты §5.4: собранные совместимые убеждения — baseline знаний
        // конфигурации. BuildEngineFromConfig перезасеивает ИМЕННО его в replay-движок
        // (тот же ReceiveRumor, что использует SeedKnowledge) — replay из табличного
        // конфига не собирает убеждения заново из пост-event состояния: позднее знание
        // не просачивается в ранние точки графика. null новых списков = пустой список.
        _lastConfig = new SessionConfig(
            npcs, actions, attitudes, praises, initialRelations, objectIds,
            merits ?? Array.Empty<MeritConfig>(),
            npcRoles ?? Array.Empty<NpcRoleConfig>(),
            roleExpectations ?? Array.Empty<RoleExpectationConfig>(),
            objectiveMemberships ?? Array.Empty<ObjectiveMembershipConfig>(),
            indirectRelations ?? Array.Empty<IndirectRelationConfig>(),
            membershipBeliefs);
    }

    /// <summary>
    /// Подсказка к сообщению о незарегистрированном идентификаторе в событии сценария.
    /// Общая для обоих путей проигрывания списка событий: <see cref="RunScenario"/>
    /// (блок «Результат») и построение графика через <see cref="SampleEmotions(int)"/>.
    /// </summary>
    internal const string UnknownEntityIdHint =
        "(проверьте, что все perceiverId/agentId/patientId — это EntityId уже добавленных персонажей)";

    /// <summary>
    /// Полная валидация строк сценария (§5.1 TASK_implementation_state_integrity_rev1.md),
    /// единая для <see cref="RunScenario"/> и replay графика: конечность и диапазон
    /// Certainty/Time, Occurred обязан иметь Certainty &gt; 0 (ноль — это Disconfirmed,
    /// молчаливого преобразования статуса нет), perceiver/observer/speaker/listener
    /// зарегистрированы, обязательные agent/patient существуют в графе (NoAgent/UnknownAgent
    /// разрешены только как агент события — там, где их предусматривает модель). Каждая
    /// ошибка содержит номер строки (1-based), поле и недопустимое значение.
    /// Возвращает null, если все строки валидны.
    /// </summary>
    internal static string? ValidateEvents(SocialDynamicsEngine engine, DeepGraph graph, IReadOnlyList<EventRow> events)
    {
        var errors = new List<string>();
        for (int i = 0; i < events.Count; i++)
        {
            var row = events[i];
            int line = i + 1;

            if (!Enum.IsDefined(row.Kind))
            {
                errors.Add($"Строка {line}: поле Kind = {(int)row.Kind} — неизвестный тип шага.");
                continue;
            }

            if (!Enum.IsDefined(row.Status))
            {
                errors.Add($"Строка {line}: поле Status = {(int)row.Status} — неизвестный статус события.");
            }

            if (!float.IsFinite(row.Time) || row.Time < 0f)
            {
                errors.Add($"Строка {line}: поле Time = {row.Time} — время обязано быть конечным и неотрицательным.");
            }

            if (!float.IsFinite(row.Certainty) || row.Certainty is < 0f or > 1f)
            {
                errors.Add($"Строка {line}: поле Certainty = {row.Certainty} — уверенность обязана быть конечной и в [0,1].");
            }
            else if (row.Kind == StepKind.Event && row.Status == EventStatus.Occurred && row.Certainty <= 0f)
            {
                errors.Add($"Строка {line}: поле Certainty = {row.Certainty} — свершившееся событие (Occurred) требует уверенность > 0; ноль означает Disconfirmed.");
            }

            // Этап C: контекстные переопределения допустимы только у шага события; конечность
            // и диапазон проверяются здесь — конструктор EventAppraisalOverride молча клампит
            // конечные значения, и путь без валидации тихо искажал бы ввод.
            if (row.Deservingness is { } deservingness &&
                (!float.IsFinite(deservingness) || deservingness is < -1f or > 1f))
            {
                errors.Add($"Строка {line}: поле Deservingness = {deservingness} — заслуженность обязана быть конечной и в [-1,1].");
            }

            if (row.PresumedDesirabilityForOther is { } presumed &&
                (!float.IsFinite(presumed) || presumed is < -1f or > 1f))
            {
                errors.Add($"Строка {line}: поле PresumedDesirabilityForOther = {presumed} — желательность для другого обязана быть конечной и в [-1,1].");
            }

            if (row.Kind != StepKind.Event &&
                (row.Deservingness is not null || row.PresumedDesirabilityForOther is not null))
            {
                errors.Add($"Строка {line}: контекстные переопределения (Deservingness/PresumedDesirabilityForOther) допустимы только у шага Event.");
            }

            // Подэтап S2: контекстная роль агента — только у шага события; пустая/пробельная
            // строка — ошибка ввода (EventAppraisalOverride её отклонит, но здесь у ошибки
            // есть номер строки — валидация идёт до построения переопределений).
            if (row.ActiveAgentRole is not null && row.ActiveAgentRole.Trim().Length == 0)
            {
                errors.Add($"Строка {line}: поле ActiveAgentRole пусто или состоит из пробелов; отсутствие роли задаётся null.");
            }

            if (row.Kind != StepKind.Event && row.ActiveAgentRole is not null)
            {
                errors.Add($"Строка {line}: контекстная роль агента (ActiveAgentRole) допустима только у шага Event.");
            }

            string perceiverRole = row.Kind switch
            {
                StepKind.Observation => "наблюдатель",
                StepKind.InformationTransfer => "говорящий",
                _ => "воспринимающий",
            };
            if (!engine.TryGetState(row.PerceiverId, out _))
            {
                errors.Add($"Строка {line}: поле PerceiverId = {row.PerceiverId} — {perceiverRole} не зарегистрирован как NPC.");
            }

            switch (row.Kind)
            {
                case StepKind.Event:
                    if (graph.GetNode(row.PatientId) is null)
                    {
                        errors.Add($"Строка {line}: поле PatientId = {row.PatientId} — пациент отсутствует в графе (нет такого узла).");
                    }

                    if (row.AgentId is not (GameEvent.NoAgent or GameEvent.UnknownAgent) &&
                        graph.GetNode(row.AgentId) is null)
                    {
                        errors.Add($"Строка {line}: поле AgentId = {row.AgentId} — агент отсутствует в графе (нет такого узла).");
                    }

                    break;

                case StepKind.Observation:
                    if (!engine.TryGetState(row.PatientId, out _))
                    {
                        errors.Add($"Строка {line}: поле PatientId = {row.PatientId} — наблюдаемый не зарегистрирован как NPC.");
                    }

                    break;

                case StepKind.InformationTransfer:
                    if (!engine.TryGetState(row.PatientId, out _))
                    {
                        errors.Add($"Строка {line}: поле PatientId = {row.PatientId} — слушающий не зарегистрирован как NPC.");
                    }

                    break;

                case StepKind.ObjectPerception:
                    // Цель встречи — любой узел графа (NPC, включая самого воспринимающего,
                    // или объект); AgentId/ActionId/Status/Certainty шагом игнорируются и
                    // не валидируются (по образцу Observation).
                    if (graph.GetNode(row.PatientId) is null)
                    {
                        errors.Add($"Строка {line}: поле PatientId = {row.PatientId} — объект встречи отсутствует в графе (нет такого узла).");
                    }

                    break;
            }
        }

        return errors.Count > 0 ? string.Join(Environment.NewLine, errors) : null;
    }

    /// <summary>
    /// Длина наибольшего префикса <paramref name="events"/>, совпадающего по значению с уже
    /// применёнными событиями: события загруженного снапшота (если baseline — снапшот) плюс
    /// накопленные <see cref="_lastEvents"/>. Совпадение — по всем полям шага, Dc не
    /// сравнивается (вычисляемое). Правка/удаление/перестановка строки обрывает префикс
    /// в точке расхождения (идемпотентное «Продолжить»,
    /// TASK_continue_after_load_events_rev1.md).
    /// </summary>
    private int ComputeAppliedPrefixLength(IReadOnlyList<EventRow> events)
    {
        int baselineCount = _replayBaseline?.Events?.Count ?? 0;
        int appliedCount = baselineCount + _lastEvents.Count;
        int length = Math.Min(events.Count, appliedCount);
        for (int i = 0; i < length; i++)
        {
            bool matches = i < baselineCount
                ? SameStep(events[i], _replayBaseline!.Events![i])
                : SameStep(events[i], _lastEvents[i - baselineCount]);
            if (!matches)
            {
                return i;
            }
        }

        return length;
    }

    /// <summary>
    /// Один и тот же шаг сценария по всем значимым полям (Kind, участники, статус,
    /// уверенность, время и контекстные переопределения этапа C + роль агента подэтапа S2:
    /// их изменение/очистка обязана обрывать распознанный префикс «Продолжить»).
    /// </summary>
    private static bool SameStep(EventRow row, EventSnapshot snap) =>
        row.Kind == snap.Kind &&
        row.PerceiverId == snap.PerceiverId &&
        row.AgentId == snap.AgentId &&
        row.ActionId == snap.ActionId &&
        row.PatientId == snap.PatientId &&
        row.Status == snap.Status &&
        row.Certainty == snap.Certainty &&
        row.Time == snap.Time &&
        row.Deservingness == snap.Deservingness &&
        row.PresumedDesirabilityForOther == snap.PresumedDesirabilityForOther &&
        SameActiveAgentRole(row.ActiveAgentRole, snap.ActiveAgentRole);

    private static bool SameStep(EventRow a, EventRow b) =>
        a.Kind == b.Kind &&
        a.PerceiverId == b.PerceiverId &&
        a.AgentId == b.AgentId &&
        a.ActionId == b.ActionId &&
        a.PatientId == b.PatientId &&
        a.Status == b.Status &&
        a.Certainty == b.Certainty &&
        a.Time == b.Time &&
        a.Deservingness == b.Deservingness &&
        a.PresumedDesirabilityForOther == b.PresumedDesirabilityForOther &&
        SameActiveAgentRole(a.ActiveAgentRole, b.ActiveAgentRole);

    /// <summary>
    /// Сравнение контекстной роли агента с единой нормализацией (подэтап S2, спецификация
    /// §4.3): Trim + OrdinalIgnoreCase. null и строка НЕ эквивалентны — и смена роли на
    /// другую, и очистка «строка → null» обрывают префикс «Продолжить».
    /// </summary>
    private static bool SameActiveAgentRole(string? a, string? b)
    {
        if (a is null || b is null)
        {
            return a is null && b is null;
        }

        return string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Прогоняет события сценария через движок. При reset=true предварительно откатывается к
    /// последнему конфигу (ResetPreservingConfig), обеспечивая идемпотентность повторных запусков.
    /// Возвращает RunResult со сводкой эмоций/отношений; при ошибке — RunResult с Error.
    ///
    /// Идемпотентное «Продолжить» (TASK_continue_after_load_events_rev1.md): без reset
    /// пропускается наибольший префикс таблицы, совпадающий по значению с уже применёнными
    /// событиями (загруженные события снапшота + накопленные <see cref="_lastEvents"/>) —
    /// применяются только новые строки, ровно по одному разу. Валидация при этом выполняется
    /// для ВСЕХ строк, включая пропускаемые.
    ///
    /// Атомарность (§8 TASK_implementation_state_integrity_rev1.md): сначала валидируются ВСЕ
    /// строки, затем прогон идёт на временной копии состояния (снапшот → восстановление), и
    /// Graph/Actions/Engine/_lastEvents/samples меняются только при полном успехе.
    /// RunResult.Error означает «прогон не применён», а не «применён частично». Вызывающая
    /// сторона (WPF) обязана переподключить строки таблиц к новому движку после успеха —
    /// замена Engine без Rebind запрещена.
    /// </summary>
    public RunResult RunScenario(IReadOnlyList<EventRow> events, bool reset)
    {
        if (reset)
        {
            // Откат к конфигу — отдельная запрошенная операция; валидация строк идёт против
            // свежего состояния, т.к. состав NPC после отката мог измениться. Объекты (этап B),
            // merits (этап C), роли/ожидания (подэтап S2) и членства/косвенные отношения
            // (UI-контракты S1/S2) передаются конфигом — иначе reset/replay терял бы их.
            ResetPreservingConfig(
                _lastConfig.Npcs, _lastConfig.Actions, _lastConfig.Attitudes,
                _lastConfig.Praises, _lastConfig.InitialRelations, _lastConfig.Objects, _lastConfig.Merits,
                _lastConfig.NpcRoles, _lastConfig.RoleExpectations,
                _lastConfig.ObjectiveMemberships, _lastConfig.IndirectRelations);
            _emotionSamples.Clear();
            _lastEvents.Clear();
        }

        // Валидация ВСЕХ строк, включая пропускаемые ниже: невалидная строка не должна
        // проходить молча только потому, что она попала в уже применённый префикс.
        var validationError = ValidateEvents(Engine, Graph, events);
        if (validationError is not null)
        {
            return new RunResult(string.Empty, reset,
                $"{validationError}\n\n{UnknownEntityIdHint}");
        }

        int skipCount = reset ? 0 : ComputeAppliedPrefixLength(events);
        // UI-контракты S1/S2 (§6.3 п.2): пары «строка — исходный индекс» индексируются
        // ДО Skip/OrderBy/GroupBy — SourceIndex остаётся индексом полного исходного
        // списка независимо от сортировки по времени и пропуска префикса.
        var indexedEvents = events
            .Select((row, index) => (Row: row, Index: index))
            .Skip(skipCount)
            .ToList();
        var eventsToApply = indexedEvents;

        try
        {
            // Атомарная копия состояния несёт и источники-сервисы (этап C, подэтап S2):
            // рабочий движок прогоняет сценарий с теми же источниками, что и текущий.
            var working = SnapshotMapper.Restore(
                SnapshotMapper.Capture(Engine), DesirabilitySource, _customRoleExpectationSource);
            var workingEngine = working.Engine;
            // MaxRumorsPerNpc переносится самим SnapshotMapper.Capture/Restore (снапшот v11);
            // отдельного присваивания не требуется, но оставлено для явности контракта.
            workingEngine.MaxRumorsPerNpc = Engine.MaxRumorsPerNpc;

            var diagnostics = new List<string>();
            var eventDiagnostics = new List<EventRunDiagnostics>();
            var newSamples = new List<EmotionSample>();
            int stepNumber = 0;
            // ADR-015: шаг = все события и наблюдения момента t. Группировка по времени и фазы —
            // уровень сессии; накопление дельты и одно применение — в движке. Первая фаза —
            // все восприятия момента (обновляют состояния), вторая — все наблюдения (читают уже
            // обновлённые состояния). OrderBy в LINQ стабилен: порядок равновременных шагов
            // на результат не влияет (пункт F аудита).
            foreach (var moment in eventsToApply.OrderBy(p => p.Row.Time).GroupBy(p => p.Row.Time))
            {
                workingEngine.BeginInteractionStep();
                // НЕ finally (§8.4): при исключении внутри момента накопленные _stepDeltas
                // не применяются как «успешный шаг» — временный движок выбрасывается целиком.
                foreach (var pair in moment.Where(p => p.Row.Kind != StepKind.Observation))
                {
                    stepNumber++;
                    var row = pair.Row;
                    switch (row.Kind)
                    {
                        case StepKind.Event:
                            var evt = new GameEvent(
                                row.AgentId,
                                new ActionId(row.ActionId),
                                row.PatientId,
                                row.Status,
                                row.Certainty);

                            // Этап C: контекстные переопределения шага события передаются
                            // в Perceive (null у обоих — EventAppraisalOverride.None).
                            // Подэтап S2: сюда же — контекстная роль агента.
                            var appraisalOverride = new EventAppraisalOverride(
                                row.Deservingness, row.PresumedDesirabilityForOther, row.ActiveAgentRole);
                            var relationBefore = evt.HasIdentifiedAgent
                                ? workingEngine.GetCurrentRelation(row.PerceiverId, row.AgentId)
                                : null;
                            // Подэтап S2: диагностическая перегрузка возвращает трассировку
                            // ролевой модуляции того же единственного прохода — источник
                            // ожиданий не вызывается повторно, p_mod не пересчитывается.
                            workingEngine.Perceive(
                                row.PerceiverId, evt, row.Time, appraisalOverride,
                                out var potential, out var roleTrace);
                            // UI-контракты §6.1: то же единственное чтение состояния после
                            // шага — и в семпл графика, и в структурированную диагностику.
                            var emotionsAfter = workingEngine.GetState(row.PerceiverId).Emotions;
                            AddZeroAppraisalDiagnostics(workingEngine, working.Graph, diagnostics, stepNumber, row, potential);
                            AddGateDiagnostics(workingEngine, diagnostics, stepNumber, row, evt, potential, relationBefore);
                            AddRoleModulationDiagnostics(diagnostics, stepNumber, row, roleTrace);
                            eventDiagnostics.Add(new EventRunDiagnostics(
                                pair.Index, row.PerceiverId, row.AgentId, row.ActionId, row.PatientId, row.Time,
                                potential, emotionsAfter, roleTrace));
                            newSamples.Add(new EmotionSample(row.PerceiverId, row.Time, emotionsAfter));
                            break;

                        case StepKind.InformationTransfer:
                            workingEngine.TransferInformation(row.PerceiverId, row.PatientId, row.Certainty, row.Time);
                            break;

                        case StepKind.ObjectPerception:
                            // Ветвь Attraction (этап B): встреча/фокус на объекте — первая фаза
                            // момента, наравне с восприятиями (ADR-015); AgentId/ActionId/Status/
                            // Certainty игнорируются, цель встречи — PatientId.
                            workingEngine.PerceiveObject(row.PerceiverId, row.PatientId, row.Time, out var objectPotential);
                            AddObjectGateDiagnostics(workingEngine, working.Graph, diagnostics, stepNumber, row, objectPotential);
                            newSamples.Add(new EmotionSample(row.PerceiverId, row.Time, workingEngine.GetState(row.PerceiverId).Emotions));
                            break;
                    }
                }

                foreach (var pair in moment.Where(p => p.Row.Kind == StepKind.Observation))
                {
                    stepNumber++;
                    workingEngine.ObserveExpression(pair.Row.PerceiverId, pair.Row.PatientId, pair.Row.Time);
                    newSamples.Add(new EmotionSample(pair.Row.PerceiverId, pair.Row.Time, workingEngine.GetState(pair.Row.PerceiverId).Emotions));
                }

                workingEngine.EndInteractionStep();
            }

            // Коммит: одна точная замена состояния только после полного успеха (§8).
            Graph = working.Graph;
            Actions = working.Actions;
            Engine = workingEngine;
            _emotionSamples.AddRange(newSamples);
            // Ровно одна копия применённых событий, и только после успешного прогона (§8.5).
            // Пропущенный префикс уже учтён в baseline/_lastEvents — дублировать его нельзя.
            _lastEvents.AddRange(eventsToApply.Select(p => p.Row));

            var sb = new StringBuilder(BuildResultsSummary(RegisteredNpcIds));
            // Строка режима запуска («сброшено»/«накоплено») дописывается окном: с устранением
            // двойного сброса (Б1) сессия от окна всегда получает reset: false и не знает,
            // какую кнопку нажал пользователь.
            // UI-контракты §6.3 п.5: структурированная диагностика публикуется только после
            // полного успеха и атомарного коммита; при ошибке возвращается пустой список.
            return new RunResult(sb.ToString(), reset, null, diagnostics, skipCount, eventDiagnostics);
        }
        catch (InvalidOperationException ex)
        {
            return new RunResult(string.Empty, reset,
                $"{ex.Message}\n\n{UnknownEntityIdHint}");
        }
        catch (ArgumentException ex)
        {
            return new RunResult(string.Empty, reset, ex.Message);
        }
    }

    /// <summary>
    /// Диагностика гейта возникновения (ADR-013, п. 8 — условие владельца к асимметричному
    /// гейту): подпороговое воздействие не должно происходить молча. Для каждой компоненты
    /// события с 0 &lt; потенциал ≤ порог активации — строка с потенциалом, порогом и
    /// фактическим сдвигом отношения к агенту (дельты отношений считаются от негейтованного
    /// потенциала — асимметрия ADR-013, п. 2). <paramref name="relationBefore"/> снято до
    /// шага; сдвиг считается аналитически (FromOwnEmotion + Apply), чтобы работать и внутри
    /// границы шага, где дельта применяется только в EndInteractionStep.
    /// </summary>
    private void AddGateDiagnostics(
        SocialDynamicsEngine engine, List<string> diagnostics, int stepNumber, EventRow row, GameEvent evt,
        EmotionVector potential, SocialRelation? relationBefore)
    {
        float threshold = engine.Thresholds.Activation;
        var gated = new List<string>();
        foreach (var kind in EmotionVector.AllKinds)
        {
            float p = potential[kind];
            if (p > 0f && p <= threshold)
            {
                gated.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1:F2}", kind, p));
            }
        }

        // Составная, возникшая при подпороговых родителях (последствие П3, ADR-010 ред.
        // 2026-09-30): показываем потенциалы обоих родителей, иначе случай читается как
        // эмоция из ниоткуда.
        var compounds = new List<string>();
        foreach (var (compound, parentA, parentB) in EmotionRules.CompoundDefinitions)
        {
            float p = potential[compound];
            float a = potential[parentA];
            float b = potential[parentB];
            if (p > threshold && (a <= threshold || b <= threshold))
            {
                compounds.Add(string.Format(CultureInfo.InvariantCulture,
                    "{0} {1:F2} возник из конъюнкции условий ({2} {3:F2}, {4} {5:F2} — ниже порога)",
                    compound, p, parentA, a, parentB, b));
            }
        }

        if (gated.Count == 0 && compounds.Count == 0)
        {
            return;
        }

        string time = row.Time.ToString(CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"Шаг {stepNumber} (t={time}): ");
        if (gated.Count > 0)
        {
            sb.Append(string.Join(", ", gated));
            sb.Append(CultureInfo.InvariantCulture,
                $" — потенциал не превысил порог {threshold:F2}, эмоция не возникла");
        }

        foreach (var compoundNote in compounds)
        {
            if (sb.Length > 0 && gated.Count > 0)
            {
                sb.Append("; ");
            }

            sb.Append(compoundNote);
        }

        if (evt.HasIdentifiedAgent && evt.AgentId != row.PerceiverId)
        {
            // Сдвиг считаем аналитически от негейтованного потенциала (дельта FromOwnEmotion,
            // применённая к отношению до шага), а не замером «после минус до»: в границе шага
            // (ADR-015) дельта применяется только в EndInteractionStep, и на момент диагностики
            // ребро ещё не изменилось.
            var before = relationBefore ?? SocialRelation.Neutral;
            var after = SocialRelationRules.Apply(before, SocialRelationRules.FromOwnEmotion(potential));
            string shift = DescribeRelationShift(before, after);
            if (shift.Length > 0)
            {
                sb.Append(CultureInfo.InvariantCulture,
                    $"; отношение {row.PerceiverId}→{row.AgentId} всё равно сдвинуто ({shift})");
            }
        }

        sb.Append('.');
        diagnostics.Add(sb.ToString());
    }

    /// <summary>
    /// Диагностика ролевой модуляции атрибуции (подэтап S2, спецификация §3.3 п. 4): одна
    /// строка с фактическими selectedRole / origin / e / p / p_mod — только при
    /// <c>roleTrace.IsApplied &amp;&amp; roleTrace.Expectedness != 0</c>, чтобы старые сценарии
    /// без ролевой модуляции не зашумлялись. Строка строится ИЗ трассировки того же
    /// единственного прохода вычисления события: источник ожиданий не вызывается повторно,
    /// A2 не выполняется второй раз, p_mod не пересчитывается (инвариант S2 §3.3 п. 3).
    /// Форматирование — только здесь, на уровне сессии: горячий путь движка строк не создаёт.
    /// </summary>
    private static void AddRoleModulationDiagnostics(
        List<string> diagnostics, int stepNumber, EventRow row, RoleModulationTrace roleTrace)
    {
        if (!roleTrace.IsApplied || roleTrace.Expectedness == 0f)
        {
            return;
        }

        string time = row.Time.ToString(CultureInfo.InvariantCulture);
        diagnostics.Add(string.Format(
            CultureInfo.InvariantCulture,
            "Шаг {0} (t={1}): ролевая модуляция атрибуции — роль \"{2}\" (origin={3}), e={4:F2}, p={5:F2} → p_mod={6:F2}.",
            stepNumber, time, roleTrace.SelectedRole, roleTrace.Origin,
            roleTrace.Expectedness, roleTrace.BaseAttribution, roleTrace.ModulatedAttribution));
    }

    /// <summary>
    /// Диагностика шага встречи с объектом (ADR-013, п. 8): нулевое attitude и подпороговый
    /// потенциал Attraction не должны происходить молча.
    /// </summary>
    private static void AddObjectGateDiagnostics(
        SocialDynamicsEngine engine, DeepGraph graph, List<string> diagnostics, int stepNumber,
        EventRow row, EmotionVector potential)
    {
        string time = row.Time.ToString(CultureInfo.InvariantCulture);
        float attitude = GetAttitudeForDiagnostics(engine, graph, row.PerceiverId, row.PatientId);
        if (attitude == 0f)
        {
            diagnostics.Add(
                $"Шаг {stepNumber} (t={time}): персонаж {row.PerceiverId} не отреагировал на объект встречи {row.PatientId} — " +
                $"attitude({row.PerceiverId}→{row.PatientId}) = 0. Моментальная эмоция Attraction не возникает при нулевой оценке.");
            return;
        }

        float threshold = engine.Thresholds.Activation;
        foreach (var kind in EmotionVector.AllKinds)
        {
            float p = potential[kind];
            if (p > 0f && p <= threshold)
            {
                diagnostics.Add(string.Format(CultureInfo.InvariantCulture,
                    "Шаг {0} (t={1}): {2} {3:F2} — потенциал не превысил порог {4:F2}, эмоция Attraction не возникла (дельт отношений нет).",
                    stepNumber, time, kind, p, threshold));
            }
        }
    }

    /// <summary>Фактический сдвиг отношения по измерениям, где он ненулевой (familiarity от Perceive не меняется никогда).</summary>
    private static string DescribeRelationShift(SocialRelation? before, SocialRelation? after)
    {
        var b = before ?? SocialRelation.Neutral;
        var a = after ?? SocialRelation.Neutral;
        var parts = new List<string>();
        AppendShift(parts, "liking", a.Liking - b.Liking);
        AppendShift(parts, "dominance", a.Dominance - b.Dominance);
        AppendShift(parts, "solidarity", a.Solidarity - b.Solidarity);
        return string.Join(", ", parts);

        static void AppendShift(List<string> parts, string name, float delta)
        {
            if (MathF.Abs(delta) > 1e-6f)
            {
                parts.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1:+0.###;-0.###}", name, delta));
            }
        }
    }

    /// <summary>
    /// Диагностика нулевых оценок воспринимающего (R6-B1) с учётом фактического потенциала
    /// события (этап C): нулевые attitude/praise не означают отсутствие реакции, если её дали
    /// Deservingness/Merit или пользовательский IDesirabilitySource. Явный нулевой d_other
    /// объясняется как нейтральность Fortunes/Well-being, а не как возможная прежняя реакция.
    /// Оценки читаются в пределах текущего шага до EndInteractionStep, поэтому дельта отношения
    /// ещё не применена; потенциал получен из только что выполненного Perceive без повторного
    /// вычисления.
    /// </summary>
    private static void AddZeroAppraisalDiagnostics(
        SocialDynamicsEngine engine, DeepGraph graph, List<string> diagnostics, int stepNumber,
        EventRow row, EmotionVector potential)
    {
        float attitude = GetAttitudeForDiagnostics(engine, graph, row.PerceiverId, row.PatientId);
        float praise = engine.GetState(row.PerceiverId).Appraisal.GetPraise(new ActionId(row.ActionId));
        string time = row.Time.ToString(CultureInfo.InvariantCulture);
        bool hasPotential = !potential.Equals(EmotionVector.Zero);
        bool explicitNeutralOther = !hasPotential &&
            row.Status == EventStatus.Occurred && row.PatientId != row.PerceiverId &&
            engine.TryGetState(row.PatientId, out _) && row.PresumedDesirabilityForOther == 0f;

        if (explicitNeutralOther)
        {
            diagnostics.Add(
                $"Шаг {stepNumber} (t={time}): PresumedDesirabilityForOther = 0 — событие осознанно нейтрально " +
                $"для пациента {row.PatientId}; Fortunes-of-others и связанный Well-being не возникают. " +
                "Ветвь атрибуции оценивается отдельно через praise.");
        }
        else if (attitude == 0f && praise == 0f)
        {
            if (hasPotential)
            {
                diagnostics.Add(
                    $"Шаг {stepNumber} (t={time}): персонаж {row.PerceiverId} отреагировал при " +
                    $"attitude({row.PerceiverId}→{row.PatientId}) = 0 и praise({row.PerceiverId}, действие {row.ActionId}) = 0. " +
                    "Потенциал получен через другие переменные модели (Deservingness/Merit) или пользовательский IDesirabilitySource.");
            }
            else
            {
                diagnostics.Add(
                    $"Шаг {stepNumber} (t={time}): персонаж {row.PerceiverId} не отреагировал — " +
                    $"attitude({row.PerceiverId}→{row.PatientId}) = 0 и praise({row.PerceiverId}, действие {row.ActionId}) = 0. " +
                    "Эмоция не возникает по обеим веткам оценки.");
            }
        }
        else if (attitude == 0f)
        {
            diagnostics.Add(
                $"Шаг {stepNumber} (t={time}): персонаж {row.PerceiverId} — attitude({row.PerceiverId}→{row.PatientId}) = 0 " +
                "(информация: ветка желательности молчит; эмоция ещё может возникнуть по ветке атрибуции, praise ненулевой).");
        }
        else if (praise == 0f)
        {
            diagnostics.Add(
                $"Шаг {stepNumber} (t={time}): персонаж {row.PerceiverId} — praise({row.PerceiverId}, действие {row.ActionId}) = 0 " +
                "(информация: ветка атрибуции молчит; эмоция ещё может возникнуть по ветке желательности, attitude ненулевой).");
        }
    }

    /// <summary>
    /// Attitude воспринимающего к цели с той же семантикой, что у источника оценок движка:
    /// к себе и к не-NPC сущностям — из Appraisal, к другому NPC — из Liking прямого ребра.
    /// </summary>
    private static float GetAttitudeForDiagnostics(SocialDynamicsEngine engine, DeepGraph graph, int perceiverId, int targetId)
    {
        var appraisal = engine.GetState(perceiverId).Appraisal;
        if (targetId == perceiverId)
        {
            return appraisal.GetAttitude(targetId);
        }

        if (engine.TryGetState(targetId, out _))
        {
            var from = graph.GetNode(perceiverId);
            var to = graph.GetNode(targetId);
            if (from is not null && to is not null &&
                graph.GetEdge<SocialRelation>(from, to)?.Relationship is SocialRelation relation)
            {
                return relation.Liking;
            }

            return SocialRelation.Neutral.Liking;
        }

        return appraisal.GetAttitude(targetId);
    }

    /// <summary>Сбрасывает сессию к пустому состоянию (новая симуляция).</summary>
    public void NewSimulation()
    {
        Graph = new DeepGraph();
        Actions = new ActionDictionary();
        Engine = new SocialDynamicsEngine(Graph, Actions)
        {
            DesirabilitySource = _desirabilitySource,
            // Подэтап S2: новый движок получает тот же внешний источник ожиданий
            // (null — его собственная встроенная таблица).
            CustomRoleExpectationSource = _customRoleExpectationSource,
        };
        _emotionSamples.Clear();
        _lastEvents.Clear();
        _nextEntityId = 1;
        _nextActionId = 1;
        CurrentFilePath = null;
        _lastConfig = SessionConfig.Empty;
        _replayBaseline = null;
    }

    /// <summary>Сериализует текущее состояние + события в файл; запоминает путь. Возвращает путь.</summary>
    public async Task<string> SaveToAsync(string path, IReadOnlyList<EventRow> events, CancellationToken cancellationToken = default)
    {
        var eventSnapshots = events
            .Select(e => new EventSnapshot(
                e.PerceiverId, e.AgentId, e.ActionId, e.PatientId, e.Dc, e.Time, e.Status, e.Certainty, e.Kind,
                e.Deservingness, e.PresumedDesirabilityForOther, e.ActiveAgentRole))
            .ToList();
        var json = SnapshotJson.Serialize(SnapshotMapper.Capture(Engine, eventSnapshots));

        string directory = Path.GetDirectoryName(path)!;
        string tempPath = Path.Combine(directory, $".tmp-{Path.GetRandomFileName()}");
        await File.WriteAllTextAsync(tempPath, json, cancellationToken);

        if (File.Exists(path))
        {
            File.Replace(tempPath, path, null);
        }
        else
        {
            File.Move(tempPath, path);
        }

        CurrentFilePath = path;
        return path;
    }

    /// <summary>
    /// Загружает снапшот из файла транзакционно (E5-W5): строит состояние во временных переменных
    /// и заменяет Graph/Actions/Engine/CurrentFilePath одним блоком только при успехе. При ошибке
    /// состояние Session не меняется — возвращается LoadResult.Fail(error). Сэмплы чистятся.
    /// </summary>
    public async Task<LoadResult> LoadFromAsync(string path, CancellationToken cancellationToken = default)
    {
        try
        {
            var json = await File.ReadAllTextAsync(path, cancellationToken);
            var snapshot = SnapshotJson.Deserialize(json);
            // Этап C: восстановленный движок получает пользовательский источник желательности.
            // Подэтап S2: сюда же — внешний источник ролевых ожиданий (сервис, не данные).
            var restored = SnapshotMapper.Restore(snapshot, DesirabilitySource, _customRoleExpectationSource);

            // Один блок присваивания — при исключении выше состояние Session не тронуто.
            Graph = restored.Graph;
            Actions = restored.Actions;
            Engine = restored.Engine;
            CurrentFilePath = path;
            _emotionSamples.Clear();
            // Б2: _lastEvents — несущий список для пересчёта (SampleEmotions реплеит его);
            // события предыдущей сессии в нём после загрузки недопустимы.
            _lastEvents.Clear();
            // E6-W3: следующий EntityId считается по ВСЕМ узлам графа (NodeIds), а не только по NPC —
            // в графе могут быть не-NPC узлы (локации, предметы), и коллизия id приводила к молчаливому
            // наследованию чужого узла. AddNodeOrThrow в AddNpc теперь бросит исключение при коллизии.
            _nextEntityId = snapshot.NodeIds.Count > 0 ? snapshot.NodeIds.Max() + 1 : 1;
            _nextActionId = snapshot.Actions.Count > 0 ? snapshot.Actions.Max(a => a.ActionId) + 1 : 1;
            // _lastConfig = пустой: после загрузки reset-прогон должен откатиться к загруженному состоянию,
            // а не к таблицам (которые окно ещё не успело восстановить). Пустой конфиг = чистый движок,
            // что при reset даст Neutral-отношения — это безопасно, т.к. RunScenario(reset) после Load
            // подразумевает полный пересчёт из таблиц, который окно сделает через ResetPreservingConfig.
            _lastConfig = SessionConfig.Empty;
            // Baseline replay графика — восстановленное состояние снапшота (§7.2.2):
            // _lastEvents после загрузки пуст, а новые события (Continue) реплеятся поверх
            // загруженного состояния, а не поверх пустого конфига. События baseline хранятся
            // НОРМАЛИЗОВАННЫМИ (restored.Events): для legacy-файлов v2–v4 dc раскладывается
            // в Status/Certainty, и префиксное сравнение «Продолжить» обязано сравнивать
            // таблицу с тем же представлением (TASK_legacy_events_normalize_rev1.md).
            _replayBaseline = snapshot with { Events = restored.Events };

            return LoadResult.Ok(snapshot, restored.Events);
        }
        catch (Exception ex)
        {
            return LoadResult.Fail($"Ошибка загрузки: {ex.Message}");
        }
    }

    /// <summary>
    /// Применяет уже восстановленные из снапшота объекты к Session (без файлового I/O). Используется
    /// <see cref="LoadFrom"/> и тестами, которым нужно задать состояние Session из подготовленного
    /// снапшота в памяти (E5-W1).
    /// </summary>
    internal void ApplyRestored(SnapshotRestored restored, SimulationSnapshot snapshot, string? path)
    {
        Graph = restored.Graph;
        Actions = restored.Actions;
        Engine = restored.Engine;
        // Этап C: второй путь загрузки (без файлового I/O) получает источник тем же
        // правилом, что и LoadFromAsync — восстановленный движок не остаётся на умолчании,
        // если вызывающий задал пользовательский.
        Engine.DesirabilitySource = _desirabilitySource;
        // Подэтап S2: тот же контракт для внешнего источника ролевых ожиданий.
        Engine.CustomRoleExpectationSource = _customRoleExpectationSource;
        CurrentFilePath = path;
        _emotionSamples.Clear();
        _lastEvents.Clear(); // Б2: см. LoadFromAsync — реплей предыдущей сессии недопустим
        // E6-W3: по всем узлам графа, не только по NPC (см. LoadFrom).
        _nextEntityId = snapshot.NodeIds.Count > 0 ? snapshot.NodeIds.Max() + 1 : 1;
        _nextActionId = snapshot.Actions.Count > 0 ? snapshot.Actions.Max(a => a.ActionId) + 1 : 1;
        _lastConfig = SessionConfig.Empty;
        _replayBaseline = snapshot with { Events = restored.Events }; // baseline — с нормализованными событиями (см. LoadFromAsync)
    }

    /// <summary>Все собранные семплы эмоций (для графика во времени).</summary>
    public IReadOnlyList<EmotionSample> SampleEmotions() => _emotionSamples;

    /// <summary>
    /// Число накопленных для replay событий (§8.5: ровно одна копия на успешный прогон).
    /// Для тестов и отладки; UI читает сам список событий таблицы.
    /// </summary>
    internal int ReplayEventCount => _lastEvents.Count;

    /// <summary>
    /// Семплы эмоций на регулярной временной сетке (§4 TASK_implementation_state_integrity_rev1.md).
    /// Каждая точка t содержит состояние после всех шагов с временем ≤ t (целыми моментами
    /// ADR-015), с затуханием ровно до t и ДО любого более позднего шага: будущее состояние
    /// в прошлые точки не просачивается. Реализация — независимый проигрыватель префикса
    /// сценария на каждую точку поверх свежего движка baseline; основной движок сессии
    /// не изменяется.
    /// Baseline (§7.2): после обычного reset — конфигурация таблиц; после загрузки —
    /// восстановленное состояние снапшота, и сетка начинается со времени baseline, а не с нуля.
    /// </summary>
    public IReadOnlyList<EmotionSample> SampleEmotions(int pointCount)
    {
        if (pointCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pointCount), "Количество точек должно быть положительным.");
        }

        if (_lastEvents.Count == 0)
        {
            return Array.Empty<EmotionSample>();
        }

        // Общая валидация (§5.1.4): replay не падает на той же строке, что отклонил бы прогон.
        var probe = BuildReplayEngine();
        var validationError = ValidateEvents(probe, probe.Graph, _lastEvents);
        if (validationError is not null)
        {
            throw new InvalidOperationException(validationError);
        }

        float baselineTime = BaselineTime();
        float maxTime = Math.Max(baselineTime, _lastEvents.Max(e => e.Time));

        if (maxTime <= baselineTime || pointCount == 1)
        {
            var single = BuildReplayEngine();
            ReplayEvents(single, _lastEvents, maxTime);
            single.AdvanceTo(maxTime);
            return single.RegisteredNpcIds
                .Select(id => new EmotionSample(id, maxTime, single.GetState(id).Emotions))
                .ToList();
        }

        var npcIds = probe.RegisteredNpcIds;
        var samples = new List<EmotionSample>(pointCount * npcIds.Count);
        for (int i = 0; i < pointCount; i++)
        {
            float time = baselineTime + i * (maxTime - baselineTime) / (pointCount - 1);
            // Префикс сценария до точки: все моменты с временем ≤ time целиком (точка на времени
            // события — состояние ПОСЛЕ этого момента), затем decay ровно до time.
            var engine = BuildReplayEngine();
            ReplayEvents(engine, _lastEvents, time);
            engine.AdvanceTo(time);
            foreach (var npcId in npcIds)
            {
                samples.Add(new EmotionSample(npcId, time, engine.GetState(npcId).Emotions));
            }
        }

        return samples;
    }

    /// <summary>
    /// Время начала сетки replay: 0 для baseline из конфигурации таблиц; для baseline загрузки —
    /// максимальный LastUpdateTime восстановленных NPC (загруженное текущее состояние не должно
    /// изображаться состоянием далёкого прошлого, §7.2.4).
    /// </summary>
    private float BaselineTime() =>
        _replayBaseline is null
            ? 0f
            : _replayBaseline.Npcs.Count > 0 ? _replayBaseline.Npcs.Max(n => n.LastUpdateTime) : 0f;

    /// <summary>
    /// Создаёт свежий движок baseline для replay, не трогая основной: после загрузки —
    /// восстановление из снапшота (§7.2.2), иначе — из конфигурации таблиц. В обоих случаях
    /// движок получает пользовательские источники (этап C — желательности, подэтап S2 —
    /// ролевых ожиданий) — иначе replay расходился бы с результатами прогона.
    /// </summary>
    private SocialDynamicsEngine BuildReplayEngine()
    {
        if (_replayBaseline is not null)
        {
            return SnapshotMapper.Restore(_replayBaseline, DesirabilitySource, _customRoleExpectationSource).Engine;
        }

        return BuildEngineFromConfig(_lastConfig);
    }

    /// <summary>Создаёт новый движок из конфигурации таблиц, не меняя текущий Session.</summary>
    private SocialDynamicsEngine BuildEngineFromConfig(SessionConfig config)
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        // C7: параметры движка переносим и сюда — replay после reset не должен
        // отличаться от живого движка (Thresholds, MaxRumorsPerNpc, ExpressionFilter,
        // а с этапом C — источник желательности, с подэтапом S2 — источник ожиданий).
        var engine = new SocialDynamicsEngine(graph, actions)
        {
            Thresholds = Engine.Thresholds,
            MaxRumorsPerNpc = Engine.MaxRumorsPerNpc,
            DesirabilitySource = _desirabilitySource,
            CustomRoleExpectationSource = _customRoleExpectationSource,
        };
        var filters = Engine.GetNpcsOrdered().ToDictionary(n => n.EntityId, n => n.ExpressionFilter);

        foreach (var npc in config.Npcs)
        {
            var state = engine.RegisterNpc(npc.EntityId);
            state.Personality = new Personality(npc.Extraversion, npc.Neuroticism);
            if (filters.TryGetValue(npc.EntityId, out var filter))
            {
                state.ExpressionFilter = filter;
            }

            graph.AddNodeOrThrow(new Node(npc.EntityId));
        }

        // Объекты (этап B): те же узлы, что и в ResetPreservingConfig, — без NpcState, иначе
        // replay-движок потерял бы их и шаги ObjectPerception падали на проверке узла.
        foreach (int objectId in config.Objects ?? Array.Empty<int>())
        {
            graph.AddNodeOrThrow(new Node(objectId));
        }

        foreach (var action in config.Actions)
        {
            actions.SetEffect(new ActionId(action.ActionId), action.Effect);
        }

        foreach (var attitude in config.Attitudes)
        {
            if (engine.TryGetState(attitude.OwnerId, out var state))
            {
                state.Appraisal.SetAttitude(attitude.TargetEntityId, attitude.Value);
            }
        }

        foreach (var praise in config.Praises)
        {
            if (engine.TryGetState(praise.OwnerId, out var state))
            {
                state.Appraisal.SetPraise(new ActionId(praise.ActionId), praise.Value);
            }
        }

        // Этап C: фоновая заслуженность (Merits) — replay обязан воспроизводить её,
        // иначе события без переопределений считались бы без фоновой Deservingness.
        foreach (var merit in config.Merits ?? Array.Empty<MeritConfig>())
        {
            if (engine.TryGetState(merit.OwnerId, out var state))
            {
                state.Appraisal.SetMerit(merit.TargetEntityId, merit.Value);
            }
        }

        // Подэтап S2: роли NPC и ролевые ожидания — конфигурационные данные сценария;
        // replay обязан воспроизводить их, иначе A2/Explicit-модуляция расходилась бы
        // с результатами прогона. Роли — только NPC конфига (по образцу attitudes).
        foreach (var roleEntry in config.NpcRoles ?? Array.Empty<NpcRoleConfig>())
        {
            if (engine.TryGetState(roleEntry.NpcId, out var state))
            {
                state.AddRole(roleEntry.Role);
            }
        }

        foreach (var expectation in config.RoleExpectations ?? Array.Empty<RoleExpectationConfig>())
        {
            engine.RoleExpectations.SetExpectedness(
                expectation.Role, new ActionId(expectation.ActionId), expectation.Expectedness);
        }

        foreach (var relation in config.InitialRelations)
        {
            if (engine.TryGetState(relation.FromId, out _) && engine.TryGetState(relation.ToId, out _) && relation.FromId != relation.ToId)
            {
                engine.SetInitialRelation(
                    relation.FromId,
                    relation.ToId,
                    new SocialRelation(relation.Liking, relation.Dominance, relation.Familiarity, relation.Solidarity));
            }
        }

        // UI-контракты S1/S2 (§5.2 п.2): объективные членства и косвенные отношения
        // воспроизводятся тем же способом, что и живой Reset, — replay из табличной
        // конфигурации совпадает с обычным прогоном из той же конфигурации.
        foreach (var membership in config.ObjectiveMemberships ?? Array.Empty<ObjectiveMembershipConfig>())
        {
            var subject = graph.GetNode(membership.SubjectId);
            var group = graph.GetNode(membership.GroupId);
            if (subject is null || group is null)
            {
                continue; // защита границы: конфиг согласован RemoveNpc/RemoveObject, но не молча падаем при ручной правке
            }

            graph.AddEdge(subject, new Edge(subject, group, MemberRelationship.Instance));
        }

        foreach (var indirect in config.IndirectRelations ?? Array.Empty<IndirectRelationConfig>())
        {
            var owner = graph.GetNode(indirect.OwnerId);
            var from = graph.GetNode(indirect.FromId);
            var to = graph.GetNode(indirect.ToId);
            if (owner is null || from is null || to is null)
            {
                continue; // защита границы — см. выше
            }

            graph.AddEdge(owner, new Edge(from, to, new SocialRelation(indirect.Liking, indirect.Dominance, indirect.Familiarity, indirect.Solidarity)));
        }

        // UI-контракты §5.4: baseline знаний, зафиксированный живым Reset, перезасеивается
        // в ЛОКАЛЬНЫЙ replay-движок тем же ReceiveRumor, который использует SeedKnowledge
        // (SeedKnowledge самой сессии относится к живому Engine — здесь он неприменим).
        // Используется именно зафиксированный при Reset baseline, а не пересбор из текущего
        // пост-event Engine: позднее знание не просачивается в ранние точки графика.
        foreach (var (ownerId, item) in config.MembershipBeliefSeed ?? Array.Empty<(int OwnerId, KnowledgeItem Item)>())
        {
            engine.ReceiveRumor(ownerId, item, item.Time);
        }

        return engine;
    }

    /// <summary>
    /// Применяет шаги сценария с временем ≤ <paramref name="maxTimeInclusive"/> к движку в
    /// порядке возрастания времени с той же границей шага, что и <see cref="RunScenario"/>
    /// (ADR-015): все восприятия момента, затем все наблюдения, одно применение суммарной
    /// дельты — иначе график расходился бы с результатами прогона. Момент либо входит целиком,
    /// либо не входит вовсе: середину момента сэмплировать нельзя (§4, п. 2).
    /// </summary>
    private static void ReplayEvents(SocialDynamicsEngine engine, IReadOnlyList<EventRow> events, float maxTimeInclusive)
    {
        foreach (var moment in events.Where(e => e.Time <= maxTimeInclusive).OrderBy(e => e.Time).GroupBy(e => e.Time))
        {
            engine.BeginInteractionStep();
            // Без finally: replay-движок временный; при исключении частичное применение
            // дельт момента не нужно — движок выбрасывается.
            foreach (var row in moment.Where(r => r.Kind != StepKind.Observation))
            {
                switch (row.Kind)
                {
                    case StepKind.Event:
                        var evt = new GameEvent(
                            row.AgentId,
                            new ActionId(row.ActionId),
                            row.PatientId,
                            row.Status,
                            row.Certainty);
                        // Подэтап S2: контекстная роль агента передаётся и в replay —
                        // иначе график расходился бы с результатами прогона.
                        engine.Perceive(
                            row.PerceiverId, evt, row.Time,
                            new EventAppraisalOverride(
                                row.Deservingness, row.PresumedDesirabilityForOther, row.ActiveAgentRole));
                        break;

                    case StepKind.InformationTransfer:
                        engine.TransferInformation(row.PerceiverId, row.PatientId, row.Certainty, row.Time);
                        break;

                    case StepKind.ObjectPerception:
                        // Ветвь Attraction (этап B): та же первая фаза, что и в RunScenario, —
                        // иначе график replay расходился бы с результатами прогона.
                        engine.PerceiveObject(row.PerceiverId, row.PatientId, row.Time);
                        break;
                }
            }

            foreach (var row in moment.Where(r => r.Kind == StepKind.Observation))
            {
                engine.ObserveExpression(row.PerceiverId, row.PatientId, row.Time);
            }

            engine.EndInteractionStep();
        }
    }

    /// <summary>Идентификаторы всех зарегистрированных NPC в порядке возрастания.</summary>
    public IReadOnlyList<int> RegisteredNpcIds => Engine.RegisteredNpcIds;

    /// <summary>
    /// Текстовая сводка эмоций всех NPC и SocialRelation по прямым рёбрам между ними. Форматирование
    /// идентично прежнему BuildResultsSummary MainWindow; параметризовано списком EntityId, чтобы
    /// Session не зависел от UI-коллекций.
    /// </summary>
    public string BuildResultsSummary(IReadOnlyList<int> npcIds)
    {
        var sb = new StringBuilder();

        sb.AppendLine("Эмоции:");
        foreach (var npcId in npcIds)
        {
            var state = Engine.GetState(npcId);
            var emotions = new string[EmotionVector.Count];
            for (int i = 0; i < EmotionVector.Count; i++)
            {
                var kind = EmotionVector.AllKinds[i];
                emotions[i] = string.Format(CultureInfo.InvariantCulture, "{0}={1:F2}", kind, state.Emotions[kind]);
            }

            sb.AppendLine($"  {npcId}: {string.Join(", ", emotions)}");
        }

        sb.AppendLine();
        sb.AppendLine("Отношения (SocialRelation по прямым рёбрам между добавленными персонажами):");
        foreach (var fromId in npcIds)
        {
            foreach (var toId in npcIds)
            {
                if (fromId == toId)
                {
                    continue;
                }

                var fromNode = Graph.GetNode(fromId);
                var toNode = Graph.GetNode(toId);
                if (fromNode is null || toNode is null)
                {
                    continue;
                }

                if (Graph.GetEdge<SocialRelation>(fromNode, toNode)?.Relationship is SocialRelation relation)
                {
                    sb.AppendLine(
                        $"  {fromId}->{toId}: liking={relation.Liking:F2} dominance={relation.Dominance:F2} " +
                        $"familiarity={relation.Familiarity:F2} solidarity={relation.Solidarity:F2}");
                }
            }
        }

        return sb.ToString();
    }

    /// <summary>Сводка с нулевыми эмоциями (используется при загрузке, когда результаты ещё не прогнаны).</summary>
    public string BuildEmptyResultsSummary(IReadOnlyList<int> npcIds)
    {
        var sb = new StringBuilder();

        sb.AppendLine("Эмоции:");
        foreach (var npcId in npcIds)
        {
            var emotions = new string[EmotionVector.Count];
            for (int i = 0; i < EmotionVector.Count; i++)
            {
                var kind = EmotionVector.AllKinds[i];
                emotions[i] = string.Format(CultureInfo.InvariantCulture, "{0}=0.00", kind);
            }

            sb.AppendLine($"  {npcId}: {string.Join(", ", emotions)}");
        }

        sb.AppendLine();
        sb.AppendLine("Отношения (SocialRelation по прямым рёбрам между добавленными персонажами):");
        return sb.ToString();
    }

    /// <summary>Внутренний снимок конфигурации таблиц для отката при RunScenario(reset=true).</summary>
    private sealed record SessionConfig(
        IReadOnlyList<NpcConfig> Npcs,
        IReadOnlyList<ActionConfig> Actions,
        IReadOnlyList<AttitudeConfig> Attitudes,
        IReadOnlyList<PraiseConfig> Praises,
        IReadOnlyList<InitialRelationConfig> InitialRelations,
        IReadOnlyList<int>? Objects = null,
        IReadOnlyList<MeritConfig>? Merits = null,
        IReadOnlyList<NpcRoleConfig>? NpcRoles = null,
        IReadOnlyList<RoleExpectationConfig>? RoleExpectations = null,
        IReadOnlyList<ObjectiveMembershipConfig>? ObjectiveMemberships = null,
        IReadOnlyList<IndirectRelationConfig>? IndirectRelations = null,
        IReadOnlyList<(int OwnerId, KnowledgeItem Item)>? MembershipBeliefSeed = null)
    {
        public static SessionConfig Empty { get; } = new(
            Array.Empty<NpcConfig>(),
            Array.Empty<ActionConfig>(),
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>(),
            Array.Empty<int>(),
            Array.Empty<MeritConfig>(),
            Array.Empty<NpcRoleConfig>(),
            Array.Empty<RoleExpectationConfig>(),
            Array.Empty<ObjectiveMembershipConfig>(),
            Array.Empty<IndirectRelationConfig>(),
            Array.Empty<(int OwnerId, KnowledgeItem Item)>());
    }
}
