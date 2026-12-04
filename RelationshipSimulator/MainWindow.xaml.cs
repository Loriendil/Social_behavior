using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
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
    private readonly SimulationSession _session = new();
    private readonly GraphViewer _graphViewer = new();
    private bool _graphViewerBound;

    /// <summary>
    /// Признак устаревания результата прогона (TASK_initial_relations_ui.md, шаг 5): выставляется
    /// при любом изменении входных данных (состав персонажей, действия, субъективные оценки,
    /// начальные отношения, события, слухи), снимается после успешного пересчёта. Вкладки
    /// «Граф отношений» и «Графики эмоций» перед отрисовкой пересчитывают сценарий, если флаг
    /// выставлен: процессорное время не тратится на то, чего никто не смотрит, но показанное
    /// всегда посчитано из введённого (двенадцать правок подряд дадут один пересчёт при переходе
    /// на вкладку графа, а если на неё не переходить — ни одного). Это верно, пока прогон дёшев:
    /// при сценариях в тысячи событий правильным решением станет явная кнопка пересчёта
    /// с видимой пометкой устаревания.
    /// </summary>
    private bool _resultsStale = true;

    /// <summary>
    /// Признак того, что отложенный пересчёт уже поставлен в очередь диспетчера, но ещё не
    /// выполнен (см. <see cref="MainTabControl_SelectionChanged"/>). Не даёт повторным
    /// переключениям вкладок поставить несколько прогонов подряд; снимается при выполнении
    /// отложенного вызова.
    /// </summary>
    private bool _recalcScheduled;

    /// <summary>Помечает результат прогона устаревшим (см. <see cref="_resultsStale"/>).</summary>
    private void MarkResultsStale() => _resultsStale = true;

    /// <summary>
    /// Ошибка последнего прогона сценария, либо null после успешного. Показывается на месте
    /// графика эмоций: replay по накопленным событиям при невалидной последней правке
    /// недоступен, и пользователь обязан видеть причину, а не пустой график (§5.1.4).
    /// </summary>
    private string? _lastRunError;

    /// <summary>
    /// Доступ к модельной сессии для тестов (E5-W1): вместо рефлексии по приватным _engine/_graph/
    /// _actions тесты читают window.Session.Engine/Graph/Actions напрямую.
    /// </summary>
    public SimulationSession Session => _session;

    // Удобные алиасы к сессионным объектам (для краткости в обработчиках и графиках).
    private DeepGraph _graph => _session.Graph;
    private ActionDictionary _actions => _session.Actions;
    private SocialDynamicsEngine _engine => _session.Engine;

    public ObservableCollection<NpcRow> Npcs { get; } = new();

    /// <summary>
    /// Объекты вкладки «Объекты» (этап B, ветвь Attraction): не-NPC узлы графа без состояния
    /// модели. Таблица — только идентификаторы; attitude к ним задаётся на вкладке
    /// «Субъективные оценки», встреча — шагом ObjectPerception на вкладке «Сценарий».
    /// </summary>
    public ObservableCollection<ObjectRow> Objects { get; } = new();

    public ObservableCollection<ActionRow> Actions { get; } = new();

    public ObservableCollection<EventRow> Events { get; } = new();

    public ObservableCollection<AttitudeRow> Attitudes { get; } = new();

    public ObservableCollection<PraiseRow> Praises { get; } = new();

    /// <summary>
    /// Фоновая заслуженность (этап C, Fortunes-of-others): Merit владельца к цели-NPC.
    /// В отличие от Attitudes, цель — только NPC (без объектов и служебных идентификаторов);
    /// общий TargetOptions не используется — комбобоксы колонки «Цель (NPC)» привязаны к Npcs.
    /// </summary>
    public ObservableCollection<MeritRow> Merits { get; } = new();

    public ObservableCollection<InitialRelationRow> InitialRelations { get; } = new();

    public ObservableCollection<RumorRow> Rumors { get; } = new();

    public ObservableCollection<StoredRumorItem> StoredRumors { get; } = new();

    /// <summary>
    /// Варианты агента для комбобоксов событий и слухов-действий: специальные значения
    /// <see cref="GameEvent.NoAgent"/> и <see cref="GameEvent.UnknownAgent"/> плюс все NPC.
    /// </summary>
    public ObservableCollection<AgentOption> AgentOptions { get; } = new();

    /// <summary>
    /// Общий список целей для комбобоксов (этап B): NPC + объекты с пометкой «(объект)».
    /// Используется колонками «Цель» (AttitudeGrid.TargetEntityId), «Объект»
    /// (EventGrid.PatientId) и «Пациент» (RumorGrid.PatientId) — attitude к не-NPC сущности
    /// и встреча с ней (ObjectPerception) требуют выбирать не только персонажей.
    /// </summary>
    public ObservableCollection<TargetOption> TargetOptions { get; } = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;

        RebuildAgentOptions();
        RebuildTargetOptions();
        UpdateFileIndicator();

        // Устаревание результата (шаг 5): структурные изменения входных таблиц ловим по
        // CollectionChanged, правки ячеек — по CellEditEnding гридов. Пороги эмоций в UI
        // не редактируются, поэтому отдельного источника для них нет.
        Npcs.CollectionChanged += (_, _) => MarkResultsStale();
        Objects.CollectionChanged += (_, _) => MarkResultsStale();
        Actions.CollectionChanged += (_, _) => MarkResultsStale();
        Events.CollectionChanged += (_, _) => MarkResultsStale();
        Attitudes.CollectionChanged += (_, _) => MarkResultsStale();
        Praises.CollectionChanged += (_, _) => MarkResultsStale();
        Merits.CollectionChanged += (_, _) => MarkResultsStale();
        InitialRelations.CollectionChanged += (_, _) => MarkResultsStale();
        Rumors.CollectionChanged += (_, _) => MarkResultsStale();

        foreach (var grid in AllEditableGrids())
        {
            grid.CellEditEnding += (_, _) => MarkResultsStale();
        }
    }

    /// <summary>Все редактируемые гриды окна — единый список для CommitAllGridEdits и подписки на правки.</summary>
    private IEnumerable<DataGrid> AllEditableGrids() =>
        new[] { NpcGrid, ActionGrid, AttitudeGrid, PraiseGrid, MeritGrid, InitialRelationGrid, EventGrid, RumorGrid };

    /// <summary>Перестраивает <see cref="AgentOptions"/> при изменении списка NPC.</summary>
    private void RebuildAgentOptions()
    {
        var options = new List<AgentOption>
        {
            new(GameEvent.NoAgent, "Нет агента"),
            new(GameEvent.UnknownAgent, "Неизвестно"),
        };
        options.AddRange(Npcs.Select(n => new AgentOption(n.EntityId, n.EntityId.ToString(CultureInfo.InvariantCulture))));

        // R6-A2: обновление на месте — пересборка коллекции через Clear() обнуляла
        // колонку «Агент» (ComboBox в CellTemplate терял SelectedItem).
        SyncRows(AgentOptions, options, o => o.Id, o => o.Id, o => o, (_, _) => { });
    }

    /// <summary>
    /// Перестраивает общий список целей <see cref="TargetOptions"/> (этап B) при изменении
    /// состава персонажей или объектов: сначала NPC, затем объекты с пометкой «(объект)»,
    /// чтобы не-NPC цель была отличима от персонажа в комбобоксе. Обновление на месте
    /// через <see cref="SyncRows"/> — как у <see cref="RebuildAgentOptions"/> (R5-A1/R6-A2:
    /// Clear() ломает выделение ComboBox в CellTemplate).
    /// </summary>
    private void RebuildTargetOptions()
    {
        var options = Npcs
            .Select(n => new TargetOption(n.EntityId, n.EntityId.ToString(CultureInfo.InvariantCulture)))
            .Concat(Objects.Select(o => new TargetOption(o.EntityId, FormatObjectDisplay(o.EntityId))))
            .ToList();

        SyncRows(TargetOptions, options, o => o.Id, o => o.Id, o => o, (_, _) => { });
    }

    /// <summary>Отображение объекта в общем списке целей — с явной пометкой не-NPC сущности (§2.2 задания этапа B).</summary>
    private static string FormatObjectDisplay(int entityId) =>
        entityId.ToString(CultureInfo.InvariantCulture) + " (объект)";

    /// <summary>
    /// Обновляет коллекцию строк на месте, сохраняя существующие экземпляры по ключу.
    /// Clear() + Add() недопустим: ComboBox в CellTemplate теряет SelectedItem при очистке
    /// ItemsSource и записывает null в целочисленное свойство модели (регрессия R5-A1, R6-A2).
    /// </summary>
    private static void SyncRows<TRow, TConfig, TKey>(
        ObservableCollection<TRow> rows,
        IReadOnlyList<TConfig> configs,
        Func<TRow, TKey> rowKey,
        Func<TConfig, TKey> configKey,
        Func<TConfig, TRow> create,
        Action<TRow, TConfig> rebind)
        where TKey : notnull
    {
        var configKeys = new HashSet<TKey>(configs.Select(configKey));
        for (int i = rows.Count - 1; i >= 0; i--)
        {
            if (!configKeys.Contains(rowKey(rows[i])))
            {
                rows.RemoveAt(i);
            }
        }

        // Очереди на случай дублей ключа в строках: каждый экземпляр сопоставляется
        // не более одному конфигу, иначе дубль накапливал бы новые строки при каждом сбросе.
        var unmatched = rows.GroupBy(rowKey).ToDictionary(g => g.Key, g => new Queue<TRow>(g));
        foreach (var config in configs)
        {
            if (unmatched.TryGetValue(configKey(config), out var queue) && queue.Count > 0)
            {
                rebind(queue.Dequeue(), config);
            }
            else
            {
                rows.Add(create(config));
            }
        }
    }

    private void AddNpc_Click(object sender, RoutedEventArgs e)
    {
        int entityId = _session.AddNpc();
        Npcs.Add(new NpcRow(_engine.GetState(entityId)));
        RebuildAgentOptions();
        RebuildTargetOptions();
        RebuildInitialRelationRows();
    }

    /// <summary>
    /// Полностью пересобирает список строк начальных отношений из состава персонажей: все
    /// упорядоченные пары (from ≠ to), отсортированные по FromId, затем по ToId. Данные при этом
    /// не теряются: строки — представление над рёбрами графа, а рёбра не трогаются. Вызывается
    /// при любом изменении состава персонажей и при загрузке снапшота.
    /// </summary>
    private void RebuildInitialRelationRows()
    {
        var ids = Npcs.Select(n => n.EntityId).OrderBy(id => id).ToList();

        InitialRelations.Clear();
        foreach (int fromId in ids)
        {
            foreach (int toId in ids)
            {
                if (fromId == toId)
                {
                    continue; // пар «сам к себе» в таблице нет по построению
                }

                InitialRelations.Add(new InitialRelationRow(_engine, fromId, toId));
            }
        }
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
            Merits.Count(r => r.OwnerId == id || r.TargetEntityId == id) +
            InitialRelations.Count(r => r.FromId == id || r.ToId == id) +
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
        // Перед удалением убираем рёбра с участием удаляемого персонажа в обе стороны (шаг 2):
        // повторное появление того же EntityId позже старых значений не воскресит —
        // рёбра удалены вместе с персонажем.
        foreach (var other in Npcs)
        {
            if (other.EntityId != entityId)
            {
                _engine.RemoveRelation(entityId, other.EntityId);
                _engine.RemoveRelation(other.EntityId, entityId);
            }
        }

        _session.RemoveNpc(entityId);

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

        // Этап C: строки merit с участием удалённого (владелец или цель). Записи в Appraisal
        // остальных владельцев уже вычищены каскадом движка (RemoveEntityReferences →
        // RemoveMerit) — UI только убирает строки и не воскрешает записи.
        for (int i = Merits.Count - 1; i >= 0; i--)
        {
            var merit = Merits[i];
            if (merit.OwnerId == entityId || merit.TargetEntityId == entityId)
            {
                Merits.RemoveAt(i);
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
        RebuildAgentOptions();
        RebuildTargetOptions();
        RebuildInitialRelationRows();
        RebuildChart();
        RefreshGraph();
    }

    private void AddObject_Click(object sender, RoutedEventArgs e)
    {
        // Session.AddObject выдаёт следующий свободный EntityId единого пространства с NPC
        // и добавляет узел графа БЕЗ регистрации в движке (у объекта нет состояния модели).
        int entityId = _session.AddObject();
        Objects.Add(new ObjectRow(entityId));
        RebuildTargetOptions();
    }

    private void DeleteObject_Click(object sender, RoutedEventArgs e)
    {
        if (ObjectGrid.SelectedItem is not ObjectRow row)
        {
            return;
        }

        int id = row.EntityId;
        int affectedRows =
            Attitudes.Count(r => r.TargetEntityId == id) +
            Events.Count(r => r.PerceiverId == id || r.AgentId == id || r.PatientId == id) +
            Rumors.Count(r => r.AgentId == id || r.PatientId == id);

        string message = affectedRows > 0
            ? $"Удалить объект {id}? Это затронет {affectedRows} строк в других таблицах (оценки, события, слухи)."
            : $"Удалить объект {id}?";

        if (MessageBox.Show(message, "Подтверждение удаления", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        DeleteObject(id);
    }

    /// <summary>
    /// Удаляет объект из графа/движка (каскад рёбер и записей знаний — в Engine.RemoveObject)
    /// и из всех UI-коллекций, ссылающихся на него: строки-цели attitude, шаги сценария
    /// (воспринимающий/агент/пациент — после удаления узла они невалидны) и исходящие слухи
    /// с его участием. Начальные отношения не затрагиваются: таблица — только про пары NPC.
    /// </summary>
    private void DeleteObject(int entityId)
    {
        _session.RemoveObject(entityId);

        var row = Objects.FirstOrDefault(r => r.EntityId == entityId);
        if (row is not null)
        {
            Objects.Remove(row);
        }

        for (int i = Attitudes.Count - 1; i >= 0; i--)
        {
            if (Attitudes[i].TargetEntityId == entityId)
            {
                Attitudes.RemoveAt(i);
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
            if (rumor.AgentId == entityId || rumor.PatientId == entityId)
            {
                Rumors.RemoveAt(i);
            }
        }

        // Знания остальных владельцев о парах с объектом вычищены каскадом движка —
        // панель принятых слухов обязана это отразить.
        RefreshStoredRumors();
        RebuildTargetOptions();
        RebuildChart();
        RefreshGraph();
    }

    private void AddAction_Click(object sender, RoutedEventArgs e)
    {
        int actionId = _session.AddAction();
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
        _session.RemoveAction(actionId);

        for (int i = Praises.Count - 1; i >= 0; i--)
        {
            if (Praises[i].ActionId == actionId)
            {
                Praises[i].RemoveOwnedPraise();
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

    private void AddEvent_Click(object sender, RoutedEventArgs e)
    {
        // Валидный явный default (§5.1.5): агент новой строки — первый NPC (или NoAgent,
        // если персонажей ещё нет), а не несуществующий 0, который раньше молча создавал
        // узел 0 в графе.
        int defaultAgent = Npcs.Count > 0 ? Npcs[0].EntityId : GameEvent.NoAgent;
        int defaultParticipant = Npcs.Count > 0 ? Npcs[0].EntityId : 0;
        Events.Add(new EventRow
        {
            PerceiverId = defaultParticipant,
            AgentId = defaultAgent,
            PatientId = defaultParticipant,
        });
    }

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
        Attitudes.Add(new AttitudeRow(_engine, ownerId, 0, AttitudeWouldDuplicate));
    }

    private void DeleteAttitude_Click(object sender, RoutedEventArgs e)
    {
        if (AttitudeGrid.SelectedItem is AttitudeRow row)
        {
            // C6 аудита: удаление строки должно удалять и запись из Appraisal владельца —
            // иначе удалённая оценка продолжает работать и воскресает после save/load.
            row.RemoveOwnedAttitude();
            Attitudes.Remove(row);
        }
    }

    private void AddPraise_Click(object sender, RoutedEventArgs e)
    {
        if (!TryAddFreePraiseRow())
        {
            ShowError("Свободных пар (владелец, действие) не осталось: строка praise не добавлена.");
        }
    }

    /// <summary>
    /// Добавляет строку praise на первую свободную пару (владелец, действие) в порядке
    /// перебора владельцев, затем действий. Строка, пришедшая на занятый ключ, читала бы
    /// чужую запись через геттер Praise и могла стереть её при смене ключа, поэтому
    /// ключ по умолчанию обязан быть свободным. Возвращает false, если свободных пар нет
    /// (в том числе при пустом списке персонажей или действий — пар тогда просто нет).
    /// </summary>
    private bool TryAddFreePraiseRow()
    {
        foreach (var npc in Npcs)
        {
            foreach (var action in Actions)
            {
                if (!Praises.Any(r => r.OwnerId == npc.EntityId && r.ActionId == action.ActionId))
                {
                    Praises.Add(new PraiseRow(_engine, npc.EntityId, action.ActionId, PraiseWouldDuplicate));
                    return true;
                }
            }
        }

        return false;
    }

    private void DeletePraise_Click(object sender, RoutedEventArgs e)
    {
        if (PraiseGrid.SelectedItem is PraiseRow row)
        {
            row.RemoveOwnedPraise(); // C6: очистка записи в Appraisal, не только строки
            Praises.Remove(row);
        }
    }

    private void AddMerit_Click(object sender, RoutedEventArgs e)
    {
        // Этап C: как у praise — новая строка обязана получить свободную пару, иначе она
        // читала бы чужую запись через геттер Merit и могла стереть её при смене ключа.
        if (!TryAddFreeMeritRow())
        {
            ShowError("Свободных пар (владелец, цель) не осталось: строка merit не добавлена. Добавьте персонажа или удалите существующую строку.");
        }
    }

    /// <summary>
    /// Добавляет строку merit на первую свободную пару (владелец, цель) в порядке перебора
    /// владельцев, затем целей (обе — NPC; пара владельца с самим собой допускается — как
    /// attitude «к себе»). Возвращает false, если свободных пар нет (в том числе при пустом
    /// списке персонажей — пар тогда просто нет).
    /// </summary>
    private bool TryAddFreeMeritRow()
    {
        foreach (var owner in Npcs)
        {
            foreach (var target in Npcs)
            {
                if (!Merits.Any(r => r.OwnerId == owner.EntityId && r.TargetEntityId == target.EntityId))
                {
                    Merits.Add(new MeritRow(_engine, owner.EntityId, target.EntityId, MeritWouldDuplicate));
                    return true;
                }
            }
        }

        return false;
    }

    private void DeleteMerit_Click(object sender, RoutedEventArgs e)
    {
        if (MeritGrid.SelectedItem is MeritRow row)
        {
            // C6 (по образцу attitude/praise): удаление строки удаляет и запись из Appraisal
            // владельца — иначе удалённая заслуженность продолжала бы работать и воскресла
            // бы после save/load.
            row.RemoveOwnedMerit();
            Merits.Remove(row);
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
            ShowError($"Строка {rowNumber}: {error}");
            return;
        }

        try
        {
            // E6-W11: передача и восприятие слуха как события Ochs — одна атомарная операция
            // ядра. R5-B1: итоговая уверенность читается из хранилища получателя через
            // Session.RelayRumor — UI не пересчитывает деградацию самостоятельно.
            bool relayOk = _session.RelayRumor(
                row.SourceId, row.ListenerId, item!, row.Time, out bool accepted, out float? resultingCertainty);

            // R6-B2: панель знаний переключается на получателя — это видно в заголовке панели
            // и явно называется в диалоге результата, иначе пользователь принимает деградированную
            // уверенность получателя за падение уверенности источника.
            var listenerRow = Npcs.FirstOrDefault(n => n.EntityId == row.ListenerId);
            bool willSwitchPanel = accepted && listenerRow is not null
                && !ReferenceEquals(RumorNpcSelector.SelectedItem, listenerRow);

            MessageBox.Show(
                BuildRelayResultMessage(relayOk, accepted, item!.Certainty, resultingCertainty,
                    willSwitchPanel ? row.ListenerId : null),
                "Результат передачи", MessageBoxButton.OK, MessageBoxImage.Information);

            if (accepted)
            {
                // Обновить панель принятых слухов: переключаем селектор на получателя,
                // чтобы результат передачи был виден сразу (SelectionChanged вызовет RefreshStoredRumors).
                if (willSwitchPanel)
                {
                    RumorNpcSelector.SelectedItem = listenerRow;
                }
                else
                {
                    RefreshStoredRumors();
                }
            }
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    /// <summary>
    /// Текст диалога результата передачи слуха (R6-B2): при принятии со сменой панели знаний
    /// переключение упоминается явно (<paramref name="panelSwitchedToId"/>), иначе пользователь
    /// мог принять уверенность получателя за деградацию уверенности источника.
    /// </summary>
    internal static string BuildRelayResultMessage(
        bool relayOk, bool accepted, float initialCertainty, float? resultingCertainty, int? panelSwitchedToId)
    {
        if (!relayOk)
        {
            return "Слух не может быть передан: источник не владеет этим знанием. Нажмите «Заложить знание источнику», если источник знает об этом из первых рук.";
        }

        if (!accepted)
        {
            return $"Слух отвергнут (недостаточное доверие к источнику / вес знания). Исходная уверенность: {initialCertainty:F2}.";
        }

        // Г4: итоговая уверенность может быть недоступна (null), если принятая запись
        // уже вытеснена из хранилища получателя лимитом слухов (EvictOldestRumorsIfNeeded
        // удаляет записи с наименьшим временем — в том числе только что принятую, если её
        // время меньше времени уже хранящихся). Текст обязан это объяснять, а не показывать
        // пустое число.
        string message = resultingCertainty is float resulting
            ? $"Слух принят. Исходная уверенность: {initialCertainty:F2}, итоговая: {resulting:F2}."
            : $"Слух принят. Исходная уверенность: {initialCertainty:F2}. Итоговая уверенность недоступна: запись не найдена в хранилище получателя (возможно, вытеснена по лимиту слухов).";
        if (panelSwitchedToId is int switchedTo)
        {
            message += $" Панель знаний переключена на персонажа {switchedTo}.";
        }

        return message;
    }

    private void RumorNpcSelector_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshStoredRumors();

    /// <summary>
    /// «Заложить знание источнику» (R5-A2): кладёт знание выделенной строки напрямую
    /// источнику, минуя передачу. Без этого первая передача невозможна: RelayAndPerceive
    /// требует, чтобы источник уже владел знанием (ADR-006).
    /// </summary>
    private void SeedKnowledge_Click(object sender, RoutedEventArgs e)
    {
        CommitAllGridEdits();

        if (RumorGrid.SelectedItem is not RumorRow row)
        {
            MessageBox.Show("Выделите строку слуха, знание которой закладывается источнику.", "Закладка знания", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!row.TryBuildKnowledgeItem(out var item, out string error))
        {
            int rowNumber = Rumors.IndexOf(row) + 1;
            ShowError($"Строка {rowNumber}: {error}");
            return;
        }

        try
        {
            if (!_session.SeedKnowledge(row.SourceId, item!, row.Time))
            {
                ShowError("Знание не заложено: источник не зарегистрирован или знание не принято (нулевая уверенность).");
                return;
            }

            // Обновить панель принятых слухов: переключаем селектор на источника,
            // чтобы результат закладки был виден сразу.
            var sourceRow = Npcs.FirstOrDefault(n => n.EntityId == row.SourceId);
            if (sourceRow is not null && !ReferenceEquals(RumorNpcSelector.SelectedItem, sourceRow))
            {
                RumorNpcSelector.SelectedItem = sourceRow;
            }
            else
            {
                RefreshStoredRumors();
            }
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    private void RefreshStoredRumors()
    {
        // R6-B2: заголовок панели динамический — смена контекста видна в самом заметном месте.
        RumorPanelHeader.Text = RumorNpcSelector.SelectedItem is NpcRow selectedRow
            ? $"Знания персонажа {selectedRow.EntityId}:"
            : "Знания персонажа (не выбран):";

        StoredRumors.Clear();
        if (RumorNpcSelector.SelectedItem is not NpcRow selected)
        {
            return;
        }

        foreach (var item in _engine.RumorsOf(selected.EntityId))
        {
            // R6-A1: после появления знания очевидца в панели оба вида записей — различаем их:
            // «из первых рук» (источник — сам владелец), иначе «пересказ от N».
            string kind = item.SourceId == selected.EntityId
                ? "из первых рук"
                : $"пересказ от {item.SourceId}";
            StoredRumors.Add(new StoredRumorItem(
                item.SourceId,
                item.Certainty,
                item.Time,
                kind,
                RumorRow.FormatStoredKnowledge(item)));
        }
    }

    private async void SaveSimulation_Click(object sender, RoutedEventArgs e)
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
            await _session.SaveToAsync(dialog.FileName, Events);
            UpdateFileIndicator();
        }
        catch (Exception ex)
        {
            ShowError($"Ошибка сохранения: {ex.Message}");
        }
    }

    private async void LoadSimulation_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*",
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        CommitAllGridEdits();
        // LoadFromAsync транзакционен (E5-W5): при ошибке состояние Session не меняется.
        try
        {
            var result = await _session.LoadFromAsync(dialog.FileName);
            if (!result.Success)
            {
                ShowError(result.Error ?? "Неизвестная ошибка");
                return;
            }

            UpdateFileIndicator();
            RestoreCollectionsFromSnapshot(result.Snapshot!, result.Events);

            // П. 5.5: после загрузки снапшота граф очищен (только узлы без рёбер);
            // события сценария восстановлены в таблицу, но автоматически не запускаются.
            RebuildChart();
            RefreshGraph();
        }
        catch (Exception ex)
        {
            ShowError($"Ошибка загрузки: {ex.Message}");
        }
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>Единообразное сообщение об ошибке в UI.</summary>
    private static void ShowError(string message) =>
        MessageBox.Show(message, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);

    /// <summary>
    /// Индикатор текущего файла снапшота (п. 5.1): имя файла и дата последнего изменения;
    /// «&lt;новая симуляция&gt;», если состояние ещё не сохранялось и не загружалось.
    /// </summary>
    private void UpdateFileIndicator()
    {
        string? currentFilePath = _session.CurrentFilePath;
        if (currentFilePath is null)
        {
            FileIndicatorText.Text = "Файл: <новая симуляция>";
            return;
        }

        string name = Path.GetFileName(currentFilePath);
        string modified = File.GetLastWriteTime(currentFilePath).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        FileIndicatorText.Text = $"Файл: {name} (изменён: {modified})";
    }

    /// <summary>
    /// Дубли по (OwnerId, ActionId) запрещены при редактировании.
    /// </summary>
    private bool PraiseWouldDuplicate(PraiseRow row, int ownerId, int actionId) =>
        Praises.Any(r => !ReferenceEquals(r, row) && r.OwnerId == ownerId && r.ActionId == actionId);

    /// <summary>
    /// Дубли по (OwnerId, TargetEntityId) в таблице merit запрещены при редактировании (этап C).
    /// Цель 0 (непривязанная строка) дублем не считается — как у AttitudeWouldDuplicate:
    /// записи по нулевому ключу не создаются, несколько непривязанных строк допустимы.
    /// </summary>
    private bool MeritWouldDuplicate(MeritRow row, int ownerId, int targetId) =>
        targetId != 0 &&
        Merits.Any(r => !ReferenceEquals(r, row) && r.OwnerId == ownerId && r.TargetEntityId == targetId);

    /// <summary>
    /// «Файл → Новая симуляция» (п. 5.3): очищает все таблицы и пересоздаёт движок с нуля.
    /// </summary>
    private void NewSimulation_Click(object sender, RoutedEventArgs e)
    {
        Npcs.Clear();
        Objects.Clear();
        Actions.Clear();
        Events.Clear();
        Attitudes.Clear();
        Praises.Clear();
        Merits.Clear();
        Rumors.Clear();
        StoredRumors.Clear();

        _session.NewSimulation();
        RebuildInitialRelationRows(); // состав пуст — таблица отношений очищается

        ResultsText.Text = string.Empty;
        _lastRunError = null;
        ChartNpcSelector.SelectedItem = null;
        RumorNpcSelector.SelectedItem = null;
        RebuildAgentOptions();
        RebuildTargetOptions();
        RebuildChart();
        UpdateFileIndicator();
    }

    /// <summary>
    /// Пересоздаёт движок и граф с нуля (п. 5.2): сбрасывает эмоции, отношения, рёбра и принятые
    /// слухи, сохраняя конфигурацию из таблиц — NPC с личностью, словарь действий и субъективные
    /// оценки (attitude/praise), т.к. эти таблицы остаются на экране и обязаны соответствовать
    /// состоянию движка. UI-строки обновляются на месте (R6-A2, SyncRows): старые экземпляры
    /// с сохранившимся ключом переподключаются к новому движку через Rebind, а не пересоздаются —
    /// иначе ComboBox в CellTemplate теряют выделение при очистке ItemsSource (регрессия R5-A1).
    /// </summary>
    private void ResetEnginePreservingConfig()
    {
        // Собираем конфиги из UI-коллекций и делегируем модельную часть Session.
        var npcs = Npcs.Select(n => new NpcConfig(n.EntityId, n.Extraversion, n.Neuroticism)).ToList();
        var actions = Actions.Select(a => new ActionConfig(a.ActionId, a.Effect)).ToList();
        var attitudes = Attitudes.Select(a => new AttitudeConfig(a.OwnerId, a.TargetEntityId, a.Attitude)).ToList();
        var praises = Praises.Select(p => new PraiseConfig(p.OwnerId, p.ActionId, p.Praise)).ToList();
        // В конфиг попадают только отмеченные флажком отношения: таблица генерируется по всем
        // парам персонажей, а снятый флажок означает отсутствие ребра (TASK_initial_relations_ui.md).
        var initialRelations = InitialRelations
            .Where(r => r.Exists)
            .Select(r => new InitialRelationConfig(r.FromId, r.ToId, r.Liking, r.Dominance, r.Familiarity, r.Solidarity))
            .ToList();
        // Объекты (этап B): без них reset/replay потерял бы узлы не-NPC сущностей, и шаги
        // ObjectPerception падали бы на проверке узла. Таблица «Начальные отношения» остаётся
        // только про пары NPC — объекты в конфиг отношений не попадают.
        var objectIds = Objects.Select(o => o.EntityId).OrderBy(id => id).ToList();
        // Merits (этап C): фоновая заслуженность — часть конфига таблиц; без неё reset/replay
        // потерял бы записи Appraisal, и события без переопределений считались бы при D = 0.
        var merits = Merits.Select(m => new MeritConfig(m.OwnerId, m.TargetEntityId, m.Merit)).ToList();

        _session.ResetPreservingConfig(npcs, actions, attitudes, praises, initialRelations, objectIds, merits);

        RebindRowsToSession(npcs, actions, attitudes, praises, merits, rebuildInitialRelations: true);
    }

    /// <summary>
    /// Переподключает строки таблиц к ТЕКУЩЕМУ движку сессии (R6-A2, SyncRows): существующие
    /// экземпляры с сохранившимся ключом переподключаются через Rebind, а не пересоздаются —
    /// иначе ComboBox в CellTemplate теряют выделение при очистке ItemsSource (регрессия R5-A1).
    /// Вызывается после каждой замены движка: пересоздание из конфига и коммит атомарного
    /// прогона (§8.3: замена Engine без Rebind запрещена).
    /// <paramref name="rebuildInitialRelations"/>: true — пересобрать таблицу отношений заново
    /// (сброс движка из конфига); false — только переподключить существующие строки к новому
    /// движку (после коммита прогона состав пар не менялся, а лишний Clear() ломал бы подсчёт
    /// пересчётов и лишний раз взводил бы stale-маркировку).
    /// </summary>
    private void RebindRowsToSession(
        IReadOnlyList<NpcConfig> npcs,
        IReadOnlyList<ActionConfig> actions,
        IReadOnlyList<AttitudeConfig> attitudes,
        IReadOnlyList<PraiseConfig> praises,
        IReadOnlyList<MeritConfig> merits,
        bool rebuildInitialRelations)
    {
        var npcIds = new HashSet<int>(npcs.Select(n => n.EntityId));

        // Строки синхронизируются на месте: существующие экземпляры переподключаются
        // к новому движку (Rebind), исчезнувшие удаляются, новые добавляются.
        SyncRows(
            Npcs, npcs,
            row => row.EntityId, config => config.EntityId,
            config => new NpcRow(_engine.GetState(config.EntityId)),
            (row, _) => row.Rebind(_engine.GetState(row.EntityId)));

        SyncRows(
            Actions, actions,
            row => row.ActionId, config => config.ActionId,
            config => new ActionRow(_actions, config.ActionId),
            (row, _) => row.Rebind(_actions));

        // Фильтрация по наличию владельца в таблице персонажей сохранена (как при пересоздании).
        var validAttitudes = attitudes.Where(a => npcIds.Contains(a.OwnerId)).ToList();
        SyncRows(
            Attitudes, validAttitudes,
            row => (row.OwnerId, row.TargetEntityId), config => (config.OwnerId, config.TargetEntityId),
            config => new AttitudeRow(_engine, config.OwnerId, config.TargetEntityId, AttitudeWouldDuplicate),
            (row, _) => row.Rebind(_engine));

        var validPraises = praises.Where(p => npcIds.Contains(p.OwnerId)).ToList();
        SyncRows(
            Praises, validPraises,
            row => (row.OwnerId, row.ActionId), config => (config.OwnerId, config.ActionId),
            config => new PraiseRow(_engine, config.OwnerId, config.ActionId, PraiseWouldDuplicate),
            (row, _) => row.Rebind(_engine));

        // Merits (этап C): цель — только NPC, поэтому строка сохраняется лишь когда и
        // владелец, и цель присутствуют в таблице персонажей (каскад DeleteNpc уже удалил
        // остальные строки; фильтр — страховка от конфигов с устаревшими целями).
        var validMerits = merits.Where(m => npcIds.Contains(m.OwnerId) && npcIds.Contains(m.TargetEntityId)).ToList();
        SyncRows(
            Merits, validMerits,
            row => (row.OwnerId, row.TargetEntityId), config => (config.OwnerId, config.TargetEntityId),
            config => new MeritRow(_engine, config.OwnerId, config.TargetEntityId, MeritWouldDuplicate),
            (row, _) => row.Rebind(_engine));

        // Строки отношений: после сброса из конфига — пересоздаются (они — чистое представление
        // над рёбрами графа, кэша значений в них нет); после коммита прогона состав пар не
        // менялся — достаточно переподключить существующие строки к новому движку.
        if (rebuildInitialRelations)
        {
            RebuildInitialRelationRows();
        }
        else
        {
            foreach (var row in InitialRelations)
            {
                row.Rebind(_engine);
            }
        }

        // Панель знаний перечитывает хранилище слухов текущего движка (RefreshStoredRumors
        // включает очистку списка; после коммита прогона в нём могли появиться знания
        // очевидцев, R6-A1).
        RefreshStoredRumors();
        RebuildAgentOptions();
        RebuildTargetOptions();
    }

    /// <summary>
    /// Восстанавливает UI-коллекции из снапшота. События таблицы строятся из
    /// <paramref name="events"/>, если передан (нормализованный список из SnapshotRestored —
    /// для legacy-файлов v2–v4 dc разложен в Status/Certainty); иначе из сырых
    /// <c>snapshot.Events</c> (путь тестов и прямых вызовов без LoadFromAsync).
    /// </summary>
    public void RestoreCollectionsFromSnapshot(SimulationSnapshot snapshot, IReadOnlyList<EventSnapshot>? events = null)
    {
        // Программное восстановление коллекций из снапшота — не редактирование входных
        // данных (§7.1.1): CollectionChanged от перезаполнения таблиц взводит
        // stale-маркировку, поэтому в конце успешного restore флаг снимается явно — иначе
        // переход на вкладки результата сразу после загрузки запускал бы reset-пересчёт
        // из таблиц и уничтожал восстановленные слухи, эмоции, отношения и историю.
        Npcs.Clear();
        Objects.Clear();
        Actions.Clear();
        Events.Clear();
        Attitudes.Clear();
        Praises.Clear();
        Merits.Clear();
        InitialRelations.Clear();
        Rumors.Clear();
        StoredRumors.Clear();
        // Сэмплы эмоций и счётчики id уже сброшены в Session.LoadFrom.

        foreach (var npc in snapshot.Npcs.OrderBy(n => n.EntityId))
        {
            var state = _engine.GetState(npc.EntityId);
            Npcs.Add(new NpcRow(state));
        }

        // Объекты (этап B, §2.4 задания UI): все не-NPC узлы снапшота. Служебные
        // идентификаторы NoAgent/UnknownAgent узлами графа не бывают (SnapshotValidator
        // их отклоняет), но защита явная — список целей не должен показать «агента-призрака».
        var snapshotNpcIds = snapshot.Npcs.Select(n => n.EntityId).ToHashSet();
        foreach (int nodeId in snapshot.NodeIds
                     .Where(id => !snapshotNpcIds.Contains(id) &&
                                  id != GameEvent.NoAgent && id != GameEvent.UnknownAgent)
                     .OrderBy(id => id))
        {
            Objects.Add(new ObjectRow(nodeId));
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
                Praises.Add(new PraiseRow(_engine, npc.EntityId, praise.ActionId, PraiseWouldDuplicate));
            }

            // Merits (этап C, снапшот v12): значение строка читает живьём из Appraisal
            // восстановленного движка (SnapshotMapper.Restore уже применил merits), поэтому
            // MeritSnapshot.Value здесь не копируется. В файлах v1–v11 секция отсутствует —
            // таблица остаётся пустой.
            foreach (var merit in npc.Merits ?? Array.Empty<MeritSnapshot>())
            {
                Merits.Add(new MeritRow(_engine, npc.EntityId, merit.TargetEntityId, MeritWouldDuplicate));
            }
        }

        // Начальные отношения НЕ заполняются из рёбер вручную: таблица генерируется по составу
        // персонажей, а геттеры строк читают начальные значения через GetInitialRelation
        // (шаг 4 — раньше здесь текущие значения рёбер присваивались сеттерам строк и тем самым
        // переписывали настоящие начальные). Старые файлы с рёбрами-призраками загружаются как
        // есть: призрачное ребро честно отображается отмеченной строкой, миграции нет.
        RebuildInitialRelationRows();

        // События сценария сохраняются в снапшоте (опционально, с версии 2); legacy-файлы
        // v2–v4 приходят уже нормализованными из SnapshotRestored (см. параметр events).
        foreach (var evt in events ?? snapshot.Events ?? Array.Empty<EventSnapshot>())
        {
            Events.Add(new EventRow
            {
                Kind = evt.Kind,
                PerceiverId = evt.PerceiverId,
                AgentId = evt.AgentId,
                ActionId = evt.ActionId,
                PatientId = evt.PatientId,
                Status = evt.Status,
                Certainty = evt.Certainty,
                Time = evt.Time,
                // Этап C: контекстные переопределения шага Event (в v1–v11 оба null —
                // ячейки остаются пустыми).
                Deservingness = evt.Deservingness,
                PresumedDesirabilityForOther = evt.PresumedDesirabilityForOther,
            });
        }

        // Исходящие слухи (таблица Rumors) не сохраняются; принятые слухи отображаются в панели NPC.
        // Счётчики id уже восстановлены в Session.LoadFrom.
        // Загруженное состояние само по себе консистентно: результат не устарел, ошибки прогона нет.
        _resultsStale = false;
        _lastRunError = null;

        // П. 5.5: при восстановлении из снапшота блок «Результат» показывает нули,
        // а панель слухов очищена. Npcs уже заполнены, поэтому summary строится корректно.
        ResultsText.Text = _session.BuildEmptyResultsSummary(_session.RegisteredNpcIds);
        RebuildAgentOptions();
        RebuildTargetOptions();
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
        // SelectionChanged у Selector — всплывающее маршрутизируемое событие, поэтому подписка
        // на TabControl ловит его и от вложенных DataGrid и ComboBox. Собственное переключение
        // вкладки отличается тем, что OriginalSource — сам TabControl. Без этого фильтра
        // обработчик отрабатывает на каждую смену выделения в любом гриде приложения, а при
        // пересборке таблиц возвращается сюда реентерабельно (см. crash.log от 2026-09-06).
        if (!ReferenceEquals(e.OriginalSource, MainTabControl))
        {
            return;
        }

        CommitAllGridEdits();

        if (MainTabControl.SelectedItem is not TabItem tab)
        {
            return;
        }

        string? header = tab.Header?.ToString();
        bool showsResults = header is "Граф отношений" or "Графики эмоций";

        // Шаг 5: показанное обязано быть посчитано из введённого. Пересчёт — только в момент
        // показа вкладки результата; переход на вкладки ввода пересчёта не выполняет.
        if (showsResults && _resultsStale && Npcs.Count > 0 && !_recalcScheduled)
        {
            // Реентерабельный вход сюда изнутри рассылки CollectionChanged (всплывшее
            // SelectionChanged от InitialRelationGrid при Clear() в RebuildInitialRelationRows)
            // перекрыт фильтром по OriginalSource выше; отложенный вызов остаётся страховкой
            // от других путей повторного входа и не даёт синхронному пересчёту выполняться
            // внутри обработчика события UI. Флаг не даёт поставить в очередь несколько
            // прогонов подряд. При пустом составе в очередь не ставим (условие выше) —
            // иначе флаг повис бы взведённым.
            _recalcScheduled = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _recalcScheduled = false;
                RunScenario(reset: true); // при успехе сам снимает _resultsStale
            }), DispatcherPriority.Background);
        }

        if (header == "Граф отношений")
        {
            RefreshGraph();
        }
    }

    private void CommitAllGridEdits()
    {
        foreach (var grid in AllEditableGrids())
        {
            grid.CommitEdit(DataGridEditingUnit.Cell, true);
            grid.CommitEdit(DataGridEditingUnit.Row, true);
        }
    }

    /// <summary>
    /// Единственное хранилище attitude — эта таблица (owner==target —
    /// это attitude "к себе"). Дубли по (OwnerId, TargetEntityId) запрещены при РЕДАКТИРОВАНИИ
    /// (см. AttitudeRow) — попытка увести строку на уже занятую пару откатывается.
    /// </summary>
    private bool AttitudeWouldDuplicate(AttitudeRow row, int ownerId, int targetId) =>
        targetId != 0 &&
        Attitudes.Any(r => !ReferenceEquals(r, row) && r.OwnerId == ownerId && r.TargetEntityId == targetId);

    private void RunScenario_Click(object sender, RoutedEventArgs e) => RunScenario(reset: true);

    private void ContinueScenario_Click(object sender, RoutedEventArgs e) => RunScenario(reset: false);

    private void RunScenario(bool reset)
    {
        CommitAllGridEdits();

        var unboundAttitudes = Attitudes.Where(r => r.IsUnbound).ToList();
        var unboundPraises = Praises.Where(r => r.IsUnbound).ToList();
        var unboundMerits = Merits.Where(r => r.IsUnbound).ToList();
        if (unboundAttitudes.Count > 0 || unboundPraises.Count > 0 || unboundMerits.Count > 0)
        {
            ResultsText.Text = $"Ошибка: {unboundAttitudes.Count + unboundPraises.Count + unboundMerits.Count} строк(и) оценок не привязаны к персонажам/целям/действиям.";
            return;
        }

        // При reset сначала синхронизируем конфиг таблиц с Session (она запомнит его для отката).
        if (reset)
        {
            ResetEnginePreservingConfig();
        }

        // Б1: движок пересоздаётся ровно один раз — в ResetEnginePreservingConfig выше, и строки
        // таблиц привязаны именно к нему. Поэтому сессии ВСЕГДА передаётся reset: false:
        // reset: true здесь создавал бы внутри Session.RunScenario второй движок с тем же
        // конфигом, а строки остались бы привязанными к первому (мёртвому) экземпляру —
        // правки таблиц после прогона уходили в объект, которого никто не видит.
        var result = _session.RunScenario(Events, reset: false);
        _lastRunError = result.Error; // показывается на месте графика (§5.1.4)
        string text = result.Success
            ? FormatRunResult(result, reset)
            : $"Ошибка: {result.Error}";

        // Идемпотентное «Продолжить» (TASK_continue_after_load_events_rev1.md): сообщаем,
        // что часть строк пропущена как уже применённые, иначе no-op выглядит как поломка.
        if (result.Success && result.SkippedCount > 0)
        {
            int applied = Events.Count - result.SkippedCount;
            text += applied == 0
                ? "\n[Новых событий нет: все строки уже применены — состояние не изменено]"
                : $"\n[Пропущено уже применённых: {result.SkippedCount}; применено новых: {applied}]";
        }

        ResultsText.Text = text;

        if (result.Success)
        {
            // §8.3: атомарный прогон коммитит НОВЫЙ движок — строки обязаны переподключиться
            // к нему, иначе правки таблиц уходили бы в выброшенный экземпляр.
            var npcs = Npcs.Select(n => new NpcConfig(n.EntityId, n.Extraversion, n.Neuroticism)).ToList();
            var actions = Actions.Select(a => new ActionConfig(a.ActionId, a.Effect)).ToList();
            var attitudes = Attitudes.Select(a => new AttitudeConfig(a.OwnerId, a.TargetEntityId, a.Attitude)).ToList();
            var praises = Praises.Select(p => new PraiseConfig(p.OwnerId, p.ActionId, p.Praise)).ToList();
            var merits = Merits.Select(m => new MeritConfig(m.OwnerId, m.TargetEntityId, m.Merit)).ToList();
            RebindRowsToSession(npcs, actions, attitudes, praises, merits, rebuildInitialRelations: false);

            // Результат посчитан из текущих входных данных — флаг устаревания снимается
            // ПОСЛЕ переподключения строк (его структурные CollectionChanged не должны
            // взводить флаг заново). При ошибке флаг остаётся: показанное не соответствует
            // введённому.
            _resultsStale = false;
        }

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

    private void ChartNpcSelector_SelectionChanged(object sender, SelectionChangedEventArgs e) => RebuildChart();

    /// <summary>
    /// Сводка прогона + строка режима запуска + раздел диагностики нулевых эмоций (R6-B1).
    /// Раздел диагностики не показывается, если диагностика пуста. Строка режима формируется
    /// здесь, а не в Session: с Б1 сессия всегда получает reset: false (сброс делает окно),
    /// и только окно знает, какую кнопку нажал пользователь.
    /// </summary>
    private static string FormatRunResult(RunResult result, bool reset)
    {
        var sb = new StringBuilder(result.Summary);
        sb.AppendLine(reset
            ? "[Запуск сценария: состояние сброшено перед прогоном]"
            : "[Продолжить: состояние накоплено поверх текущего]");

        if (result.Diagnostics.Count == 0)
        {
            return sb.ToString();
        }

        sb.AppendLine();
        sb.AppendLine("Диагностика (почему эмоции нулевые):");
        foreach (var diagnostic in result.Diagnostics)
        {
            sb.AppendLine($"  {diagnostic}");
        }

        return sb.ToString();
    }

    /// <summary>
    /// Строит график эмоций выбранного персонажа во времени (рис. 9 статьи Ochs).
    /// Отображаются только эмоции, хотя бы раз превысившие ноль в выборке (24 линии нечитаемы,
    /// а инертные типы этапов B-D тождественно нулевые). Фон светло-серый, сетка белая,
    /// легенда горизонтальная внизу.
    /// </summary>
    private void RebuildChart()
    {
        if (ChartNpcSelector.SelectedItem is not NpcRow selected)
        {
            EmotionPlot.Model = new PlotModel { Title = "Сначала добавьте персонажа и запустите сценарий" };
            return;
        }

        // Последний прогон завершился ошибкой валидации/обработки: replay невозможен,
        // показываем причину на месте графика (§5.1.4), а не устаревшие или пустые данные.
        if (_lastRunError is not null)
        {
            EmotionPlot.Model = new PlotModel { Title = _lastRunError };
            return;
        }

        List<EmotionSample> samples;
        try
        {
            samples = _session.SampleEmotions(100)
                .Where(s => s.NpcId == selected.EntityId)
                .OrderBy(s => s.Time)
                .ToList();
        }
        catch (InvalidOperationException ex)
        {
            // Реплей в SampleEmotions проигрывает тот же список событий, что и RunScenario,
            // и падает на незарегистрированном идентификаторе тем же InvalidOperationException.
            // Показываем то же по смыслу сообщение на месте графика — существующим путём
            // «нет данных» (пустой PlotModel с пояснением); приложение продолжает работать.
            EmotionPlot.Model = new PlotModel
            {
                Title = $"{ex.Message}\n{SimulationSession.UnknownEntityIdHint}",
            };
            return;
        }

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

        // Палитра tab20: первые 10 — тёмные варианты, новые 14 — светлые варианты tab20
        // и начало tab20b. Маркер — по валентности чувства (OCC-2e), а не по моральной окраске:
        // Circle = положительная эмоция (Schadenfreude — положительная!), Square = отрицательная.
        var emotionConfig = new Dictionary<EmotionKind, (OxyColor Color, MarkerType Marker)>
        {
            [EmotionKind.Joy] = (OxyColor.FromRgb(0x1F, 0x77, 0xB4), MarkerType.Circle),
            [EmotionKind.Distress] = (OxyColor.FromRgb(0xFF, 0x7F, 0x0E), MarkerType.Square),
            [EmotionKind.Hope] = (OxyColor.FromRgb(0x2C, 0xA0, 0x2C), MarkerType.Circle),
            [EmotionKind.Fear] = (OxyColor.FromRgb(0xD6, 0x27, 0x28), MarkerType.Square),
            [EmotionKind.Relief] = (OxyColor.FromRgb(0x94, 0x67, 0xBD), MarkerType.Square),
            [EmotionKind.Disappointment] = (OxyColor.FromRgb(0x8C, 0x56, 0x4B), MarkerType.Square),
            [EmotionKind.Pride] = (OxyColor.FromRgb(0xE3, 0x77, 0xC2), MarkerType.Circle),
            [EmotionKind.SelfReproach] = (OxyColor.FromRgb(0x7F, 0x7F, 0x7F), MarkerType.Square),
            [EmotionKind.Admiration] = (OxyColor.FromRgb(0xBC, 0xBD, 0x22), MarkerType.Circle),
            [EmotionKind.Reproach] = (OxyColor.FromRgb(0x17, 0xBE, 0xCF), MarkerType.Square),
            [EmotionKind.Gratification] = (OxyColor.FromRgb(0xAE, 0xC7, 0xE8), MarkerType.Circle),
            [EmotionKind.FearsConfirmed] = (OxyColor.FromRgb(0xFF, 0xBB, 0x78), MarkerType.Square),
            [EmotionKind.HappyFor] = (OxyColor.FromRgb(0x98, 0xDF, 0x8A), MarkerType.Circle),
            [EmotionKind.SorryFor] = (OxyColor.FromRgb(0xFF, 0x98, 0x96), MarkerType.Square),
            [EmotionKind.Resentment] = (OxyColor.FromRgb(0xC5, 0xB0, 0xD5), MarkerType.Square),
            [EmotionKind.Schadenfreude] = (OxyColor.FromRgb(0xC4, 0x9C, 0x94), MarkerType.Circle),
            [EmotionKind.Gratitude] = (OxyColor.FromRgb(0xF7, 0xB6, 0xD2), MarkerType.Circle),
            [EmotionKind.Anger] = (OxyColor.FromRgb(0xC7, 0xC7, 0xC7), MarkerType.Square),
            [EmotionKind.SelfSatisfaction] = (OxyColor.FromRgb(0xDB, 0xDB, 0x8D), MarkerType.Circle),
            [EmotionKind.SelfAnger] = (OxyColor.FromRgb(0x9E, 0xDA, 0xE5), MarkerType.Square),
            [EmotionKind.Affection] = (OxyColor.FromRgb(0x39, 0x3B, 0x79), MarkerType.Circle),
            [EmotionKind.Enmity] = (OxyColor.FromRgb(0x52, 0x54, 0xA3), MarkerType.Square),
            [EmotionKind.Appreciation] = (OxyColor.FromRgb(0x6B, 0x6E, 0xCF), MarkerType.Circle),
            [EmotionKind.Distaste] = (OxyColor.FromRgb(0x9C, 0x9E, 0xDE), MarkerType.Square),
        };

        // Нейтральный дефолт — страховка на будущие расширения перечисления.
        var fallbackConfig = (Color: OxyColors.Gray, Marker: MarkerType.None);

        foreach (var kind in EmotionVector.AllKinds)
        {
            // Серию не строим для эмоции, которая ни в одной выборке не превысила ноль.
            if (samples.Count > 0 && samples.All(s => s.Emotions[kind] <= 0f))
            {
                continue;
            }

            if (samples.Count == 0)
            {
                continue;
            }

            var config = emotionConfig.TryGetValue(kind, out var entry) ? entry : fallbackConfig;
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

            foreach (var sample in samples)
            {
                series.Points.Add(new DataPoint(sample.Time, sample.Emotions[kind]));
            }

            model.Series.Add(series);
        }

        // R6-B1: все эмоции нулевые (например, нулевые attitude/praise воспринимающего) —
        // серий нет, и без пояснения вкладка выглядит сломанной (E6-W9).
        if (samples.Count > 0 && model.Series.Count == 0)
        {
            model.Subtitle = "Нет ненулевых эмоций для отображения — см. раздел «Диагностика (почему эмоции нулевые)» в блоке «Результат»";
        }

        EmotionPlot.Model = model;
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

        // Объекты (этап B, ветвь Attraction): не-NPC узлы — отдельный стиль (ромб,
        // стальная заливка; у узлов-персонажей стиль MSAGL по умолчанию), чтобы персонаж
        // и предмет/локация различались на графе. Узлы добавляются ДО рёбер: концы
        // indirect-рёбер знаний могут ссылаться на объект, и MSAGL не должен создавать их
        // автоматически без стиля. Существующие рёбра (прямые и косвенные) не меняются (§2.5).
        foreach (var obj in Objects)
        {
            var objectNode = graph.AddNode(obj.EntityId.ToString());
            objectNode.Attr.Shape = Microsoft.Msagl.Drawing.Shape.Diamond;
            objectNode.Attr.FillColor = Microsoft.Msagl.Drawing.Color.LightSteelBlue;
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

        // Indirect-рёбра (ownerId != fromId): знания узлов о чужих парах.
        // E6-W12: ActionKnowledge и SocialRelation рисуются разными стилями;
        // certainty ищется по полному ключу знания (§6: при нескольких действиях одной пары
        // ключ (from, to, type) неоднозначен) через словарь.
        // GroupBy вместо ToDictionary: при коллизии ключей (нарушенный инвариант хранилища)
        // UI не падает, а берёт самый свежий слух по Time.
        var rumorsByOwner = Npcs.ToDictionary(
            n => n.EntityId,
            n => _engine.RumorsOf(n.EntityId)
                .GroupBy(r => r.GetKey())
                .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.Time).First()));

        foreach (var owner in Npcs)
        {
            var ownerNode = _graph.GetNode(owner.EntityId);
            if (ownerNode is null)
            {
                continue;
            }

            if (!rumorsByOwner.TryGetValue(owner.EntityId, out var ownerRumors))
            {
                ownerRumors = new Dictionary<KnowledgeKey, KnowledgeItem>();
            }

            // Группировка по паре: несколько знаний одной пары (разные ActionKnowledge)
            // рисуются одним ребром с объединённой подписью — иначе подписи накладываются
            // (замечание из отчёта TASK_implementation_state_integrity_rev1.md).
            foreach (var pair in _graph.GetIndirectEdges(ownerNode).GroupBy(e => (e.From.EntityId, e.To.EntityId)))
            {
                int fromId = pair.Key.Item1;
                int toId = pair.Key.Item2;
                bool anyActionKnowledge = pair.Any(e => e.Relationship is ActionKnowledge);

                var edge = graph.AddEdge(fromId.ToString(), toId.ToString());

                if (anyActionKnowledge)
                {
                    edge.Attr.Color = Microsoft.Msagl.Drawing.Color.Orange;
                    edge.Attr.AddStyle(Microsoft.Msagl.Drawing.Style.Dotted);
                }
                else
                {
                    edge.Attr.Color = Microsoft.Msagl.Drawing.Color.Gray;
                    edge.Attr.AddStyle(Microsoft.Msagl.Drawing.Style.Dashed);
                }

                var certaintyParts = pair
                    .Select(e => ownerRumors.TryGetValue(KnowledgeKey.Of(fromId, toId, e.Relationship), out var rumor)
                        ? $"certainty={rumor.Certainty:F2}"
                        : string.Empty)
                    .Where(t => t.Length > 0)
                    .ToList();
                string certaintyText = certaintyParts.Count > 0 ? $", {string.Join(" | ", certaintyParts)}" : string.Empty;

                edge.LabelText = $"знание {owner.EntityId}: {fromId}→{toId}{certaintyText}";
            }
        }

        _graphViewer.Graph = graph;
    }
}
