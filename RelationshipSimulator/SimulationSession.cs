using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using RelationshipCore.Dynamics;
using RelationshipCore.Dynamics.Rules;
using RelationshipCore.Graphs;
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

    public SimulationSession()
    {
        Graph = new DeepGraph();
        Actions = new ActionDictionary();
        Engine = new SocialDynamicsEngine(Graph, Actions);
    }

    /// <summary>
    /// Добавляет NPC со следующим свободным EntityId; возвращает присвоенный id. AddNodeOrThrow
    /// (E4-K5) — если EntityId случайно занят (напр., не-NPC узлом после загрузки), бросает
    /// ArgumentException вместо молчаливого наследования чужого узла (E6-W3).
    /// </summary>
    public int AddNpc()
    {
        int entityId = _nextEntityId++;
        Engine.RegisterNpc(entityId);
        Graph.AddNodeOrThrow(new Node(entityId)); // без узла Perceive бросит исключение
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
                Attitudes = _lastConfig.Attitudes.Where(a => a.OwnerId != entityId).ToList(),
                Praises = _lastConfig.Praises.Where(p => p.OwnerId != entityId).ToList(),
                InitialRelations = _lastConfig.InitialRelations
                    .Where(r => r.FromId != entityId && r.ToId != entityId)
                    .ToList(),
            };
        }

        return removed;
    }

    /// <summary>Добавляет действие со следующим свободным ActionId (effect=0); возвращает id.</summary>
    public int AddAction()
    {
        int actionId = _nextActionId++;
        Actions.SetEffect(new ActionId(actionId), 0f);
        return actionId;
    }

    /// <summary>Удаляет действие из словаря и из последнего конфига (включая praises на него).</summary>
    public bool RemoveAction(int actionId)
    {
        bool removed = Actions.Remove(new ActionId(actionId));
        if (removed)
        {
            _lastConfig = _lastConfig with
            {
                Actions = _lastConfig.Actions.Where(a => a.ActionId != actionId).ToList(),
                Praises = _lastConfig.Praises.Where(p => p.ActionId != actionId).ToList(),
            };
        }

        return removed;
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
            resultingCertainty = Engine.RumorsOf(listenerId)
                .FirstOrDefault(r =>
                    r.FromId == item.FromId &&
                    r.ToId == item.ToId &&
                    r.Relationship.GetType() == item.Relationship.GetType())
                ?.Certainty;
        }

        return relayOk;
    }

    /// <summary>
    /// Пересоздаёт граф/движок/словарь, заполняя их конфигурацией таблиц, и запоминает её как
    /// последний применённый конфиг (основа для RunScenario(reset=true)). Сэмплы эмоций чистятся.
    /// </summary>
    public void ResetPreservingConfig(
        IReadOnlyList<NpcConfig> npcs,
        IReadOnlyList<ActionConfig> actions,
        IReadOnlyList<AttitudeConfig> attitudes,
        IReadOnlyList<PraiseConfig> praises,
        IReadOnlyList<InitialRelationConfig> initialRelations)
    {
        Graph = new DeepGraph();
        Actions = new ActionDictionary();
        Engine = new SocialDynamicsEngine(Graph, Actions);
        _emotionSamples.Clear();
        _lastEvents.Clear();

        var npcIds = new HashSet<int>();
        foreach (var npc in npcs)
        {
            var state = Engine.RegisterNpc(npc.EntityId);
            state.Personality = new Personality(npc.Extraversion, npc.Neuroticism);
            Graph.AddNodeOrThrow(new Node(npc.EntityId));
            npcIds.Add(npc.EntityId);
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

        _lastConfig = new SessionConfig(npcs, actions, attitudes, praises, initialRelations);
    }

    /// <summary>
    /// Подсказка к сообщению о незарегистрированном идентификаторе в событии сценария.
    /// Общая для обоих путей проигрывания списка событий: <see cref="RunScenario"/>
    /// (блок «Результат») и построение графика через <see cref="SampleEmotions(int)"/>.
    /// </summary>
    internal const string UnknownEntityIdHint =
        "(проверьте, что все perceiverId/agentId/patientId — это EntityId уже добавленных персонажей)";

    /// <summary>
    /// Прогоняет события сценария через движок. При reset=true предварительно откатывается к
    /// последнему конфигу (ResetPreservingConfig), обеспечивая идемпотентность повторных запусков.
    /// Возвращает RunResult со сводкой эмоций/отношений; при исключении — RunResult с Error.
    /// </summary>
    public RunResult RunScenario(IReadOnlyList<EventRow> events, bool reset)
    {
        try
        {
            if (reset)
            {
                ResetPreservingConfig(
                    _lastConfig.Npcs, _lastConfig.Actions, _lastConfig.Attitudes,
                    _lastConfig.Praises, _lastConfig.InitialRelations);
                _emotionSamples.Clear();
                _lastEvents.Clear();
            }

            _lastEvents.AddRange(events);

            var diagnostics = new List<string>();
            int stepNumber = 0;
            // ADR-015: шаг = все события и наблюдения момента t. Группировка по времени и фазы —
            // уровень сессии; накопление дельты и одно применение — в движке. Первая фаза —
            // все восприятия момента (обновляют состояния), вторая — все наблюдения (читают уже
            // обновлённые состояния). OrderBy в LINQ стабилен: порядок равновременных шагов
            // на результат не влияет (пункт F аудита).
            foreach (var moment in events.OrderBy(r => r.Time).GroupBy(r => r.Time))
            {
                Engine.BeginInteractionStep();
                try
                {
                    foreach (var row in moment.Where(r => r.Kind != StepKind.Observation))
                    {
                        stepNumber++;
                        switch (row.Kind)
                        {
                            case StepKind.Event:
                                var evt = new GameEvent(
                                    row.AgentId,
                                    new ActionId(row.ActionId),
                                    row.PatientId,
                                    row.Status,
                                    row.Certainty);

                                AddZeroAppraisalDiagnostics(diagnostics, stepNumber, row);
                                var relationBefore = evt.HasIdentifiedAgent
                                    ? Engine.GetCurrentRelation(row.PerceiverId, row.AgentId)
                                    : null;
                                Engine.Perceive(row.PerceiverId, evt, row.Time, out var potential);
                                AddGateDiagnostics(diagnostics, stepNumber, row, evt, potential, relationBefore);
                                _emotionSamples.Add(new EmotionSample(row.PerceiverId, row.Time, Engine.GetState(row.PerceiverId).Emotions));
                                break;

                            case StepKind.InformationTransfer:
                                Engine.TransferInformation(row.PerceiverId, row.PatientId, row.Certainty, row.Time);
                                break;
                        }
                    }

                    foreach (var row in moment.Where(r => r.Kind == StepKind.Observation))
                    {
                        stepNumber++;
                        Engine.ObserveExpression(row.PerceiverId, row.PatientId, row.Time);
                        _emotionSamples.Add(new EmotionSample(row.PerceiverId, row.Time, Engine.GetState(row.PerceiverId).Emotions));
                    }
                }
                finally
                {
                    Engine.EndInteractionStep();
                }
            }

            var sb = new StringBuilder(BuildResultsSummary(RegisteredNpcIds));
            // Строка режима запуска («сброшено»/«накоплено») дописывается окном: с устранением
            // двойного сброса (Б1) сессия от окна всегда получает reset: false и не знает,
            // какую кнопку нажал пользователь.
            return new RunResult(sb.ToString(), reset, null, diagnostics);
        }
        catch (InvalidOperationException ex)
        {
            return new RunResult(string.Empty, reset,
                $"{ex.Message}\n\n{UnknownEntityIdHint}");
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
        List<string> diagnostics, int stepNumber, EventRow row, GameEvent evt,
        EmotionVector potential, SocialRelation? relationBefore)
    {
        float threshold = Engine.Thresholds.Activation;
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
    /// Диагностика нулевых оценок воспринимающего (R6-B1): эмоция возникает, только если
    /// ненулевой attitude к пациенту (ветка желательности) или ненулевой praise действия
    /// (ветка атрибуции). Оба нуля — корректный ответ модели, но без пояснения неотличим
    /// от поломки, поэтому шаг попадает в диагностику как предупреждение; одна нулевая
    /// величина — информационная строка (одна ветка вполне может молчать законно).
    /// Оценки читаются ДО применения шага, чтобы диагностика отражала состояние на момент
    /// события, а не после всего прогона (attitude к NPC-пациенту — это Liking ребра,
    /// которое меняется по ходу сценария).
    /// </summary>
    private void AddZeroAppraisalDiagnostics(List<string> diagnostics, int stepNumber, EventRow row)
    {
        float attitude = GetAttitudeForDiagnostics(row.PerceiverId, row.PatientId);
        float praise = Engine.GetState(row.PerceiverId).Appraisal.GetPraise(new ActionId(row.ActionId));
        string time = row.Time.ToString(CultureInfo.InvariantCulture);

        if (attitude == 0f && praise == 0f)
        {
            diagnostics.Add(
                $"Шаг {stepNumber} (t={time}): персонаж {row.PerceiverId} не отреагировал — " +
                $"attitude({row.PerceiverId}→{row.PatientId}) = 0 и praise({row.PerceiverId}, действие {row.ActionId}) = 0. " +
                "Эмоция не возникает по обеим веткам оценки.");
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
    private float GetAttitudeForDiagnostics(int perceiverId, int targetId)
    {
        var appraisal = Engine.GetState(perceiverId).Appraisal;
        if (targetId == perceiverId)
        {
            return appraisal.GetAttitude(targetId);
        }

        if (Engine.TryGetState(targetId, out _))
        {
            var from = Graph.GetNode(perceiverId);
            var to = Graph.GetNode(targetId);
            if (from is not null && to is not null &&
                Graph.GetEdge<SocialRelation>(from, to)?.Relationship is SocialRelation relation)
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
        Engine = new SocialDynamicsEngine(Graph, Actions);
        _emotionSamples.Clear();
        _lastEvents.Clear();
        _nextEntityId = 1;
        _nextActionId = 1;
        CurrentFilePath = null;
        _lastConfig = SessionConfig.Empty;
    }

    /// <summary>Сериализует текущее состояние + события в файл; запоминает путь. Возвращает путь.</summary>
    public async Task<string> SaveToAsync(string path, IReadOnlyList<EventRow> events, CancellationToken cancellationToken = default)
    {
        var eventSnapshots = events
            .Select(e => new EventSnapshot(e.PerceiverId, e.AgentId, e.ActionId, e.PatientId, e.Dc, e.Time, e.Status, e.Certainty, e.Kind))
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
            var restored = SnapshotMapper.Restore(snapshot);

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

            return LoadResult.Ok(snapshot);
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
        CurrentFilePath = path;
        _emotionSamples.Clear();
        _lastEvents.Clear(); // Б2: см. LoadFromAsync — реплей предыдущей сессии недопустим
        // E6-W3: по всем узлам графа, не только по NPC (см. LoadFrom).
        _nextEntityId = snapshot.NodeIds.Count > 0 ? snapshot.NodeIds.Max() + 1 : 1;
        _nextActionId = snapshot.Actions.Count > 0 ? snapshot.Actions.Max(a => a.ActionId) + 1 : 1;
        _lastConfig = SessionConfig.Empty;
    }

    /// <summary>Все собранные семплы эмоций (для графика во времени).</summary>
    public IReadOnlyList<EmotionSample> SampleEmotions() => _emotionSamples;

    /// <summary>
    /// Семплы эмоций на регулярной временной сетке. Создаёт временный движок из последнего конфига,
    /// воспроизводит накопленные события и вызывает <see cref="SocialDynamicsEngine.AdvanceTo(float)"/>
    /// в <paramref name="pointCount"/> равноудалённых точках, считывая эмоции всех NPC.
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

        var engine = BuildEngineFromConfig(_lastConfig);
        ReplayEvents(engine, _lastEvents);

        float maxTime = _lastEvents.Max(e => e.Time);
        if (maxTime <= 0f || pointCount == 1)
        {
            engine.AdvanceTo(0f);
            return engine.RegisteredNpcIds
                .Select(id => new EmotionSample(id, 0f, engine.GetState(id).Emotions))
                .ToList();
        }

        var samples = new List<EmotionSample>(pointCount * engine.RegisteredNpcIds.Count);
        for (int i = 0; i < pointCount; i++)
        {
            float time = i * maxTime / (pointCount - 1);
            engine.AdvanceTo(time);
            foreach (var npcId in engine.RegisteredNpcIds)
            {
                samples.Add(new EmotionSample(npcId, time, engine.GetState(npcId).Emotions));
            }
        }

        return samples;
    }

    /// <summary>Создаёт новый движок из конфигурации таблиц, не меняя текущий Session.</summary>
    private static SocialDynamicsEngine BuildEngineFromConfig(SessionConfig config)
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);

        foreach (var npc in config.Npcs)
        {
            var state = engine.RegisterNpc(npc.EntityId);
            state.Personality = new Personality(npc.Extraversion, npc.Neuroticism);
            graph.AddNodeOrThrow(new Node(npc.EntityId));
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

        return engine;
    }

    /// <summary>
    /// Применяет шаги сценария к движку в порядке возрастания времени с той же границей шага,
    /// что и <see cref="RunScenario"/> (ADR-015): все восприятия момента, затем все наблюдения,
    /// одно применение суммарной дельты — иначе график расходился бы с результатами прогона.
    /// </summary>
    private static void ReplayEvents(SocialDynamicsEngine engine, IReadOnlyList<EventRow> events)
    {
        foreach (var moment in events.OrderBy(e => e.Time).GroupBy(e => e.Time))
        {
            engine.BeginInteractionStep();
            try
            {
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
                            engine.Perceive(row.PerceiverId, evt, row.Time);
                            break;

                        case StepKind.InformationTransfer:
                            engine.TransferInformation(row.PerceiverId, row.PatientId, row.Certainty, row.Time);
                            break;
                    }
                }

                foreach (var row in moment.Where(r => r.Kind == StepKind.Observation))
                {
                    engine.ObserveExpression(row.PerceiverId, row.PatientId, row.Time);
                }
            }
            finally
            {
                engine.EndInteractionStep();
            }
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
        IReadOnlyList<InitialRelationConfig> InitialRelations)
    {
        public static SessionConfig Empty { get; } = new(
            Array.Empty<NpcConfig>(),
            Array.Empty<ActionConfig>(),
            Array.Empty<AttitudeConfig>(),
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());
    }
}
