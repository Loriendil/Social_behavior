using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Msagl.WpfGraphControl;
using Microsoft.Win32;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Legends;
using OxyPlot.Series;
using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;

namespace RelationshipSimulator;

/// <summary>
/// Редактор персонажей/словаря действий, редактор сценария, графики эмоций и визуализация графа
/// (Этап 6, все четыре подпункта). Держит единственный экземпляр
/// DeepGraph/ActionDictionary/SocialDynamicsEngine на всё приложение — все вкладки работают с
/// одним и тем же движком, а не создают свои копии.
///
/// Типы MSAGL (Microsoft.Msagl.Drawing.Graph/Node) везде пишутся полным именем — короткие имена
/// Graph/Node уже заняты RelationshipCore.Graphs.Graph/RelationshipCore.Nodes.Node через using выше.
/// </summary>
public partial class MainWindow : Window
{
    private DeepGraph _graph;
    private ActionDictionary _actions;
    private SocialDynamicsEngine _engine;
    private readonly List<(int NpcId, float Time, EmotionVector Emotions)> _emotionSamples = new();
    private readonly GraphViewer _graphViewer = new();
    private bool _graphViewerBound;
    private int _nextEntityId = 1;
    private int _nextActionId = 1;

    /// <summary>Путь текущего файла снапшота для индикатора в статусной строке (п. 5.1); null — ещё не сохранялся/не загружался.</summary>
    private string? _currentFilePath;

    public ObservableCollection<NpcRow> Npcs { get; } = new();

    public ObservableCollection<ActionRow> Actions { get; } = new();

    public ObservableCollection<EventRow> Events { get; } = new();

    public ObservableCollection<AttitudeRow> Attitudes { get; } = new();

    public ObservableCollection<PraiseRow> Praises { get; } = new();

    public ObservableCollection<RumorRow> Rumors { get; } = new();

    public ObservableCollection<StoredRumorItem> StoredRumors { get; } = new();

    public MainWindow()
    {
        _actions = new ActionDictionary();
        _graph = new DeepGraph();
        _engine = new SocialDynamicsEngine(_graph, _actions);
        InitializeComponent();
        DataContext = this;

        // DataGridComboBoxColumn не наследует DataContext окна, ItemsSource задаём из кода.
        KnowledgeKindColumn.ItemsSource = RumorRow.KnowledgeKinds;
        UpdateFileIndicator();
    }

    private void AddNpc_Click(object sender, RoutedEventArgs e)
    {
        int entityId = _nextEntityId++;
        var state = _engine.RegisterNpc(entityId);
        _graph.AddNode(new Node(entityId)); // без этого Perceive не найдёт узел и бросит исключение
        Npcs.Add(new NpcRow(state));
    }

    private void DeleteNpc_Click(object sender, RoutedEventArgs e)
    {
        if (NpcGrid.SelectedItem is not NpcRow row)
        {
            return;
        }

        int id = row.EntityId;
        int affectedRows =
            Attitudes.Count(r => r.OwnerId == id || r.TargetEntityId == id) +
            Praises.Count(r => r.OwnerId == id) +
            Events.Count(r => r.PerceiverId == id || r.AgentId == id || r.PatientId == id) +
            Rumors.Count(r => r.SourceId == id || r.ListenerId == id || r.AgentId == id || r.PatientId == id);

        string message = affectedRows > 0
            ? $"Удалить персонажа {id}? Это затронет {affectedRows} строк в других таблицах (отношения, оценки, события, слухи)."
            : $"Удалить персонажа {id}?";

        if (MessageBox.Show(message, "Подтверждение удаления", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        DeleteNpc(id);
    }

    /// <summary>
    /// Удаляет NPC из движка и всех UI-коллекций, каскадно задевая строки, которые на него ссылаются.
    /// </summary>
    private void DeleteNpc(int entityId)
    {
        _engine.RemoveNpc(entityId);

        var row = Npcs.FirstOrDefault(r => r.EntityId == entityId);
        if (row is not null)
        {
            Npcs.Remove(row);
        }

        for (int i = Attitudes.Count - 1; i >= 0; i--)
        {
            var attitude = Attitudes[i];
            if (attitude.OwnerId == entityId || attitude.TargetEntityId == entityId)
            {
                Attitudes.RemoveAt(i);
            }
        }

        for (int i = Praises.Count - 1; i >= 0; i--)
        {
            if (Praises[i].OwnerId == entityId)
            {
                Praises.RemoveAt(i);
            }
        }

        for (int i = Events.Count - 1; i >= 0; i--)
        {
            var evt = Events[i];
            if (evt.PerceiverId == entityId || evt.AgentId == entityId || evt.PatientId == entityId)
            {
                Events.RemoveAt(i);
            }
        }

        for (int i = Rumors.Count - 1; i >= 0; i--)
        {
            var rumor = Rumors[i];
            if (rumor.SourceId == entityId || rumor.ListenerId == entityId || rumor.AgentId == entityId || rumor.PatientId == entityId)
            {
                Rumors.RemoveAt(i);
            }
        }

        RefreshStoredRumors();
        RebuildChart();
        RefreshGraph();
    }

    private void AddAction_Click(object sender, RoutedEventArgs e)
    {
        int actionId = _nextActionId++;
        _actions.SetEffect(new ActionId(actionId), 0f);
        Actions.Add(new ActionRow(_actions, actionId));
    }

    private void DeleteAction_Click(object sender, RoutedEventArgs e)
    {
        if (ActionGrid.SelectedItem is not ActionRow row)
        {
            return;
        }

        int actionId = row.ActionId;
        string message = $"Удалить действие {actionId}? Это затронет связанные оценки, события и слухи.";

        if (MessageBox.Show(message, "Подтверждение удаления", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        DeleteAction(actionId);
    }

    /// <summary>
    /// Удаляет действие из словаря эффектов и каскадно удаляет строки, которые на него ссылаются.
    /// </summary>
    private void DeleteAction(int actionId)
    {
        _actions.Remove(new ActionId(actionId));

        for (int i = Praises.Count - 1; i >= 0; i--)
        {
            if (Praises[i].ActionId == actionId)
            {
                Praises.RemoveAt(i);
            }
        }

        for (int i = Events.Count - 1; i >= 0; i--)
        {
            if (Events[i].ActionId == actionId)
            {
                Events.RemoveAt(i);
            }
        }

        for (int i = Rumors.Count - 1; i >= 0; i--)
        {
            if (Rumors[i].ActionId == actionId)
            {
                Rumors.RemoveAt(i);
            }
        }

        var row = Actions.FirstOrDefault(r => r.ActionId == actionId);
        if (row is not null)
        {
            Actions.Remove(row);
        }
    }

    private void AddEvent_Click(object sender, RoutedEventArgs e) => Events.Add(new EventRow());

    private void DeleteEvent_Click(object sender, RoutedEventArgs e)
    {
        if (EventGrid.SelectedItem is EventRow row)
        {
            Events.Remove(row);
        }
    }

    private void AddAttitude_Click(object sender, RoutedEventArgs e)
    {
        int ownerId = Npcs.Count > 0 ? Npcs[0].EntityId : 0;
        int placeholderTarget = Attitudes.Count == 0 ? -1 : Math.Min(-1, Attitudes.Min(r => r.TargetEntityId) - 1);
        Attitudes.Add(new AttitudeRow(_engine, ownerId, placeholderTarget, AttitudeWouldDuplicate));
    }

    private void DeleteAttitude_Click(object sender, RoutedEventArgs e)
    {
        if (AttitudeGrid.SelectedItem is AttitudeRow row)
        {
            Attitudes.Remove(row);
        }
    }

    private void AddPraise_Click(object sender, RoutedEventArgs e)
    {
        int ownerId = Npcs.Count > 0 ? Npcs[0].EntityId : 0;
        int actionId = Actions.Count > 0 ? Actions[0].ActionId : 0;
        Praises.Add(new PraiseRow(_engine, ownerId, actionId));
    }

    private void DeletePraise_Click(object sender, RoutedEventArgs e)
    {
        if (PraiseGrid.SelectedItem is PraiseRow row)
        {
            Praises.Remove(row);
        }
    }

    private void AddRumor_Click(object sender, RoutedEventArgs e)
    {
        int sourceId = Npcs.Count > 0 ? Npcs[0].EntityId : 0;
        int listenerId = Npcs.Count > 1 ? Npcs[1].EntityId : sourceId;

        // По умолчанию — тип «Действие» (основной сценарий): JSON знания сгенерируется
        // сам из выбранных Агент/Действие/Пациент (см. RumorRow.RegenerateActionKnowledgeJson).
        Rumors.Add(new RumorRow
        {
            SourceId = sourceId,
            ListenerId = listenerId,
            AgentId = sourceId,
            ActionId = Actions.Count > 0 ? Actions[0].ActionId : 0,
            PatientId = listenerId,
            Certainty = 1f,
            Time = 0f,
        });
    }

    private void DeleteRumor_Click(object sender, RoutedEventArgs e)
    {
        if (RumorGrid.SelectedItem is RumorRow row)
        {
            Rumors.Remove(row);
        }
    }

    private void RelayRumor_Click(object sender, RoutedEventArgs e)
    {
        CommitAllGridEdits();

        if (RumorGrid.SelectedItem is not RumorRow row)
        {
            MessageBox.Show("Выделите строку слуха для передачи.", "Передача слуха", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!row.TryBuildKnowledgeItem(out var item, out string error))
        {
            int rowNumber = Rumors.IndexOf(row) + 1;
            MessageBox.Show($"Строка {rowNumber}: {error}", "Ошибка в поле 'Знание'", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            // Передача = ретрансляция (certainty деградирует за хоп) + восприятие слуха как
            // события Ochs через PerceiveRumor. Метод возвращает флаг принятия, нужный для
            // сообщения «принят/отвергнут» (п. 3.2 задания).
            var parameters = new RumorParameters();
            var relayed = item!.ForRelay(row.SourceId, parameters.HopDecay, row.Time);
            bool accepted = _engine.PerceiveRumor(row.ListenerId, relayed, row.Time, parameters);

            MessageBox.Show(
                accepted
                    ? $"Слух принят (certainty после передачи: {relayed.Certainty:F2})"
                    : "Слух отвергнут (недостаточное доверие к источнику / вес знания).",
                "Результат передачи", MessageBoxButton.OK, MessageBoxImage.Information);

            if (accepted)
            {
                // Обновить панель принятых слухов: переключаем селектор на получателя,
                // чтобы результат передачи был виден сразу (SelectionChanged вызовет RefreshStoredRumors).
                var listenerRow = Npcs.FirstOrDefault(n => n.EntityId == row.ListenerId);
                if (listenerRow is not null && !ReferenceEquals(RumorNpcSelector.SelectedItem, listenerRow))
                {
                    RumorNpcSelector.SelectedItem = listenerRow;
                }
                else
                {
                    RefreshStoredRumors();
                }
            }
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(ex.Message, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RumorNpcSelector_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshStoredRumors();

    private void RefreshStoredRumors()
    {
        StoredRumors.Clear();
        if (RumorNpcSelector.SelectedItem is not NpcRow selected)
        {
            return;
        }

        foreach (var item in _engine.RumorsOf(selected.EntityId))
        {
            StoredRumors.Add(new StoredRumorItem(
                item.SourceId,
                item.Certainty,
                item.Time,
                RumorRow.FormatStoredKnowledge(item)));
        }
    }

    private void SaveSimulation_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "JSON files (*.json)|*.json",
            DefaultExt = "json",
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            CommitAllGridEdits();
            var eventSnapshots = Events
                .Select(e => new EventSnapshot(e.PerceiverId, e.AgentId, e.ActionId, e.PatientId, e.Dc, e.Time))
                .ToList();
            var json = SnapshotJson.Serialize(SnapshotMapper.Capture(_engine, eventSnapshots));
            File.WriteAllText(dialog.FileName, json);
            _currentFilePath = dialog.FileName;
            UpdateFileIndicator();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Ошибка сохранения: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void LoadSimulation_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*",
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            CommitAllGridEdits();
            var json = File.ReadAllText(dialog.FileName);
            var snapshot = SnapshotJson.Deserialize(json);
            var restored = SnapshotMapper.Restore(snapshot);

            _graph = restored.Graph;
            _actions = restored.Actions;
            _engine = restored.Engine;
            _currentFilePath = dialog.FileName;
            UpdateFileIndicator();

            RestoreCollectionsFromSnapshot(snapshot);

            // П. 5.5: после загрузки снапшота граф очищен (только узлы без рёбер);
            // события сценария восстановлены в таблицу, но автоматически не запускаются.
            RebuildChart();
            RefreshGraph();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Ошибка загрузки: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// Индикатор текущего файла снапшота (п. 5.1): имя файла и дата последнего изменения;
    /// «&lt;новая симуляция&gt;», если состояние ещё не сохранялось и не загружалось.
    /// </summary>
    private void UpdateFileIndicator()
    {
        if (_currentFilePath is null)
        {
            FileIndicatorText.Text = "Файл: <новая симуляция>";
            return;
        }

        string name = Path.GetFileName(_currentFilePath);
        string modified = File.GetLastWriteTime(_currentFilePath).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        FileIndicatorText.Text = $"Файл: {name} (изменён: {modified})";
    }

    /// <summary>
    /// «Файл → Новая симуляция» (п. 5.3): очищает все таблицы и пересоздаёт движок с нуля.
    /// </summary>
    private void NewSimulation_Click(object sender, RoutedEventArgs e)
    {
        Npcs.Clear();
        Actions.Clear();
        Events.Clear();
        Attitudes.Clear();
        Praises.Clear();
        Rumors.Clear();
        StoredRumors.Clear();
        _emotionSamples.Clear();

        _graph = new DeepGraph();
        _actions = new ActionDictionary();
        _engine = new SocialDynamicsEngine(_graph, _actions);
        _nextEntityId = 1;
        _nextActionId = 1;
        _currentFilePath = null;

        ResultsText.Text = string.Empty;
        ChartNpcSelector.SelectedItem = null;
        RumorNpcSelector.SelectedItem = null;
        RebuildChart();
        UpdateFileIndicator();
    }

    /// <summary>
    /// Пересоздаёт движок и граф с нуля (п. 5.2): сбрасывает эмоции, отношения, рёбра и принятые
    /// слухи, сохраняя конфигурацию из таблиц — NPC с личностью, словарь действий и субъективные
    /// оценки (attitude/praise), т.к. эти таблицы остаются на экране и обязаны соответствовать
    /// состоянию движка. Строки пересоздаются: старые NpcRow/AttitudeRow/PraiseRow ссылались бы
    /// на состояние прежнего движка и писали бы «в никуда».
    /// </summary>
    private void ResetEnginePreservingConfig()
    {
        var npcData = Npcs.Select(n => (n.EntityId, n.Extraversion, n.Neuroticism)).ToList();
        var actionData = Actions.Select(a => (a.ActionId, a.Effect)).ToList();
        var attitudeData = Attitudes.Select(a => (a.OwnerId, a.TargetEntityId, a.Attitude)).ToList();
        var praiseData = Praises.Select(p => (p.OwnerId, p.ActionId, p.Praise)).ToList();

        _graph = new DeepGraph();
        _actions = new ActionDictionary();
        _engine = new SocialDynamicsEngine(_graph, _actions);
        _emotionSamples.Clear();

        var npcIds = new HashSet<int>(npcData.Select(n => n.EntityId));

        Npcs.Clear();
        foreach (var (entityId, extraversion, neuroticism) in npcData)
        {
            var state = _engine.RegisterNpc(entityId);
            state.Personality = new Personality(extraversion, neuroticism);
            _graph.AddNode(new Node(entityId)); // без узла Perceive не найдёт узел и бросит исключение
            Npcs.Add(new NpcRow(state));
        }

        Actions.Clear();
        foreach (var (actionId, effect) in actionData)
        {
            _actions.SetEffect(new ActionId(actionId), effect);
            Actions.Add(new ActionRow(_actions, actionId));
        }

        Attitudes.Clear();
        foreach (var (ownerId, targetEntityId, attitude) in attitudeData)
        {
            if (!npcIds.Contains(ownerId))
            {
                continue; // владелец оценки отсутствует в таблице персонажей — восстановить некуда
            }

            _engine.GetState(ownerId).Appraisal.SetAttitude(targetEntityId, attitude);
            Attitudes.Add(new AttitudeRow(_engine, ownerId, targetEntityId, AttitudeWouldDuplicate));
        }

        Praises.Clear();
        foreach (var (ownerId, actionId, praise) in praiseData)
        {
            if (!npcIds.Contains(ownerId))
            {
                continue;
            }

            _engine.GetState(ownerId).Appraisal.SetPraise(new ActionId(actionId), praise);
            Praises.Add(new PraiseRow(_engine, ownerId, actionId));
        }

        StoredRumors.Clear();
    }

    private void RestoreCollectionsFromSnapshot(SimulationSnapshot snapshot)
    {
        Npcs.Clear();
        Actions.Clear();
        Events.Clear();
        Attitudes.Clear();
        Praises.Clear();
        Rumors.Clear();
        StoredRumors.Clear();
        _emotionSamples.Clear();

        foreach (var npc in snapshot.Npcs.OrderBy(n => n.EntityId))
        {
            var state = _engine.GetState(npc.EntityId);
            Npcs.Add(new NpcRow(state));
        }

        foreach (var action in snapshot.Actions.OrderBy(a => a.ActionId))
        {
            Actions.Add(new ActionRow(_actions, action.ActionId));
        }

        foreach (var npc in snapshot.Npcs)
        {
            var state = _engine.GetState(npc.EntityId);
            foreach (var attitude in npc.Attitudes)
            {
                Attitudes.Add(new AttitudeRow(_engine, npc.EntityId, attitude.TargetEntityId, AttitudeWouldDuplicate));
            }

            foreach (var praise in npc.Praises)
            {
                Praises.Add(new PraiseRow(_engine, npc.EntityId, praise.ActionId));
            }
        }

        // События сценария сохраняются в снапшоте (опционально, с версии 2).
        foreach (var evt in snapshot.Events ?? Array.Empty<EventSnapshot>())
        {
            Events.Add(new EventRow
            {
                PerceiverId = evt.PerceiverId,
                AgentId = evt.AgentId,
                ActionId = evt.ActionId,
                PatientId = evt.PatientId,
                Dc = evt.Dc,
                Time = evt.Time,
            });
        }

        // Исходящие слухи (таблица Rumors) не сохраняются; принятые слухи отображаются в панели NPC.

        _nextEntityId = snapshot.Npcs.Count > 0 ? snapshot.Npcs.Max(n => n.EntityId) + 1 : 1;
        _nextActionId = snapshot.Actions.Count > 0 ? snapshot.Actions.Max(a => a.ActionId) + 1 : 1;

        // П. 5.5: при восстановлении из снапшота блок «Результат» показывает нули,
        // а панель слухов очищена. Npcs уже заполнены, поэтому summary строится корректно.
        ResultsText.Text = BuildEmptyResultsSummary();
    }

    /// <summary>
    /// WPF DataGrid держит незавершённое редактирование строки открытым, пока пользователь не
    /// перейдёт на другую строку/элемент управления В ТОЙ ЖЕ вкладке (это вызывает CommitEdit).
    /// Переключение TabItem само по себе НЕ гарантирует commit — обнаружено вручную: если
    /// отредактировать 2+ ячейки одной строки (например, TargetEntityId и Attitude) и сразу
    /// переключиться на другую вкладку, WPF может отменить (CancelEdit), а не зафиксировать
    /// последнее изменение. Форсируем commit на всех гридах при каждом переключении вкладки.
    /// </summary>
    private void MainTabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        CommitAllGridEdits();
    }

    private void Window_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
    }

    /// <summary>
    /// AttitudeRow/PraiseRow имеют "перекрёстные" ячейки: Attitude/Praise читают значение по
    /// ключу, собранному из OwnerId+TargetEntityId (или OwnerId+ActionId) ДРУГИХ ячеек той же
    /// строки. Обнаружено вручную (см. TASK_fixes_round1.md, задача 1): если отредактировать
    /// TargetEntityId, а затем сразу Attitude на той же строке и уйти со вкладки, WPF DataGrid
    /// может не закрыть транзакцию редактирования строки полностью, и второе значение теряется
    /// (не долетает до модели) — воспроизводится и настоящим кликом мыши, это не баг автоматизации.
    /// Форсируем CommitEdit строки сразу после КАЖДОЙ ячейки (не дожидаясь ухода со строки/вкладки).
    /// Dispatcher.BeginInvoke — чтобы не вызывать CommitEdit реентрантно изнутри CellEditEnding.
    /// </summary>
    private void CrossFieldGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction != DataGridEditAction.Commit)
        {
            return;
        }

        var grid = (DataGrid)sender;
        Dispatcher.BeginInvoke(new Action(() => grid.CommitEdit(DataGridEditingUnit.Row, true)));
    }

    private void CommitAllGridEdits()
    {
        foreach (var grid in new[] { NpcGrid, ActionGrid, AttitudeGrid, PraiseGrid, EventGrid, RumorGrid })
        {
            grid.CommitEdit(DataGridEditingUnit.Cell, true);
            grid.CommitEdit(DataGridEditingUnit.Row, true);
        }
    }

    /// <summary>
    /// Задача 3 (раунд правок 2): единственное хранилище attitude — эта таблица (owner==target —
    /// это attitude "к себе"). Дубли по (OwnerId, TargetEntityId) запрещены при РЕДАКТИРОВАНИИ
    /// (см. AttitudeRow) — попытка увести строку на уже занятую пару откатывается.
    /// </summary>
    private bool AttitudeWouldDuplicate(AttitudeRow row, int ownerId, int targetId) =>
        Attitudes.Any(r => !ReferenceEquals(r, row) && r.OwnerId == ownerId && r.TargetEntityId == targetId);

    private void RunScenario_Click(object sender, RoutedEventArgs e) => RunScenario(reset: true);

    private void ContinueScenario_Click(object sender, RoutedEventArgs e) => RunScenario(reset: false);

    private void RunScenario(bool reset)
    {
        try
        {
            CommitAllGridEdits();

            if (reset)
            {
                // E1-W4: запуск сценария всегда идемпотентен — сбрасываем движок перед прогоном.
                ResetEnginePreservingConfig();
                _emotionSamples.Clear();
            }

            foreach (var row in Events.OrderBy(r => r.Time))
            {
                _engine.Perceive(
                    row.PerceiverId,
                    new GameEvent(row.AgentId, new ActionId(row.ActionId), row.PatientId, row.Dc),
                    row.Time);

                _emotionSamples.Add((row.PerceiverId, row.Time, _engine.GetState(row.PerceiverId).Emotions));
            }

            var sb = new StringBuilder(BuildResultsSummary());
            sb.AppendLine();
            sb.AppendLine(reset
                ? "[Запуск сценария: состояние сброшено перед прогоном]"
                : "[Продолжить: состояние накоплено поверх текущего]");
            ResultsText.Text = sb.ToString();

            if (ChartNpcSelector.SelectedItem is null && Npcs.Count > 0)
            {
                ChartNpcSelector.SelectedIndex = 0; // это само вызовет ChartNpcSelector_SelectionChanged
            }
            else
            {
                RebuildChart();
            }

            RefreshGraph();
        }
        catch (InvalidOperationException ex)
        {
            ResultsText.Text = $"Ошибка: {ex.Message}\n\n(проверьте, что все perceiverId/agentId/patientId — это EntityId уже добавленных персонажей)";
        }
    }

    private void ChartNpcSelector_SelectionChanged(object sender, SelectionChangedEventArgs e) => RebuildChart();

    /// <summary>
    /// Строит график эмоций выбранного персонажа во времени (рис. 9 статьи Ochs).
    /// Все 10 эмоций всегда отображаются; фон светло-серый, сетка белая, легенда горизонтальная внизу.
    /// </summary>
    private void RebuildChart()
    {
        if (ChartNpcSelector.SelectedItem is not NpcRow selected)
        {
            EmotionPlot.Model = new PlotModel { Title = "Сначала добавьте персонажа и запустите сценарий" };
            return;
        }

        var samples = _emotionSamples
            .Where(s => s.NpcId == selected.EntityId)
            .OrderBy(s => s.Time)
            .ToList();

        var model = new PlotModel
        {
            Title = $"Эмоции персонажа {selected.EntityId} во времени",
            PlotAreaBackground = OxyColor.FromRgb(0xE0, 0xE0, 0xE0),
            PlotAreaBorderColor = OxyColors.White,
        };

        model.Legends.Add(new Legend
        {
            LegendPosition = LegendPosition.BottomCenter,
            LegendOrientation = LegendOrientation.Horizontal,
            LegendPlacement = LegendPlacement.Outside,
        });

        model.Axes.Add(new LinearAxis
        {
            Position = AxisPosition.Bottom,
            Title = "Время",
            Minimum = 0,
            Maximum = samples.Count > 0 ? samples.Max(s => s.Time) : 1,
            MajorGridlineColor = OxyColors.White,
            MinorGridlineColor = OxyColors.White,
            MajorGridlineStyle = LineStyle.Solid,
            MinorGridlineStyle = LineStyle.Dot,
        });

        model.Axes.Add(new LinearAxis
        {
            Position = AxisPosition.Left,
            Title = "Интенсивность",
            Minimum = 0,
            Maximum = 1,
            MajorGridlineColor = OxyColors.White,
            MinorGridlineColor = OxyColors.White,
            MajorGridlineStyle = LineStyle.Solid,
            MinorGridlineStyle = LineStyle.Dot,
        });

        var emotionConfig = new Dictionary<EmotionKind, (OxyColor Color, MarkerType Marker)>
        {
            [EmotionKind.Joy] = (OxyColor.FromRgb(0x1F, 0x77, 0xB4), MarkerType.Circle),
            [EmotionKind.Distress] = (OxyColor.FromRgb(0xFF, 0x7F, 0x0E), MarkerType.Square),
            [EmotionKind.Hope] = (OxyColor.FromRgb(0x2C, 0xA0, 0x2C), MarkerType.Circle),
            [EmotionKind.Fear] = (OxyColor.FromRgb(0xD6, 0x27, 0x28), MarkerType.Square),
            [EmotionKind.Relief] = (OxyColor.FromRgb(0x94, 0x67, 0xBD), MarkerType.Square),
            [EmotionKind.Disappointment] = (OxyColor.FromRgb(0x8C, 0x56, 0x4B), MarkerType.Square),
            [EmotionKind.Pride] = (OxyColor.FromRgb(0xE3, 0x77, 0xC2), MarkerType.Circle),
            [EmotionKind.Shame] = (OxyColor.FromRgb(0x7F, 0x7F, 0x7F), MarkerType.Square),
            [EmotionKind.Admiration] = (OxyColor.FromRgb(0xBC, 0xBD, 0x22), MarkerType.Circle),
            [EmotionKind.Anger] = (OxyColor.FromRgb(0x17, 0xBE, 0xCF), MarkerType.Square),
        };

        foreach (var kind in Enum.GetValues<EmotionKind>())
        {
            var config = emotionConfig[kind];
            var series = new LineSeries
            {
                Title = kind.ToString().ToUpperInvariant(),
                Color = config.Color,
                MarkerType = config.Marker,
                MarkerFill = config.Color,
                MarkerStroke = OxyColors.White,
                MarkerStrokeThickness = 1,
                StrokeThickness = 2,
            };

            if (samples.Count == 0)
            {
                series.Points.Add(new DataPoint(0, 0));
            }
            else
            {
                foreach (var sample in samples)
                {
                    series.Points.Add(new DataPoint(sample.Time, sample.Emotions[kind]));
                }
            }

            model.Series.Add(series);
        }

        EmotionPlot.Model = model;
    }

    /// <summary>
    /// Строит сводку «Результат» с нулевыми эмоциями и без рёбер — состояние UI после загрузки
    /// снапшота (п. 5.5) или при пустом сценарии до первого прогона.
    /// </summary>
    private string BuildEmptyResultsSummary()
    {
        var sb = new StringBuilder();

        sb.AppendLine("Эмоции:");
        foreach (var npc in Npcs)
        {
            var emotions = Enum.GetValues<EmotionKind>()
                .Select(kind => string.Format(CultureInfo.InvariantCulture, "{0}=0.00", kind));
            sb.AppendLine($"  {npc.EntityId}: {string.Join(", ", emotions)}");
        }

        sb.AppendLine();
        sb.AppendLine("Отношения (SocialRelation по прямым рёбрам между добавленными персонажами):");

        return sb.ToString();
    }

    /// <summary>Строит MSAGL-граф из добавленных персонажей и прямых SocialRelation-рёбер между ними.</summary>
    private void RefreshGraph_Click(object sender, RoutedEventArgs e) => RefreshGraph();

    /// <summary>
    /// Обновляет визуализацию графа отношений: direct-рёбра (зелёные/красные) и indirect-рёбра
    /// (пунктирные серые, п. 4 задания). Может вызываться напрямую из кода, не только из обработчика.
    /// </summary>
    private void RefreshGraph()
    {
        if (!_graphViewerBound)
        {
            _graphViewer.BindToPanel(GraphHost);
            _graphViewerBound = true;
        }

        var graph = new Microsoft.Msagl.Drawing.Graph("relationships");

        foreach (var npc in Npcs)
        {
            graph.AddNode(npc.EntityId.ToString());
        }

        foreach (var from in Npcs)
        {
            foreach (var to in Npcs)
            {
                if (from.EntityId == to.EntityId)
                {
                    continue;
                }

                var fromNode = _graph.GetNode(from.EntityId);
                var toNode = _graph.GetNode(to.EntityId);
                if (fromNode is null || toNode is null)
                {
                    continue;
                }

                if (_graph.GetEdge<SocialRelation>(fromNode, toNode)?.Relationship is SocialRelation relation)
                {
                    var edge = graph.AddEdge(from.EntityId.ToString(), to.EntityId.ToString());
                    edge.LabelText = $"liking={relation.Liking:F2}, dominance={relation.Dominance:F2}, " +
                                     $"familiarity={relation.Familiarity:F2}, solidarity={relation.Solidarity:F2}";
                    edge.Attr.Color = relation.Liking >= 0
                        ? Microsoft.Msagl.Drawing.Color.Green
                        : Microsoft.Msagl.Drawing.Color.Red;
                }
            }
        }

        // Indirect-рёбра (ownerId != fromId, п. 4 задания): знания узлов о чужих парах —
        // пунктирная серая линия, чтобы отличать от direct с первого взгляда.
        foreach (var owner in Npcs)
        {
            var ownerNode = _graph.GetNode(owner.EntityId);
            if (ownerNode is null)
            {
                continue;
            }

            foreach (var indirect in _graph.GetIndirectEdges(ownerNode))
            {
                int fromId = indirect.From.EntityId;
                int toId = indirect.To.EntityId;

                var edge = graph.AddEdge(fromId.ToString(), toId.ToString());
                edge.Attr.Color = Microsoft.Msagl.Drawing.Color.Gray;
                edge.Attr.AddStyle(Microsoft.Msagl.Drawing.Style.Dashed);

                // Certainty — из хранилища слухов владельца, если соответствующий слух есть.
                var rumor = _engine.RumorsOf(owner.EntityId).FirstOrDefault(r =>
                    r.FromId == fromId &&
                    r.ToId == toId &&
                    r.Relationship.GetType() == indirect.Relationship.GetType());

                edge.LabelText = rumor is not null
                    ? $"знание {owner.EntityId}: {fromId}→{toId}, certainty={rumor.Certainty:F2}"
                    : $"знание {owner.EntityId}: {fromId}→{toId}";
            }
        }

        _graphViewer.Graph = graph;
    }

    private string BuildResultsSummary()
    {
        var sb = new StringBuilder();

        sb.AppendLine("Эмоции:");
        foreach (var npc in Npcs)
        {
            var state = _engine.GetState(npc.EntityId);
            var emotions = Enum.GetValues<EmotionKind>()
                .Select(kind => string.Format(CultureInfo.InvariantCulture, "{0}={1:F2}", kind, state.Emotions[kind]));
            sb.AppendLine($"  {npc.EntityId}: {string.Join(", ", emotions)}");
        }

        sb.AppendLine();
        sb.AppendLine("Отношения (SocialRelation по прямым рёбрам между добавленными персонажами):");
        foreach (var from in Npcs)
        {
            foreach (var to in Npcs)
            {
                if (from.EntityId == to.EntityId)
                {
                    continue;
                }

                var fromNode = _graph.GetNode(from.EntityId);
                var toNode = _graph.GetNode(to.EntityId);
                if (fromNode is null || toNode is null)
                {
                    continue;
                }

                if (_graph.GetEdge<SocialRelation>(fromNode, toNode)?.Relationship is SocialRelation relation)
                {
                    sb.AppendLine(
                        $"  {from.EntityId}->{to.EntityId}: liking={relation.Liking:F2} dominance={relation.Dominance:F2} " +
                        $"familiarity={relation.Familiarity:F2} solidarity={relation.Solidarity:F2}");
                }
            }
        }

        return sb.ToString();
    }
}
