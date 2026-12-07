using RelationshipCore.Dynamics;
using RelationshipCore.Dynamics.Rules;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Groups;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
// Подэтап S2: статический импорт нормализации ожидаемости — свойство движка
// RoleExpectations (имя зафиксировано спецификацией) затеняет одноимённый класс-хелпер.
using static RelationshipCore.Dynamics.RoleExpectations;

namespace RelationshipCore.Simulation;

/// <summary>
/// Оркестратор (см. раздел «Архитектура объединения слоёв»): единственное место, где встречаются
/// слой графа O'Connor (DeepGraph) и слой чистой математики Ochs (Dynamics/Dynamics.Rules).
/// Хранит реестр <see cref="NpcState"/> по EntityId, обрабатывает восприятие событий и наблюдение
/// чужих эмоций, записывает результат как SocialRelation на прямом рёбре графа.
/// </summary>
public sealed class SocialDynamicsEngine
{
    private readonly Dictionary<int, NpcState> _npcs = new();
    private readonly Dictionary<int, List<KnowledgeItem>> _rumors = new();

    public SocialDynamicsEngine(DeepGraph graph, ActionDictionary actions, EmotionThresholds? thresholds = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(actions);
        Graph = graph;
        Actions = actions;
        Thresholds = thresholds ?? new EmotionThresholds();
    }

    public DeepGraph Graph { get; }

    public ActionDictionary Actions { get; }

    /// <summary>
    /// Пороги активации и насыщения эмоций (статья, III-C-3). Можно менять в процессе
    /// симуляции; новые значения применяются с следующего вызова.
    /// </summary>
    public EmotionThresholds Thresholds { get; set; }

    private IDesirabilitySource _desirabilitySource = EngineDesirabilitySource.Default;

    /// <summary>
    /// Источник оценки желательности (этап C, ADR-019): единая точка, через которую
    /// ComputeStimulus получает desirability-for-self и Fortunes-of-others. Умолчание —
    /// stateless-синглтон <see cref="EngineDesirabilitySource.Default"/>; пользовательский
    /// источник (например, BDI/GOAP-движок) подставляется сюда и переживает пересоздание
    /// движка, потому что не хранит ссылки на него. null отклоняется. Сам источник —
    /// исполняемый сервис и в снапшот не сериализуется.
    /// </summary>
    public IDesirabilitySource DesirabilitySource
    {
        get => _desirabilitySource;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _desirabilitySource = value;
        }
    }

    private int _maxRumorsPerNpc = 256;

    /// <summary>
    /// Максимальное количество слухов, которое один NPC может хранить одновременно.
    /// При превышении вытесняются самые старые по <see cref="KnowledgeItem.Time"/>.
    /// Допустимы 0 («не хранить записей» — вытеснение удаляет каждую принятую запись
    /// вместе с её ребром знания) и положительные значения; отрицательный лимит
    /// отклоняется <see cref="ArgumentOutOfRangeException"/>, ранее установленное
    /// значение при этом сохраняется (C-02).
    /// </summary>
    public int MaxRumorsPerNpc
    {
        get => _maxRumorsPerNpc;
        set
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value,
                    "Лимит слухов не может быть отрицательным; 0 означает «не хранить записи».");
            }

            _maxRumorsPerNpc = value;
        }
    }

    /// <summary>
    /// Встроенная таблица ролевых ожиданий движка (подэтап S2, ADR-021): разделяемые
    /// социальные нормы [П] — сериализуется в снапшот v14 и переживает Capture/Restore.
    /// Принадлежит ЭТОМУ движку: пересоздание движка создаёт новую таблицу, содержимое
    /// сессия пересоздаёт из конфига — ссылки на таблицу выброшенного движка не утекают.
    /// Отдельна от Ochs-таблицы <see cref="SocialRoleTable"/> (спецификация S2 §2.2).
    /// </summary>
    public RoleExpectationTable RoleExpectations { get; } = new();

    private IRoleExpectationSource? _customRoleExpectationSource;

    /// <summary>
    /// Пользовательский источник ролевых ожиданий (подэтап S2, ADR-021): например,
    /// субъективные нормы конкретных наблюдателей (per-perceiver) или BDI-модель.
    /// null (умолчание) — используется <see cref="RoleExpectations"/> ЭТОГО движка,
    /// что исключает утечку ссылки на таблицу выброшенного движка. Исполняемый сервис:
    /// в снапшот не сериализуется, пробрасывается сессией во все создаваемые движки
    /// и через опциональный параметр <see cref="Persistence.SnapshotMapper.Restore"/>.
    /// </summary>
    public IRoleExpectationSource? CustomRoleExpectationSource
    {
        get => _customRoleExpectationSource;
        set => _customRoleExpectationSource = value;
    }

    /// <summary>Фактический источник ожиданий: внешний, если задан, иначе встроенная таблица.</summary>
    private IRoleExpectationSource EffectiveRoleExpectationSource =>
        _customRoleExpectationSource ?? RoleExpectations;

    /// <summary>
    /// Все зарегистрированные NPC в порядке возрастания EntityId. Метод (не свойство), т.к.
    /// выполняет OrderBy + ToList на каждый вызов — имя сигнализирует стоимость (E4-P3).
    /// Для частого доступа по id без аллокаций используйте <see cref="RegisteredNpcIds"/> + <see cref="GetState"/>.
    /// </summary>
    public IReadOnlyList<NpcState> GetNpcsOrdered() => _npcs.Values.OrderBy(n => n.EntityId).ToList();

    /// <summary>Регистрирует NPC в реестре движка. Повторная регистрация того же EntityId возвращает уже существующее состояние (как Graph.AddNode).</summary>
    public NpcState RegisterNpc(int entityId, Personality personality = default)
    {
        // C11 аудита: служебные идентификаторы NoAgent/UnknownAgent не бывают узлами
        // графа — отклоняем на входе (симметрично SnapshotMapper.Capture).
        if (entityId is GameEvent.NoAgent or GameEvent.UnknownAgent)
        {
            throw new ArgumentOutOfRangeException(
                nameof(entityId), entityId, "Служебный идентификатор (NoAgent/UnknownAgent) не может быть EntityId NPC.");
        }

        if (_npcs.TryGetValue(entityId, out var existing))
        {
            return existing;
        }

        var state = new NpcState(entityId, personality);
        _npcs[entityId] = state;
        return state;
    }

    public NpcState GetState(int entityId) =>
        _npcs.TryGetValue(entityId, out var state)
            ? state
            : throw new InvalidOperationException($"NPC {entityId} не зарегистрирован в SocialDynamicsEngine.");

    /// <summary>Пытается получить состояние зарегистрированного NPC.</summary>
    public bool TryGetState(int entityId, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out NpcState? state)
    {
        if (_npcs.TryGetValue(entityId, out var value))
        {
            state = value;
            return true;
        }

        state = null;
        return false;
    }

    /// <summary>Идентификаторы всех зарегистрированных NPC в порядке возрастания.</summary>
    public IReadOnlyList<int> RegisteredNpcIds => _npcs.Keys.OrderBy(id => id).ToList();

    /// <summary>
    /// Продвигает время для всех зарегистрированных NPC, применяя затухание эмоций.
    /// Не воспринимает событий — только decay.
    /// </summary>
    public void AdvanceTo(float time)
    {
        foreach (var state in _npcs.Values)
        {
            DecayToTime(state, time);
        }
    }

    /// <summary>
    /// Задаёт стартовое отношение <paramref name="fromId"/> → <paramref name="toId"/>.
    /// История ребра СБРАСЫВАЕТСЯ: после вызова она содержит ровно одну запись — переданное
    /// значение. Это и означает «начальное»: нулевая позиция истории обязана соответствовать
    /// тому, из чего выросло всё остальное. Изменение начального отношения после прогона делает
    /// результаты прогона недействительными — это ответственность вызывающей стороны.
    /// Дальнейшее изменение этого ребра идёт через динамику эмоций.
    /// </summary>
    public void SetInitialRelation(int fromId, int toId, SocialRelation relation)
    {
        ArgumentNullException.ThrowIfNull(relation);
        var from = Graph.GetNode(fromId) ?? CreateAndRegisterNode(fromId);
        var to = Graph.GetNode(toId) ?? CreateAndRegisterNode(toId);

        // Сброс истории: удаляем существующее ребро SocialRelation и создаём новое с одной
        // записью. Удаление строго типизированное — параллельные Relationship других типов
        // на этой паре (слой O'Connor, WideEdge) не затрагиваются.
        Graph.RemoveEdge(from, from, to, typeof(SocialRelation));
        WriteRelation(from, to, relation);
    }

    /// <summary>
    /// Начальное значение отношения <paramref name="fromId"/> → <paramref name="toId"/>,
    /// либо null, если ребра нет. Начальное значение неизменно и не зависит от переполнения
    /// окна истории: читается из <see cref="HistoryEdge.InitialRelationship"/>, а не из
    /// History[0] (после вытеснения History[0] — лишь самая старая из ОСТАВШИХСЯ записей).
    /// Для ребра без истории возвращает текущее значение — оно же и единственное.
    /// </summary>
    public SocialRelation? GetInitialRelation(int fromId, int toId)
    {
        var edge = FindSocialRelationEdge(fromId, toId);
        if (edge is null)
        {
            return null;
        }

        return edge is HistoryEdge historyEdge
            ? historyEdge.InitialRelationship as SocialRelation
            : edge.Relationship as SocialRelation;
    }

    /// <summary>Текущее (последнее) значение отношения <paramref name="fromId"/> → <paramref name="toId"/>, либо null, если ребра нет.</summary>
    public SocialRelation? GetCurrentRelation(int fromId, int toId)
        => FindSocialRelationEdge(fromId, toId)?.Relationship as SocialRelation;

    /// <summary>
    /// Удаляет прямое ребро SocialRelation <paramref name="fromId"/> → <paramref name="toId"/>
    /// вместе с его историей. Возвращает false, если ребра не было. Параллельные Relationship
    /// других типов на этой паре не затрагиваются.
    /// </summary>
    public bool RemoveRelation(int fromId, int toId)
    {
        var from = Graph.GetNode(fromId);
        var to = Graph.GetNode(toId);
        if (from is null || to is null)
        {
            return false;
        }

        return Graph.RemoveEdge(from, from, to, typeof(SocialRelation));
    }

    /// <summary>
    /// Прямое ребро SocialRelation from → to, либо null, если узлов или ребра нет.
    /// Отсутствие ребра — отдельное состояние («не знакомы»), а не нейтральное ребро (ADR-011).
    /// </summary>
    private IEdge? FindSocialRelationEdge(int fromId, int toId)
    {
        var from = Graph.GetNode(fromId);
        var to = Graph.GetNode(toId);
        if (from is null || to is null)
        {
            return null;
        }

        return Graph.GetEdge<SocialRelation>(from, to);
    }

    /// <summary>
    /// Передача информации от <paramref name="speakerId"/> к <paramref name="listenerId"/>
    /// (статья, III-D-4): повышает familiarity в отношении listener → speaker пропорционально
    /// конфиденциальности сказанного. Слушатель воспринимает доверие говорящего, поэтому
    /// familiarity растёт направлением к источнику информации. confidentiality ∈ [0,1].
    /// </summary>
    public void TransferInformation(int speakerId, int listenerId, float confidentiality, float time)
    {
        if (!_npcs.ContainsKey(speakerId))
        {
            throw new InvalidOperationException($"NPC {speakerId} не зарегистрирован в SocialDynamicsEngine.");
        }

        if (!_npcs.ContainsKey(listenerId))
        {
            throw new InvalidOperationException($"NPC {listenerId} не зарегистрирован в SocialDynamicsEngine.");
        }

        DecayToTime(GetState(speakerId), time);
        DecayToTime(GetState(listenerId), time);

        var from = Graph.GetNode(listenerId) ?? CreateAndRegisterNode(listenerId);
        var to = Graph.GetNode(speakerId) ?? CreateAndRegisterNode(speakerId);

        var current = Graph.GetEdge<SocialRelation>(from, to)?.Relationship as SocialRelation ?? SocialRelation.Neutral;
        var updated = SocialRelationRules.FamiliarityFromInformationTransfer(current, confidentiality);
        WriteDerivedRelation(from, to, updated);
    }

    private const float MaxDisclosureLikingCoefficient = 0.3f;
    private const float MaxDisclosureFamiliarityCoefficient = 0.5f;
    private const float MaxDisclosureBaseline = 0.2f;

    /// <summary>
    /// Максимальная конфиденциальность информации, которую speaker готов сообщить listener
    /// (статья, III-D-4: «one confides more in another when the former likes the latter»).
    /// Зависит от liking и familiarity отношения speaker → listener; конкретные веса — расширение модели.
    /// </summary>
    public float MaxDisclosureLevel(int speakerId, int listenerId)
    {
        if (!_npcs.ContainsKey(speakerId))
        {
            throw new InvalidOperationException($"NPC {speakerId} не зарегистрирован в SocialDynamicsEngine.");
        }

        if (!_npcs.ContainsKey(listenerId))
        {
            throw new InvalidOperationException($"NPC {listenerId} не зарегистрирован в SocialDynamicsEngine.");
        }

        var relation = GetRelation(speakerId, listenerId);
        return Math.Clamp(
            MaxDisclosureLikingCoefficient * (relation.Liking + 1f)
            + MaxDisclosureFamiliarityCoefficient * relation.Familiarity
            + MaxDisclosureBaseline,
            0f,
            1f);
    }

    private SocialRelation GetRelation(int fromId, int toId)
    {
        var from = Graph.GetNode(fromId);
        var to = Graph.GetNode(toId);
        if (from is null || to is null)
        {
            return SocialRelation.Neutral;
        }

        return Graph.GetEdge<SocialRelation>(from, to)?.Relationship as SocialRelation ?? SocialRelation.Neutral;
    }

    /// <summary>
    /// Возвращает узел по EntityId, создавая и регистрируя его в графе при отсутствии. Единая
    /// точка политики неявной регистрации узла (E4-K6) — раньше тот же паттерн
    /// «GetNode ?? new Node + AddNode» дублировался в SetInitialRelation/TransferInformation,
    /// а UpdateRelation вместо этого тихо возвращал false.
    /// </summary>
    private INode CreateAndRegisterNode(int entityId)
    {
        var node = new Node(entityId);
        Graph.AddNode(node);
        return node;
    }

    /// <summary>
    /// Эмоции, видимые наблюдателю (выше порога активации), с ленивым затуханием
    /// к моменту <paramref name="time"/>.
    /// </summary>
    public EmotionVector VisibleEmotions(int entityId, float time)
    {
        var state = GetState(entityId);
        DecayToTime(state, time);
        return state.Emotions.Gate(Thresholds.Activation);
    }

    /// <summary>
    /// Подавлено ли рациональное решение: какая-либо эмоция выше порога насыщения
    /// (статья, III-C-3). Задел (ADR-010, ред. 2026-09-30): вызовов вне тестов нет, движка
    /// поведения, которому насыщение что-то подавляет, пока нет; цена noisy-OR «составные
    /// чаще доходят до насыщения» материализуется только с появлением поведенческого слоя.
    /// </summary>
    public bool IsOverwhelmed(int entityId, float time)
    {
        var state = GetState(entityId);
        DecayToTime(state, time);
        for (int i = 0; i < EmotionVector.Count; i++)
        {
            if (state.Emotions[(EmotionKind)i] >= Thresholds.Saturation)
            {
                return true;
            }
        }

        return false;
    }

    public bool RemoveNpc(int entityId)
    {
        if (!_npcs.ContainsKey(entityId))
        {
            return false;
        }

        _npcs.Remove(entityId);
        _rumors.Remove(entityId);

        RemoveEntityReferences(entityId);
        return true;
    }

    /// <summary>
    /// Удаляет не-NPC узел (объект этапа B: предмет, локация) из графа с каскадом знаний —
    /// по образцу <see cref="RemoveNpc"/>: у ОСТАЛЬНЫХ владельцев удаляются записи хранилища
    /// слухов и рёбра, где <paramref name="entityId"/> участвует как FromId/ToId, затем узел
    /// покидает граф. Возвращает false, если узла нет. Для зарегистрированного NPC бросает
    /// <see cref="InvalidOperationException"/> — у NPC есть состояние модели, и удалять его
    /// обязан <see cref="RemoveNpc"/>.
    /// </summary>
    public bool RemoveObject(int entityId)
    {
        if (_npcs.ContainsKey(entityId))
        {
            throw new InvalidOperationException(
                $"Сущность {entityId} зарегистрирована как NPC — используйте RemoveNpc.");
        }

        if (Graph.GetNode(entityId) is null)
        {
            return false;
        }

        RemoveEntityReferences(entityId);
        return true;
    }

    /// <summary>
    /// Каскад удаления сущности из графа — общий хвост <see cref="RemoveNpc"/> и
    /// <see cref="RemoveObject"/>: записи хранилища слухов у остальных владельцев, где
    /// сущность участвует как FromId/ToId (для ActionKnowledge это согласовано с фактом:
    /// конструктор KnowledgeItem гарантирует AgentId == FromId и PatientId == ToId), рёбра
    /// других узлов, ссылающиеся на сущность, и сам узел.
    /// </summary>
    private void RemoveEntityReferences(int entityId)
    {
        // Каскад знаний об удалённом (§11 TASK_implementation_state_integrity_rev1.md):
        // без этого чужие знания о несуществующей сущности переживали удаление
        // и оставались доступны для ретрансляции.
        foreach (var ownerId in _rumors.Keys.ToList())
        {
            var list = _rumors[ownerId];
            list.RemoveAll(r => r.FromId == entityId || r.ToId == entityId);
            if (list.Count == 0)
            {
                _rumors.Remove(ownerId);
            }
        }

        // C6 аудита: зомби-оценки и причины у оставшихся NPC — иначе удалённые attitude
        // продолжали работать в расчёте и воскресали после save/load. Этап C: сюда же —
        // фоновая заслуженность (Merits), из которой выводится Deservingness.
        foreach (var state in _npcs.Values)
        {
            state.Appraisal.RemoveAttitude(entityId);
            state.Appraisal.RemoveMerit(entityId);
            for (int i = 0; i < state.EmotionCauses.Length; i++)
            {
                if (state.EmotionCauses[i] == entityId)
                {
                    state.EmotionCauses[i] = null;
                }
            }
        }

        var removed = Graph.GetNode(entityId);
        if (removed is not null)
        {
            // Удаляем рёбра других узлов, которые ссылаются на удаляемую сущность.
            foreach (var owner in Graph.Nodes.ToList())
            {
                if (owner.EntityId == entityId)
                {
                    continue;
                }

                var edgesToRemove = Graph.GetEdges(owner)
                    .Where(e => e.From.EntityId == entityId || e.To.EntityId == entityId)
                    .ToList();

                foreach (var edge in edgesToRemove)
                {
                    Graph.RemoveEdge(owner, edge);
                }
            }

            Graph.RemoveNode(removed);
        }
    }

    /// <summary>
    /// Воспринимает событие от имени <paramref name="perceiverId"/> с единой валидацией.
    /// Возвращает <c>false</c> и сообщение об ошибке, если воспринимающий или обязательные
    /// участники события отсутствуют в модели.
    /// </summary>
    public bool TryPerceive(int perceiverId, GameEvent evt, float time, out string error) =>
        TryPerceive(perceiverId, evt, time, EventAppraisalOverride.None, out error);

    /// <summary>
    /// Тот же <see cref="TryPerceive(int, GameEvent, float, out string)"/> с контекстными
    /// переопределениями оценки события (этап C). Валидация не зависит от переопределений.
    /// </summary>
    public bool TryPerceive(int perceiverId, GameEvent evt, float time, EventAppraisalOverride appraisalOverride, out string error)
    {
        if (!_npcs.TryGetValue(perceiverId, out _))
        {
            error = $"NPC {perceiverId} не зарегистрирован в SocialDynamicsEngine.";
            return false;
        }

        if (Graph.GetNode(evt.PatientId) is null)
        {
            error = $"Узел пациента {evt.PatientId} отсутствует в графе.";
            return false;
        }

        if (evt.HasIdentifiedAgent && Graph.GetNode(evt.AgentId) is null)
        {
            error = $"Узел агента {evt.AgentId} отсутствует в графе.";
            return false;
        }

        Perceive(perceiverId, evt, time, appraisalOverride);
        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Принимает слух от имени узла <paramref name="learnerId"/>, используя правило
    /// доверия к источнику (§4.4.2, §6.2.1 дисс. О'Коннора). Вес присланного знания =
    /// сила знания × доверие к источнику × уверенность в слухе. Если знание принято,
    /// оно заменяет ранее принятый слух с тем же ключом знания (<see cref="KnowledgeItem.GetKey"/>):
    /// для SocialRelation — та же пара и тип, для ActionKnowledge — ещё и тот же факт
    /// (агент, действие, пациент). Слух с certainty ≤ 0 не принимается: он не несёт знания
    /// (вес обнуляется), а для слухов о совершённых действиях Occurred-событие с нулевой
    /// уверенностью запрещено конструктором <see cref="GameEvent"/> — явная защита вместо
    /// падения в ToEvent.
    /// </summary>
    public bool ReceiveRumor(int learnerId, KnowledgeItem item, float time, RumorParameters? parameters = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Certainty <= 0f)
        {
            return false;
        }

        var learner = Graph.GetNode(learnerId)
            ?? throw new InvalidOperationException($"Узел {learnerId} отсутствует в графе.");

        var p = parameters ?? new RumorParameters();
        float? existingStrength = ComputeExistingRumorStrength(learnerId, item, p.TrustFloor);
        bool accepted = ConnectionLearning.LearnWithTrust(
            Graph, learner, item,
            RelationshipWeights.Default,
            RelationshipWeights.Trust,
            p,
            existingStrength);

        if (accepted)
        {
            if (!_rumors.TryGetValue(learnerId, out var list))
            {
                list = new List<KnowledgeItem>();
                _rumors[learnerId] = list;
            }

            int existingIndex = list.FindIndex(r => r.GetKey() == item.GetKey());
            if (existingIndex >= 0)
            {
                list[existingIndex] = item;
            }
            else
            {
                list.Add(item);
            }

            EvictOldestRumorsIfNeeded(learnerId, list);
        }

        return accepted;
    }

    /// <summary>
    /// Вытесняет самые старые по времени записи сверх лимита <see cref="MaxRumorsPerNpc"/>.
    /// Вытеснение согласовано с графом (§6, п. 8): ребро вытесненного знания удаляется
    /// у владельца вместе с записью, иначе граф показывал бы знание, которого в хранилище
    /// уже нет (и наоборот при повторном принятии).
    /// </summary>
    private void EvictOldestRumorsIfNeeded(int ownerId, List<KnowledgeItem> list)
    {
        if (list.Count <= MaxRumorsPerNpc)
        {
            return;
        }

        int removeCount = list.Count - MaxRumorsPerNpc;
        foreach (var old in list.OrderBy(r => r.Time).Take(removeCount).ToList())
        {
            list.Remove(old);
            RemoveKnowledgeEdge(ownerId, old);
        }
    }

    /// <summary>Удаляет у владельца ребро, несущее то же знание, что запись (по ключу знания).</summary>
    private void RemoveKnowledgeEdge(int ownerId, KnowledgeItem item)
    {
        var owner = Graph.GetNode(ownerId);
        var from = Graph.GetNode(item.FromId);
        var to = Graph.GetNode(item.ToId);
        if (owner is null || from is null || to is null)
        {
            return;
        }

        var edge = Graph.GetNodeEdge(owner, from, to, item.Relationship);
        if (edge is not null)
        {
            Graph.RemoveEdge(owner, edge);
        }
    }

    /// <summary>
    /// Сила ранее принятого слуха с тем же ключом знания (weight × trust × certainty),
    /// или <c>null</c>, если записи нет — «нет знания» разведено с «знанием силой X»
    /// явным типом вместо магического -1 (R4-C5).
    /// </summary>
    private float? ComputeExistingRumorStrength(int learnerId, KnowledgeItem item, float trustFloor)
    {
        if (!_rumors.TryGetValue(learnerId, out var list))
        {
            return null;
        }

        var prev = list.FirstOrDefault(r => r.GetKey() == item.GetKey());
        if (prev is null)
        {
            return null;
        }

        // Доверие к самому себе как к источнику — 1.0: знание из первых рук
        // (очевидец или ручная закладка, sourceId == владельцу записи) не должно
        // деградировать от чужого пересказа с меньшей уверенностью (R6-A1).
        float prevTrust = prev.SourceId == learnerId ? 1f : ComputeTrust(learnerId, prev.SourceId, trustFloor);
        return RelationshipWeights.Default(prev.Relationship) * prevTrust * prev.Certainty;
    }

    private float ComputeTrust(int learnerId, int sourceId, float trustFloor)
    {
        var learner = Graph.GetNode(learnerId);
        var source = Graph.GetNode(sourceId);
        if (learner is null || source is null)
        {
            return trustFloor;
        }

        return ConnectionLearning.ComputeTrust(
            Graph, learner, source, RelationshipWeights.Trust, trustFloor);
    }

    /// <summary>Список слухов, которые узел <paramref name="entityId"/> принял и может пересказать.</summary>
    public IReadOnlyList<KnowledgeItem> RumorsOf(int entityId) =>
        _rumors.TryGetValue(entityId, out var list)
            ? list
            : Array.Empty<KnowledgeItem>();

    /// <summary>
    /// Субъективное знание о членстве (подэтап S1, ADR-020): фиксирует у
    /// <paramref name="knowerId"/> убеждение <see cref="MembershipBelief"/>(isMember) о
    /// членстве <paramref name="subjectId"/> в группе <paramref name="groupId"/>.
    /// Первичное знание (<paramref name="sourceId"/> == <paramref name="knowerId"/>) —
    /// знакомые сослуживцы, проверка документов на КПП: минует конкуренцию доверия
    /// <see cref="ConnectionLearning.LearnWithTrust"/> и фиксируется безусловно через
    /// <see cref="CommitKnowledge"/>, заменяя тот же ключ (subject, group) даже при равной
    /// или меньшей certainty (по образцу RecordFirsthandKnowledge). Внешнее сообщение
    /// (<paramref name="sourceId"/> ≠ knower) идёт обычным правилом доверия
    /// <see cref="ReceiveRumor"/>: равное по силе опровержение отклоняется, строго
    /// бо́льшее — принимается. Certainty влияет на принятие/замену/ретрансляцию, но НЕ
    /// масштабирует активацию когнитивной единицы (она бинарна, сила — через Solidarity).
    /// Валидация идентификаторов симметрична ReceiveRumor; certainty ≤ 0 → false;
    /// конечная certainty &gt; 1 клампится в 1.
    /// </summary>
    public bool KnowMembership(
        int knowerId, int subjectId, int groupId,
        bool isMember, float certainty, int sourceId, float time,
        RumorParameters? parameters = null)
    {
        foreach (int id in new[] { knowerId, subjectId, groupId, sourceId })
        {
            if (id is GameEvent.NoAgent or GameEvent.UnknownAgent)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(knowerId), id, "Служебный идентификатор (NoAgent/UnknownAgent) не может быть участником знания о членстве.");
            }
        }

        foreach ((int id, string role) in new[]
            { (knowerId, "знающий"), (subjectId, "субъект"), (groupId, "группа"), (sourceId, "источник") })
        {
            if (Graph.GetNode(id) is null)
            {
                throw new InvalidOperationException($"Узел {role} {id} отсутствует в графе.");
            }
        }

        if (!float.IsFinite(certainty))
        {
            throw new ArgumentOutOfRangeException(nameof(certainty), certainty, "Уверенность должна быть конечным числом.");
        }

        if (!float.IsFinite(time))
        {
            throw new ArgumentOutOfRangeException(nameof(time), time, "Время должно быть конечным числом.");
        }

        if (certainty <= 0f)
        {
            return false;
        }

        var item = new KnowledgeItem(
            subjectId, groupId, new MembershipBelief(isMember), MathF.Min(certainty, 1f), sourceId, time);

        if (sourceId == knowerId)
        {
            // Первичное знание: без правила доверия, безусловно, с заменой того же ключа
            // даже при равной/меньшей certainty (спецификация S1 §4.2.1).
            CommitKnowledge(knowerId, item);
            return true;
        }

        // Внешнее сообщение: обычная конкуренция доверия; приятии фиксация идёт тем же
        // путём «ребро → запись → вытеснение» внутри ReceiveRumor (LearnWithTrust добавляет
        // ребро, запись и eviction — семантика CommitKnowledge, без дублирования кода).
        return ReceiveRumor(knowerId, item, time, parameters);
    }

    /// <summary>
    /// Общая внутренняя точка фиксации принятого знания (подэтап S1, ADR-020, спецификация
    /// §4.2.2) — строгий порядок операций: (1) ребро в <see cref="DeepGraph"/>, (2) запись в
    /// хранилище слухов по ключу <see cref="KnowledgeItem.GetKey"/>, (3) вытеснение
    /// <see cref="EvictOldestRumorsIfNeeded"/>. Порядок гарантирует, что при
    /// MaxRumorsPerNpc == 0 или переполнении вытесняемое ребро удаляется синхронно с записью
    /// и не остаётся «висящим» в графе.
    /// </summary>
    private void CommitKnowledge(int ownerId, KnowledgeItem item)
    {
        var owner = Graph.GetNode(ownerId)
            ?? throw new InvalidOperationException($"Узел {ownerId} отсутствует в графе.");
        var from = Graph.GetNode(item.FromId)
            ?? throw new InvalidOperationException($"Узел {item.FromId} отсутствует в графе.");
        var to = Graph.GetNode(item.ToId)
            ?? throw new InvalidOperationException($"Узел {item.ToId} отсутствует в графе.");

        // 1. Ребро (upsert по ключу слота — SameRelationshipSlot).
        Graph.AddEdge(owner, new Edge(from, to, item.Relationship));

        // 2. Запись хранилища (замена того же ключа, а не дубль).
        if (!_rumors.TryGetValue(ownerId, out var list))
        {
            list = new List<KnowledgeItem>();
            _rumors[ownerId] = list;
        }

        int existingIndex = list.FindIndex(r => r.GetKey() == item.GetKey());
        if (existingIndex >= 0)
        {
            list[existingIndex] = item;
        }
        else
        {
            list.Add(item);
        }

        // 3. Вытеснение — синхронно с ребром (см. EvictOldestRumorsIfNeeded).
        EvictOldestRumorsIfNeeded(ownerId, list);
    }

    /// <summary>
    /// Все принятые слухи по узлам-хранителям — копия для сериализации снапшота. Метод (не свойство),
    /// т.к. выполняет ToDictionary на каждый вызов — имя сигнализирует стоимость (E4-P3).
    /// </summary>
    internal IReadOnlyDictionary<int, IReadOnlyList<KnowledgeItem>> GetAllRumors() =>
        _rumors.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<KnowledgeItem>)kv.Value);

    /// <summary>
    /// Передаёт слух от <paramref name="tellerId"/> к <paramref name="listenerId"/>.
    /// Certainty деградирует ровно один раз за хоп (здесь, не в <see cref="ReceiveRumor"/>).
    /// Передаётся ХРАНИМОЕ знание: факт ищется в хранилище источника по полному ключу знания
    /// (<see cref="KnowledgeItem.GetKey"/>), и в передачу уходит найденная запись — присланные
    /// извне Relationship, Certainty, SourceId и Time не используются. Если источник не владеет
    /// точно таким фактом (например, действие подменено при той же паре и типе), передача
    /// отклоняется — подмена содержимого невозможна (§6 TASK_implementation_state_integrity_rev1.md).
    /// </summary>
    public bool RelayRumor(int tellerId, int listenerId, KnowledgeItem item, float time, RumorParameters? parameters = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!TryGetStoredKnowledge(tellerId, item, out var stored))
        {
            return false;
        }

        var p = parameters ?? new RumorParameters();
        var relayed = stored.ForRelay(tellerId, p.HopDecay, time);
        return ReceiveRumor(listenerId, relayed, time, p);
    }

    /// <summary>
    /// Передаёт слух от <paramref name="tellerId"/> к <paramref name="listenerId"/>,
    /// доставая актуальное знание из хранилища teller по паре, типу отношения и — для
    /// знаний о действиях — идентификатору действия <paramref name="actionId"/>.
    /// Это предпочтительная перегрузка для UI, так как гарантирует, что передаётся именно
    /// то знание, которое teller хранит, а не произвольный <see cref="KnowledgeItem"/>.
    /// Если по (fromId, toId, relationshipType) у teller несколько записей (разные действия
    /// одной пары) и <paramref name="actionId"/> не задан, передача отклоняется как
    /// неоднозначная — молчаливого выбора «первого подходящего» нет (§6, п. 5).
    /// </summary>
    public bool RelayRumor(
        int tellerId,
        int listenerId,
        int fromId,
        int toId,
        Type relationshipType,
        float time,
        RumorParameters? parameters = null,
        int? actionId = null)
    {
        ArgumentNullException.ThrowIfNull(relationshipType);
        var candidates = RumorsOf(tellerId)
            .Where(r =>
                r.FromId == fromId &&
                r.ToId == toId &&
                r.Relationship.GetType() == relationshipType &&
                (actionId is null || r.Relationship is ActionKnowledge action && action.ActionValue == actionId.Value))
            .ToList();
        if (candidates.Count != 1)
        {
            return false; // нет такого знания либо выбор неоднозначен
        }

        return RelayRumor(tellerId, listenerId, candidates[0], time, parameters);
    }

    /// <summary>
    /// Ищет в хранилище <paramref name="tellerId"/> запись с тем же ключом знания, что у
    /// <paramref name="item"/> (для ActionKnowledge — включая факт действия: агент, действие,
    /// пациент). Найденная запись — единственное, что может быть передано дальше.
    /// </summary>
    private bool TryGetStoredKnowledge(int tellerId, KnowledgeItem item, out KnowledgeItem stored)
    {
        var key = item.GetKey();
        var found = RumorsOf(tellerId).FirstOrDefault(r => r.GetKey() == key);
        stored = found!;
        return found is not null;
    }

    /// <summary>
    /// Передаёт слух от <paramref name="tellerId"/> к <paramref name="listenerId"/> и,
    /// если слух принят, воспринимает его как событие модели Ochs. Certainty деградирует
    /// ровно один раз за хоп внутри этого метода. Передаётся хранимое знание источника,
    /// найденное по полному ключу (<see cref="KnowledgeItem.GetKey"/>): присланный извне
    /// <paramref name="item"/> служит только адресом факта, его Relationship/Certainty/
    /// SourceId/Time в передачу не попадают (защита от подмены, §6, п. 6).
    /// </summary>
    public bool RelayAndPerceive(
        int tellerId,
        int listenerId,
        KnowledgeItem item,
        float time,
        out bool accepted,
        RumorParameters? parameters = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        var p = parameters ?? new RumorParameters();
        if (!TryGetStoredKnowledge(tellerId, item, out var stored))
        {
            accepted = false;
            return false;
        }

        var relayed = stored.ForRelay(tellerId, p.HopDecay, time);
        accepted = PerceiveRumor(listenerId, relayed, time, p);
        return true;
    }

    /// <summary>
    /// Восприятие слуха как события модели Ochs: сначала принятие по доверию
    /// (<see cref="ReceiveRumor"/>), затем — если знание принято и отношение умеет
    /// отдавать связанное действие (<see cref="IActionCarrying"/>) — эмоциональная
    /// реакция через обычный <see cref="Perceive"/> с событием Occurred и уверенностью
    /// item.Certainty (R4-C4). Слухи с certainty ≤ 0 отвергаются ещё в
    /// <see cref="ReceiveRumor"/>, поэтому сюда нулевая уверенность не доходит.
    /// Возвращает <c>true</c>, если слух был принят (независимо от того, породил ли он эмоции).
    /// </summary>
    public bool PerceiveRumor(int perceiverId, KnowledgeItem item, float time, RumorParameters? parameters = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        bool accepted = ReceiveRumor(perceiverId, item, time, parameters);
        if (!accepted)
        {
            return false;
        }

        if (item.Relationship is IActionCarrying carrier)
        {
            var evt = carrier.ToEvent(item.Certainty);
            if (evt.HasValue)
            {
                // recordKnowledge: false — слух о действии не должен порождать вторую запись
                // и тем более поднимать уверенность до 1.0: она уже установлена в ReceiveRumor
                // (с деградацией за хоп), и «переживание» слуха не делает слушателя очевидцем.
                // Override — None: чужие субъективные переопределения не переносятся через
                // ActionKnowledge (этап C) — слух масштабируется на Certainty ровно один раз
                // и использует Merit слушателя, а не рассказчика.
                PerceiveCore(perceiverId, evt.Value, time, EventAppraisalOverride.None, recordKnowledge: false);
            }
        }

        return true;
    }

    /// <summary>
    /// Восприятие события perceiverId (раздел IV статьи Ochs): стимул (источник желательности,
    /// этап C) → модуляция личностью → слияние с затухшими старыми эмоциями
    /// (e(t)=max(триггер, затухшее)) → обновление отношения perceiver к причине эмоции
    /// собственной эмоцией (рис. 4-6, FromOwnEmotion). Причина (causeId) — буквально
    /// evt.AgentId, никогда не пациент. Если perceiver сам — причина (perceiver == agent,
    /// самопричинённая эмоция), социальный эффект отбрасывается целиком: рёбер «к себе»
    /// не существует, и никакого fallback на пациента или другого участника события нет —
    /// раньше именно этот fallback давал «обвинение жертвы» (перceiver, причинивший вред
    /// пациенту, из-за своего distress понижал liking к пациенту). Эмоция при этом всё равно
    /// остаётся в EmotionVector perceiver — отбрасывается только её вклад в социальное
    /// отношение.
    /// При опознанном агенте дополнительно записывает знание очевидца о действии
    /// (уверенность 1.0, источник — сам воспринимающий) — см. RecordFirsthandKnowledge (R6-A1).
    /// </summary>
    public void Perceive(int perceiverId, GameEvent evt, float time)
        => Perceive(perceiverId, evt, time, EventAppraisalOverride.None, out _);

    /// <summary>
    /// Тот же <see cref="Perceive(int, GameEvent, float)"/> с перехватом потенциала
    /// (ADR-013, «Последствия»): <paramref name="potential"/> получает негейтованный вектор
    /// события (после модуляции личностью и AddCompounds, до гейта возникновения) без
    /// повторного вычисления. Нужен этапу D (память ожиданий: правило Relief требует
    /// FEAR-POTENTIAL &gt; 0 в прошлом, а не переживавшегося страха) и диагностике шага.
    /// </summary>
    public void Perceive(int perceiverId, GameEvent evt, float time, out EmotionVector potential)
        => Perceive(perceiverId, evt, time, EventAppraisalOverride.None, out potential);

    /// <summary>
    /// Восприятие события с контекстными переопределениями оценки (этап C, ADR-019):
    /// <paramref name="appraisalOverride"/> задаёт заслуженность исхода и/или предполагаемую
    /// желательность события для пациента; <see cref="EventAppraisalOverride.None"/> — фоновый
    /// расчёт (Merit, effect действия). Переопределения действуют только в активном случае
    /// Fortunes-of-others (Occurred + пациент — другой NPC): для self, объектов и
    /// Prospective/Disconfirmed они игнорируются.
    /// </summary>
    public void Perceive(int perceiverId, GameEvent evt, float time, EventAppraisalOverride appraisalOverride)
        => Perceive(perceiverId, evt, time, appraisalOverride, out _);

    /// <summary>
    /// Тот же <see cref="Perceive(int, GameEvent, float, EventAppraisalOverride)"/> с перехватом
    /// потенциала (по образцу перегрузки без override).
    /// </summary>
    public void Perceive(int perceiverId, GameEvent evt, float time, EventAppraisalOverride appraisalOverride, out EmotionVector potential)
        => potential = PerceiveCore(perceiverId, evt, time, appraisalOverride, recordKnowledge: true).Potential;

    /// <summary>
    /// Диагностическая перегрузка (подэтап S2, ADR-021): возвращает вместе с потенциалом
    /// трассировку ролевой модуляции атрибуции — выбранную роль, её происхождение
    /// (Explicit/A2), нормализованное e, базальную p = |praise| и применённый p_mod.
    /// Трассировка формируется за тот же единственный проход вычисления события
    /// (инвариант спецификации S2 §3.3): источник ожиданий не вызывается повторно,
    /// A2 не выполняется второй раз, p_mod не пересчитывается. Прежние перегрузки
    /// сохраняют сигнатуры и отбрасывают trace. Value-тип — без аллокаций в куче.
    /// </summary>
    public void Perceive(
        int perceiverId,
        GameEvent evt,
        float time,
        EventAppraisalOverride appraisalOverride,
        out EmotionVector potential,
        out RoleModulationTrace roleTrace)
    {
        var result = PerceiveCore(perceiverId, evt, time, appraisalOverride, recordKnowledge: true);
        potential = result.Potential;
        roleTrace = result.RoleTrace;
    }

    /// <summary>Результат <see cref="PerceiveCore"/>: потенциал события + трассировка ролевой модуляции S2.</summary>
    private readonly struct PerceiveResult
    {
        public PerceiveResult(EmotionVector potential, RoleModulationTrace roleTrace)
        {
            Potential = potential;
            RoleTrace = roleTrace;
        }

        public EmotionVector Potential { get; }
        public RoleModulationTrace RoleTrace { get; }
    }

    private PerceiveResult PerceiveCore(int perceiverId, GameEvent evt, float time, EventAppraisalOverride appraisalOverride, bool recordKnowledge)
    {
        var perceiver = GetState(perceiverId);
        DecayToTime(perceiver, time);

        // Подэтап S2 (ADR-020/021): выбор эффективного ожидания роли агента выполняется
        // ДО построения контекста — движок знает реестр NPC и роли агента, источник
        // ожиданий вызывается ровно за один проход (спецификация S2 §2.3: допускается
        // вычисление до активной ветви атрибуции — при evt.AgentId != NoAgent).
        // Явная ActiveAgentRole оценивается только она (Origin = Explicit) — работает
        // при UnknownAgent и ошибочной атрибуции; иначе A2 по всем ролям опознанного
        // зарегистрированного агента (включая agent == perceiver). NoAgent атрибуции
        // не имеет — выбор пропускается целиком.
        string? selectedRole = null;
        var roleOrigin = RoleExpectationOrigin.None;
        float roleExpectedness = 0f;
        if (evt.AgentId != GameEvent.NoAgent)
        {
            var expectationSource = EffectiveRoleExpectationSource;
            if (appraisalOverride.ActiveAgentRole is not null)
            {
                roleExpectedness = NormalizeExpectedness(
                    expectationSource.GetExpectedness(perceiverId, appraisalOverride.ActiveAgentRole, evt.Action));
                selectedRole = appraisalOverride.ActiveAgentRole;
                roleOrigin = RoleExpectationOrigin.Explicit;
            }
            else if (evt.HasIdentifiedAgent &&
                     _npcs.TryGetValue(evt.AgentId, out var agentState) &&
                     agentState.RoleCount > 0)
            {
                SelectRoleByExpectation(
                    perceiverId, agentState, evt.Action, expectationSource,
                    out selectedRole, out roleExpectedness);
                if (selectedRole is not null)
                {
                    roleOrigin = RoleExpectationOrigin.A2;
                }
            }
        }

        // Единая оценка желательности через источник (этап C): фактический тип пациента —
        // из реестра движка, а не из предположения вызывающего. Подэтап S1 (ADR-020):
        // движок подключает адаптеры живых зависимостей — источник косвенных убеждений
        // (ветвь Fortunes о третьих лицах) и предвычисленную силу когнитивной единицы
        // «формальное Я» для Pride/SelfReproach; stateless-синглон движка не захватывает.
        // Подэтап S2: roleExpectedness — предвычисленное выше ожидание выбранной роли.
        var attitudeSource = new EngineAttitudeSource(this, perceiverId, perceiver.Appraisal);
        bool patientIsNpc = _npcs.ContainsKey(evt.PatientId);
        float cognitiveUnitStrength = ComputeCognitiveUnitStrengthIfActive(perceiver, evt);
        var context = new DesirabilityContext(
            evt, perceiverId, patientIsNpc, Actions, attitudeSource, perceiver.Appraisal, appraisalOverride,
            new EngineIndirectBeliefSource(this), cognitiveUnitStrength, roleExpectedness);
        var stimulusResult = EmotionRules.ComputeStimulusDetailed(in context, DesirabilitySource);
        var stimulus = stimulusResult.Stimulus;
        var triggered = PersonalityRules.Modulate(perceiver.Personality, stimulus);
        triggered = EmotionRules.AddCompounds(triggered);

        // Гейт возникновения (ADR-013): в ветку переживания (Merge → состояние) попадают только
        // компоненты, чей потенциал СТРОГО превышает порог активации. Гейт применяется только к
        // вектору события: затухшие ниже порога остатки накопленного состояния остаются в нём
        // (ADR-013, п. 5 — порог гейтит возникновение, а не существование).
        var experienced = EmotionRules.GateActivation(triggered, Thresholds, perceiver.Personality);

        // ADR-016: покомпонентная причина фиксируется по правилу «значение события перебило
        // затухший остаток». Остаток снимаем до слияния: EmotionVector immutable, ссылка та же.
        var decayedOld = perceiver.Emotions;
        perceiver.Emotions = DecayRules.Merge(perceiver.Emotions, experienced);

        // После слияния: причину обновляют только компоненты, где значение события (после гейта)
        // перебило затухший остаток; остальные сохраняют прежнюю причину. Подпороговое значение
        // после гейта равно нулю, остатка не перебивает и причину не перезаписывает (пункт G
        // аудита). Для типов вне Fortunes-of-others причина — агент события: событие без
        // опознанного агента (NoAgent/UnknownAgent) — отсутствие причины (null), а не служебное
        // значение. Для четырёх типов Fortunes причина — победивший кандидат события (этап C —
        // пациент, подэтап S1 — пациент или третье лицо, о котором убеждение): причины приходят
        // из ComputeStimulusDetailed вместе со стимулом (включая события с NoAgent/UnknownAgent).
        int? eventCauseId = evt.HasIdentifiedAgent ? evt.AgentId : null;
        for (int i = 0; i < EmotionVector.Count; i++)
        {
            var kind = (EmotionKind)i;
            if (experienced[kind] > decayedOld[kind])
            {
                perceiver.EmotionCauses[i] = kind switch
                {
                    EmotionKind.HappyFor => stimulusResult.HappyForCauseId,
                    EmotionKind.SorryFor => stimulusResult.SorryForCauseId,
                    EmotionKind.Resentment => stimulusResult.ResentmentCauseId,
                    EmotionKind.Schadenfreude => stimulusResult.SchadenfreudeCauseId,
                    _ => eventCauseId,
                };
            }
        }

        if (evt.AgentId != perceiverId && evt.HasIdentifiedAgent)
        {
            // Асимметрия ADR-013, п. 2: дельты отношений считаются от НЕгейтованного потенциала —
            // подпороговое событие не порождает эмоции, но сдвигает отношение как прежде.
            AccumulateRelationDelta(perceiverId, evt.AgentId, SocialRelationRules.FromOwnEmotion(triggered));
        }
        // Самопричинённая эмоция (perceiver == agent) по-прежнему не обновляет социальное
        // ребро к себе — этой ветки для неё не существует. С подэтапа S1 (ADR-020, п. 6–7)
        // Pride/SelfReproach возникают и при ЧУЖОМ опознанном агенте — через когнитивную
        // единицу «формальное Я» — и вместе с базовой атрибуцией реально достигают
        // SocialRelationRules.FromOwnEmotion; предотвращение их двойного социального
        // вклада выполняется централизованно там (вычитание при живой паре
        // Admiration/Pride или Reproach/SelfReproach), при нулевой базовой атрибуции
        // поведение прежнее. Историческое примечание E2-A6 описывало состояние до S1,
        // когда самопричинённая атрибуция была единственным путём Pride/SelfReproach.

        // Восприятие события из первых рук делает воспринимающего носителем знания о действии
        // с уверенностью 1.0 (KnowledgeItem: «очевидец события имеет 1.0»). Без этого цепочка
        // «событие → знание → слух» разорвана: знание могло появиться только ручной закладкой.
        // Записывается только при опознанном агенте И статусе Occurred (Astra B):
        // Prospective/Disconfirmed не описывают свершившийся факт — знание «Боб собирается
        // украсть» нельзя пересказывать как «Боб украл». Для NoAgent/UnknownAgent пара
        // агент–пациент не определена.
        if (recordKnowledge && evt.HasIdentifiedAgent && evt.Status == EventStatus.Occurred)
        {
            RecordFirsthandKnowledge(perceiverId, evt, time);
        }

        // Трассировка S2: движок комбинирует свой выбор роли (selectedRole/origin/e) с
        // фактическим результатом ветви атрибуции из ComputeStimulusDetailed. IsApplied
        // строго отражает активную ветвь (спецификация S2 §3.3 п. 1): при неактивной
        // атрибуции ожидание могло быть вычислено, но модуляция не применялась.
        var roleTrace = new RoleModulationTrace(
            selectedRole, roleOrigin, roleExpectedness,
            stimulusResult.AttributionBase, stimulusResult.AttributionModulated, stimulusResult.AttributionActive);

        return new PerceiveResult(triggered, roleTrace);
    }

    /// <summary>
    /// Автоматический перебор ролей агента (A2, подэтап S2, спецификация §2.3): все роли
    /// зарегистрированного агента в одном проходе без LINQ-аллокаций; каждый ответ источника
    /// немедленно нормализуется (B2) ДО проверки нуля и сравнений — невалидное значение
    /// не-первой роли не может быть пропущено. Роли с e = 0 пропускаются; побеждает роль
    /// с максимальным |e|; при равных модулях — нарушение (e &lt; 0); при равных значении и
    /// знаке — лексикографически меньшая роль (OrdinalIgnoreCase, затем Ordinal), поэтому
    /// результат не зависит от порядка итерации множества. selectedRole — существующая
    /// ссылка на строку из множества ролей агента (без новой строки); null — ненулевых
    /// ожиданий нет.
    /// </summary>
    private static void SelectRoleByExpectation(
        int perceiverId,
        NpcState agentState,
        ActionId action,
        IRoleExpectationSource source,
        out string? selectedRole,
        out float expectedness)
    {
        string? bestRole = null;
        float bestValue = 0f, bestAbs = 0f;
        foreach (var role in agentState.RolesInternal)
        {
            float value = NormalizeExpectedness(
                source.GetExpectedness(perceiverId, role, action));
            if (value == 0f)
            {
                continue;
            }

            float abs = MathF.Abs(value);
            if (bestRole is null || IsBetterCandidate(abs, value, role, bestAbs, bestValue, bestRole))
            {
                bestRole = role;
                bestValue = value;
                bestAbs = abs;
            }
        }

        selectedRole = bestRole;
        expectedness = bestValue;
    }

    /// <summary>Tie-break A2: больший |e|; при равенстве — нарушение (e &lt; 0); при равенстве значения и знака — лексикографически меньшая роль.</summary>
    private static bool IsBetterCandidate(float abs, float value, string role, float bestAbs, float bestValue, string bestRole)
    {
        if (abs != bestAbs)
        {
            return abs > bestAbs;
        }

        if (value > 0f != bestValue > 0f)
        {
            return value < 0f; // равные модули: нарушение ожидания предпочтительнее конгруэнтности
        }

        // Равные значение и знак: детерминизм — лексикографически меньшая роль.
        // OrdinalIgnoreCase-стадия различает все роли множества (оно регистронезависимо
        // уникально); Ordinal-стадия — защитный полный tie-break по букве спецификации.
        int ignoreCase = string.Compare(role, bestRole, StringComparison.OrdinalIgnoreCase);
        return ignoreCase != 0 ? ignoreCase < 0 : string.CompareOrdinal(role, bestRole) < 0;
    }

    /// <summary>
    /// Ветвь объектов OCC-2e (Attraction, гл. 8): встреча воспринимающего с сущностью или фокус
    /// на ней порождает моментальное liking — <see cref="EmotionKind.Affection"/>/
    /// <see cref="EmotionKind.Enmity"/> к эмоционально-способной цели (зарегистрированный NPC,
    /// включая самого воспринимающего — «ourselves», OCC-2e, гл. 8, с. 178) либо
    /// <see cref="EmotionKind.Appreciation"/>/<see cref="EmotionKind.Distaste"/> к не-NPC узлу
    /// (предмет, локация). Это отдельная операция, а не автоматический запуск из
    /// <see cref="Perceive(int, GameEvent, float)"/>: эмоция возникает потому, что персонаж
    /// ВСТРЕТИЛ объект («encountered something that resonates with our tastes», OCC-2e, гл. 3,
    /// с. 53), а событие ⟨агент, действие, пациент⟩ о встрече ничего не сообщает.
    /// Appealingness (диспозиционное liking, OCC-2e, гл. 8) читается существующим
    /// источником оценок: к NPC — <see cref="SocialRelation.Liking"/> прямого ребра, к себе и
    /// к не-NPC сущностям — <see cref="Appraisal"/>. Отдельного хранилища вкусов нет.
    /// Не порождает дельт отношений (моментальная эмоция не обязана менять схему, OCC-2e,
    /// гл. 8, с. 193), не модулируется личностью, не порождает составных и не создаёт
    /// знаний — встреча не является событием «кто-то что-то сделал» (ADR-018).
    /// </summary>
    public void PerceiveObject(int perceiverId, int targetEntityId, float time)
    {
        PerceiveObject(perceiverId, targetEntityId, time, out _);
    }

    /// <summary>
    /// Тот же <see cref="PerceiveObject(int, int, float)"/> с перехватом потенциала (по образцу
    /// <see cref="Perceive(int, GameEvent, float, out EmotionVector)"/>): <paramref name="potential"/>
    /// получает негейтованный вектор встречи — одну компоненту <see cref="EmotionKind.Affection"/>,
    /// <see cref="EmotionKind.Enmity"/>, <see cref="EmotionKind.Appreciation"/> или
    /// <see cref="EmotionKind.Distaste"/> либо нулевой вектор.
    /// </summary>
    public void PerceiveObject(int perceiverId, int targetEntityId, float time, out EmotionVector potential)
    {
        var perceiver = GetState(perceiverId);
        if (Graph.GetNode(targetEntityId) is null)
        {
            throw new InvalidOperationException($"Узел {targetEntityId} отсутствует в графе.");
        }

        DecayToTime(perceiver, time);

        // Appealingness цели тем же источником, что и у событий (EngineAttitudeSource): к NPC —
        // Liking ребра, к себе и не-NPC — Appraisal. OCC-familiarity НЕ вводится (этап B
        // отклонил немонотонность Вундта), отдельного хранилища вкусов нет.
        var attitudeSource = new EngineAttitudeSource(this, perceiverId, perceiver.Appraisal);
        float appealingness = attitudeSource.GetAttitude(targetEntityId);

        // Формула [П] (ADR-018): нулевая appealingness — нулевой вектор; иначе потенциал = |appealingness|.
        // Выбор типа по (способность цели испытывать эмоции, знак): критерий способности —
        // наличие targetEntityId в реестре NPC, а НЕ то, откуда прочитана appealingness
        // (OCC-2e, гл. 8: и себя, и другого персонажа встречаем как «наших»).
        var builder = new EmotionVector.Builder();
        if (appealingness != 0f)
        {
            bool targetIsEmotionCapable = _npcs.ContainsKey(targetEntityId);
            var kind = (targetIsEmotionCapable, appealingness > 0f) switch
            {
                (true, true) => EmotionKind.Affection,
                (true, false) => EmotionKind.Enmity,
                (false, true) => EmotionKind.Appreciation,
                (false, false) => EmotionKind.Distaste,
            };

            builder.Set(kind, MathF.Abs(appealingness));
        }

        potential = builder.Build();

        // Конвейер единообразен с Perceive (ADR-018): гейт возникновения со строгим сравнением
        // (ADR-013) → слияние → покомпонентная причина (ADR-016). Модуляции личностью и
        // составных здесь нет по определению ветви.
        var experienced = EmotionRules.GateActivation(potential, Thresholds, perceiver.Personality);
        var decayedOld = perceiver.Emotions;
        perceiver.Emotions = DecayRules.Merge(perceiver.Emotions, experienced);

        // Причина моментальной эмоции — сам объект встречи, тем же правилом перебития остатка,
        // что и у событий (ADR-016): подпороговая встреча остаток не перебивает и причину
        // не перезаписывает.
        for (int i = 0; i < EmotionVector.Count; i++)
        {
            if (experienced[(EmotionKind)i] > decayedOld[(EmotionKind)i])
            {
                perceiver.EmotionCauses[i] = targetEntityId;
            }
        }
    }

    /// <summary>
    /// Записывает знание очевидца о событии (R6-A1): <see cref="ActionKnowledge"/> с уверенностью
    /// 1.0, источник — сам воспринимающий (он очевидец, а не пересказчик). Запись безусловна:
    /// минует <see cref="ConnectionLearning.LearnWithTrust"/> и проверку доверия — доверие
    /// относится к пересказу, у собственного наблюдения источника нет. Правило владения при
    /// ретрансляции (ADR-006) не ослабляется: очевидец владеет знанием законно.
    /// Запись с тем же ключом знания (та же пара и тот же факт действия) замещается: наблюдение
    /// сильнее пересказа, поэтому знание очевидца заменяет ранее принятый слух о том же факте
    /// с уверенностью &lt; 1 (и наоборот не происходит — см. <see cref="ReceiveRumor"/>, где
    /// существующая запись силой 1.0 отвергает более слабый слух). Знание о ДРУГОМ действии той
    /// же пары — отдельная запись и отдельное ребро (ключ знания, §6).
    /// Косвенное ребро добавляется так же, как в успешной ветке <see cref="ReceiveRumor"/>.
    /// </summary>
    private void RecordFirsthandKnowledge(int perceiverId, GameEvent evt, float time)
    {
        var knowledge = new ActionKnowledge(evt.AgentId, evt.Action.Value, evt.PatientId);
        var item = new KnowledgeItem(evt.AgentId, evt.PatientId, knowledge, certainty: 1.0f, sourceId: perceiverId, time);

        if (!_rumors.TryGetValue(perceiverId, out var list))
        {
            list = new List<KnowledgeItem>();
            _rumors[perceiverId] = list;
        }

        // Ключ знания включает факт действия: повторное наблюдение ТОГО ЖЕ факта обновляет
        // запись (новое время), а наблюдение другого действия той же пары — отдельная запись.
        int existingIndex = list.FindIndex(r => r.GetKey() == item.GetKey());
        if (existingIndex >= 0)
        {
            list[existingIndex] = item;
        }
        else
        {
            list.Add(item);
        }

        EvictOldestRumorsIfNeeded(perceiverId, list);

        // Неявная регистрация узлов (E4-K6), как в UpdateRelation: пациентом может быть
        // не-NPC сущность (концепт, локация), которой ещё нет в графе.
        var owner = Graph.GetNode(perceiverId) ?? CreateAndRegisterNode(perceiverId);
        var from = Graph.GetNode(evt.AgentId) ?? CreateAndRegisterNode(evt.AgentId);
        var to = Graph.GetNode(evt.PatientId) ?? CreateAndRegisterNode(evt.PatientId);
        Graph.AddEdge(owner, new Edge(from, to, knowledge));
    }

    /// <summary>
    /// Наблюдение observerId за текущим выраженным эмоциональным состоянием expresserId (рис. 5
    /// "emotions expressed by j" + рис. 6 совпадение/несовпадение выражаемых эмоций). Не создаёт
    /// новых эмоций у observer — только считывает уже накопленное (с ленивым затуханием)
    /// состояние обеих сторон и обновляет отношение observer -&gt; expresser.
    /// </summary>
    public void ObserveExpression(int observerId, int expresserId, float time)
    {
        var observer = GetState(observerId);
        var expresser = GetState(expresserId);

        DecayToTime(observer, time);
        DecayToTime(expresser, time);

        var expressed = expresser.ExpressedEmotions(Thresholds);
        // ADR-016: причина проверяется покомпонентно — конгруэнтность по типу k подавляется,
        // только если эмоция типа k вызвана самим выражающим (рис. 6 «and is not caused by j»).
        var delta = SocialRelationRules.FromObservedExpression(expressed)
            + SocialRelationRules.FromEmotionalCoincidence(observer.Emotions, expressed, observer.EmotionCauses, expresserId);

        AccumulateRelationDelta(observerId, expresserId, delta);
    }

    /// <summary>
    /// Открывает шаг взаимодействия (ADR-015): все восприятия и наблюдения момента t.
    /// Пока шаг открыт, дельты отношений не применяются, а накапливаются по парам (from, to)
    /// и применяются один раз в <see cref="EndInteractionStep"/> (демпфер от суммарной дельты).
    /// Группировка по времени и порядок фаз (все восприятия → все наблюдения) — обязанность
    /// вызывающей стороны (уровень сессии). Прямые вызовы <see cref="Perceive(int, GameEvent, float)"/>
    /// и <see cref="ObserveExpression"/> вне шага ведут себя как шаг из одного события:
    /// дельта применяется немедленно, как прежде (совместимость API).
    /// </summary>
    public void BeginInteractionStep()
    {
        if (_stepDeltas is not null)
        {
            throw new InvalidOperationException("Шаг взаимодействия уже открыт: вложенные шаги не поддерживаются (ADR-015).");
        }

        _stepDeltas = new Dictionary<(int FromId, int ToId), SocialRelationDelta>();
    }

    /// <summary>
    /// Закрывает шаг взаимодействия: суммарная дельта применяется один раз на каждое отношение
    /// (демпфер g_sr берётся от суммы, а не от каждой дельты по отдельности — ADR-015).
    /// Порядок применения детерминирован (по fromId, затем toId) для воспроизводимых историй рёбер.
    /// </summary>
    public void EndInteractionStep()
    {
        if (_stepDeltas is null)
        {
            throw new InvalidOperationException("Нет открытого шага взаимодействия (ADR-015).");
        }

        var deltas = _stepDeltas;
        _stepDeltas = null;
        foreach (var ((fromId, toId), delta) in deltas.OrderBy(kv => kv.Key.FromId).ThenBy(kv => kv.Key.ToId))
        {
            UpdateRelation(fromId, toId, delta);
        }
    }

    private Dictionary<(int FromId, int ToId), SocialRelationDelta>? _stepDeltas;

    /// <summary>
    /// Дельта отношения: вне шага взаимодействия применяется немедленно (совместимость API
    /// ADR-015 — прямой вызов как шаг из одного события); внутри шага суммируется с дельтами
    /// других событий и наблюдений того же момента и применяется один раз на отношение.
    /// </summary>
    private void AccumulateRelationDelta(int fromId, int toId, SocialRelationDelta delta)
    {
        if (_stepDeltas is null)
        {
            UpdateRelation(fromId, toId, delta);
            return;
        }

        var key = (fromId, toId);
        _stepDeltas[key] = _stepDeltas.TryGetValue(key, out var existing) ? existing + delta : delta;
    }

    private static void DecayToTime(NpcState state, float time)
    {
        // C11 аудита: нефинитное время (NaN, ±∞) отклоняется явно, а не молча игнорируется.
        if (!float.IsFinite(time))
        {
            throw new ArgumentOutOfRangeException(nameof(time), time, "Время должно быть конечным числом.");
        }

        // LastUpdateTime продвигается только вперёд: если вызывающий передаст time из
        // прошлого (например, события пришли не по порядку), dt <= 0 и мы просто ничего не
        // делаем, вместо того чтобы отмотать часы назад — иначе следующий вызов посчитал бы
        // задержку от заниженного LastUpdateTime и затух бы эмоции сильнее, чем реально прошло.
        float dt = time - state.LastUpdateTime;
        if (dt > 0f)
        {
            state.Emotions = DecayRules.Decay(state.Emotions, dt);
            state.LastUpdateTime = time;
        }
    }

    /// <summary>
    /// Сила когнитивной единицы «формальное Я» (подэтап S1, ADR-020; «Strength of cognitive
    /// unit», OCC-2e гл. 4, с. 91–93): вычисляется только при живой атрибутивной ветви —
    /// praise ≠ 0, статус не Disconfirmed, Certainty &gt; 0, опознанный чужой агент
    /// (спецификация S1 §4.3.1). Общая субъективно известная группа G требует ОДНОВРЕМЕННО
    /// прямого объективного MemberRelationship(perceiver → G) и косвенного убеждения
    /// MembershipBelief(agent → G, IsMember = true) у perceiver; Unknown и
    /// BelievedNotMember единицу не активируют. Сила [П]:
    /// u = max по общим группам от max(Solidarity(perceiver→G), Solidarity(perceiver→agent)).
    /// </summary>
    private float ComputeCognitiveUnitStrengthIfActive(NpcState perceiver, GameEvent evt)
    {
        if (evt.Status == EventStatus.Disconfirmed || evt.Certainty <= 0f ||
            !evt.HasIdentifiedAgent || evt.AgentId == perceiver.EntityId ||
            perceiver.Appraisal.GetPraise(evt.Action) == 0f)
        {
            return 0f;
        }

        var perceiverNode = Graph.GetNode(perceiver.EntityId);
        var agentNode = Graph.GetNode(evt.AgentId);
        if (perceiverNode is null || agentNode is null)
        {
            return 0f;
        }

        float best = 0f;
        foreach (var edge in Graph.GetEdges(perceiverNode))
        {
            // Прямое объективное членство perceiver → G.
            if (edge.From.EntityId != perceiver.EntityId || edge.Relationship is not MemberRelationship)
            {
                continue;
            }

            // Субъективное убеждение об агенте в той же группе: косвенное ребро
            // agent → MembershipBelief(true) → G, хранящееся у perceiver.
            var beliefEdge = Graph.GetNodeEdge(perceiverNode, agentNode, edge.To, typeof(MembershipBelief));
            if (beliefEdge?.Relationship is not MembershipBelief { IsMember: true })
            {
                continue;
            }

            float solidarityToGroup = SolidarityOf(perceiverNode, edge.To);
            float solidarityToAgent = SolidarityOf(perceiverNode, agentNode);
            best = MathF.Max(best, MathF.Max(solidarityToGroup, solidarityToAgent));
        }

        return best;
    }

    /// <summary>Solidarity прямого ребра SocialRelation from → to; 0 при отсутствии ребра.</summary>
    private float SolidarityOf(INode from, INode to) =>
        Graph.GetEdge<SocialRelation>(from, to)?.Relationship is SocialRelation relation
            ? relation.Solidarity
            : 0f;

    private bool UpdateRelation(int fromId, int toId, SocialRelationDelta delta)
    {
        if (fromId == toId)
        {
            return false;
        }

        // Неявная регистрация узлов (E4-K6): если узла ещё нет в графе — создаём, как это делает
        // AddEdge через MutableEdgesOf. Раньше тут был тихий return false, что создавало диссонанс
        // с соседним AddEdge (неявная регистрация) и заставляло вызывающую сторону помнить о двух
        // разных политиках. Теперь обе точки ведут себя одинаково. На горячем пути (Perceive/
        // ObserveExpression) узлы уже зарегистрированы — ветка практически не срабатывает.
        var from = Graph.GetNode(fromId) ?? CreateAndRegisterNode(fromId);
        var to = Graph.GetNode(toId) ?? CreateAndRegisterNode(toId);

        // Типизированный поиск — на паре узлов может параллельно жить и другое Relationship
        // (например, структурное MEMBER слоя O'Connor, Этап 5), untyped GetEdge мог бы вернуть его.
        var current = Graph.GetEdge<SocialRelation>(from, to)?.Relationship as SocialRelation ?? SocialRelation.Neutral;
        var updated = SocialRelationRules.Apply(current, delta);

        WriteDerivedRelation(from, to, updated);
        return true;
    }

    /// <summary>
    /// Производная запись отношения: результат вычисления, а не авторское задание.
    /// Отличается от WriteRelation двумя вещами, обе — когда ребра ещё нет.
    /// Первая: если вычисление дало ровно «ничего» (нейтральное отношение), ребро не создаётся.
    /// Отсутствие ребра означает «не знакомы и друг о друге не слышали» (ADR-011), и пустой
    /// результат такого утверждения не опровергает. Знание о событии хранится отдельно —
    /// рёбрами ActionKnowledge, они создаются независимо от этой ветки.
    /// Вторая: если отношение возникло, нулевой позицией его истории кладётся нейтральное
    /// состояние — то, от которого вычисление и стартовало. Иначе у ребра, родившегося
    /// в прогоне, начального состояния нет вовсе, GetInitialRelation вернёт уже изменённое
    /// значение, и оно попадёт в конфигурацию при следующем сбросе движка.
    /// SetInitialRelation сюда НЕ ходит: там значение и есть начальное, подставлять перед ним
    /// нейтраль незачем, а нейтральное ребро означает поставленный флажок «отношение есть,
    /// отношусь нейтрально» (ADR-012) и создаваться обязано.
    /// </summary>
    private void WriteDerivedRelation(INode from, INode to, SocialRelation updated)
    {
        if (Graph.GetEdge<SocialRelation>(from, to) is null)
        {
            if (updated.Equals(SocialRelation.Neutral))
            {
                return;
            }

            WriteRelation(from, to, SocialRelation.Neutral);
        }

        WriteRelation(from, to, updated);
    }

    /// <summary>
    /// Создаёт или обновляет прямое ребро SocialRelation from → to. Все рёбра социальных отношений
    /// ведут историю (дисс. О'Коннора, раздел 4.2.4): при отсутствии ребра создаётся HistoryEdge,
    /// при наличии — обновление уходит в сеттер Relationship уже существующего ребра и потому
    /// дописывается в историю. Единственная точка создания: раньше их было две (SetInitialRelation
    /// и UpdateRelation), обе конструировали обычное Edge, из-за чего история не велась нигде.
    /// </summary>
    private void WriteRelation(INode from, INode to, SocialRelation relation)
    {
        var existing = Graph.GetEdge<SocialRelation>(from, to);
        if (existing is null)
        {
            Graph.AddDirectEdge(new HistoryEdge(from, to, relation));
        }
        else
        {
            // DeepGraph.AddEdge при найденном существующем ребре присваивает
            // existing.Relationship = edge.Relationship и выбрасывает переданный объект, поэтому
            // передавать HistoryEdge бессмысленно: само присваивание уже является записью
            // в историю, если существующее ребро историю ведёт.
            Graph.AddDirectEdge(new Edge(from, to, relation));
        }
    }

    /// <summary>
    /// Восстанавливает хранилище слухов из снапшота. Используется только
    /// <see cref="Persistence.SnapshotMapper.Restore"/>; не запускает правила принятия.
    /// </summary>
    internal void RestoreRumors(IReadOnlyDictionary<int, List<KnowledgeItem>> rumors)
    {
        _rumors.Clear();
        foreach (var kv in rumors)
        {
            _rumors[kv.Key] = new List<KnowledgeItem>(kv.Value);
        }
    }

    /// <summary>
    /// Адаптер живых зависимостей движка для ветви косвенных Fortunes-of-others (подэтап S1,
    /// ADR-020): рёбра воспринимающего и реестр NPC — без захвата stateless-синглтона
    /// источника желательности. Создаётся на каждое восприятие, по образцу
    /// <see cref="EngineAttitudeSource"/>.
    /// </summary>
    private sealed class EngineIndirectBeliefSource : IIndirectBeliefSource
    {
        private readonly SocialDynamicsEngine _engine;

        public EngineIndirectBeliefSource(SocialDynamicsEngine engine)
        {
            _engine = engine;
        }

        public IReadOnlyList<IEdge> GetPerceiverEdges(int perceiverId)
        {
            var node = _engine.Graph.GetNode(perceiverId);
            return node is null ? Array.Empty<IEdge>() : _engine.Graph.GetEdges(node);
        }

        public bool IsRegisteredNpc(int entityId) => _engine._npcs.ContainsKey(entityId);
    }

    /// <summary>
    /// Источник attitude для <see cref="EmotionRules"/>:
    /// attitude к NPC берётся из Liking прямого ребра perceiver → target (статья, III-A-2),
    /// attitude к себе и к не-NPC сущностям — из Appraisal.
    /// </summary>
    private sealed class EngineAttitudeSource : IAttitudeSource
    {
        private readonly SocialDynamicsEngine _engine;
        private readonly int _perceiverId;
        private readonly Appraisal _appraisal;

        public EngineAttitudeSource(SocialDynamicsEngine engine, int perceiverId, Appraisal appraisal)
        {
            _engine = engine;
            _perceiverId = perceiverId;
            _appraisal = appraisal;
        }

        public float GetAttitude(int targetEntityId)
        {
            // Attitude к себе всегда из Appraisal (self-esteem не является социальным ребром).
            if (targetEntityId == _perceiverId)
            {
                return _appraisal.GetAttitude(targetEntityId);
            }

            // Attitude к зарегистрированному NPC — из Liking прямого ребра.
            if (_engine._npcs.ContainsKey(targetEntityId))
            {
                var from = _engine.Graph.GetNode(_perceiverId);
                var to = _engine.Graph.GetNode(targetEntityId);
                if (from is not null && to is not null)
                {
                    var edge = _engine.Graph.GetEdge<SocialRelation>(from, to);
                    if (edge is not null)
                    {
                        return ((SocialRelation)edge.Relationship).Liking;
                    }
                }

                return SocialRelation.Neutral.Liking;
            }

            // Attitude к предметам, локациям и прочим сущностям — из Appraisal.
            return _appraisal.GetAttitude(targetEntityId);
        }
    }
}
