using RelationshipCore.Dynamics;
using RelationshipCore.Dynamics.Rules;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Learning;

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

    public SocialDynamicsEngine(DeepGraph graph, ActionDictionary actions)
    {
        Graph = graph;
        Actions = actions;
    }

    public DeepGraph Graph { get; }

    public ActionDictionary Actions { get; }

    /// <summary>Все зарегистрированные NPC в порядке возрастания EntityId — только для чтения, для сериализации снапшота.</summary>
    public IReadOnlyCollection<NpcState> Npcs => _npcs.Values.OrderBy(n => n.EntityId).ToList();

    /// <summary>Регистрирует NPC в реестре движка. Повторная регистрация того же EntityId возвращает уже существующее состояние (как Graph.AddNode).</summary>
    public NpcState RegisterNpc(int entityId, Personality personality = default)
    {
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

    /// <summary>
    /// Принимает слух от имени узла <paramref name="learnerId"/>, используя правило
    /// доверия к источнику (§4.4.2, §6.2.1 дисс. О'Коннора). Если знание принято,
    /// оно сохраняется в хранилище слухов узла для будущей ретрансляции.
    /// </summary>
    public bool ReceiveRumor(int learnerId, KnowledgeItem item, float time, RumorParameters? parameters = null)
    {
        var learner = Graph.GetNode(learnerId)
            ?? throw new InvalidOperationException($"Узел {learnerId} отсутствует в графе.");

        var p = parameters ?? new RumorParameters();
        bool accepted = ConnectionLearning.LearnWithTrust(Graph, learner, item, RelationshipWeights.SocialRelation, p);

        if (accepted)
        {
            if (!_rumors.TryGetValue(learnerId, out var list))
            {
                list = new List<KnowledgeItem>();
                _rumors[learnerId] = list;
            }

            list.Add(item);
        }

        return accepted;
    }

    /// <summary>Список слухов, которые узел <paramref name="entityId"/> принял и может пересказать.</summary>
    public IReadOnlyList<KnowledgeItem> RumorsOf(int entityId) =>
        _rumors.TryGetValue(entityId, out var list)
            ? list
            : Array.Empty<KnowledgeItem>();

    /// <summary>Все принятые слухи по узлам-хранителям — только для сериализации снапшота.</summary>
    internal IReadOnlyDictionary<int, IReadOnlyList<KnowledgeItem>> AllRumors =>
        _rumors.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<KnowledgeItem>)kv.Value);

    /// <summary>
    /// Передаёт слух от <paramref name="tellerId"/> к <paramref name="listenerId"/>.
    /// Certainty деградирует ровно один раз за хоп (здесь, не в <see cref="ReceiveRumor"/>).
    /// </summary>
    public bool RelayRumor(int tellerId, int listenerId, KnowledgeItem item, float time, RumorParameters? parameters = null)
    {
        var p = parameters ?? new RumorParameters();
        var relayed = item.ForRelay(tellerId, p.HopDecay, time);
        return ReceiveRumor(listenerId, relayed, time, p);
    }

    /// <summary>
    /// Восприятие слуха как события модели Ochs: сначала принятие по доверию
    /// (<see cref="ReceiveRumor"/>), затем — если знание принято и отношение умеет
    /// отдавать связанное действие (<see cref="IActionCarrying"/>) — эмоциональная
    /// реакция через обычный <see cref="Perceive"/> с dc = item.Certainty.
    /// Возвращает <c>true</c>, если слух был принят (независимо от того, породил ли он эмоции).
    /// </summary>
    public bool PerceiveRumor(int perceiverId, KnowledgeItem item, float time, RumorParameters? parameters = null)
    {
        bool accepted = ReceiveRumor(perceiverId, item, time, parameters);
        if (!accepted)
        {
            return false;
        }

        if (item.Relationship is IActionCarrying carrier)
        {
            var evt = carrier.ToEvent(item.Certainty, time);
            if (evt.HasValue)
            {
                Perceive(perceiverId, evt.Value, time);
            }
        }

        return true;
    }

    /// <summary>
    /// Восприятие события perceiverId (раздел IV статьи Ochs): стимул (рис. 2) → модуляция
    /// личностью → слияние с затухшими старыми эмоциями (e(t)=max(триггер, затухшее)) →
    /// обновление отношения perceiver к причине эмоции собственной эмоцией (рис. 4-6,
    /// FromOwnEmotion). Причина (causeId) — буквально evt.AgentId, никогда не пациент (раунд
    /// правок 2, задача 1 — см. «Осознанные трактовки статьи Ochs» в CLAUDE.md). Если
    /// perceiver сам — причина (perceiver == agent, самопричинённая эмоция), социальный эффект
    /// отбрасывается целиком: рёбер «к себе» не существует, и никакого fallback на пациента или
    /// другого участника события нет — раньше именно этот fallback давал «обвинение жертвы»
    /// (перceiver, причинивший вред пациенту, из-за своего distress понижал liking к пациенту).
    /// Эмоция при этом всё равно остаётся в EmotionVector perceiver — отбрасывается только её
    /// вклад в социальное отношение.
    /// </summary>
    public void Perceive(int perceiverId, GameEvent evt, float time)
    {
        var perceiver = GetState(perceiverId);
        DecayToTime(perceiver, time);

        var stimulus = EmotionRules.ComputeStimulus(evt, Actions, perceiver.Appraisal, perceiverId);
        var triggered = PersonalityRules.Modulate(perceiver.Personality, stimulus);

        perceiver.Emotions = DecayRules.Merge(perceiver.Emotions, triggered);

        int causeId = evt.AgentId;
        if (causeId != perceiverId)
        {
            UpdateRelation(perceiverId, causeId, SocialRelationRules.FromOwnEmotion(triggered));
        }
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

        var delta = SocialRelationRules.FromObservedExpression(expresser.Emotions)
            + SocialRelationRules.FromEmotionalCoincidence(observer.Emotions, expresser.Emotions);

        UpdateRelation(observerId, expresserId, delta);
    }

    private static void DecayToTime(NpcState state, float time)
    {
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

    private void UpdateRelation(int fromId, int toId, SocialRelationDelta delta)
    {
        if (fromId == toId)
        {
            return;
        }

        var from = Graph.GetNode(fromId) ?? throw new InvalidOperationException($"Узел {fromId} отсутствует в графе.");
        var to = Graph.GetNode(toId) ?? throw new InvalidOperationException($"Узел {toId} отсутствует в графе.");

        // Типизированный поиск — на паре узлов может параллельно жить и другое Relationship
        // (например, структурное MEMBER слоя O'Connor, Этап 5), untyped GetEdge мог бы вернуть его.
        var current = Graph.GetEdge<SocialRelation>(from, to)?.Relationship as SocialRelation ?? SocialRelation.Neutral;
        var updated = SocialRelationRules.Apply(current, delta);

        Graph.AddDirectEdge(new Edge(from, to, updated));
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
}
