using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;

namespace RelationshipSimulator.Tests;

public class MainWindowTests
{
    /// <summary>
    /// Запускает делегат в STA-потоке, как того требует WPF.
    /// </summary>
    private static void RunInSta(Action action)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { captured = ex; }
            finally
            {
                // Явно завершаем Dispatcher WPF, иначе поток не остановится.
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvokeShutdown(
                    System.Windows.Threading.DispatcherPriority.Background);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;               // не держать процесс при таймауте
        thread.Start();

        bool finished = thread.Join(TimeSpan.FromSeconds(10));
        if (captured is not null)
        {
            ExceptionDispatchInfo.Capture(captured).Throw();
        }

        Assert.True(finished, "STA-поток не завершился вовремя.");
    }

    [Fact]
    public void RunInSta_PropagatesAssertionFailure()
    {
        var ex = Assert.Throws<Xunit.Sdk.XunitException>(() =>
            RunInSta(() => throw new Xunit.Sdk.XunitException("Намеренный провал для проверки проброса.")));
        Assert.Contains("Намеренный провал", ex.Message);
    }

    [Fact]
    public void RestoreCollectionsFromSnapshot_RestoresNpcsActionsAttitudesPraisesAndRumors()
    {
        RunInSta(() =>
        {
            // Готовим снапшот вручную.
            var engine = CreateEngineWithData();
            var snapshot = SnapshotMapper.Capture(engine);
            var restored = SnapshotMapper.Restore(snapshot);

            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            // Применяем восстановленное состояние к Session окна (как LoadFrom, но без файла).
            window.Session.ApplyRestored(restored, snapshot, path: null);
            window.RestoreCollectionsFromSnapshot(snapshot);

            Assert.Equal(1, Enumerate(window.Npcs));
            Assert.Equal(1, Enumerate(window.Actions));
            Assert.Equal(1, Enumerate(window.Attitudes));
            Assert.Equal(1, Enumerate(window.Praises));
            Assert.Equal(0, Enumerate(window.Rumors)); // исходящие слухи не сохраняются
        });
    }

    [Fact]
    public void RestoreCollectionsFromSnapshot_RestoresEventsAndClearsResults()
    {
        RunInSta(() =>
        {
            var engine = CreateEngineWithData();
            var events = new[]
            {
                new EventSnapshot(1, 2, 10, 1, 0.8f, 0f),
            };
            var snapshot = SnapshotMapper.Capture(engine, events);
            var restored = SnapshotMapper.Restore(snapshot);

            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            window.Session.ApplyRestored(restored, snapshot, path: null);
            window.RestoreCollectionsFromSnapshot(snapshot);

            // П. 5.5: события восстановлены в таблицу «Сценарий».
            Assert.Single(window.Events);
            var evt = window.Events[0];
            Assert.Equal(1, evt.PerceiverId);
            Assert.Equal(2, evt.AgentId);
            Assert.Equal(10, evt.ActionId);
            Assert.Equal(1, evt.PatientId);
            Assert.Equal(0.8f, evt.Dc, precision: 5);
            Assert.Equal(0f, evt.Time, precision: 5);

            // П. 5.5: блок «Результат» очищен (нули), панель слухов пуста.
            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(window, "ResultsText");
            Assert.Contains("Joy=0.00", resultsText.Text);
            Assert.Empty(window.StoredRumors);
        });
    }

    [Fact]
    public void RunScenario_EmptyEvents_ResetsEngineKeepingTableConfig()
    {
        // П. 5.2 задания «Задание_слухи_действия_UI(26.07.26).md»: запуск с пустой таблицей
        // событий пересоздаёт движок — «Результат» обнуляется, состояние прошлых прогонов
        // не торчит в UI; конфигурация таблиц (NPC, действия) при этом сохраняется.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2
            InvokePrivate(window, "AddAction_Click"); // действие 1
            window.Actions[0].Effect = -1f; // через строку таблицы — она и есть источник конфигурации при сбросе

            // Эмоция joy/distress требует ненулевого attitude воспринимающего к пациенту
            // (EmotionRules: ветка desirability срабатывает только при attitude != 0).
            // E1-W4: запуск всегда сбрасывает движок из таблиц, поэтому attitude задаём через UI-таблицу.
            var engine = window.Session.Engine;
            window.Attitudes.Add(new AttitudeRow(engine, 1, 1, (_, _, _) => false) { Attitude = 0.8f });

            // Событие: NPC 1 сам себе вредит (effect = -1, dc = 1) → Distress > 0.
            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 1, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred });
            InvokePrivate(window, "RunScenario_Click");

            var usedEngine = window.Session.Engine;
            Assert.True(usedEngine.GetState(1).Emotions[EmotionKind.Distress] > 0f);

            // Удаляем событие и запускаем снова — движок обязан сброситься.
            window.Events.Clear();
            InvokePrivate(window, "RunScenario_Click");

            var freshEngine = window.Session.Engine;
            Assert.NotSame(usedEngine, freshEngine);
            foreach (var kind in EmotionVector.AllKinds)
            {
                Assert.Equal(0f, freshEngine.GetState(1).Emotions[kind], precision: 5);
            }

            // Конфигурация таблиц сохранена: оба NPC и эффект действия на месте.
            Assert.Equal(2, window.Npcs.Count);
            Assert.Equal(-1f, freshEngine.Actions.GetEffect(new ActionId(1)), precision: 5);

            // Блок «Результат» показывает нули, а не прошлые эмоции.
            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(window, "ResultsText");
            Assert.Contains("Distress=0.00", resultsText.Text);
        });
    }

    [Fact]
    public void FileIndicator_BeforeSaveOrLoad_ShowsNewSimulation()
    {
        // П. 5.1: до первого сохранения/загрузки индикатор показывает «<новая симуляция>».
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            var indicator = (System.Windows.Controls.TextBlock)GetPrivateField(window, "FileIndicatorText");
            Assert.Equal("Файл: <новая симуляция>", indicator.Text);
        });
    }

    [Fact]
    public void FileIndicator_WithCurrentFile_ShowsNameAndWriteTime()
    {
        // П. 5.1: при заданном пути индикатор показывает имя файла и дату изменения.
        RunInSta(() =>
        {
            using var tempFile = new TempFile();
            File.WriteAllText(tempFile.Path, "{}");

            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            window.Session.CurrentFilePath = tempFile.Path;
            InvokePrivate(window, "UpdateFileIndicator");

            var indicator = (System.Windows.Controls.TextBlock)GetPrivateField(window, "FileIndicatorText");
            Assert.Contains(Path.GetFileName(tempFile.Path), indicator.Text);
            Assert.Contains("изменён:", indicator.Text);
        });
    }

    [Fact]
    public void NewSimulation_ClearsAllTablesResetsEngineAndIndicator()
    {
        // П. 5.3: «Файл → Новая симуляция» очищает все таблицы, пересоздаёт движок
        // и возвращает индикатор файла в «<новая симуляция>».
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddAction_Click");
            window.Events.Add(new EventRow());
            window.Rumors.Add(new RumorRow());
            window.Session.CurrentFilePath = "dummy.json";

            InvokePrivate(window, "NewSimulation_Click");

            Assert.Empty(window.Npcs);
            Assert.Empty(window.Actions);
            Assert.Empty(window.Events);
            Assert.Empty(window.Attitudes);
            Assert.Empty(window.Praises);
            Assert.Empty(window.Rumors);
            Assert.Empty(window.StoredRumors);

            var indicator = (System.Windows.Controls.TextBlock)GetPrivateField(window, "FileIndicatorText");
            Assert.Equal("Файл: <новая симуляция>", indicator.Text);

            // Движок пересоздан с нуля: NPC 1 больше не зарегистрирован.
            var engine = window.Session.Engine;
            Assert.Throws<InvalidOperationException>(() => engine.GetState(1));
        });
    }

    [Fact]
    public void DeleteNpc_RemovedNpcDoesNotSurviveSaveLoad()
    {
        // E1-W2: удаление NPC должно доходить до движка — иначе save/load воскрешает его.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2
            InvokePrivate(window, "AddAction_Click"); // действие 1

            var engine = window.Session.Engine;
            engine.SetInitialRelation(1, 2, new SocialRelation(0.5f, 0f, 0f, 0f));
            window.Attitudes.Add(new AttitudeRow(engine, 1, 2, (_, _, _) => false));
            window.Praises.Add(new PraiseRow(engine, 1, 1));

            InvokePrivate(window, "DeleteNpc", new[] { typeof(int) }, new object?[] { 1 });

            Assert.Single(window.Npcs);
            Assert.Equal(2, window.Npcs[0].EntityId);
            Assert.False(engine.TryGetState(1, out _));

            var json = SnapshotJson.Serialize(SnapshotMapper.Capture(engine));
            var loaded = SnapshotMapper.Restore(SnapshotJson.Deserialize(json));
            Assert.Single(loaded.Engine.RegisteredNpcIds);
            Assert.Equal(2, loaded.Engine.RegisteredNpcIds[0]);
        });
    }

    [Fact]
    public void DeleteNpc_CascadesAttitudeAndPraiseRows()
    {
        // E1-W2: удаление NPC каскадно убирает строки, которые на него ссылаются.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2
            InvokePrivate(window, "AddAction_Click"); // действие 1

            var engine = window.Session.Engine;
            window.Attitudes.Add(new AttitudeRow(engine, 1, 2, (_, _, _) => false));
            window.Praises.Add(new PraiseRow(engine, 1, 1));
            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1 });
            window.Rumors.Add(new RumorRow { SourceId = 1, ListenerId = 2, AgentId = 1, ActionId = 1, PatientId = 2 });

            InvokePrivate(window, "DeleteNpc", new[] { typeof(int) }, new object?[] { 1 });

            Assert.Empty(window.Attitudes);
            Assert.Empty(window.Praises);
            Assert.Empty(window.Events);
            Assert.Empty(window.Rumors);
        });
    }

    [Fact]
    public void DeleteAction_RemovesEffectFromDictionary()
    {
        // E1-W2: удаление действия убирает эффект из ActionDictionary и каскадно чистит UI-строки.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddAction_Click"); // действие 1
            window.Actions[0].Effect = -0.7f;

            var engine = window.Session.Engine;
            window.Praises.Add(new PraiseRow(engine, 1, 1));
            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 1, ActionId = 1, PatientId = 1 });
            window.Rumors.Add(new RumorRow { SourceId = 1, ListenerId = 1, AgentId = 1, ActionId = 1, PatientId = 1 });

            InvokePrivate(window, "DeleteAction", new[] { typeof(int) }, new object?[] { 1 });

            Assert.Equal(0f, engine.Actions.GetEffect(new ActionId(1)), precision: 5);
            Assert.Empty(window.Actions);
            Assert.Empty(window.Praises);
            Assert.Empty(window.Events);
            Assert.Empty(window.Rumors);
        });
    }

    [Fact]
    public void RunScenario_ChartAndSummaryAgree()
    {
        // E1-W4: график содержит ровно одну точку на событие одного прогона.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddAction_Click"); // действие 1
            window.Actions[0].Effect = -1f;

            var engine = window.Session.Engine;
            engine.GetState(1).Appraisal.SetAttitude(1, 0.8f);

            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 1, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 0f });
            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 1, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 2f });

            InvokePrivate(window, "RunScenario_Click");

            var samples = window.Session.SampleEmotions();
            Assert.Equal(2, samples.Count);

            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(window, "ResultsText");
            Assert.Contains("[Запуск сценария: состояние сброшено перед прогоном]", resultsText.Text);
        });
    }

    [Fact]
    public void RebuildChart_All24EmotionKinds_BuildsWithoutKeyNotFound()
    {
        // Этап A (TASK_occ24_stageA_rev5.md, §5 тест 25): график строится по всем 24 типам
        // EmotionKind без KeyNotFoundException; инертные типы этапов B-D тождественно нулевые
        // и серий не порождают, составная Anger при срабатывании видна.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2
            InvokePrivate(window, "AddAction_Click"); // действие 1
            window.Actions[0].Effect = -0.8f;

            // Конфигурация из таблиц (движок пересоздаётся при запуске): событие задевает
            // самого перцевера (attitude к себе) и предосудительно (praise < 0).
            var engine = window.Session.Engine;
            window.Attitudes.Add(new AttitudeRow(engine, 1, 1, (_, _, _) => false) { Attitude = 0.9f });
            window.Praises.Add(new PraiseRow(engine, 1, 1) { Praise = -0.7f });

            // Агент 2 предосудительно вредит перцеверу 1 → Reproach + Distress → составная Anger.
            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 0f });
            InvokePrivate(window, "RunScenario_Click");

            var plot = (OxyPlot.Wpf.PlotView)GetPrivateField(window, "EmotionPlot");
            Assert.NotNull(plot.Model);
            var titles = plot.Model.Series.Select(s => s.Title).ToList();

            // Родители и составная отображены.
            Assert.Contains("REPROACH", titles);
            Assert.Contains("DISTRESS", titles);
            Assert.Contains("ANGER", titles);

            // Инертные типы этапов B-D нулевые — серий для них нет.
            foreach (var inert in new[]
            {
                "GRATIFICATION", "FEARSCONFIRMED", "HAPPYFOR", "SORRYFOR", "RESENTMENT",
                "SCHADENFREUDE", "AFFECTION", "ENMITY", "APPRECIATION", "DISTASTE",
            })
            {
                Assert.DoesNotContain(inert, titles);
            }
        });
    }

    [Fact]
    public void RumorPanelHeader_ReflectsSelectedNpc()
    {
        // R6-B2: заголовок панели знаний динамический — «Знания персонажа N:»,
        // чтобы смена контекста после передачи слуха была видна.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2

            var header = (System.Windows.Controls.TextBlock)GetPrivateField(window, "RumorPanelHeader");
            var selector = (System.Windows.Controls.ComboBox)GetPrivateField(window, "RumorNpcSelector");

            selector.SelectedItem = window.Npcs[0];
            Assert.Equal("Знания персонажа 1:", header.Text);

            selector.SelectedItem = window.Npcs[1];
            Assert.Equal("Знания персонажа 2:", header.Text);
        });
    }

    [Fact]
    public void RelayRumor_Accepted_MessageMentionsPanelSwitch()
    {
        // R6-B2: при принятии слуха и автоматическом переключении панели знаний диалог
        // результата явно называет переключение — иначе пользователь принимает деградированную
        // уверенность получателя за падение уверенности источника.
        string withSwitch = MainWindow.BuildRelayResultMessage(
            relayOk: true, accepted: true, initialCertainty: 1f, resultingCertainty: 0.8f, panelSwitchedToId: 4);
        Assert.Contains("Слух принят", withSwitch);
        Assert.Contains("Панель знаний переключена на персонажа 4", withSwitch);

        // Без переключения (панель уже показывала получателя) упоминания нет.
        string withoutSwitch = MainWindow.BuildRelayResultMessage(
            relayOk: true, accepted: true, initialCertainty: 1f, resultingCertainty: 0.8f, panelSwitchedToId: null);
        Assert.DoesNotContain("переключена", withoutSwitch);
    }

    [Fact]
    public void RumorPanel_ShowsFirsthandAndRelayedDistinctly()
    {
        // R6-B2 + R6-A1: у очевидца запись помечена «из первых рук», у получателя —
        // «пересказ от N». Персонаж 3 воспринимает событие (знание из первых рук),
        // затем передаёт слух персонажу 4 (деградированная уверенность 0.8).
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            for (int i = 0; i < 4; i++)
            {
                InvokePrivate(window, "AddNpc_Click");
            }

            InvokePrivate(window, "AddAction_Click"); // действие 1

            var engine = window.Session.Engine;
            engine.Perceive(3, GameEvent.Occurred(1, new ActionId(1), 2), time: 0f);
            Assert.True(engine.RelayRumor(3, 4, 1, 2, typeof(ActionKnowledge), time: 1f));

            var selector = (System.Windows.Controls.ComboBox)GetPrivateField(window, "RumorNpcSelector");

            selector.SelectedItem = window.Npcs[2]; // персонаж 3 — очевидец
            var firsthand = Assert.Single(window.StoredRumors);
            Assert.Equal("из первых рук", firsthand.Kind);
            Assert.Equal(1f, firsthand.Certainty, precision: 5);

            selector.SelectedItem = window.Npcs[3]; // персонаж 4 — получатель пересказа
            var relayed = Assert.Single(window.StoredRumors);
            Assert.Equal("пересказ от 3", relayed.Kind);
            Assert.Equal(0.8f, relayed.Certainty, precision: 5);
        });
    }

    [Fact]
    public void RebuildChart_AllEmotionsZero_ShowsPlaceholderText()
    {
        // R6-B1: все эмоции нулевые (нулевые attitude/praise воспринимающего) — серии не
        // строятся (E6-W9), и на месте графика выводится пояснение со ссылкой на диагностику.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2
            InvokePrivate(window, "AddAction_Click"); // действие 1
            window.Actions[0].Effect = -1f;
            // attitude и praise намеренно нулевые — эмоции законно не возникают.

            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 2, Status = EventStatus.Occurred, Time = 0f });
            InvokePrivate(window, "RunScenario_Click");

            var plot = (OxyPlot.Wpf.PlotView)GetPrivateField(window, "EmotionPlot");
            Assert.NotNull(plot.Model);
            Assert.Empty(plot.Model!.Series);
            Assert.Contains("Нет ненулевых эмоций", plot.Model.Subtitle);

            // Блок «Результат» содержит раздел диагностики.
            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(window, "ResultsText");
            Assert.Contains("Диагностика (почему эмоции нулевые)", resultsText.Text);
            Assert.Contains("персонаж 1 не отреагировал", resultsText.Text);
        });
    }

    [Fact]
    public void AllComboBoxColumns_HaveItemsSourceInCellTemplate()
    {
        // R5-A1: DataGridComboBoxColumn держит ItemsSource только в EditingElementStyle,
        // поэтому вне режима редактирования ячейка пуста. Все ComboBox-колонки переведены
        // на DataGridTemplateColumn с ComboBox в CellTemplate — фиксируем, что класс
        // DataGridComboBoxColumn в разметке больше не используется.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            foreach (var gridName in new[] { "AttitudeGrid", "PraiseGrid", "InitialRelationGrid", "EventGrid", "RumorGrid" })
            {
                var grid = (System.Windows.Controls.DataGrid)GetPrivateField(window, gridName);
                foreach (var column in grid.Columns)
                {
                    Assert.IsNotType<System.Windows.Controls.DataGridComboBoxColumn>(column);
                }
            }
        });
    }

    [Fact]
    public void LoadedSnapshot_ScenarioRow_ShowsPerceiverActionAndPatient()
    {
        // R5-A1: прямая проверка симптома — у строки сценария, восстановленной из снапшота,
        // колонки «Кто воспринимает», «Действие» и «Объект» показывают значения
        // без входа в режим редактирования (до правки ячейки рендерились пустыми).
        RunInSta(() =>
        {
            // Снапшот: 3 NPC, действие 10; событие ⟨агент 1, действие 10, пациент 2⟩
            // воспринимает NPC 3 — все три идентификатора ненулевые.
            var graph = new RelationshipCore.Graphs.DeepGraph();
            var actions = new ActionDictionary();
            actions.SetEffect(new ActionId(10), 0.5f);
            var engine = new SocialDynamicsEngine(graph, actions);
            for (int id = 1; id <= 3; id++)
            {
                graph.AddNode(new RelationshipCore.Nodes.Node(id));
                engine.RegisterNpc(id, new Personality(0f, 0f));
            }

            var events = new[] { new EventSnapshot(3, 1, 10, 2, 1f, 0f) };
            var snapshot = SnapshotMapper.Capture(engine, events);

            using var host = new WindowHost();
            var window = host.Window;
            window.Show();
            window.Session.ApplyRestored(SnapshotMapper.Restore(snapshot), snapshot, path: null);
            window.RestoreCollectionsFromSnapshot(snapshot);

            // Грид живёт на вкладке «Сценарий» — без её выбора строки не материализуются.
            var tabs = (System.Windows.Controls.TabControl)GetPrivateField(window, "MainTabControl");
            tabs.SelectedIndex = 4;

            var grid = (System.Windows.Controls.DataGrid)GetPrivateField(window, "EventGrid");
            grid.UpdateLayout();
            var row = (System.Windows.Controls.DataGridRow?)grid.ItemContainerGenerator.ContainerFromIndex(0);
            Assert.NotNull(row);

            AssertCellComboShowsValue(grid, row!, "Кто воспринимает", 3);
            AssertCellComboShowsValue(grid, row!, "Действие", 10);
            AssertCellComboShowsValue(grid, row!, "Объект", 2);
        });
    }

    [Fact]
    public void ResetEnginePreservingConfig_KeepsEventRowComboBoxValues()
    {
        // R6-A2: сброс движка не должен обнулять ComboBox строк сценария. До правки
        // Npcs.Clear() обнулял SelectedItem ComboBox в CellTemplate, привязка SelectedValue
        // пыталась записать null в int и ячейка оставалась пустой с красной рамкой.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2
            InvokePrivate(window, "AddAction_Click"); // действие 1

            window.Events.Add(new EventRow { PerceiverId = 2, AgentId = 1, ActionId = 1, PatientId = 2, Status = EventStatus.Occurred });

            var tabs = (System.Windows.Controls.TabControl)GetPrivateField(window, "MainTabControl");
            tabs.SelectedIndex = 4; // «Сценарий»
            var grid = (System.Windows.Controls.DataGrid)GetPrivateField(window, "EventGrid");
            grid.UpdateLayout();

            InvokePrivate(window, "ResetEnginePreservingConfig");
            grid.UpdateLayout();

            var evt = window.Events[0];
            Assert.Equal(2, evt.PerceiverId);
            Assert.Equal(1, evt.AgentId);
            Assert.Equal(1, evt.ActionId);
            Assert.Equal(2, evt.PatientId);

            var row = (System.Windows.Controls.DataGridRow?)grid.ItemContainerGenerator.ContainerFromIndex(0);
            Assert.NotNull(row);
            AssertCellComboShowsValue(grid, row!, "Кто воспринимает", 2);
            AssertCellComboShowsValue(grid, row!, "Агент", 1);
            AssertCellComboShowsValue(grid, row!, "Действие", 1);
            AssertCellComboShowsValue(grid, row!, "Объект", 2);
        });
    }

    [Fact]
    public void ResetEnginePreservingConfig_KeepsRumorRowComboBoxValues()
    {
        // R6-A2: то же для таблицы слухов — ComboBox Источник/Получатель/Агент/Действие/Пациент.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2
            InvokePrivate(window, "AddAction_Click"); // действие 1

            window.Rumors.Add(new RumorRow { SourceId = 1, ListenerId = 2, AgentId = 1, ActionId = 1, PatientId = 2, Certainty = 1f });

            var tabs = (System.Windows.Controls.TabControl)GetPrivateField(window, "MainTabControl");
            tabs.SelectedIndex = 5; // «Слухи»
            var grid = (System.Windows.Controls.DataGrid)GetPrivateField(window, "RumorGrid");
            grid.UpdateLayout();

            InvokePrivate(window, "ResetEnginePreservingConfig");
            grid.UpdateLayout();

            var rumor = window.Rumors[0];
            Assert.Equal(1, rumor.SourceId);
            Assert.Equal(2, rumor.ListenerId);
            Assert.Equal(1, rumor.AgentId);
            Assert.Equal(1, rumor.ActionId);
            Assert.Equal(2, rumor.PatientId);

            var row = (System.Windows.Controls.DataGridRow?)grid.ItemContainerGenerator.ContainerFromIndex(0);
            Assert.NotNull(row);
            AssertCellComboShowsValue(grid, row!, "Источник", 1);
            AssertCellComboShowsValue(grid, row!, "Получатель", 2);
            AssertCellComboShowsValue(grid, row!, "Агент", 1);
            AssertCellComboShowsValue(grid, row!, "Действие", 1);
            AssertCellComboShowsValue(grid, row!, "Пациент", 2);
        });
    }

    [Fact]
    public void ResetEnginePreservingConfig_ReusesNpcRowInstances()
    {
        // R6-A2: строки с теми же EntityId сохраняются как экземпляры (обновление на месте).
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2
            var before = window.Npcs.ToList();

            InvokePrivate(window, "ResetEnginePreservingConfig");

            Assert.Equal(before.Count, window.Npcs.Count);
            for (int i = 0; i < before.Count; i++)
            {
                Assert.Same(before[i], window.Npcs[i]);
            }
        });
    }

    [Fact]
    public void ResetEnginePreservingConfig_RemovesDeletedNpcRows()
    {
        // R6-A2: удалённый персонаж не воскресает при сбросе — коллекция содержит только живые id.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2
            InvokePrivate(window, "AddNpc_Click"); // NPC 3
            InvokePrivate(window, "DeleteNpc", new[] { typeof(int) }, new object?[] { 2 });

            InvokePrivate(window, "ResetEnginePreservingConfig");

            Assert.Equal(new[] { 1, 3 }, window.Npcs.Select(n => n.EntityId).ToArray());
        });
    }

    [Fact]
    public void ResetEnginePreservingConfig_RebindsRowsToNewEngine()
    {
        // R6-A2: сохранённая строка переподключается к состоянию НОВОГО движка (Rebind),
        // а не продолжает читать состояние прежнего.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            var row = window.Npcs[0];
            row.Extraversion = 0.5f;
            var oldEngine = window.Session.Engine;

            InvokePrivate(window, "ResetEnginePreservingConfig");

            Assert.NotSame(oldEngine, window.Session.Engine);
            Assert.Same(row, window.Npcs[0]);
            Assert.Equal(0.5f, row.Extraversion, precision: 5); // значение пережило сброс

            // Прямая запись в состояние нового движка видна через строку.
            window.Session.Engine.GetState(row.EntityId).Personality = new Personality(-0.9f, 0.3f);
            Assert.Equal(-0.9f, row.Extraversion, precision: 5);
            Assert.Equal(0.3f, row.Neuroticism, precision: 5);
        });
    }

    [Fact]
    public void RunScenario_DoesNotProduceValidationErrors()
    {
        // R6-A2: после «Запустить сценарий» ни одна ячейка-ComboBox сценария не имеет
        // ошибок валидации (красной рамки) — регрессия R5-A1 устранена.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2
            InvokePrivate(window, "AddAction_Click"); // действие 1
            window.Actions[0].Effect = -1f;

            var engine = window.Session.Engine;
            window.Attitudes.Add(new AttitudeRow(engine, 1, 1, (_, _, _) => false) { Attitude = 0.8f });
            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 0f });

            var tabs = (System.Windows.Controls.TabControl)GetPrivateField(window, "MainTabControl");
            tabs.SelectedIndex = 4; // «Сценарий»
            var grid = (System.Windows.Controls.DataGrid)GetPrivateField(window, "EventGrid");
            // Материализуем ячейки ДО прогона: дефект R6-A2 проявляется, только когда
            // ComboBox уже существуют в момент очистки Npcs (пользователь на вкладке «Сценарий»).
            grid.UpdateLayout();
            Assert.NotEmpty(EnumerateRowComboBoxes(grid));

            InvokePrivate(window, "RunScenario_Click");

            grid.UpdateLayout();
            var combos = EnumerateRowComboBoxes(grid);
            Assert.NotEmpty(combos); // иначе тест вырожден: строки не материализовались
            foreach (var combo in combos)
            {
                Assert.False(System.Windows.Controls.Validation.GetHasError(combo),
                    $"ComboBox со значением {combo.SelectedValue} имеет ошибку валидации.");
                Assert.NotNull(combo.SelectedValue);
            }

            // Значения строки не обнулены.
            var evt = window.Events[0];
            Assert.Equal(1, evt.PerceiverId);
            Assert.Equal(2, evt.AgentId);
            Assert.Equal(1, evt.ActionId);
            Assert.Equal(1, evt.PatientId);
        });
    }

    private static List<System.Windows.Controls.ComboBox> EnumerateRowComboBoxes(System.Windows.Controls.DataGrid grid)
    {
        var result = new List<System.Windows.Controls.ComboBox>();
        for (int i = 0; i < grid.Items.Count; i++)
        {
            if (grid.ItemContainerGenerator.ContainerFromIndex(i) is not System.Windows.Controls.DataGridRow row)
            {
                continue;
            }

            foreach (var column in grid.Columns)
            {
                var combo = FindVisualChild<System.Windows.Controls.ComboBox>(column.GetCellContent(row));
                if (combo is not null)
                {
                    result.Add(combo);
                }
            }
        }

        return result;
    }

    private static void AssertCellComboShowsValue(
        System.Windows.Controls.DataGrid grid, System.Windows.Controls.DataGridRow row, string header, int expected)
    {
        var column = grid.Columns.Single(c => Equals(c.Header, header));
        // Для DataGridTemplateColumn GetCellContent возвращает ContentPresenter —
        // ComboBox ищем в его визуальном поддереве.
        var content = (System.Windows.DependencyObject?)column.GetCellContent(row);
        var combo = FindVisualChild<System.Windows.Controls.ComboBox>(content);
        Assert.NotNull(combo);
        Assert.Equal(expected, Assert.IsType<int>(combo!.SelectedValue));
    }

    private static T? FindVisualChild<T>(System.Windows.DependencyObject? parent) where T : System.Windows.DependencyObject
    {
        if (parent is null)
        {
            return null;
        }

        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T match)
            {
                return match;
            }

            var nested = FindVisualChild<T>(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    [Fact]
    public void AttitudeRow_ChangingTarget_RecalculatesAttitude()
    {
        // R5-B2: после перевода колонок на CellTemplate (R5-A1) ComboBox пишет в модель
        // немедленно (UpdateSourceTrigger=PropertyChanged) — смена цели пересчитывает Attitude
        // и уведомляет привязку без принудительного коммита строки (CrossFieldGrid_CellEditEnding
        // удалён). Это модельный тест: присваивание свойству — тот же путь, что у привязки.
        var engine = CreateEngineWithTwoNpcsAndRelation();
        var row = new AttitudeRow(engine, 1, 1, (_, _, _) => false) { Attitude = 0.3f };

        var notified = new List<string?>();
        row.PropertyChanged += (_, args) => notified.Add(args.PropertyName);

        row.TargetEntityId = 2;

        Assert.Equal(0.6f, row.Attitude, precision: 5); // attitude к NPC 2 — из Liking ребра 1→2
        Assert.Contains(nameof(AttitudeRow.Attitude), notified);
    }

    [Fact]
    public void AttitudeRow_ChangingTarget_RecalculatesIsReadOnly()
    {
        // R5-B2: смена цели пересчитывает и IsReadOnly (цель — другой NPC → attitude выводится
        // из Liking и недоступно для редактирования), иначе триггер колонки Attitude не сработает.
        var engine = CreateEngineWithTwoNpcsAndRelation();
        var row = new AttitudeRow(engine, 1, 1, (_, _, _) => false);
        Assert.False(row.IsReadOnly); // цель — сам владелец

        var notified = new List<string?>();
        row.PropertyChanged += (_, args) => notified.Add(args.PropertyName);

        row.TargetEntityId = 2;

        Assert.True(row.IsReadOnly); // цель — другой зарегистрированный NPC
        Assert.Contains(nameof(AttitudeRow.IsReadOnly), notified);
    }

    [Fact]
    public void AttitudeRow_DuplicatePair_RejectsAndRevertsDisplayedValue()
    {
        // R5-B3: при отклонении дублирующей пары модель сохраняет прежнее значение, а
        // ComboBox возвращается к нему. Уведомление об откате откладывается на следующий
        // проход диспетчера: синхронное PropertyChanged внутри сеттера привязка в общем
        // случае игнорирует (она сама — источник изменения), поэтому тест фиксирует именно
        // отложенный механизм, а не только итоговое состояние.
        RunInSta(() =>
        {
            var engine = CreateEngineWithTwoNpcsAndRelation();
            var rows = new List<AttitudeRow>();
            bool IsDuplicate(AttitudeRow self, int ownerId, int targetId) =>
                rows.Any(r => !ReferenceEquals(r, self) && r.OwnerId == ownerId && r.TargetEntityId == targetId);

            rows.Add(new AttitudeRow(engine, 1, 1, IsDuplicate));
            var second = new AttitudeRow(engine, 2, 1, IsDuplicate);
            rows.Add(second);

            var combo = CreateBoundComboBox(second, nameof(AttitudeRow.OwnerId), new[] { 1, 2 });
            Assert.Equal(2, combo.SelectedValue); // исходное значение отображается

            var notified = new List<string?>();
            second.PropertyChanged += (_, args) => notified.Add(args.PropertyName);

            combo.SelectedValue = 1; // пользователь выбрал дублирующего владельца (1, 1) уже есть

            Assert.Equal(2, second.OwnerId); // модель отклонила
            // Синхронного уведомления из сеттера быть не должно — оно отложено диспетчером.
            Assert.DoesNotContain(notified, n => n == nameof(AttitudeRow.OwnerId));
            PumpDispatcher();
            Assert.Contains(notified, n => n == nameof(AttitudeRow.OwnerId)); // откат дошёл
            Assert.Equal(2, combo.SelectedValue); // ComboBox вернулся к значению модели
        });
    }

    [Fact]
    public void PraiseRow_DuplicatePair_RejectsAndRevertsDisplayedValue()
    {
        // R5-B3: то же для PraiseRow — пара (OwnerId, ActionId).
        RunInSta(() =>
        {
            var engine = CreateEngineWithTwoNpcsAndRelation();
            var rows = new List<PraiseRow>();
            bool IsDuplicate(PraiseRow self, int ownerId, int actionId) =>
                rows.Any(r => !ReferenceEquals(r, self) && r.OwnerId == ownerId && r.ActionId == actionId);

            rows.Add(new PraiseRow(engine, 2, 1, IsDuplicate));
            var second = new PraiseRow(engine, 2, 2, IsDuplicate);
            rows.Add(second);

            var combo = CreateBoundComboBox(second, nameof(PraiseRow.ActionId), new[] { 1, 2 });
            Assert.Equal(2, combo.SelectedValue);

            var notified = new List<string?>();
            second.PropertyChanged += (_, args) => notified.Add(args.PropertyName);

            combo.SelectedValue = 1; // дублирующее действие: пара (2, 1) уже есть

            Assert.Equal(2, second.ActionId); // модель отклонила
            Assert.DoesNotContain(notified, n => n == nameof(PraiseRow.ActionId));
            PumpDispatcher();
            Assert.Contains(notified, n => n == nameof(PraiseRow.ActionId));
            Assert.Equal(2, combo.SelectedValue);
        });
    }

    private static System.Windows.Controls.ComboBox CreateBoundComboBox(object dataContext, string path, int[] items)
    {
        var combo = new System.Windows.Controls.ComboBox { ItemsSource = items, DataContext = dataContext };
        combo.SetBinding(
            System.Windows.Controls.ComboBox.SelectedValueProperty,
            new System.Windows.Data.Binding(path)
            {
                Mode = System.Windows.Data.BindingMode.TwoWay,
                UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged,
            });
        return combo;
    }

    private static void PumpDispatcher() =>
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
            System.Windows.Threading.DispatcherPriority.Background, new Action(() => { }));

    private static SocialDynamicsEngine CreateEngineWithTwoNpcsAndRelation()
    {
        var graph = new RelationshipCore.Graphs.DeepGraph();
        var engine = new SocialDynamicsEngine(graph, new ActionDictionary());
        foreach (var id in new[] { 1, 2 })
        {
            graph.AddNode(new RelationshipCore.Nodes.Node(id));
            engine.RegisterNpc(id, new Personality(0f, 0f));
        }

        engine.SetInitialRelation(1, 2, new SocialRelation(0.6f, 0f, 0f, 0f));
        return engine;
    }

    private static object GetPrivateField(MainWindow window, string name)
    {
        var field = typeof(MainWindow).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.True(field is not null, $"Поле {name} не найдено.");
        return field!.GetValue(window)!;
    }

    private static void InvokePrivate(MainWindow window, string name)
    {
        var method = typeof(MainWindow).GetMethod(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.True(method is not null, $"Метод {name} не найден.");
        // Обработчики *_Click ждут (sender, e); методы без параметров — пустой список.
        object?[] args = method!.GetParameters().Length == 0 ? Array.Empty<object?>() : new object?[] { null, null };
        method.Invoke(window, args);
    }

    private static void InvokePrivate(MainWindow window, string name, Type[] paramTypes, object?[] args)
    {
        var method = typeof(MainWindow).GetMethod(
            name,
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
            null,
            paramTypes,
            null);
        Assert.True(method is not null, $"Метод {name} не найден.");
        method!.Invoke(window, args);
    }

    private sealed class TempFile : IDisposable
    {
        public string Path { get; }
        public TempFile() => Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), System.IO.Path.GetRandomFileName());
        public void Dispose()
        {
            try { if (File.Exists(Path)) File.Delete(Path); } catch { /* игнорируем занятые файлы */ }
        }
    }

    private sealed class WindowHost : IDisposable
    {
        public MainWindow Window { get; }
        public WindowHost() => Window = new MainWindow();
        public void Dispose() => Window.Close();
    }

    private static SocialDynamicsEngine CreateEngineWithData()
    {
        var graph = new RelationshipCore.Graphs.DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(new ActionId(10), 0.5f);

        var engine = new SocialDynamicsEngine(graph, actions);
        var node = new RelationshipCore.Nodes.Node(1);
        graph.AddNode(node);
        var state = engine.RegisterNpc(1, new Personality(0.2f, -0.3f));
        state.Appraisal.SetAttitude(2, 0.4f);
        state.Appraisal.SetPraise(new ActionId(10), 0.6f);

        return engine;
    }

    private static int Enumerate(System.Collections.IEnumerable enumerable)
    {
        int count = 0;
        foreach (var _ in enumerable) count++;
        return count;
    }

    /// <summary>
    /// Ручной smoke-сценарий из критериев приёмки задания «Задание_слухи_действия_UI(26.07.26).md»:
    /// 5 персонажей, attitude(5→2)=0.85, действие 1 с effect=-1; слух «1 совершил действие 1 над 2"
    /// от 4 к 5 с certainty=0.5 принимается, порождает эмоции и direct-ребро 5→1,
    /// а также indirect-ребро «знание 5: 1→2». Сохранение/загрузка восстанавливает слух и рёбра.
    /// </summary>
    [Fact]
    public void Smoke_ActionKnowledgeRumor_AcceptedAndAffectsGraphAndEmotions()
    {
        RunInSta(() =>
        {
            var (engine, graph) = BuildActionKnowledgeRumorStand(out var row);

            var parameters = new RumorParameters();
            Assert.True(row.TryBuildKnowledgeItem(out var item, out string error), error);
            var relayed = item!.ForRelay(row.SourceId, parameters.HopDecay, row.Time);
            Assert.True(engine.PerceiveRumor(row.ListenerId, relayed, row.Time, parameters));

            // Certainty после одного хопа: 0.5 × 0.8 = 0.40.
            var rumor = Assert.Single(engine.RumorsOf(5));
            Assert.Equal(0.4f, rumor.Certainty, precision: 5);
            var knowledge = Assert.IsType<ActionKnowledge>(rumor.Relationship);
            Assert.Equal(1, knowledge.AgentId);
            Assert.Equal(1, knowledge.ActionValue);
            Assert.Equal(2, knowledge.PatientId);

            // Эмоции NPC 5 ненулевые (Distress > 0 при effect < 0 и attitude > 0 — слух о
            // совершённом действии даёт Occurred-событие, R4-C4).
            Assert.True(engine.GetState(5).Emotions[EmotionKind.Distress] > 0f);

            // Direct-ребро 5 → 1 с liking < 0.
            var directEdge = graph.GetEdge<SocialRelation>(graph.GetNode(5)!, graph.GetNode(1)!);
            Assert.NotNull(directEdge);
            Assert.True(((SocialRelation)directEdge!.Relationship).Liking < 0f);

            // Indirect-ребро «знание 5: 1 → 2».
            var indirectEdge = graph.GetIndirectEdges(graph.GetNode(5)!)
                .SingleOrDefault(e => e.From.EntityId == 1 && e.To.EntityId == 2);
            Assert.NotNull(indirectEdge);
        });
    }

    [Fact]
    public void Smoke_ActionKnowledgeRumor_SurvivesSaveLoad()
    {
        RunInSta(() =>
        {
            var (engine, _) = BuildActionKnowledgeRumorStand(out var row);

            var parameters = new RumorParameters();
            Assert.True(row.TryBuildKnowledgeItem(out var item, out _));
            var relayed = item!.ForRelay(row.SourceId, parameters.HopDecay, row.Time);
            Assert.True(engine.PerceiveRumor(row.ListenerId, relayed, row.Time, parameters));

            using var tempFile = new TempFile();
            var json = SnapshotJson.Serialize(SnapshotMapper.Capture(engine));
            File.WriteAllText(tempFile.Path, json);

            var loaded = SnapshotMapper.Restore(SnapshotJson.Deserialize(File.ReadAllText(tempFile.Path)));
            var loadedEngine = loaded.Engine;
            var loadedGraph = loaded.Graph;

            var loadedRumor = Assert.Single(loadedEngine.RumorsOf(5));
            Assert.Equal(0.4f, loadedRumor.Certainty, precision: 5);
            Assert.IsType<ActionKnowledge>(loadedRumor.Relationship);

            Assert.NotNull(loadedGraph.GetEdge<SocialRelation>(loadedGraph.GetNode(5)!, loadedGraph.GetNode(1)!));
            Assert.NotNull(loadedGraph.GetIndirectEdges(loadedGraph.GetNode(5)!)
                .SingleOrDefault(e => e.From.EntityId == 1 && e.To.EntityId == 2));
        });
    }

    /// <summary>
    /// Общий стенд для двух ActionKnowledgeRumor-тестов: 5 NPC, действие effect=-1,
    /// attitude(5→2)=0.85, слух «1 действовал на 2». Возвращает движок, граф и строку слуха.
    /// </summary>
    private static (SocialDynamicsEngine Engine, DeepGraph Graph) BuildActionKnowledgeRumorStand(out RumorRow row)
    {
        using var host = new WindowHost();
        var window = host.Window;
        window.Show();

        for (int i = 0; i < 5; i++)
        {
            InvokePrivate(window, "AddNpc_Click");
        }

        InvokePrivate(window, "AddAction_Click");
        window.Actions[0].Effect = -1f;

        var engine = window.Session.Engine;
        engine.SetInitialRelation(5, 2, new SocialRelation(0.85f, 0f, 0f, 0f));

        row = new RumorRow
        {
            SourceId = 4,
            ListenerId = 5,
            AgentId = 1,
            ActionId = 1,
            PatientId = 2,
            Certainty = 0.5f,
            Time = 0f,
        };

        return (engine, window.Session.Graph);
    }
}
