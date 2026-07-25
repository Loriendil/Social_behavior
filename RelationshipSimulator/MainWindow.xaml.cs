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

        // API ядра не предоставляет удаление NPC из движка, поэтому удаляем только из UI-графа.
        var node = _graph.GetNode(row.EntityId);
        if (node is not null)
        {
            _graph.RemoveNode(node);
        }

        Npcs.Remove(row);
    }

    private void AddAction_Click(object sender, RoutedEventArgs e)
    {
        int actionId = _nextActionId++;
        _actions.SetEffect(new ActionId(actionId), 0f);
        Actions.Add(new ActionRow(_actions, actionId));
    }

    private void DeleteAction_Click(object sender, RoutedEventArgs e)
    {
        if (ActionGrid.SelectedItem is ActionRow row)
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
        Rumors.Add(new RumorRow
        {
            SourceId = sourceId,
            ListenerId = listenerId,
            Knowledge = "{\"fromId\":1,\"toId\":2,\"relationship\":{\"type\":\"SocialRelation\",\"liking\":0.0,\"dominance\":0.0,\"familiarity\":0.0,\"solidarity\":0.0}}",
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
            MessageBox.Show(error, "Ошибка в поле 'Знание'", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            bool accepted = _engine.RelayRumor(row.SourceId, row.ListenerId, item!, row.Time);
            string message = accepted
                ? $"Слух принят NPC {row.ListenerId}."
                : $"Слух отвергнут NPC {row.ListenerId}.";
            MessageBox.Show(message, "Результат передачи", MessageBoxButton.OK, MessageBoxImage.Information);

            if (RumorNpcSelector.SelectedItem is NpcRow selected && selected.EntityId == row.ListenerId)
            {
                RefreshStoredRumors();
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
            var json = SnapshotJson.Serialize(SnapshotMapper.Capture(_engine));
            File.WriteAllText(dialog.FileName, json);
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

            RestoreCollectionsFromSnapshot(snapshot);
            ResultsText.Text = BuildResultsSummary();

            if (Npcs.Count > 0)
            {
                ChartNpcSelector.SelectedIndex = 0;
                RumorNpcSelector.SelectedIndex = 0;
                RefreshStoredRumors();
            }
            else
            {
                RebuildChart();
                RefreshStoredRumors();
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Ошибка загрузки: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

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

        // События сценария не сохраняются в снапшоте, поэтому таблица Events остаётся пустой.
        // Исходящие слухи (таблица Rumors) тоже не сохраняются; принятые слухи отображаются в панели NPC.

        _nextEntityId = snapshot.Npcs.Count > 0 ? snapshot.Npcs.Max(n => n.EntityId) + 1 : 1;
        _nextActionId = snapshot.Actions.Count > 0 ? snapshot.Actions.Max(a => a.ActionId) + 1 : 1;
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

    private void RunScenario_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            CommitAllGridEdits();
            _emotionSamples.Clear();
            foreach (var row in Events.OrderBy(r => r.Time))
            {
                _engine.Perceive(
                    row.PerceiverId,
                    new GameEvent(row.AgentId, new ActionId(row.ActionId), row.PatientId, row.Dc),
                    row.Time);

                _emotionSamples.Add((row.PerceiverId, row.Time, _engine.GetState(row.PerceiverId).Emotions));
            }

            ResultsText.Text = BuildResultsSummary();

            if (ChartNpcSelector.SelectedItem is null && Npcs.Count > 0)
            {
                ChartNpcSelector.SelectedIndex = 0; // это само вызовет ChartNpcSelector_SelectionChanged
            }
            else
            {
                RebuildChart();
            }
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

    /// <summary>Строит MSAGL-граф из добавленных персонажей и прямых SocialRelation-рёбер между ними.</summary>
    private void RefreshGraph_Click(object sender, RoutedEventArgs e)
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
