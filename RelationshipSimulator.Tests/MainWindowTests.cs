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
    public void RelayRumor_Accepted_ResultingCertaintyUnavailable_MessageSaysSo()
    {
        // Г4 (группа А): итоговая уверенность null (принятая запись уже вытеснена из
        // хранилища получателя лимитом слухов) — сообщение обязано явно сказать о
        // недоступности значения, а не показать пустое число «итоговая: .».
        string message = MainWindow.BuildRelayResultMessage(
            relayOk: true, accepted: true, initialCertainty: 1f, resultingCertainty: null, panelSwitchedToId: null);
        Assert.DoesNotContain("итоговая: .", message);
        Assert.Contains("недоступна", message);

        // Суффикс про переключение панели добавляется и в этом случае.
        string withSwitch = MainWindow.BuildRelayResultMessage(
            relayOk: true, accepted: true, initialCertainty: 1f, resultingCertainty: null, panelSwitchedToId: 4);
        Assert.Contains("Панель знаний переключена на персонажа 4", withSwitch);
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

            foreach (var gridName in new[] { "AttitudeGrid", "PraiseGrid", "MeritGrid", "InitialRelationGrid", "EventGrid", "RumorGrid" })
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
            SelectTab(window, "Сценарий");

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

            SelectTab(window, "Сценарий");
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

            SelectTab(window, "Слухи");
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

            SelectTab(window, "Сценарий");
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

    // ====================================================================
    // TASK_initial_relations_ui.md: генерируемая таблица начальных отношений
    // (флажок наличия, вычисляемые свойства), устаревание результата,
    // утечки ключей в AttitudeRow/PraiseRow, дефекты Б1/Б2/Б3.
    // ====================================================================

    /// <summary>Находит строку начальных отношений по паре (FromId, ToId).</summary>
    private static InitialRelationRow RelationRow(MainWindow window, int fromId, int toId) =>
        window.InitialRelations.Single(r => r.FromId == fromId && r.ToId == toId);

    private static bool ResultsStale(MainWindow window) => (bool)GetPrivateField(window, "_resultsStale");

    /// <summary>
    /// Прогоняет очередь диспетчера до завершения рендер-фазы: тестовый STA-поток не крутит
    /// цикл сообщений, поэтому без этого визуальные контейнеры виртуализованных строк
    /// не материализуются.
    /// </summary>
    private static void PumpRender(System.Windows.Threading.DispatcherObject element)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        element.Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Render,
            new Action(() => frame.Continue = false));
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    private static void SelectTab(MainWindow window, string header)
    {
        var tabs = (System.Windows.Controls.TabControl)GetPrivateField(window, "MainTabControl");
        tabs.SelectedItem = tabs.Items.Cast<System.Windows.Controls.TabItem>()
            .Single(t => (string)t.Header == header);
    }

    [Fact]
    public void InitialRelations_ThreeNpcs_GenerateSixRowsWithoutSelfPairs()
    {
        // §4.1: три персонажа дают ровно шесть строк; ни одной с FromId == ToId.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");

            Assert.Equal(6, window.InitialRelations.Count);
            Assert.DoesNotContain(window.InitialRelations, r => r.FromId == r.ToId);
        });
    }

    [Fact]
    public void InitialRelations_AddFourthNpc_TwelveRowsAndValuesPreserved()
    {
        // §4.2: добавление четвёртого персонажа даёт двенадцать строк; значения ранее
        // заполненных пар не изменились.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");

            var row12 = RelationRow(window, 1, 2);
            row12.Exists = true;
            row12.Liking = 0.5f;

            InvokePrivate(window, "AddNpc_Click"); // NPC 4

            Assert.Equal(12, window.InitialRelations.Count);
            var reread = RelationRow(window, 1, 2);
            Assert.True(reread.Exists);
            Assert.Equal(0.5f, reread.Liking, precision: 5);
        });
    }

    [Fact]
    public void InitialRelations_DeleteNpc_RemovesRowsAndEdgesInBothDirections()
    {
        // §4.3: удаление персонажа убирает строки с его участием и рёбра в обе стороны;
        // остальные значения не изменились.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");

            RelationRow(window, 1, 2).Exists = true;
            RelationRow(window, 1, 2).Liking = 0.5f;
            RelationRow(window, 2, 1).Exists = true;
            RelationRow(window, 2, 1).Liking = -0.3f;
            RelationRow(window, 1, 3).Exists = true;
            RelationRow(window, 1, 3).Liking = 0.7f;

            var engine = window.Session.Engine;
            InvokePrivate(window, "DeleteNpc", new[] { typeof(int) }, new object?[] { 2 });

            Assert.Equal(2, window.InitialRelations.Count); // остались пары 1→3 и 3→1
            Assert.Null(engine.GetInitialRelation(1, 2));
            Assert.Null(engine.GetInitialRelation(2, 1));
            Assert.Null(engine.GetInitialRelation(2, 3));
            Assert.Null(engine.GetInitialRelation(3, 2));

            var row13 = RelationRow(window, 1, 3);
            Assert.True(row13.Exists);
            Assert.Equal(0.7f, row13.Liking, precision: 5);
        });
    }

    [Fact]
    public void InitialRelations_RowOrder_DependsOnlyOnPairNotInsertionHistory()
    {
        // §4.4: порядок строк — по паре (FromId, ToId), а не по истории добавления персонажей.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");

            Assert.Equal(
                new[] { (1, 2), (1, 3), (2, 1), (2, 3), (3, 1), (3, 2) },
                window.InitialRelations.Select(r => (r.FromId, r.ToId)).ToArray());

            // Удаление и повторное добавление (новый id 4) не меняют сортировку по паре.
            InvokePrivate(window, "DeleteNpc", new[] { typeof(int) }, new object?[] { 2 });
            InvokePrivate(window, "AddNpc_Click"); // NPC 4

            Assert.Equal(
                new[] { (1, 3), (1, 4), (3, 1), (3, 4), (4, 1), (4, 3) },
                window.InitialRelations.Select(r => (r.FromId, r.ToId)).ToArray());
        });
    }

    [Fact]
    public void InitialRelations_NewRows_UncheckedByDefaultAndNoEdges()
    {
        // §4.5: снятый флажок у новой строки — по умолчанию; ребра в графе нет.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");

            Assert.All(window.InitialRelations, r => Assert.False(r.Exists));
            Assert.Null(window.Session.Engine.GetInitialRelation(1, 2));
            Assert.Null(window.Session.Engine.GetInitialRelation(2, 1));
        });
    }

    [Fact]
    public void InitialRelations_CheckCreatesZeroEdge_UncheckRemovesIt()
    {
        // §4.6: постановка флажка создаёт ребро с нулевыми значениями; снятие — удаляет ребро.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");

            var row = RelationRow(window, 1, 2);
            row.Exists = true;

            var relation = window.Session.Engine.GetInitialRelation(1, 2);
            Assert.NotNull(relation);
            Assert.Equal(0f, relation!.Liking, precision: 5);
            Assert.Equal(0f, relation.Dominance, precision: 5);
            Assert.Equal(0f, relation.Familiarity, precision: 5);
            Assert.Equal(0f, relation.Solidarity, precision: 5);

            row.Exists = false;
            Assert.Null(window.Session.Engine.GetInitialRelation(1, 2));
            Assert.False(row.Exists);
        });
    }

    [Fact]
    public void InitialRelations_ValueInputWithUncheckedFlag_CreatesNoEdge()
    {
        // §4.7: ввод значения при снятом флажке ребра не создаёт.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");

            var row = RelationRow(window, 1, 2);
            row.Liking = 0.7f;

            Assert.Null(window.Session.Engine.GetInitialRelation(1, 2));
            Assert.Equal(0f, row.Liking, precision: 5); // геттер читает отсутствующее ребро
        });
    }

    [Fact]
    public void InitialRelations_ZeroEdgeAndMissingEdge_AreDistinguishable()
    {
        // §4.8: ребро с нулевыми значениями и отсутствие ребра различимы через Exists.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");

            RelationRow(window, 1, 2).Exists = true; // ребро с нулями

            Assert.True(RelationRow(window, 1, 2).Exists);
            Assert.False(RelationRow(window, 2, 1).Exists);
            Assert.NotNull(window.Session.Engine.GetInitialRelation(1, 2));
            Assert.Null(window.Session.Engine.GetInitialRelation(2, 1));
        });
    }

    [Fact]
    public void InitialRelations_DirectModelChange_ReflectedAfterRefresh()
    {
        // §4.9: изменение отношения в графе напрямую и последующий Refresh() отражаются в строке.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");

            var row = RelationRow(window, 1, 2);
            row.Exists = true;

            window.Session.Engine.SetInitialRelation(1, 2, new SocialRelation(0.4f, -0.2f, 0.1f, 0.9f));
            row.Refresh();

            Assert.Equal(0.4f, row.Liking, precision: 5);
            Assert.Equal(-0.2f, row.Dominance, precision: 5);
            Assert.Equal(0.1f, row.Familiarity, precision: 5);
            Assert.Equal(0.9f, row.Solidarity, precision: 5);
        });
    }

    [Fact]
    public void InitialRelations_Rebuild_DoesNotChangeGraph()
    {
        // §4.10: пересоздание строк (RebuildInitialRelationRows) не меняет ни одного значения в графе.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");

            RelationRow(window, 1, 2).Exists = true;
            RelationRow(window, 1, 2).Liking = 0.5f;
            RelationRow(window, 2, 1).Exists = true;
            RelationRow(window, 2, 1).Dominance = -0.4f;

            var engine = window.Session.Engine;
            InvokePrivate(window, "RebuildInitialRelationRows");

            Assert.Equal(2, window.InitialRelations.Count);
            Assert.Equal(0.5f, engine.GetInitialRelation(1, 2)!.Liking, precision: 5);
            Assert.Equal(-0.4f, engine.GetInitialRelation(2, 1)!.Dominance, precision: 5);
            Assert.True(RelationRow(window, 1, 2).Exists);
            Assert.True(RelationRow(window, 2, 1).Exists);
        });
    }

    /// <summary>
    /// Общий стенд тестов 11/12: два NPC, действие с effect=-1, отношение 1→2 с Liking=0.5,
    /// attitude персонажа 1 к себе 0.8; событие «2 вредит 1» меняет отношение 1→2 по ходу прогона.
    /// </summary>
    private static MainWindow BuildRunChangingRelation(out WindowHost host)
    {
        host = new WindowHost();
        var window = host.Window;
        window.Show();

        InvokePrivate(window, "AddNpc_Click"); // NPC 1
        InvokePrivate(window, "AddNpc_Click"); // NPC 2
        InvokePrivate(window, "AddAction_Click"); // действие 1
        window.Actions[0].Effect = -1f;

        var row12 = RelationRow(window, 1, 2);
        row12.Exists = true;
        row12.Liking = 0.5f;

        // Ветка желательности: attitude воспринимающего к пациенту (себе) ненулевой.
        window.Attitudes.Add(new AttitudeRow(window.Session.Engine, 1, 1, (_, _, _) => false) { Attitude = 0.8f });
        window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred });

        InvokePrivate(window, "RunScenario_Click");
        return window;
    }

    [Fact]
    public void InitialRelations_AfterRun_RowShowsInitialValue_NotCurrent()
    {
        // §4.11: после прогона, изменившего отношение, строка показывает НАЧАЛЬНОЕ значение,
        // а вкладка графа — текущее (она читает текущие рёбра, здесь — через GetCurrentRelation).
        RunInSta(() =>
        {
            var window = BuildRunChangingRelation(out var host);
            using (host)
            {
                var engine = window.Session.Engine;
                var current = engine.GetCurrentRelation(1, 2);
                Assert.NotNull(current);
                Assert.NotEqual(0.5f, current!.Liking, precision: 5); // прогон изменил отношение

                Assert.Equal(0.5f, RelationRow(window, 1, 2).Liking, precision: 5); // строка — начальное
                Assert.Equal(0.5f, engine.GetInitialRelation(1, 2)!.Liking, precision: 5);
            }
        });
    }

    [Fact]
    public void InitialRelations_EditAfterRun_ResetsHistoryToSingleEntry()
    {
        // §4.12: правка значения в строке после прогона сбрасывает историю ребра к одной записи —
        // начальное и текущее значения совпадают с введённым.
        RunInSta(() =>
        {
            var window = BuildRunChangingRelation(out var host);
            using (host)
            {
                RelationRow(window, 1, 2).Liking = 0.1f;

                var engine = window.Session.Engine;
                Assert.Equal(0.1f, engine.GetInitialRelation(1, 2)!.Liking, precision: 5);
                Assert.Equal(0.1f, engine.GetCurrentRelation(1, 2)!.Liking, precision: 5);
            }
        });
    }

    [Fact]
    public void ResultsStale_SetOnAnyInputChange_ClearedByRun()
    {
        // §4.13: изменение любого входного набора выставляет флаг устаревания;
        // успешный прогон его снимает.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2
            InvokePrivate(window, "AddAction_Click"); // действие 1
            InvokePrivate(window, "RunScenario_Click");
            Assert.False(ResultsStale(window));

            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1 });
            Assert.True(ResultsStale(window)); // события
            InvokePrivate(window, "RunScenario_Click");
            Assert.False(ResultsStale(window));

            window.Attitudes.Add(new AttitudeRow(window.Session.Engine, 1, 1, (_, _, _) => false));
            Assert.True(ResultsStale(window)); // субъективные оценки
            InvokePrivate(window, "RunScenario_Click");
            Assert.False(ResultsStale(window));

            window.Praises.Add(new PraiseRow(window.Session.Engine, 1, 1));
            Assert.True(ResultsStale(window)); // praises
            InvokePrivate(window, "RunScenario_Click");
            Assert.False(ResultsStale(window));

            window.Rumors.Add(new RumorRow { SourceId = 1, ListenerId = 2, AgentId = 1, ActionId = 1, PatientId = 2 });
            Assert.True(ResultsStale(window)); // слухи
            InvokePrivate(window, "RunScenario_Click");
            Assert.False(ResultsStale(window));

            InvokePrivate(window, "AddAction_Click"); // действия
            Assert.True(ResultsStale(window));
            InvokePrivate(window, "RunScenario_Click");
            Assert.False(ResultsStale(window));

            InvokePrivate(window, "AddNpc_Click"); // состав персонажей (перегенерирует и отношения)
            Assert.True(ResultsStale(window));
        });
    }

    [Fact]
    public void ResultsStale_SwitchToGraphTab_RerunsAndClearsFlag()
    {
        // §4.14: переход на вкладку графа при выставленном флаге выполняет пересчёт и снимает флаг.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddAction_Click");
            InvokePrivate(window, "RunScenario_Click");
            Assert.False(ResultsStale(window));

            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(window, "ResultsText");
            resultsText.Text = string.Empty; // маркер: пересчёт заполнит блок заново

            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1 });
            Assert.True(ResultsStale(window));

            SelectTab(window, "Граф отношений");
            // Пересчёт отложен (DispatcherPriority.Background): до прокачки очереди флаг
            // ещё взведён, после — снят (TASK_ui_diagnostics_reentrancy_rev4.md, §5.1).
            Assert.True(ResultsStale(window));
            PumpDispatcher();

            Assert.False(ResultsStale(window));
            Assert.Contains("[Запуск сценария", resultsText.Text);
        });
    }

    [Fact]
    public void ResultsStale_SwitchToNonResultTab_DoesNotRerun()
    {
        // §4.15: переход на вкладку, не показывающую результат, пересчёта не выполняет.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            Assert.True(ResultsStale(window));

            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(window, "ResultsText");
            SelectTab(window, "Слухи");
            PumpDispatcher();

            Assert.True(ResultsStale(window));
            Assert.False((bool)GetPrivateField(window, "_recalcScheduled"));
            Assert.Empty(resultsText.Text);
        });
    }

    // ====================================================================
    // TASK_ui_diagnostics_reentrancy_rev4.md, §5: отложенный пересчёт вкладок
    // результата (Dispatcher.BeginInvoke + флаг «пересчёт запланирован»).
    // ====================================================================

    [Fact]
    public void ResultsStale_TwoResultTabSwitches_ScheduleSingleRerun()
    {
        // §5.2: двукратное переключение на вкладки результата при взведённом флаге ставит
        // в очередь ровно один пересчёт — второй подавляется флагом «запланирован».
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddAction_Click");
            InvokePrivate(window, "RunScenario_Click");
            Assert.False(ResultsStale(window));

            // Счётчик прогонов: каждый пересчёт пересобирает InitialRelations через Clear(),
            // что даёт Reset в CollectionChanged.
            int resetCount = 0;
            window.InitialRelations.CollectionChanged += (_, e) =>
            {
                if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
                {
                    resetCount++;
                }
            };

            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(window, "ResultsText");
            resultsText.Text = string.Empty; // маркер: пересчёт заполнит блок заново

            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1 });
            Assert.True(ResultsStale(window));

            SelectTab(window, "Графики эмоций");
            // Прогон отложен: синхронно ничего не выполнилось, пересчёт стоит в очереди.
            Assert.True(ResultsStale(window));
            Assert.True((bool)GetPrivateField(window, "_recalcScheduled"));
            Assert.Empty(resultsText.Text);

            SelectTab(window, "Граф отношений"); // повторная постановка подавлена флагом
            Assert.True((bool)GetPrivateField(window, "_recalcScheduled"));

            PumpDispatcher();

            Assert.False(ResultsStale(window));
            Assert.False((bool)GetPrivateField(window, "_recalcScheduled"));
            Assert.Equal(1, resetCount);
            Assert.Contains("[Запуск сценария", resultsText.Text);
        });
    }

    [Fact]
    public void ResultsStale_FailedDeferredRun_KeepsStaleFlag()
    {
        // §5.4: неуспешный отложенный прогон флаг устаревания не снимает — показанное
        // не соответствует введённому. Флаг «запланирован» при этом снимается выполнением.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddAction_Click");
            InvokePrivate(window, "RunScenario_Click");
            Assert.False(ResultsStale(window));

            // Непривязанная строка оценок (цель 0) взводит флаг и роняет прогон ошибкой
            // до пересоздания движка — безопасный путь неуспеха.
            window.Attitudes.Add(new AttitudeRow(window.Session.Engine, 1, 0, (_, _, _) => false));
            Assert.True(ResultsStale(window));

            SelectTab(window, "Графики эмоций");
            PumpDispatcher();

            Assert.True(ResultsStale(window));
            Assert.False((bool)GetPrivateField(window, "_recalcScheduled"));
            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(window, "ResultsText");
            Assert.Contains("не привязаны", resultsText.Text);
        });
    }

    [Fact]
    public void ResultsStale_EmptyRoster_NotScheduled_ThenRerunsAfterNpcAdded()
    {
        // §5.5: при пустом составе пересчёт в очередь не ставится (иначе флаг «запланирован»
        // повис бы взведённым); после добавления персонажа переход на вкладку результата
        // отрабатывает нормально.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            Assert.True(ResultsStale(window)); // флаг взведён с самого начала
            Assert.Empty(window.Npcs);

            SelectTab(window, "Графики эмоций");
            Assert.False((bool)GetPrivateField(window, "_recalcScheduled"));
            PumpDispatcher();
            Assert.True(ResultsStale(window)); // пересчёта не было — флаг на месте
            Assert.False((bool)GetPrivateField(window, "_recalcScheduled"));

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddAction_Click");

            SelectTab(window, "Сценарий"); // вкладка ввода: пересчёт не планируется
            Assert.False((bool)GetPrivateField(window, "_recalcScheduled"));

            SelectTab(window, "Графики эмоций");
            Assert.True((bool)GetPrivateField(window, "_recalcScheduled"));
            PumpDispatcher();

            Assert.False(ResultsStale(window));
            Assert.False((bool)GetPrivateField(window, "_recalcScheduled"));
            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(window, "ResultsText");
            Assert.Contains("[Запуск сценария", resultsText.Text);
        });
    }

    [Fact]
    public void ResultsStale_RumorRelayDoesNotSetFlag_InputEditDoes()
    {
        // §4 шага 4 (вариант 4): передача слуха (RelayRumor) флаг устаревания НЕ взводит —
        // отложенный пересчёт запускает последующая правка входных данных.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            for (int i = 0; i < 4; i++)
            {
                InvokePrivate(window, "AddNpc_Click");
            }

            InvokePrivate(window, "AddAction_Click");
            InvokePrivate(window, "RunScenario_Click");
            Assert.False(ResultsStale(window));

            var engine = window.Session.Engine;
            engine.Perceive(3, GameEvent.Occurred(1, new ActionId(1), 2), time: 0f);
            Assert.True(engine.RelayRumor(3, 4, 1, 2, typeof(ActionKnowledge), time: 1f));
            Assert.False(ResultsStale(window)); // передача слуха флаг не взводит

            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1 });
            Assert.True(ResultsStale(window)); // правка входных данных — взводит

            SelectTab(window, "Граф отношений");
            PumpDispatcher();

            Assert.False(ResultsStale(window));
            Assert.False((bool)GetPrivateField(window, "_recalcScheduled"));
        });
    }

    [Fact]
    public void InitialRelationGrid_CellEditEnding_MarksResultsStale()
    {
        // §5.6: правка ячейки грида отношений взводит флаг устаревания через CellEditEnding —
        // и текстовая ячейка (Liking), и флажок наличия отношения (Exists).
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "RunScenario_Click");
            Assert.False(ResultsStale(window));

            var row = RelationRow(window, 1, 2);
            var grid = (System.Windows.Controls.DataGrid)GetPrivateField(window, "InitialRelationGrid");

            // Грид живёт на вкладке «Начальные отношения»: материализуем визуальное дерево.
            SelectTab(window, "Начальные отношения");
            grid.ScrollIntoView(row);
            PumpRender(grid);

            // Флажок «Есть отношение» (колонка 0): BeginEdit → переключение → CommitEdit.
            grid.Focus();
            grid.CurrentCell = new System.Windows.Controls.DataGridCellInfo(row, grid.Columns[0]);
            grid.BeginEdit();
            var checkBox = Assert.IsType<System.Windows.Controls.CheckBox>(grid.Columns[0].GetCellContent(row));
            checkBox.IsChecked = true;
            InvokePrivate(window, "CommitAllGridEdits");

            Assert.True(row.Exists);
            Assert.True(ResultsStale(window)); // флажок взвёл флаг через CellEditEnding

            InvokePrivate(window, "RunScenario_Click");
            Assert.False(ResultsStale(window));

            // Прогон пересобрал InitialRelations (Clear()+Add) — ссылка на строку устарела.
            row = RelationRow(window, 1, 2);

            // Текстовая ячейка Liking (колонка 3).
            grid.ScrollIntoView(row);
            PumpRender(grid);
            grid.Focus();
            grid.CurrentCell = new System.Windows.Controls.DataGridCellInfo(row, grid.Columns[3]);
            grid.BeginEdit();
            var textBox = Assert.IsType<System.Windows.Controls.TextBox>(grid.Columns[3].GetCellContent(row));
            textBox.Text = "1";
            InvokePrivate(window, "CommitAllGridEdits");

            Assert.Equal(1f, row.Liking, precision: 5);
            Assert.True(ResultsStale(window)); // текстовая правка взвела флаг через CellEditEnding
        });
    }

    // ====================================================================
    // TASK_ui_routed_events_and_replay_rev1.md: фильтр всплывающего SelectionChanged (Н1)
    // и единообразная обработка неизвестного идентификатора в событии (Н2).
    // ====================================================================

    [Fact]
    public void BubbledSelectionChanged_FromNestedGrid_DoesNotCommitOrSchedule()
    {
        // §5.1 (Н1): всплывшее SelectionChanged от вложенного Selector не вызывает
        // CommitAllGridEdits и не запускает пересчёт, даже при взведённом флаге устаревания.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");
            RelationRow(window, 1, 2).Exists = true;
            InvokePrivate(window, "RunScenario_Click");
            Assert.False(ResultsStale(window));

            // Прогон пересобрал InitialRelations — ссылка на строку берём заново.
            var row = RelationRow(window, 1, 2);
            var grid = (System.Windows.Controls.DataGrid)GetPrivateField(window, "InitialRelationGrid");

            SelectTab(window, "Начальные отношения");
            grid.ScrollIntoView(row);
            PumpRender(grid);

            // Незафиксированная правка ячейки — маркер: если обработчик вызовет
            // CommitAllGridEdits, значение уедет в модель.
            grid.Focus();
            grid.CurrentCell = new System.Windows.Controls.DataGridCellInfo(row, grid.Columns[3]);
            grid.BeginEdit();
            var textBox = Assert.IsType<System.Windows.Controls.TextBox>(grid.Columns[3].GetCellContent(row));
            textBox.Text = "0.5";

            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1 });
            Assert.True(ResultsStale(window));

            // Всплывающее событие от грида: обработчик вкладок обязан его игнорировать.
            grid.RaiseEvent(new System.Windows.Controls.SelectionChangedEventArgs(
                System.Windows.Controls.Primitives.Selector.SelectionChangedEvent,
                Array.Empty<object>(), new object[] { row }));

            Assert.True(ResultsStale(window)); // пересчёт не запланирован и не выполнен
            Assert.False((bool)GetPrivateField(window, "_recalcScheduled"));
            Assert.Equal(0f, row.Liking, precision: 5); // правка не зафиксирована: CommitAllGridEdits не вызывался
        });
    }

    [Fact]
    public void ChartNpcSelector_Change_WithStaleFlag_DoesNotScheduleRecalc()
    {
        // §5.3 (Н1): смена персонажа в выпадающем списке на вкладке «Графики эмоций» при
        // взведённом флаге пересчёта не вызывает — всплывшее SelectionChanged отфильтровано.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddAction_Click");
            InvokePrivate(window, "RunScenario_Click");
            Assert.False(ResultsStale(window));

            SelectTab(window, "Графики эмоций");
            PumpDispatcher();
            Assert.False((bool)GetPrivateField(window, "_recalcScheduled"));

            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(window, "ResultsText");
            string marker = resultsText.Text;

            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1 });
            Assert.True(ResultsStale(window));

            // Смена персонажа в комбобоксе: событие всплывает в обработчик вкладок, но
            // OriginalSource — ComboBox, а не TabControl.
            var selector = (System.Windows.Controls.ComboBox)GetPrivateField(window, "ChartNpcSelector");
            selector.SelectedItem = window.Npcs[1];

            Assert.True(ResultsStale(window));
            Assert.False((bool)GetPrivateField(window, "_recalcScheduled"));
            PumpDispatcher();
            Assert.Equal(marker, resultsText.Text); // пересчёта не было
        });
    }

    [Fact]
    public void RebuildChart_UnknownPerceiverId_ShowsMessageInsteadOfCrashing()
    {
        // §5.4 (Н2): событие с PerceiverId = 0 — сообщение вместо необработанного исключения
        // при построении графика. Реплей в SampleEmotions бросает то же InvalidOperationException,
        // что ловит RunScenario, — теперь его ловит и RebuildChart.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddAction_Click");

            window.Events.Add(new EventRow { PerceiverId = 0, AgentId = 1, ActionId = 1, PatientId = 2, Status = EventStatus.Occurred });
            InvokePrivate(window, "RunScenario_Click"); // раньше: крах приложения в RebuildChart

            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(window, "ResultsText");
            Assert.Contains("не зарегистрирован", resultsText.Text);
            Assert.Contains("EntityId уже добавленных персонажей", resultsText.Text);

            var plot = (OxyPlot.Wpf.PlotView)GetPrivateField(window, "EmotionPlot");
            Assert.NotNull(plot.Model);
            Assert.Contains("не зарегистрирован", plot.Model!.Title);
            Assert.Empty(plot.Model.Series);
        });
    }

    [Fact]
    public void RebuildChart_UnknownAgentOrPatientId_ShowsRowNumberedError()
    {
        // Тест переписан по §5.1 TASK_implementation_state_integrity_rev1.md (прежнее имя —
        // RebuildChart_UnknownAgentOrPatientId_NoUnhandledException). До правки неизвестный
        // AgentId молча регистрировал узел неявно (E4-K6 на уровне ядра), а дефект §3
        // («AgentId=0 от новой пустой строки молча создаёт узел 0») требовал валидации:
        // теперь несуществующий агент/пациент отклоняется ПОНЯТНОЙ ошибкой с номером строки
        // и в блоке «Результат», и на месте графика, а состояние не меняется (атомарность §8).
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddAction_Click");

            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(window, "ResultsText");
            var plot = (OxyPlot.Wpf.PlotView)GetPrivateField(window, "EmotionPlot");

            // AgentId = 99 не зарегистрирован: прогон отклонён валидацией, сообщение с номером
            // строки показано и в блоке «Результат», и на месте графика — без исключений.
            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 99, ActionId = 1, PatientId = 2, Status = EventStatus.Occurred, Time = 0f });
            InvokePrivate(window, "RunScenario_Click");

            Assert.Contains("Строка 1", resultsText.Text);
            Assert.Contains("AgentId = 99", resultsText.Text);
            Assert.Contains("EntityId уже добавленных персонажей", resultsText.Text);
            Assert.NotNull(plot.Model);
            Assert.Contains("AgentId = 99", plot.Model!.Title);
            Assert.Empty(plot.Model.Series);
            // Атомарность: неуспешный прогон не применён — узел 99 не создан, эмоций нет.
            Assert.Null(window.Session.Graph.GetNode(99));
            Assert.Equal(EmotionVector.Zero, window.Session.Engine.GetState(1).Emotions);

            // PatientId = 99 в шаге-наблюдении: наблюдаемый обязан быть зарегистрированным NPC.
            window.Events.Add(new EventRow { Kind = StepKind.Observation, PerceiverId = 1, PatientId = 99, Time = 1f });
            InvokePrivate(window, "RunScenario_Click");

            Assert.Contains("Строка 2", resultsText.Text);
            Assert.Contains("PatientId = 99", resultsText.Text);
            Assert.NotNull(plot.Model);
            Assert.Contains("PatientId = 99", plot.Model!.Title);
            Assert.Empty(plot.Model.Series);
        });
    }

    [Fact]
    public void SaveLoad_RoundTrip_PreservesAllThreeTables()
    {
        // §4.16: сохранение и загрузка — набор строк, флажки и значения совпадают с исходными
        // для всех трёх таблиц (отношения, attitudes, praises).
        RunInSta(() =>
        {
            using var hostA = new WindowHost();
            var windowA = hostA.Window;
            windowA.Show();

            InvokePrivate(windowA, "AddNpc_Click"); // NPC 1
            InvokePrivate(windowA, "AddNpc_Click"); // NPC 2
            InvokePrivate(windowA, "AddAction_Click"); // действие 1

            var engineA = windowA.Session.Engine;
            var row12 = RelationRow(windowA, 1, 2);
            row12.Exists = true;
            row12.Liking = 0.5f;
            row12.Dominance = -0.2f;
            row12.Familiarity = 0.1f;
            row12.Solidarity = 0.3f;
            // Цель 5 — не-NPC сущность: attitude хранится в Appraisal, а не на ребре.
            windowA.Attitudes.Add(new AttitudeRow(engineA, 1, 5, (_, _, _) => false) { Attitude = 0.7f });
            windowA.Praises.Add(new PraiseRow(engineA, 1, 1) { Praise = 0.6f });

            using var tempFile = new TempFile();
            windowA.Session.SaveToAsync(tempFile.Path, windowA.Events).GetAwaiter().GetResult();

            using var hostB = new WindowHost();
            var windowB = hostB.Window;
            windowB.Show();

            var result = windowB.Session.LoadFromAsync(tempFile.Path).GetAwaiter().GetResult();
            Assert.True(result.Success, result.Error);
            windowB.RestoreCollectionsFromSnapshot(result.Snapshot!);

            Assert.Equal(2, windowB.InitialRelations.Count);
            var loadedRow = RelationRow(windowB, 1, 2);
            Assert.True(loadedRow.Exists);
            Assert.Equal(0.5f, loadedRow.Liking, precision: 5);
            Assert.Equal(-0.2f, loadedRow.Dominance, precision: 5);
            Assert.Equal(0.1f, loadedRow.Familiarity, precision: 5);
            Assert.Equal(0.3f, loadedRow.Solidarity, precision: 5);
            Assert.False(RelationRow(windowB, 2, 1).Exists);

            var attitude = Assert.Single(windowB.Attitudes);
            Assert.Equal(1, attitude.OwnerId);
            Assert.Equal(5, attitude.TargetEntityId);
            Assert.Equal(0.7f, attitude.Attitude, precision: 5);

            var praise = Assert.Single(windowB.Praises);
            Assert.Equal(1, praise.OwnerId);
            Assert.Equal(1, praise.ActionId);
            Assert.Equal(0.6f, praise.Praise, precision: 5);
        });
    }

    [Fact]
    public void LoadFromAsync_LegacyV5Snapshot_BuildsCorrectRelationsTable()
    {
        // §4.17: фикстура версии 5 (десять эмоций, isHistory: false) — легаси-ветка чтения
        // снапшота обязана иметь покрытие со стороны интерфейса. Два NPC, ребро только 1→2.
        const string json = """
        {
          "version": 5,
          "nodeIds": [1, 2],
          "edges": [
            {
              "ownerId": 1,
              "fromId": 1,
              "toId": 2,
              "isHistory": false,
              "relationships": [
                { "type": "SocialRelation", "liking": 0.5, "dominance": -0.2, "familiarity": 0.1, "solidarity": 0.3 }
              ]
            }
          ],
          "npcs": [
            {
              "entityId": 1,
              "extraversion": 0.2,
              "neuroticism": 0.7,
              "emotions": [0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.75, 0.8, 0.85],
              "lastUpdateTime": 1.5,
              "attitudes": [ { "targetEntityId": 2, "value": 0.5 } ],
              "praises": [ { "actionId": 1, "value": -0.4 } ]
            },
            {
              "entityId": 2,
              "extraversion": 0.1,
              "neuroticism": 0.3,
              "emotions": [0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
              "lastUpdateTime": 0,
              "attitudes": [],
              "praises": []
            }
          ],
          "actions": [ { "actionId": 1, "effect": -0.8 } ],
          "rumors": [],
          "events": [],
          "thresholds": { "Activation": 0.25, "Saturation": 0.75 }
        }
        """;

        RunInSta(() =>
        {
            using var tempFile = new TempFile();
            File.WriteAllText(tempFile.Path, json);

            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            var result = window.Session.LoadFromAsync(tempFile.Path).GetAwaiter().GetResult();
            Assert.True(result.Success, result.Error);
            window.RestoreCollectionsFromSnapshot(result.Snapshot!);

            Assert.Equal(2, window.InitialRelations.Count); // пары 1→2 и 2→1
            var row12 = RelationRow(window, 1, 2);
            Assert.True(row12.Exists); // легаси-ребро (isHistory: false) читается как начальное
            Assert.Equal(0.5f, row12.Liking, precision: 5);
            Assert.Equal(-0.2f, row12.Dominance, precision: 5);
            Assert.Equal(0.1f, row12.Familiarity, precision: 5);
            Assert.Equal(0.3f, row12.Solidarity, precision: 5);
            Assert.False(RelationRow(window, 2, 1).Exists);
        });
    }

    [Fact]
    public void AttitudeRow_KeyChange_RemovesEntryAtOldKey()
    {
        // §4.18: смена цели (и владельца) не оставляет записи по старому ключу (дефект 7).
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2

            var engine = window.Session.Engine;
            // Цель 5 — не-NPC сущность: запись живёт в Appraisal владельца.
            var row = new AttitudeRow(engine, 1, 5, (_, _, _) => false) { Attitude = 0.7f };
            Assert.True(engine.GetState(1).Appraisal.ToAttitudesSnapshot().ContainsKey(5));

            row.TargetEntityId = 6;
            Assert.False(engine.GetState(1).Appraisal.ToAttitudesSnapshot().ContainsKey(5));
            // Значение на новый ключ не переносится: строка показывает хранимое (0).
            Assert.Equal(0f, row.Attitude, precision: 5);

            // То же при смене владельца.
            row.Attitude = 0.4f; // пишет по ключу (1, 6)
            row.OwnerId = 2;
            Assert.False(engine.GetState(1).Appraisal.ToAttitudesSnapshot().ContainsKey(6));
            Assert.Empty(engine.GetState(2).Appraisal.ToAttitudesSnapshot());
        });
    }

    [Fact]
    public void PraiseRow_KeyChange_RemovesEntryAtOldKey()
    {
        // §4.19: смена действия (и владельца) не оставляет записи по старому ключу (дефект 8).
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2
            InvokePrivate(window, "AddAction_Click"); // действие 1
            InvokePrivate(window, "AddAction_Click"); // действие 2

            var engine = window.Session.Engine;
            var row = new PraiseRow(engine, 1, 1) { Praise = 0.7f };
            Assert.True(engine.GetState(1).Appraisal.ToPraisesSnapshot().ContainsKey(1));

            row.ActionId = 2;
            Assert.False(engine.GetState(1).Appraisal.ToPraisesSnapshot().ContainsKey(1));
            Assert.Equal(0f, row.Praise, precision: 5);

            // То же при смене владельца.
            row.Praise = 0.3f; // пишет по ключу (1, 2)
            row.OwnerId = 2;
            Assert.False(engine.GetState(1).Appraisal.ToPraisesSnapshot().ContainsKey(2));
            Assert.Empty(engine.GetState(2).Appraisal.ToPraisesSnapshot());
        });
    }

    [Fact]
    public void InitialRelationGrid_CellEdit_CommittedWithoutLeavingCell()
    {
        // §4.20 (Б3): значение, введённое в грид отношений, сохраняется без выхода из ячейки —
        // CommitAllGridEdits охватывает InitialRelationGrid.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");

            var row = RelationRow(window, 1, 2);
            row.Exists = true;

            var grid = (System.Windows.Controls.DataGrid)GetPrivateField(window, "InitialRelationGrid");
            var likingColumn = grid.Columns[3]; // 0 — флажок, 1 — FromId, 2 — ToId, 3 — Liking

            // Грид живёт на вкладке «Начальные отношения»: пока она не показана, визуальное
            // дерево не создано и ячейки не существуют. Плюс при включённой виртуализации строк
            // ячейку надо материализовать; тестовый STA-поток не крутит цикл сообщений,
            // поэтому рендер-фазу проталкиваем вручную через DispatcherFrame.
            SelectTab(window, "Начальные отношения");
            grid.ScrollIntoView(row);
            PumpRender(grid);

            grid.Focus();
            grid.CurrentCell = new System.Windows.Controls.DataGridCellInfo(row, likingColumn);
            grid.BeginEdit();

            var textBox = Assert.IsType<System.Windows.Controls.TextBox>(likingColumn.GetCellContent(row));
            textBox.Text = "1";

            InvokePrivate(window, "CommitAllGridEdits");

            Assert.Equal(1f, row.Liking, precision: 5);
            Assert.Equal(1f, window.Session.Engine.GetInitialRelation(1, 2)!.Liking, precision: 5);
        });
    }

    [Fact]
    public void RunScenario_SingleEngine_RowsStayBoundToLiveEngine()
    {
        // §4.21 (Б1): прогон создаёт ровно один движок — правки таблиц после прогона уходят
        // в действующий Session.Engine, а не в мёртвый первый экземпляр двойного сброса.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");
            RelationRow(window, 1, 2).Exists = true;

            InvokePrivate(window, "RunScenario_Click");

            var liveEngine = window.Session.Engine;
            RelationRow(window, 1, 2).Liking = 0.3f;
            Assert.Equal(0.3f, liveEngine.GetInitialRelation(1, 2)!.Liking, precision: 5);
            Assert.Equal(0.3f, liveEngine.GetCurrentRelation(1, 2)!.Liking, precision: 5);
        });
    }

    [Fact]
    public void LoadFromAsync_ClearsLastEvents_NoReplayOfPreviousSession()
    {
        // §4.22 (Б2): загрузка снапшота очищает _lastEvents — графики не строятся по событиям
        // предыдущей сессии (SampleEmotions реплеит именно этот список).
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddAction_Click"); // действие 1
            window.Actions[0].Effect = -1f;
            window.Attitudes.Add(new AttitudeRow(window.Session.Engine, 1, 1, (_, _, _) => false) { Attitude = 0.8f });
            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 1, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred });

            InvokePrivate(window, "RunScenario_Click");
            Assert.NotEmpty(window.Session.SampleEmotions(5)); // реплей по событиям прогона

            using var tempFile = new TempFile();
            window.Session.SaveToAsync(tempFile.Path, window.Events).GetAwaiter().GetResult();

            var result = window.Session.LoadFromAsync(tempFile.Path).GetAwaiter().GetResult();
            Assert.True(result.Success, result.Error);
            window.RestoreCollectionsFromSnapshot(result.Snapshot!);

            Assert.Empty(window.Session.SampleEmotions(5));
        });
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

    // ====================================================================
    // TASK_praise_attitude_dataloss_rev2.md: потеря введённых praise и attitude —
    // страховка от удаления чужой записи, свободный ключ новой строке praise,
    // запрет записи по ключу непривязанной строки.
    // ====================================================================

    /// <summary>Вызывает приватный TryAddFreePraiseRow — ту же логику, что у кнопки «Добавить praise».</summary>
    private static bool TryAddFreePraiseRow(MainWindow window)
    {
        var method = typeof(MainWindow).GetMethod(
            "TryAddFreePraiseRow",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.True(method is not null, "Метод TryAddFreePraiseRow не найден.");
        return (bool)method!.Invoke(window, null)!;
    }

    [Fact]
    public void PraiseRow_SharedKey_OwnerChangeOnOtherRow_PreservesEntry()
    {
        // §6.1: две строки на одном ключе (1, 1); значение введено в первую; смена
        // владельца у второй не должна удалять запись, которую показывает первая.
        RunInSta(() =>
        {
            var engine = CreateEngineWithTwoNpcsAndRelation();
            var rows = new List<PraiseRow>();
            bool IsDuplicate(PraiseRow self, int ownerId, int actionId) =>
                rows.Any(r => !ReferenceEquals(r, self) && r.OwnerId == ownerId && r.ActionId == actionId);

            var first = new PraiseRow(engine, 1, 1, IsDuplicate);
            rows.Add(first);
            var second = new PraiseRow(engine, 1, 1, IsDuplicate); // коллизия ключей, как в §1 дефекта
            rows.Add(second);

            first.Praise = 1f;
            second.OwnerId = 2;

            Assert.Equal(1f, engine.GetState(1).Appraisal.ToPraisesSnapshot()[1], precision: 5);
            Assert.Equal(1f, first.Praise, precision: 5); // первая строка по-прежнему показывает своё значение
            Assert.Empty(engine.GetState(2).Appraisal.ToPraisesSnapshot());
        });
    }

    [Fact]
    public void AddPraise_NewRow_GetsFreeKeyAndShowsZero()
    {
        // §6.3 и §6.5: при занятой паре (1, 1) новая строка получает следующую свободную
        // пару в порядке перебора владельцев, затем действий — и показывает 0, а не
        // значение чужой записи.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2
            InvokePrivate(window, "AddAction_Click"); // действие 1

            InvokePrivate(window, "AddPraise_Click");
            var first = window.Praises[0];
            Assert.Equal((1, 1), (first.OwnerId, first.ActionId));
            first.Praise = 0.9f;

            InvokePrivate(window, "AddPraise_Click");
            var second = window.Praises[1];
            Assert.Equal((2, 1), (second.OwnerId, second.ActionId)); // (1, 1) занята
            Assert.Equal(0f, second.Praise, precision: 5);

            // Запись первой строки на месте.
            Assert.Equal(0.9f, window.Session.Engine.GetState(1).Appraisal.ToPraisesSnapshot()[1], precision: 5);
        });
    }

    [Fact]
    public void AddPraise_NoFreePairs_RowNotAdded()
    {
        // §6.4: все пары заняты — строка не добавляется, коллекция не растёт. Ветка
        // ShowError (модальный MessageBox) в тесте не вызывается: проверяется
        // TryAddFreePraiseRow, которым пользуется обработчик кнопки.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddAction_Click"); // действие 1

            InvokePrivate(window, "AddPraise_Click");
            Assert.Single(window.Praises); // единственная пара (1, 1) занята

            Assert.False(TryAddFreePraiseRow(window));
            Assert.Single(window.Praises);
        });
    }

    [Fact]
    public void PraiseRow_Unbound_DoesNotWriteToAppraisal()
    {
        // §6.6: значение, введённое в непривязанную строку praise (ActionId == 0),
        // записи не создаёт.
        RunInSta(() =>
        {
            var engine = CreateEngineWithTwoNpcsAndRelation();
            var row = new PraiseRow(engine, 1, 0) { Praise = 0.5f };

            Assert.True(row.IsUnbound);
            Assert.Empty(engine.GetState(1).Appraisal.ToPraisesSnapshot());
        });
    }

    [Fact]
    public void AttitudeRow_UnboundRows_TargetChangeOnOtherRow_PreservesEntryAtZeroKey()
    {
        // §6.7: две непривязанные строки attitude одного владельца делят ключ (1, 0).
        // После правки ввод значения в такую строку записи не создаёт (§6.8), поэтому
        // запись по ключу 0 подсажена напрямую — как данные, оставшиеся от версии
        // до правки или загруженные из файла. Выбор цели у второй строки не должен
        // её удалить.
        RunInSta(() =>
        {
            var engine = CreateEngineWithTwoNpcsAndRelation();
            engine.GetState(1).Appraisal.SetAttitude(0, 0.8f);

            var rows = new List<AttitudeRow>();
            bool IsDuplicate(AttitudeRow self, int ownerId, int targetId) =>
                targetId != 0 &&
                rows.Any(r => !ReferenceEquals(r, self) && r.OwnerId == ownerId && r.TargetEntityId == targetId);

            rows.Add(new AttitudeRow(engine, 1, 0, IsDuplicate));
            var second = new AttitudeRow(engine, 1, 0, IsDuplicate);
            rows.Add(second);

            second.TargetEntityId = 2;

            Assert.Equal(0.8f, engine.GetState(1).Appraisal.GetAttitude(0), precision: 5);
        });
    }

    [Fact]
    public void AttitudeRow_Unbound_DoesNotWriteToAppraisal()
    {
        // §6.8: значение, введённое в непривязанную строку attitude (цель 0),
        // не создаёт записи по ключу 0.
        RunInSta(() =>
        {
            var engine = CreateEngineWithTwoNpcsAndRelation();
            var row = new AttitudeRow(engine, 1, 0, (_, _, _) => false) { Attitude = 0.5f };

            Assert.True(row.IsUnbound);
            Assert.Empty(engine.GetState(1).Appraisal.ToAttitudesSnapshot());
        });
    }

    [Fact]
    public void AttitudeRow_TargetIsOtherNpc_KeyChangeLeavesAppraisalUntouched()
    {
        // §6.9: цель — другой зарегистрированный NPC; attitude к нему живёт в Liking
        // ребра, поэтому ни ввод значения, ни смена цели не трогают Appraisal владельца
        // (существующее условие принадлежности в RemoveOwnedAttitude сохранено).
        RunInSta(() =>
        {
            var engine = CreateEngineWithTwoNpcsAndRelation(); // NPC 1 и 2, ребро 1→2 с Liking 0.6
            engine.GetState(1).Appraisal.SetAttitude(1, 0.4f); // attitude к себе
            engine.GetState(1).Appraisal.SetAttitude(5, 0.3f); // attitude к не-NPC сущности

            var row = new AttitudeRow(engine, 1, 2, (_, _, _) => false) { Attitude = 0.9f };
            Assert.Equal(0.6f, row.Attitude, precision: 5); // читается из Liking ребра, в Appraisal не пишется

            row.TargetEntityId = 1; // уходим на attitude к себе

            var snapshot = engine.GetState(1).Appraisal.ToAttitudesSnapshot();
            Assert.Equal(0.4f, snapshot[1], precision: 5);
            Assert.Equal(0.3f, snapshot[5], precision: 5);
            Assert.False(snapshot.ContainsKey(2));
        });
    }

    [Fact]
    public void PraiseDataloss_ReproSequence_SaveLoad_PreservesEntry()
    {
        // §6.10: цепочка из §1 до файла — ввести praise владельцу 1, добавить вторую
        // строку на том же ключе (коллизия, как в исходном дефекте), сменить ей владельца
        // на 2, сохранить и загрузить: запись персонажа 1 на месте.
        RunInSta(() =>
        {
            using var hostA = new WindowHost();
            var windowA = hostA.Window;
            windowA.Show();

            InvokePrivate(windowA, "AddNpc_Click"); // NPC 1
            InvokePrivate(windowA, "AddNpc_Click"); // NPC 2
            InvokePrivate(windowA, "AddAction_Click"); // действие 1

            var engineA = windowA.Session.Engine;
            bool IsDuplicate(PraiseRow self, int ownerId, int actionId) =>
                windowA.Praises.Any(r => !ReferenceEquals(r, self) && r.OwnerId == ownerId && r.ActionId == actionId);

            InvokePrivate(windowA, "AddPraise_Click"); // строка на свободном ключе (1, 1)
            var first = windowA.Praises[0];
            first.Praise = 1f;

            // Вторая строка на ТОМ ЖЕ ключе — состояние из §1 (так AddPraise_Click
            // работал до правки).
            var second = new PraiseRow(engineA, 1, 1, IsDuplicate);
            windowA.Praises.Add(second);
            second.OwnerId = 2; // до правки это удаляло запись первой строки

            Assert.Equal(1f, engineA.GetState(1).Appraisal.ToPraisesSnapshot()[1], precision: 5);
            Assert.Equal(0f, second.Praise, precision: 5); // новый ключ (2, 1) — чужого значения нет

            using var tempFile = new TempFile();
            windowA.Session.SaveToAsync(tempFile.Path, windowA.Events).GetAwaiter().GetResult();

            using var hostB = new WindowHost();
            var windowB = hostB.Window;
            windowB.Show();

            var result = windowB.Session.LoadFromAsync(tempFile.Path).GetAwaiter().GetResult();
            Assert.True(result.Success, result.Error);
            windowB.RestoreCollectionsFromSnapshot(result.Snapshot!);

            var loaded = Assert.Single(windowB.Praises);
            Assert.Equal(1, loaded.OwnerId);
            Assert.Equal(1, loaded.ActionId);
            Assert.Equal(1f, loaded.Praise, precision: 5);
        });
    }

    // ====================================================================
    // TASK_implementation_state_integrity_rev1.md: загрузка не уничтожает состояние (§7.1),
    // baseline replay после Continue (§7.2), default агента новой строки (§5.1.5),
    // NaN-валидация (§5.2.1), каскад знаний при удалении NPC (§11).
    // ====================================================================

    [Fact]
    public void Load_ThenSwitchToResults_PreservesRumorsAndCurrentState()
    {
        // §7.1/§7.2 (сквозной, через реальный MainWindow и dispatcher): после загрузки
        // переход на вкладки «Граф отношений»/«Графики эмоций» не запускает reset из таблиц
        // и не удаляет восстановленные слухи, эмоции, отношения и историю.
        RunInSta(() =>
        {
            using var hostA = new WindowHost();
            var windowA = hostA.Window;
            windowA.Show();

            InvokePrivate(windowA, "AddNpc_Click"); // NPC 1
            InvokePrivate(windowA, "AddNpc_Click"); // NPC 2
            InvokePrivate(windowA, "AddNpc_Click"); // NPC 3
            InvokePrivate(windowA, "AddAction_Click"); // действие 1
            windowA.Actions[0].Effect = -1f;
            windowA.Attitudes.Add(new AttitudeRow(windowA.Session.Engine, 1, 1, (_, _, _) => false) { Attitude = 0.8f });
            windowA.Events.Add(new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 0f });
            InvokePrivate(windowA, "RunScenario_Click");

            // У NPC 3 — знание из первых рук о действии (очевидец события «2 вредит 1»).
            windowA.Session.Engine.Perceive(3, GameEvent.Occurred(2, new ActionId(1), 1), time: 0f);
            Assert.Single(windowA.Session.Engine.RumorsOf(3));

            using var tempFile = new TempFile();
            windowA.Session.SaveToAsync(tempFile.Path, windowA.Events).GetAwaiter().GetResult();

            using var hostB = new WindowHost();
            var windowB = hostB.Window;
            windowB.Show();

            var result = windowB.Session.LoadFromAsync(tempFile.Path).GetAwaiter().GetResult();
            Assert.True(result.Success, result.Error);
            windowB.RestoreCollectionsFromSnapshot(result.Snapshot!);

            // Сразу после загрузки: результат не помечен устаревшим — программный restore
            // коллекций не считается редактированием входных данных.
            Assert.False(ResultsStale(windowB));

            float distressBefore = windowB.Session.Engine.GetState(1).Emotions[EmotionKind.Distress];
            Assert.True(distressBefore > 0f); // sanity: загруженное состояние эмоционально непустое

            // Переходы на вкладки результата не должны запускать пересчёт из таблиц.
            SelectTab(windowB, "Граф отношений");
            PumpDispatcher();
            SelectTab(windowB, "Графики эмоций");
            PumpDispatcher();

            Assert.False(ResultsStale(windowB));
            Assert.False((bool)GetPrivateField(windowB, "_recalcScheduled"));
            Assert.Single(windowB.Session.Engine.RumorsOf(3)); // слухи не удалены
            Assert.Equal(distressBefore, windowB.Session.Engine.GetState(1).Emotions[EmotionKind.Distress], precision: 5);
            Assert.NotNull(windowB.Session.Engine.GetCurrentRelation(1, 2)); // отношение не потеряно
        });
    }

    [Fact]
    public void Load_Continue_Save_Load_StateNotLostOrDuplicated()
    {
        // §14 (сквозной): загрузка → просмотр вкладок → Continue → график → сохранение →
        // повторная загрузка; состояние не теряется и не дублируется.
        RunInSta(() =>
        {
            using var hostA = new WindowHost();
            var windowA = hostA.Window;
            windowA.Show();

            InvokePrivate(windowA, "AddNpc_Click"); // NPC 1
            InvokePrivate(windowA, "AddNpc_Click"); // NPC 2
            InvokePrivate(windowA, "AddAction_Click"); // действие 1
            windowA.Actions[0].Effect = -1f;
            windowA.Attitudes.Add(new AttitudeRow(windowA.Session.Engine, 1, 1, (_, _, _) => false) { Attitude = 0.8f });
            windowA.Events.Add(new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 0f });
            InvokePrivate(windowA, "RunScenario_Click");

            using var tempFile = new TempFile();
            windowA.Session.SaveToAsync(tempFile.Path, windowA.Events).GetAwaiter().GetResult();

            using var hostB = new WindowHost();
            var windowB = hostB.Window;
            windowB.Show();
            var resultB = windowB.Session.LoadFromAsync(tempFile.Path).GetAwaiter().GetResult();
            Assert.True(resultB.Success, resultB.Error);
            windowB.RestoreCollectionsFromSnapshot(resultB.Snapshot!);

            // Просмотр вкладок до Continue — без пересчёта.
            SelectTab(windowB, "Графики эмоций");
            PumpDispatcher();

            // Continue: новое событие в t=2.
            windowB.Events.Add(new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 2f });
            InvokePrivate(windowB, "ContinueScenario_Click");
            Assert.Contains("[Продолжить", ((System.Windows.Controls.TextBox)GetPrivateField(windowB, "ResultsText")).Text);

            // График строится без ошибки и совпадает с живым движком в конечной точке.
            var grid = windowB.Session.SampleEmotions(10);
            Assert.NotEmpty(grid);
            float tEnd = grid.Max(s => s.Time);
            windowB.Session.Engine.AdvanceTo(tEnd);
            foreach (var kind in EmotionVector.AllKinds)
            {
                Assert.Equal(
                    windowB.Session.Engine.GetState(1).Emotions[kind],
                    grid.Single(s => s.NpcId == 1 && s.Time == tEnd).Emotions[kind],
                    precision: 4);
            }

            // Сохранение и повторная загрузка: состояние не теряется и не дублируется.
            string jsonAfterContinue = SnapshotJson.Serialize(SnapshotMapper.Capture(windowB.Session.Engine));
            using var tempFile2 = new TempFile();
            windowB.Session.SaveToAsync(tempFile2.Path, windowB.Events).GetAwaiter().GetResult();

            using var hostC = new WindowHost();
            var windowC = hostC.Window;
            windowC.Show();
            var resultC = windowC.Session.LoadFromAsync(tempFile2.Path).GetAwaiter().GetResult();
            Assert.True(resultC.Success, resultC.Error);
            string jsonReloaded = SnapshotJson.Serialize(SnapshotMapper.Capture(windowC.Session.Engine));

            // JSON повторно загруженного состояния совпадает с сохранённым — без потерь и дублей.
            Assert.Equal(jsonAfterContinue, jsonReloaded);
        });
    }

    [Fact]
    public void AddEvent_NewRow_HasValidDefaultAgent()
    {
        // §5.1.5: новая строка события получает валидный явный default агента (первый NPC),
        // а не несуществующий 0, который раньше молча создавал узел 0 при прогоне.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2

            InvokePrivate(window, "AddEvent_Click");

            var row = window.Events[0];
            Assert.Equal(1, row.AgentId);
            Assert.Equal(1, row.PerceiverId);
            Assert.Equal(1, row.PatientId);

            // Такая строка проходит валидацию прогона.
            InvokePrivate(window, "RunScenario_Click");
            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(window, "ResultsText");
            Assert.Contains("[Запуск сценария", resultsText.Text);
        });
    }

    [Fact]
    public void RangeValidationRule_RejectsNaNAndInfinity()
    {
        // §5.2.1: RangeValidationRule отклоняет NaN и бесконечности до сравнения с диапазоном;
        // конечные значения проходят прежнюю проверку диапазона.
        var rule = new RangeValidationRule { Min = -1, Max = 1 };
        var culture = System.Globalization.CultureInfo.InvariantCulture;

        Assert.False(rule.Validate("NaN", culture).IsValid);
        Assert.False(rule.Validate("nan", culture).IsValid);
        Assert.False(rule.Validate("Infinity", culture).IsValid);
        Assert.False(rule.Validate("-Infinity", culture).IsValid);
        Assert.False(rule.Validate(double.NaN, culture).IsValid);
        Assert.False(rule.Validate(float.PositiveInfinity, culture).IsValid);
        Assert.False(rule.Validate("5", culture).IsValid); // вне диапазона — как раньше
        Assert.True(rule.Validate("0.5", culture).IsValid);
        Assert.True(rule.Validate("0,5", culture).IsValid);
    }

    [Fact]
    public void DeleteNpc_RemovesKnowledgeAboutRemovedNpc_FromStoredRumors()
    {
        // §11 (UI): после удаления NPC знания о нём исчезают из хранилищ остальных
        // и из панели «Знания персонажа».
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1 — будущий удаляемый агент
            InvokePrivate(window, "AddNpc_Click"); // NPC 2 — пациент
            InvokePrivate(window, "AddNpc_Click"); // NPC 3 — очевидец
            InvokePrivate(window, "AddAction_Click"); // действие 1

            window.Session.Engine.Perceive(3, GameEvent.Occurred(1, new ActionId(1), 2), time: 0f);
            Assert.Single(window.Session.Engine.RumorsOf(3));

            var selector = (System.Windows.Controls.ComboBox)GetPrivateField(window, "RumorNpcSelector");
            selector.SelectedItem = window.Npcs[2]; // панель знаний NPC 3
            Assert.Single(window.StoredRumors);

            InvokePrivate(window, "DeleteNpc", new[] { typeof(int) }, new object?[] { 1 });

            Assert.Empty(window.Session.Engine.RumorsOf(3));
            Assert.Empty(window.StoredRumors);
            // Знания оставшихся друг о друге не затронуты — relay невозможен по удалённому.
            var gone = new KnowledgeItem(1, 2, new ActionKnowledge(1, 1, 2), 1f, 3, 0f);
            Assert.False(window.Session.Engine.RelayRumor(3, 2, gone, 1f));
        });
    }

    [Fact]
    public void LoadLegacyV3_EventsNormalizedInTableAndBaseline()
    {
        // TASK_legacy_events_normalize_rev1.md: события снапшотов v2–v4 (dc без Status/Kind)
        // восстанавливаются в таблицу «Сценарий» НОРМАЛИЗОВАННЫМИ (dc раскладывается в
        // Status/Certainty), а не сырыми значениями по умолчанию; префиксное сравнение
        // идемпотентного «Продолжить» работает с тем же представлением.
        const string json = """
        {
          "version": 3,
          "nodeIds": [1, 2],
          "edges": [],
          "npcs": [
            { "entityId": 1, "extraversion": 0, "neuroticism": 0, "emotions": [0,0,0,0,0,0,0,0,0,0], "lastUpdateTime": 0, "attitudes": [], "praises": [] },
            { "entityId": 2, "extraversion": 0, "neuroticism": 0, "emotions": [0,0,0,0,0,0,0,0,0,0], "lastUpdateTime": 0, "attitudes": [], "praises": [] }
          ],
          "actions": [],
          "events": [
            { "perceiverId": 1, "agentId": 2, "actionId": 1, "patientId": 1, "dc": 1, "time": 0 },
            { "perceiverId": 1, "agentId": 2, "actionId": 1, "patientId": 1, "dc": 0.5, "time": 1 },
            { "perceiverId": 1, "agentId": 2, "actionId": 1, "patientId": 1, "dc": 0, "time": 2 }
          ]
        }
        """;

        RunInSta(() =>
        {
            using var tempFile = new TempFile();
            File.WriteAllText(tempFile.Path, json);

            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            var result = window.Session.LoadFromAsync(tempFile.Path).GetAwaiter().GetResult();
            Assert.True(result.Success, result.Error);
            window.RestoreCollectionsFromSnapshot(result.Snapshot!, result.Events);

            // Таблица содержит нормализованные статусы и уверенности.
            Assert.Equal(3, window.Events.Count);
            Assert.Equal((EventStatus.Occurred, 1f), (window.Events[0].Status, window.Events[0].Certainty));
            Assert.Equal((EventStatus.Prospective, 0.5f), (window.Events[1].Status, window.Events[1].Certainty));
            Assert.Equal((EventStatus.Disconfirmed, 0f), (window.Events[2].Status, window.Events[2].Certainty));

            // «Продолжить» с нетронутой таблицей — no-op: префикс распознан, ничего не
            // применяется повторно (состояние побитово то же).
            string beforeJson = SnapshotJson.Serialize(SnapshotMapper.Capture(window.Session.Engine));
            var continued = window.Session.RunScenario(window.Events, reset: false);
            Assert.True(continued.Success);
            Assert.Equal(3, continued.SkippedCount);
            string afterJson = SnapshotJson.Serialize(SnapshotMapper.Capture(window.Session.Engine));
            Assert.Equal(beforeJson, afterJson);
        });
    }

    // ====================================================================
    // TASK_stageB_ui_attraction_rev1.md §4: вкладка «Объекты», общий список
    // целей (NPC + объекты), шаг «Встреча с объектом» (ObjectPerception),
    // восстановление объектов из снапшота, сквозной B-2, Save/Load,
    // идемпотентное «Продолжить» и валидация.
    // ====================================================================

    /// <summary>Проверяет, что ComboBox ячейки принимает ItemsSource из общего списка целей окна.</summary>
    private static void AssertCellComboUsesTargetOptions(
        MainWindow window, System.Windows.Controls.DataGrid grid, System.Windows.Controls.DataGridRow row, string header)
    {
        var column = grid.Columns.Single(c => Equals(c.Header, header));
        var combo = FindVisualChild<System.Windows.Controls.ComboBox>((System.Windows.DependencyObject?)column.GetCellContent(row));
        Assert.NotNull(combo);
        Assert.Same(window.TargetOptions, combo!.ItemsSource);
    }

    [Fact]
    public void ObjectsTab_AddObject_CreatesGraphNodeWithoutNpcState()
    {
        // §2.1: «Добавить объект» создаёт не-NPC узел графа в едином пространстве
        // идентификаторов с NPC; строка появляется в таблице вкладки «Объекты».
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");    // NPC 1
            InvokePrivate(window, "AddObject_Click"); // объект 2

            var row = Assert.Single(window.Objects);
            Assert.Equal(2, row.EntityId);
            Assert.NotNull(window.Session.Graph.GetNode(2));
            Assert.False(window.Session.Engine.TryGetState(2, out _)); // объект — не NPC
            Assert.Equal(new[] { 2 }, window.Session.Objects);
        });
    }

    [Fact]
    public void DeleteObject_RemovesNodeAndCascadesReferencingRows()
    {
        // §2.1: «Удалить объект» (каскад — как у NPC): узел покидает граф, строки других
        // таблиц, ссылающиеся на объект, удаляются; не затронутые строки и NPC целы.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");    // NPC 1
            InvokePrivate(window, "AddNpc_Click");    // NPC 2
            InvokePrivate(window, "AddObject_Click"); // объект 3
            InvokePrivate(window, "AddAction_Click"); // действие 1

            var engine = window.Session.Engine;
            window.Attitudes.Add(new AttitudeRow(engine, 1, 3, (_, _, _) => false) { Attitude = 0.8f });
            window.Attitudes.Add(new AttitudeRow(engine, 1, 1, (_, _, _) => false) { Attitude = 0.5f }); // к себе — не затронута
            window.Events.Add(new EventRow { Kind = StepKind.ObjectPerception, PerceiverId = 1, PatientId = 3, Time = 0f });
            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 1f });
            window.Rumors.Add(new RumorRow { SourceId = 1, ListenerId = 2, AgentId = 1, ActionId = 1, PatientId = 3, Certainty = 1f });

            InvokePrivate(window, "DeleteObject", new[] { typeof(int) }, new object?[] { 3 });

            Assert.Null(window.Session.Graph.GetNode(3));
            Assert.Empty(window.Session.Objects);
            Assert.Empty(window.Objects);

            // Каскад: attitude к объекту, шаг встречи и слух с пациентом-объектом удалены.
            var attitude = Assert.Single(window.Attitudes);
            Assert.Equal(1, attitude.TargetEntityId);
            var evt = Assert.Single(window.Events);
            Assert.Equal(StepKind.Event, evt.Kind);
            Assert.Empty(window.Rumors);

            // Общий список целей без объекта; оба NPC и их строки целы.
            Assert.DoesNotContain(window.TargetOptions, o => o.Id == 3);
            Assert.Equal(2, window.Npcs.Count);
            Assert.Equal(2, window.InitialRelations.Count);
        });
    }

    [Fact]
    public void TargetOptions_ContainsNpcsThenObjectsWithMarker()
    {
        // §2.2: общий список целей = NPC + объекты; не-NPC помечены «(объект)».
        // Список агентов не меняется: объект не может быть агентом события/слуха.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");    // 1
            InvokePrivate(window, "AddNpc_Click");    // 2
            InvokePrivate(window, "AddObject_Click"); // 3
            InvokePrivate(window, "AddObject_Click"); // 4

            Assert.Equal(new[] { 1, 2, 3, 4 }, window.TargetOptions.Select(o => o.Id));
            Assert.Equal("1", window.TargetOptions[0].Display);
            Assert.Equal("2", window.TargetOptions[1].Display);
            Assert.Equal("3 (объект)", window.TargetOptions[2].Display);
            Assert.Equal("4 (объект)", window.TargetOptions[3].Display);

            Assert.Equal(
                new[] { GameEvent.NoAgent, GameEvent.UnknownAgent, 1, 2 },
                window.AgentOptions.Select(o => o.Id));
        });
    }

    [Fact]
    public void TargetCombos_BoundToSharedTargetOptions_AndShowObjectValue()
    {
        // §2.2: колонки «Цель» (attitudes), «Объект» (сценарий) и «Пациент» (слухи)
        // берут пункты из общего списка целей и показывают значение-объект.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");    // NPC 1
            InvokePrivate(window, "AddObject_Click"); // объект 2

            var engine = window.Session.Engine;
            window.Attitudes.Add(new AttitudeRow(engine, 1, 2, (_, _, _) => false));
            window.Events.Add(new EventRow { Kind = StepKind.ObjectPerception, PerceiverId = 1, PatientId = 2, Time = 0f });
            window.Rumors.Add(new RumorRow { SourceId = 1, ListenerId = 1, AgentId = 1, ActionId = 1, PatientId = 2, Certainty = 1f });

            SelectTab(window, "Субъективные оценки");
            var attitudeGrid = (System.Windows.Controls.DataGrid)GetPrivateField(window, "AttitudeGrid");
            attitudeGrid.UpdateLayout();
            var attitudeRow = (System.Windows.Controls.DataGridRow?)attitudeGrid.ItemContainerGenerator.ContainerFromIndex(0);
            Assert.NotNull(attitudeRow);
            AssertCellComboShowsValue(attitudeGrid, attitudeRow!, "Цель (TargetEntityId)", 2);
            AssertCellComboUsesTargetOptions(window, attitudeGrid, attitudeRow!, "Цель (TargetEntityId)");

            SelectTab(window, "Сценарий");
            var eventGrid = (System.Windows.Controls.DataGrid)GetPrivateField(window, "EventGrid");
            eventGrid.UpdateLayout();
            var eventRow = (System.Windows.Controls.DataGridRow?)eventGrid.ItemContainerGenerator.ContainerFromIndex(0);
            Assert.NotNull(eventRow);
            AssertCellComboShowsValue(eventGrid, eventRow!, "Объект", 2);
            AssertCellComboUsesTargetOptions(window, eventGrid, eventRow!, "Объект");

            SelectTab(window, "Слухи");
            var rumorGrid = (System.Windows.Controls.DataGrid)GetPrivateField(window, "RumorGrid");
            rumorGrid.UpdateLayout();
            var rumorRow = (System.Windows.Controls.DataGridRow?)rumorGrid.ItemContainerGenerator.ContainerFromIndex(0);
            Assert.NotNull(rumorRow);
            AssertCellComboShowsValue(rumorGrid, rumorRow!, "Пациент", 2);
            AssertCellComboUsesTargetOptions(window, rumorGrid, rumorRow!, "Пациент");
        });
    }

    [Fact]
    public void StepKindConverter_ObjectPerception_MapsBothWays()
    {
        // §2.3: шаг «Встреча с объектом» отображается локализованно и читается обратно.
        var converter = new StepKindConverter();
        var culture = System.Globalization.CultureInfo.InvariantCulture;

        Assert.Equal("Встреча с объектом", converter.Convert(StepKind.ObjectPerception, typeof(string), null, culture));
        Assert.Equal(StepKind.ObjectPerception, converter.ConvertBack("Встреча с объектом", typeof(StepKind), null, culture));
    }

    [Fact]
    public void StepKindValuesResource_ContainsObjectPerception()
    {
        // §2.3: ObjectPerception доступен для выбора в ComboBox колонки «Тип шага».
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var values = Assert.IsType<StepKind[]>(host.Window.Resources["StepKindValues"]);
            Assert.Contains(StepKind.ObjectPerception, values);
        });
    }

    [Fact]
    public void InitialRelations_ObjectsAreNotIncluded()
    {
        // §2.6: вкладка «Начальные отношения» остаётся только про пары NPC —
        // объекты в таблицу отношений не попадают.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");    // 1
            InvokePrivate(window, "AddNpc_Click");    // 2
            InvokePrivate(window, "AddObject_Click"); // 3
            InvokePrivate(window, "AddObject_Click"); // 4

            Assert.Equal(2, window.InitialRelations.Count); // только 1→2 и 2→1
            Assert.All(window.InitialRelations, r =>
            {
                Assert.InRange(r.FromId, 1, 2);
                Assert.InRange(r.ToId, 1, 2);
            });
        });
    }

    [Fact]
    public void RunScenario_Reset_PreservesObjectsAndRunsObjectPerception()
    {
        // §4: RunScenario(reset: true) не теряет объекты при сбросе — узлы пересоздаются
        // конфигом, шаг встречи даёт Appreciation = |attitude| (формула [П], порог > 0.2).
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");    // NPC 1
            InvokePrivate(window, "AddObject_Click"); // объект 2

            window.Attitudes.Add(new AttitudeRow(window.Session.Engine, 1, 2, (_, _, _) => false) { Attitude = 0.8f });
            window.Events.Add(new EventRow { Kind = StepKind.ObjectPerception, PerceiverId = 1, PatientId = 2, Time = 0f });

            InvokePrivate(window, "RunScenario_Click"); // reset: true

            Assert.Equal(new[] { 2 }, window.Session.Objects);
            Assert.Single(window.Objects);
            Assert.Equal(0.8f, window.Session.Engine.GetState(1).Emotions[EmotionKind.Appreciation], precision: 4);
            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(window, "ResultsText");
            Assert.DoesNotContain("Ошибка", resultsText.Text);

            // Повторный запуск идемпотентен: объекты и результат те же.
            InvokePrivate(window, "RunScenario_Click");
            Assert.Equal(new[] { 2 }, window.Session.Objects);
            Assert.Equal(0.8f, window.Session.Engine.GetState(1).Emotions[EmotionKind.Appreciation], precision: 4);
        });
    }

    [Fact]
    public void RunScenario_B2ReferenceScenario_AttractionNumbersThroughUi()
    {
        // §4, эталон B-2: NPC 1–2 + объекты 100–103 (attitudes +0.80/−0.65/0.00/+0.20).
        // Встречи дают Appreciation = 0.8000 / Distaste = 0.6500; 102 — нулевой потенциал;
        // 103 — подпороговый потенциал 0.20 без пережитого (строгий гейт > 0.2: иначе
        // noisy-OR поднял бы Appreciation до 0.84). Событие ⟨2, Destroy(−0.8), 100⟩ даёт
        // Distress = 0.8000 и НЕ запускает Attraction (Affection/Enmity нулевые).
        // Личность (1,0)/(0,1) на числа не влияет (модуляции личностью в ветви нет).
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2
            window.Npcs[0].Extraversion = 1f;
            window.Npcs[0].Neuroticism = 0f;
            window.Npcs[1].Extraversion = 0f;
            window.Npcs[1].Neuroticism = 1f;

            // Эталонные идентификаторы B-2: узлы добавляются в граф напрямую, строки —
            // в таблицу вкладки «Объекты» (AddObject_Click выдаёт последовательные id,
            // а нумерология 100–103 приходит из согласованной спецификации ядра).
            foreach (int id in new[] { 100, 101, 102, 103 })
            {
                window.Session.Graph.AddNodeOrThrow(new RelationshipCore.Nodes.Node(id));
                window.Objects.Add(new ObjectRow(id));
            }

            var engine = window.Session.Engine;
            window.Attitudes.Add(new AttitudeRow(engine, 1, 100, (_, _, _) => false) { Attitude = 0.80f });
            window.Attitudes.Add(new AttitudeRow(engine, 1, 101, (_, _, _) => false) { Attitude = -0.65f });
            window.Attitudes.Add(new AttitudeRow(engine, 1, 102, (_, _, _) => false)); // 0.00 — записи нет, потенциал нулевой
            window.Attitudes.Add(new AttitudeRow(engine, 1, 103, (_, _, _) => false) { Attitude = 0.20f });

            InvokePrivate(window, "AddAction_Click"); // действие 1 = Destroy
            window.Actions[0].Effect = -0.8f;

            window.Events.Add(new EventRow { Kind = StepKind.ObjectPerception, PerceiverId = 1, PatientId = 100, Time = 0f });
            window.Events.Add(new EventRow { Kind = StepKind.ObjectPerception, PerceiverId = 1, PatientId = 101, Time = 0f });
            window.Events.Add(new EventRow { Kind = StepKind.ObjectPerception, PerceiverId = 1, PatientId = 102, Time = 0f });
            window.Events.Add(new EventRow { Kind = StepKind.ObjectPerception, PerceiverId = 1, PatientId = 103, Time = 0f });
            window.Events.Add(new EventRow
            {
                Kind = StepKind.Event, PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 100,
                Status = EventStatus.Occurred, Certainty = 1f, Time = 0f,
            });

            InvokePrivate(window, "RunScenario_Click");

            var state = window.Session.Engine.GetState(1);
            Assert.Equal(0.80f, state.Emotions[EmotionKind.Appreciation], precision: 4);
            Assert.Equal(0.65f, state.Emotions[EmotionKind.Distaste], precision: 4);
            Assert.Equal(0.80f, state.Emotions[EmotionKind.Distress], precision: 4);
            // Событие на объекте не запускает ветвь Attraction; к NPC-агенту 2 встречи не было.
            Assert.Equal(0f, state.Emotions[EmotionKind.Affection], precision: 4);
            Assert.Equal(0f, state.Emotions[EmotionKind.Enmity], precision: 4);
            Assert.Equal(new[] { 100, 101, 102, 103 }, window.Session.Objects);
        });
    }

    [Fact]
    public void SaveLoad_ObjectsAndObjectPerceptionSteps_RoundTripThroughUi()
    {
        // §4 Save/Load: объекты, attitudes к ним и шаги ObjectPerception переживают
        // Save → Load → RestoreCollections → RunScenario(reset: true); replay графика
        // показывает Appreciation/Distaste/Distress с затуханием (decay 0.1).
        RunInSta(() =>
        {
            using var hostA = new WindowHost();
            var windowA = hostA.Window;
            windowA.Show();

            InvokePrivate(windowA, "AddNpc_Click");    // NPC 1
            InvokePrivate(windowA, "AddNpc_Click");    // NPC 2
            InvokePrivate(windowA, "AddObject_Click"); // объект 3
            InvokePrivate(windowA, "AddObject_Click"); // объект 4
            InvokePrivate(windowA, "AddAction_Click"); // действие 1 = Destroy
            windowA.Actions[0].Effect = -0.8f;

            var engineA = windowA.Session.Engine;
            windowA.Attitudes.Add(new AttitudeRow(engineA, 1, 3, (_, _, _) => false) { Attitude = 0.80f });
            windowA.Attitudes.Add(new AttitudeRow(engineA, 1, 4, (_, _, _) => false) { Attitude = -0.65f });

            // Шаги разнесены по времени, чтобы затухание было наблюдаемо на сетке replay.
            windowA.Events.Add(new EventRow { Kind = StepKind.ObjectPerception, PerceiverId = 1, PatientId = 3, Time = 0f });
            windowA.Events.Add(new EventRow { Kind = StepKind.ObjectPerception, PerceiverId = 1, PatientId = 4, Time = 2f });
            windowA.Events.Add(new EventRow
            {
                Kind = StepKind.Event, PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 3,
                Status = EventStatus.Occurred, Certainty = 1f, Time = 4f,
            });

            InvokePrivate(windowA, "RunScenario_Click");

            using var tempFile = new TempFile();
            windowA.Session.SaveToAsync(tempFile.Path, windowA.Events).GetAwaiter().GetResult();

            using var hostB = new WindowHost();
            var windowB = hostB.Window;
            windowB.Show();

            var result = windowB.Session.LoadFromAsync(tempFile.Path).GetAwaiter().GetResult();
            Assert.True(result.Success, result.Error);
            windowB.RestoreCollectionsFromSnapshot(result.Snapshot!, result.Events);

            // Объекты, их attitude и шаги восстановлены; снапшот записан версией 10.
            Assert.Equal(new[] { 3, 4 }, windowB.Objects.Select(o => o.EntityId));
            Assert.Equal(0.80f, windowB.Attitudes.Single(a => a.TargetEntityId == 3).Attitude, precision: 4);
            Assert.Equal(-0.65f, windowB.Attitudes.Single(a => a.TargetEntityId == 4).Attitude, precision: 4);
            Assert.Equal(2, windowB.Events.Count(e => e.Kind == StepKind.ObjectPerception));
            Assert.Contains(windowB.TargetOptions, o => o.Id == 3 && o.Display == "3 (объект)");

            // Reset-прогон после загрузки: объекты не потеряны, числа эталона B-2
            // с затуханием (decay 0.1): Distaste возник в t=2 и к t=4 затух (0.65·e^(-0.2)),
            // Distress возник в t=4 (0.8), Appreciation затух от t=0 до t=4 (0.8·e^(-0.4)).
            InvokePrivate(windowB, "RunScenario_Click");
            Assert.Equal(new[] { 3, 4 }, windowB.Session.Objects);
            var state = windowB.Session.Engine.GetState(1);
            Assert.Equal(0.65f * MathF.Exp(-0.2f), state.Emotions[EmotionKind.Distaste], precision: 3);
            Assert.Equal(0.80f, state.Emotions[EmotionKind.Distress], precision: 4);
            Assert.Equal(0.80f * MathF.Exp(-0.4f), state.Emotions[EmotionKind.Appreciation], precision: 3);

            // Replay графика: те же эмоции на регулярной сетке [0..4] с затуханием.
            var grid = windowB.Session.SampleEmotions(100)
                .Where(s => s.NpcId == 1)
                .OrderBy(s => s.Time)
                .ToList();
            Assert.Equal(0f, grid[0].Time, precision: 4);
            Assert.Equal(4f, grid[^1].Time, precision: 4);
            Assert.Equal(0.80f, grid[0].Emotions[EmotionKind.Appreciation], precision: 3);
            Assert.True(grid[^1].Emotions[EmotionKind.Appreciation] < grid[0].Emotions[EmotionKind.Appreciation],
                "Appreciation обязан затухать к концу сетки replay.");
            Assert.True(grid[^1].Emotions[EmotionKind.Distaste] > 0f);
            Assert.True(grid[^1].Emotions[EmotionKind.Distress] > 0f);
        });
    }

    [Fact]
    public void LoadLegacyV9_NonNpcNodesRestoredIntoObjectsTab()
    {
        // §2.4: снапшот v9 (до ворот ObjectPerception) читается: не-NPC узлы и attitude
        // к ним сериализовались и в v9, поэтому узел 100 восстанавливается в таблицу
        // «Объекты» и в общий список целей.
        const string json = """
        {
          "version": 9,
          "nodeIds": [1, 100],
          "edges": [],
          "npcs": [
            {
              "entityId": 1,
              "extraversion": 0,
              "neuroticism": 0,
              "emotions": [0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0],
              "lastUpdateTime": 0,
              "attitudes": [ { "targetEntityId": 100, "value": 0.8 } ],
              "praises": []
            }
          ],
          "actions": [],
          "rumors": [],
          "events": []
        }
        """;

        RunInSta(() =>
        {
            using var tempFile = new TempFile();
            File.WriteAllText(tempFile.Path, json);

            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            var result = window.Session.LoadFromAsync(tempFile.Path).GetAwaiter().GetResult();
            Assert.True(result.Success, result.Error);
            window.RestoreCollectionsFromSnapshot(result.Snapshot!, result.Events);

            Assert.Equal(new[] { 100 }, window.Objects.Select(o => o.EntityId));
            Assert.Contains(window.TargetOptions, o => o.Id == 100 && o.Display == "100 (объект)");
            Assert.Equal(0.8f, window.Attitudes.Single(a => a.TargetEntityId == 100).Attitude, precision: 4);
            Assert.Empty(window.InitialRelations); // единственный NPC — пар нет
        });
    }

    [Fact]
    public void ContinueAfterLoad_ObjectPerceptionPrefixRecognizedAsNoOp()
    {
        // §4: идемпотентное «Продолжить» после загрузки — префикс распознаёт шаги
        // ObjectPerception так же, как остальные: таблица не тронута → ничего не
        // применяется повторно (иначе повторная встреча изменила бы эмоцию).
        RunInSta(() =>
        {
            using var hostA = new WindowHost();
            var windowA = hostA.Window;
            windowA.Show();

            InvokePrivate(windowA, "AddNpc_Click");    // NPC 1
            InvokePrivate(windowA, "AddObject_Click"); // объект 2
            windowA.Attitudes.Add(new AttitudeRow(windowA.Session.Engine, 1, 2, (_, _, _) => false) { Attitude = 0.8f });
            windowA.Events.Add(new EventRow { Kind = StepKind.ObjectPerception, PerceiverId = 1, PatientId = 2, Time = 0f });
            windowA.Events.Add(new EventRow { Kind = StepKind.ObjectPerception, PerceiverId = 1, PatientId = 2, Time = 1f });

            InvokePrivate(windowA, "RunScenario_Click");

            using var tempFile = new TempFile();
            windowA.Session.SaveToAsync(tempFile.Path, windowA.Events).GetAwaiter().GetResult();

            using var hostB = new WindowHost();
            var windowB = hostB.Window;
            windowB.Show();

            var result = windowB.Session.LoadFromAsync(tempFile.Path).GetAwaiter().GetResult();
            Assert.True(result.Success, result.Error);
            windowB.RestoreCollectionsFromSnapshot(result.Snapshot!, result.Events);

            string beforeJson = SnapshotJson.Serialize(SnapshotMapper.Capture(windowB.Session.Engine));
            InvokePrivate(windowB, "ContinueScenario_Click");

            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(windowB, "ResultsText");
            Assert.Contains("[Новых событий нет: все строки уже применены — состояние не изменено]", resultsText.Text);
            Assert.Equal(0, windowB.Session.ReplayEventCount); // новых применений не было
            string afterJson = SnapshotJson.Serialize(SnapshotMapper.Capture(windowB.Session.Engine));
            Assert.Equal(beforeJson, afterJson);
        });
    }

    [Fact]
    public void RunScenario_ObjectPerceptionUnknownPatient_ErrorWithLineNumberAndStateUnchanged()
    {
        // §4 Валидация: ObjectPerception с несуществующим patientId — понятная ошибка
        // с номером строки; прогон не применён (атомарность §8): эмоций нет, узлы и
        // attitude на месте, список накопленных событий пуст.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");    // NPC 1
            InvokePrivate(window, "AddObject_Click"); // объект 2
            window.Attitudes.Add(new AttitudeRow(window.Session.Engine, 1, 2, (_, _, _) => false) { Attitude = 0.8f });
            window.Events.Add(new EventRow { Kind = StepKind.ObjectPerception, PerceiverId = 1, PatientId = 999, Time = 0f });

            InvokePrivate(window, "RunScenario_Click");

            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(window, "ResultsText");
            Assert.StartsWith("Ошибка", resultsText.Text);
            Assert.Contains("Строка 1", resultsText.Text);
            Assert.Contains("999", resultsText.Text);
            Assert.Contains("объект встречи отсутствует", resultsText.Text);

            var state = window.Session.Engine.GetState(1);
            Assert.Equal(0f, state.Emotions[EmotionKind.Appreciation], precision: 4);
            Assert.NotNull(window.Session.Graph.GetNode(2));
            Assert.Equal(0.8f, state.Appraisal.GetAttitude(2), precision: 4);
            Assert.Equal(0, window.Session.ReplayEventCount);
        });
    }

    [Fact]
    public void DeleteAction_RemovesAppraisalPraise_BeforeReset()
    {
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddAction_Click"); // действие 1
            window.Praises.Add(new PraiseRow(window.Session.Engine, 1, 1) { Praise = -0.7f });

            InvokePrivate(window, "DeleteAction", new[] { typeof(int) }, new object?[] { 1 });

            Assert.Empty(window.Praises);
            Assert.Equal(0f, window.Session.Engine.GetState(1).Appraisal.GetPraise(new ActionId(1)));
            var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(
                SnapshotJson.Serialize(SnapshotMapper.Capture(window.Session.Engine))));
            Assert.Equal(0f, restored.Engine.GetState(1).Appraisal.GetPraise(new ActionId(1)));
        });
    }

    [Fact]
    public void DeleteAttitude_RemovesAppraisalEntry_NotJustRow()
    {
        // C6 аудита: DeleteAttitude_Click удаляет и запись из Appraisal владельца,
        // а не только строку UI — иначе удалённая оценка воскресла бы после save/load.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            window.Attitudes.Add(new AttitudeRow(window.Session.Engine, 1, 5, (_, _, _) => false) { Attitude = 0.8f });
            Assert.Equal(0.8f, window.Session.Engine.GetState(1).Appraisal.GetAttitude(5));
            window.AttitudeGrid.SelectedItem = window.Attitudes[0];

            InvokePrivate(window, "DeleteAttitude_Click");

            Assert.Empty(window.Attitudes);
            Assert.Equal(0f, window.Session.Engine.GetState(1).Appraisal.GetAttitude(5));

            var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(
                SnapshotJson.Serialize(SnapshotMapper.Capture(window.Session.Engine))));
            Assert.Equal(0f, restored.Engine.GetState(1).Appraisal.GetAttitude(5));
        });
    }

    [Fact]
    public void DeletePraise_RemovesAppraisalEntry_NotJustRow()
    {
        // C6 аудита: DeletePraise_Click удаляет и запись из Appraisal владельца.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddAction_Click"); // действие 1
            window.Praises.Add(new PraiseRow(window.Session.Engine, 1, 1) { Praise = -0.7f });
            Assert.Equal(-0.7f, window.Session.Engine.GetState(1).Appraisal.GetPraise(new ActionId(1)));
            window.PraiseGrid.SelectedItem = window.Praises[0];

            InvokePrivate(window, "DeletePraise_Click");

            Assert.Empty(window.Praises);
            Assert.Equal(0f, window.Session.Engine.GetState(1).Appraisal.GetPraise(new ActionId(1)));
            var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(
                SnapshotJson.Serialize(SnapshotMapper.Capture(window.Session.Engine))));
            Assert.Equal(0f, restored.Engine.GetState(1).Appraisal.GetPraise(new ActionId(1)));
        });
    }

    [Fact]
    public void RefreshGraph_TwoActionKnowledgeSamePair_SingleEdgeWithJoinedLabel()
    {
        // TASK_cleanup_pre_stageC_rev1.md, §2.6 (MSAGL): два знания-действия одной пары
        // рисуются ОДНИМ ребром с объединённой подписью, а не накладываются.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2
            InvokePrivate(window, "AddNpc_Click"); // NPC 3 — очевидец
            InvokePrivate(window, "AddAction_Click"); // действие 1
            InvokePrivate(window, "AddAction_Click"); // действие 2

            window.Session.Engine.Perceive(3, GameEvent.Occurred(1, new ActionId(1), 2), time: 0f);
            window.Session.Engine.Perceive(3, GameEvent.Occurred(1, new ActionId(2), 2), time: 1f);
            Assert.Equal(2, window.Session.Engine.RumorsOf(3).Count);

            InvokePrivate(window, "RefreshGraph");

            var viewer = (Microsoft.Msagl.WpfGraphControl.GraphViewer)GetPrivateField(window, "_graphViewer");
            Assert.NotNull(viewer.Graph);
            var edge = Assert.Single(viewer.Graph.Edges); // одно ребро на пару, не два
            Assert.Contains(" | ", edge.LabelText);
            Assert.Equal(2, edge.LabelText.Split("certainty=").Length - 1);
        });
    }

    [Fact]
    public void RefreshGraph_ObjectsGetDistinctNodeStyle()    {
        // §2.5: не-NPC узлы отображаются отдельным стилем (ромб со стальной заливкой),
        // персонажи — стилем по умолчанию; существующие рёбра не меняются.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");    // NPC 1
            InvokePrivate(window, "AddObject_Click"); // объект 2

            InvokePrivate(window, "RefreshGraph");

            var viewer = (Microsoft.Msagl.WpfGraphControl.GraphViewer)GetPrivateField(window, "_graphViewer");
            Assert.NotNull(viewer.Graph);

            var npcNode = viewer.Graph.FindNode("1");
            Assert.NotNull(npcNode);
            Assert.NotEqual(Microsoft.Msagl.Drawing.Shape.Diamond, npcNode!.Attr.Shape);

            var objectNode = viewer.Graph.FindNode("2");
            Assert.NotNull(objectNode);
            Assert.Equal(Microsoft.Msagl.Drawing.Shape.Diamond, objectNode!.Attr.Shape);
            Assert.Equal(Microsoft.Msagl.Drawing.Color.LightSteelBlue, objectNode.Attr.FillColor);

            // Рёбер нет: ни отношений, ни знаний — стиль объектов не добавляет их сам.
            Assert.Empty(viewer.Graph.Edges);
        });
    }

    [Fact]
    public void NewSimulation_ClearsObjectsTableAndTargetOptions()
    {
        // §2.1: «Новая симуляция» очищает таблицу объектов и общий список целей.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddObject_Click");
            InvokePrivate(window, "AddObject_Click");

            InvokePrivate(window, "NewSimulation_Click");

            Assert.Empty(window.Objects);
            Assert.Empty(window.Session.Objects);
            Assert.Empty(window.TargetOptions);
        });
    }

    // ====================================================================
    // TASK_QWEN_stageC_fortunes_ui_rev1.md §5–§8: редактор Merit во вкладке
    // «Субъективные оценки», nullable-колонки переопределений шага Event
    // («Заслуженность», «Ожидаемая желат. для другого»), Save/Load/Reset/
    // «Продолжить» с merits и override, сквозной эталонный C-сценарий.
    // ====================================================================

    /// <summary>Вызывает приватный TryAddFreeMeritRow — ту же логику, что у кнопки «Добавить merit».</summary>
    private static bool TryAddFreeMeritRow(MainWindow window)
    {
        var method = typeof(MainWindow).GetMethod(
            "TryAddFreeMeritRow",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.True(method is not null, "Метод TryAddFreeMeritRow не найден.");
        return (bool)method!.Invoke(window, null)!;
    }

    /// <summary>
    /// Эталонный C-сценарий §8.3 через таблицы окна: NPC 1 — наблюдатель, NPC 2 — друг/пациент,
    /// NPC 3 — начальник/агент; Liking(1→2) = +0.6; действие 1: effect = +0.8;
    /// Praise(NPC 1, действие 1) = −0.6; Merit(1→2) = +0.5 (переопределяется явной
    /// Deservingness события — в числах не участвует, проверяется на выживание);
    /// событие Occurred(агент 3, действие 1, пациент 2), Certainty = 1, Time = 0.
    /// </summary>
    private static void SetupCReferenceScenario(MainWindow window, float? deservingness = -0.6f, float? presumed = null)
    {
        InvokePrivate(window, "AddNpc_Click"); // NPC 1 — наблюдатель
        InvokePrivate(window, "AddNpc_Click"); // NPC 2 — друг/пациент
        InvokePrivate(window, "AddNpc_Click"); // NPC 3 — начальник/агент

        InvokePrivate(window, "AddAction_Click"); // действие 1
        window.Actions[0].Effect = 0.8f;

        // Liking(1→2) = +0.6 — через таблицу вкладки «Начальные отношения».
        var relation = window.InitialRelations.Single(r => r.FromId == 1 && r.ToId == 2);
        relation.Exists = true;
        relation.Liking = 0.6f;

        var engine = window.Session.Engine;
        window.Praises.Add(new PraiseRow(engine, 1, 1) { Praise = -0.6f });
        window.Merits.Add(new MeritRow(engine, 1, 2) { Merit = 0.5f });

        window.Events.Add(new EventRow
        {
            Kind = StepKind.Event, PerceiverId = 1, AgentId = 3, ActionId = 1, PatientId = 2,
            Status = EventStatus.Occurred, Certainty = 1f, Time = 0f,
            Deservingness = deservingness, PresumedDesirabilityForOther = presumed,
        });
    }

    /// <summary>
    /// Числа §8.3 (малый epsilon): HappyFor = √(0.6·0.8)·(1 − 0.75·0.6) = 0.381051,
    /// Resentment = √(0.6·0.8) = 0.692820, сопутствующий Well-being: Joy = (0.6+0.8)/2·0.55 = 0.385,
    /// Distress = 0.692820; Attribution: Reproach = |praise| = 0.6,
    /// Anger = noisy-OR(0.6; 0.692820) = 0.877128.
    /// </summary>
    private static void AssertCReferenceEmotions(NpcState state)
    {
        Assert.Equal(0.381051f, state.Emotions[EmotionKind.HappyFor], precision: 5);
        Assert.Equal(0.692820f, state.Emotions[EmotionKind.Resentment], precision: 5);
        Assert.Equal(0.385f, state.Emotions[EmotionKind.Joy], precision: 5);
        Assert.Equal(0.692820f, state.Emotions[EmotionKind.Distress], precision: 5);
        Assert.Equal(0.6f, state.Emotions[EmotionKind.Reproach], precision: 5);
        Assert.Equal(0.877128f, state.Emotions[EmotionKind.Anger], precision: 5);
    }

    [Fact]
    public void AddMerit_NewRow_GetsFreeNpcPair_WritesAppraisal()
    {
        // §5: добавление выбирает свободную пару (перебор владельцев, затем целей; пара
        // «к себе» допустима — как attitude «к себе»); значение пишется в Appraisal
        // владельца; дубли пары не создаются; при отсутствии свободных пар строка не
        // добавляется (ветка ShowError с модальным окном в тесте не вызывается —
        // проверяется TryAddFreeMeritRow, которым пользуется обработчик кнопки).
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2

            InvokePrivate(window, "AddMerit_Click");
            var first = Assert.Single(window.Merits);
            Assert.Equal((1, 1), (first.OwnerId, first.TargetEntityId));
            first.Merit = 0.7f;
            Assert.Equal(0.7f, window.Session.Engine.GetState(1).Appraisal.GetMerit(1), precision: 5);

            InvokePrivate(window, "AddMerit_Click");
            Assert.Equal((1, 2), (window.Merits[1].OwnerId, window.Merits[1].TargetEntityId));
            InvokePrivate(window, "AddMerit_Click");
            Assert.Equal((2, 1), (window.Merits[2].OwnerId, window.Merits[2].TargetEntityId));
            InvokePrivate(window, "AddMerit_Click");
            Assert.Equal((2, 2), (window.Merits[3].OwnerId, window.Merits[3].TargetEntityId));

            Assert.False(TryAddFreeMeritRow(window));
            Assert.Equal(4, window.Merits.Count);
        });
    }

    [Fact]
    public void DeleteMerit_RemovesAppraisalEntry_NotJustRow()
    {
        // §5/§8.1: удаление строки вызывает RemoveMerit — удалённое значение не воскресает
        // ни сразу, ни после Save/Load (в снапшот записи уже нет).
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2
            window.Merits.Add(new MeritRow(window.Session.Engine, 1, 2) { Merit = 0.7f });
            Assert.Equal(0.7f, window.Session.Engine.GetState(1).Appraisal.GetMerit(2), precision: 5);
            window.MeritGrid.SelectedItem = window.Merits[0];

            InvokePrivate(window, "DeleteMerit_Click");

            Assert.Empty(window.Merits);
            Assert.Equal(0f, window.Session.Engine.GetState(1).Appraisal.GetMerit(2), precision: 5);

            var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(
                SnapshotJson.Serialize(SnapshotMapper.Capture(window.Session.Engine))));
            Assert.Equal(0f, restored.Engine.GetState(1).Appraisal.GetMerit(2), precision: 5);
        });
    }

    [Fact]
    public void MeritRows_SurviveResetRun_RowReboundToNewEngine()
    {
        // §5: ни одна операция Reset не теряет Merit из-за пересоздания движка — конфиг
        // таблиц включает MeritConfig; строка переподключается (SyncRows, тот же экземпляр)
        // и последующая правка пишет в ЖИВОЙ движок.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2
            window.Merits.Add(new MeritRow(window.Session.Engine, 1, 2) { Merit = 0.7f });
            var rowBefore = window.Merits[0];
            var engineBefore = window.Session.Engine;

            InvokePrivate(window, "RunScenario_Click"); // reset-прогон с пустой таблицей событий

            Assert.NotSame(engineBefore, window.Session.Engine); // движок пересоздан
            Assert.Equal(0.7f, window.Session.Engine.GetState(1).Appraisal.GetMerit(2), precision: 5);
            var rowAfter = Assert.Single(window.Merits);
            Assert.Same(rowBefore, rowAfter); // экземпляр строки сохранён — выделение ComboBox не lost
            Assert.Equal(0.7f, rowAfter.Merit, precision: 5); // геттер читает новый движок

            rowAfter.Merit = -0.5f; // сеттер пишет в текущий движок, не в выброшенный
            Assert.Equal(-0.5f, window.Session.Engine.GetState(1).Appraisal.GetMerit(2), precision: 5);
        });
    }

    [Fact]
    public void DeleteNpc_CascadesMeritRows_ResetDoesNotResurrect()
    {
        // §5/§8.1: DeleteNpc удаляет строки владельца И цели; движок уже выполнил свой
        // каскад (RemoveEntityReferences → RemoveMerit) — UI записи не воскрешает,
        // а Session.RemoveNpc вычищает merits из конфига (reset-прогон не восстанавливает).
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2
            InvokePrivate(window, "AddNpc_Click"); // NPC 3
            var engine = window.Session.Engine;
            window.Merits.Add(new MeritRow(engine, 1, 2) { Merit = 0.7f });
            window.Merits.Add(new MeritRow(engine, 2, 1) { Merit = 0.3f });
            window.Merits.Add(new MeritRow(engine, 1, 3) { Merit = 0.4f });

            InvokePrivate(window, "DeleteNpc", new[] { typeof(int) }, new object?[] { 2 });

            var remaining = Assert.Single(window.Merits);
            Assert.Equal((1, 3), (remaining.OwnerId, remaining.TargetEntityId));
            Assert.Equal(0f, window.Session.Engine.GetState(1).Appraisal.GetMerit(2), precision: 5); // каскад движка
            Assert.Equal(0.4f, window.Session.Engine.GetState(1).Appraisal.GetMerit(3), precision: 5);

            InvokePrivate(window, "RunScenario_Click"); // reset-прогон

            Assert.Equal(0f, window.Session.Engine.GetState(1).Appraisal.GetMerit(2), precision: 5); // не воскрес
            Assert.Equal(0.4f, window.Session.Engine.GetState(1).Appraisal.GetMerit(3), precision: 5);
            Assert.Same(remaining, Assert.Single(window.Merits));
        });
    }

    [Fact]
    public void NewSimulation_ClearsMerits()
    {
        // §5/§8.1: после «Новой симуляции» коллекция merit пуста.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddNpc_Click");
            InvokePrivate(window, "AddMerit_Click");
            Assert.Single(window.Merits);

            InvokePrivate(window, "NewSimulation_Click");

            Assert.Empty(window.Merits);
        });
    }

    [Fact]
    public void MeritGrid_TargetCombo_BoundToNpcsOnly_AttitudeTargetNotRegressed()
    {
        // §5/§8.1: список целей Merit — только NPC (без объектов и служебных идентификаторов);
        // общий TargetOptions вкладки этапа B не сломан и не смешан с NPC-only списком.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");    // NPC 1
            InvokePrivate(window, "AddNpc_Click");    // NPC 2
            InvokePrivate(window, "AddObject_Click"); // объект 3

            var engine = window.Session.Engine;
            window.Merits.Add(new MeritRow(engine, 1, 2));
            window.Attitudes.Add(new AttitudeRow(engine, 1, 3, (_, _, _) => false));

            SelectTab(window, "Субъективные оценки");
            var meritGrid = (System.Windows.Controls.DataGrid)GetPrivateField(window, "MeritGrid");
            meritGrid.UpdateLayout();
            var meritRowContainer = (System.Windows.Controls.DataGridRow?)meritGrid.ItemContainerGenerator.ContainerFromIndex(0);
            Assert.NotNull(meritRowContainer);

            var targetColumn = meritGrid.Columns.Single(c => Equals(c.Header, "Цель (NPC)"));
            var meritCombo = FindVisualChild<System.Windows.Controls.ComboBox>(
                (System.Windows.DependencyObject?)targetColumn.GetCellContent(meritRowContainer!));
            Assert.NotNull(meritCombo);
            Assert.Same(window.Npcs, meritCombo!.ItemsSource);          // NPC — и только они
            Assert.NotSame(window.TargetOptions, meritCombo.ItemsSource); // общий список не используется
            Assert.Equal(2, Assert.IsType<int>(meritCombo.SelectedValue));

            // Регрессия этапа B: цель attitude по-прежнему из общего списка (с объектами).
            var attitudeGrid = (System.Windows.Controls.DataGrid)GetPrivateField(window, "AttitudeGrid");
            attitudeGrid.UpdateLayout();
            var attitudeRowContainer = (System.Windows.Controls.DataGridRow?)attitudeGrid.ItemContainerGenerator.ContainerFromIndex(0);
            Assert.NotNull(attitudeRowContainer);
            AssertCellComboUsesTargetOptions(window, attitudeGrid, attitudeRowContainer!, "Цель (TargetEntityId)");
            Assert.Contains(window.TargetOptions, o => o.Id == 3 && o.Display == "3 (объект)");
        });
    }

    [Fact]
    public void EventGrid_OverrideColumns_UseNullableConverterWithAllowEmpty()
    {
        // §6: колонки «Заслуженность» и «Ожидаемая желат. для другого» привязаны к
        // nullable-полям EventRow через NullableFloatConverter (пусто ≠ ноль) с правилом
        // RangeValidationRule(AllowEmpty, [-1,1]) — некорректный ввод не проходит в модель.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            var grid = (System.Windows.Controls.DataGrid)GetPrivateField(window, "EventGrid");
            AssertOverrideColumn(grid, "Заслуженность", nameof(EventRow.Deservingness));
            AssertOverrideColumn(grid, "Ожидаемая желат. для другого", nameof(EventRow.PresumedDesirabilityForOther));

            static void AssertOverrideColumn(
                System.Windows.Controls.DataGrid grid, string header, string expectedPath)
            {
                var column = grid.Columns.OfType<System.Windows.Controls.DataGridTextColumn>()
                    .Single(c => Equals(c.Header, header));
                var binding = Assert.IsType<System.Windows.Data.Binding>(column.Binding);
                Assert.Equal(expectedPath, binding.Path.Path);
                Assert.IsType<NullableFloatConverter>(binding.Converter);
                var rule = Assert.IsType<RangeValidationRule>(Assert.Single(binding.ValidationRules));
                Assert.True(rule.AllowEmpty); // пустая ячейка = null, а не ошибка «Ожидалось число»
                Assert.Equal(-1d, rule.Min);
                Assert.Equal(1d, rule.Max);
            }
        });
    }

    [Fact]
    public void NullableOverrideBinding_EmptyIsNull_ZeroExplicit_GarbageRejected()
    {
        // §6/§8.2: пустая ячейка = null; введённый «0» = явный 0f (не пусто); значения в
        // [-1,1] проходят; ошибочный и нефинитный ввод отклоняется правилом и НЕ превращается
        // молча в 0 — прежнее значение сохраняется, ячейка помечается ошибкой валидации.
        RunInSta(() =>
        {
            var row = new EventRow();
            var box = new System.Windows.Controls.TextBox { DataContext = row };
            var binding = new System.Windows.Data.Binding(nameof(EventRow.Deservingness))
            {
                Mode = System.Windows.Data.BindingMode.TwoWay,
                UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged,
                Converter = new NullableFloatConverter(),
                NotifyOnValidationError = true,
            };
            binding.ValidationRules.Add(new RangeValidationRule { Min = -1, Max = 1, AllowEmpty = true });
            box.SetBinding(System.Windows.Controls.TextBox.TextProperty, binding);

            // Пусто ↔ null (исходно и после очистки).
            Assert.Equal(string.Empty, box.Text);
            Assert.Null(row.Deservingness);

            box.Text = "0.5";
            Assert.Equal(0.5f, row.Deservingness);

            box.Text = "";
            Assert.Null(row.Deservingness); // очистка — снова «нет переопределения»

            box.Text = "0";
            Assert.NotNull(row.Deservingness);
            Assert.Equal(0f, row.Deservingness!.Value, precision: 5); // явный ноль, НЕ пусто

            box.Text = "0,25"; // запятая как разделитель
            Assert.Equal(0.25f, row.Deservingness!.Value, precision: 5);

            box.Text = "1.5"; // вне [-1,1]
            Assert.Equal(0.25f, row.Deservingness!.Value, precision: 5); // молча не изменилось
            PumpDispatcher();
            Assert.True(System.Windows.Controls.Validation.GetHasError(box));

            box.Text = "abc"; // непарсимый ввод
            Assert.Equal(0.25f, row.Deservingness!.Value, precision: 5);

            box.Text = "NaN"; // нефинитный ввод
            Assert.Equal(0.25f, row.Deservingness!.Value, precision: 5);

            box.Text = "-1"; // граница диапазона проходит, ошибка валидации снята
            Assert.Equal(-1f, row.Deservingness!.Value, precision: 5);
            PumpDispatcher();
            Assert.False(System.Windows.Controls.Validation.GetHasError(box));
        });
    }

    [Fact]
    public void EventRow_KindChange_DoesNotClearOverrides()
    {
        // §6: смена типа шага не стирает введённые переопределения молча — их отклонит
        // сессионная валидация с номером строки (см. тест прогона ниже), а данные остаются
        // видимыми и редактируемыми.
        var row = new EventRow
        {
            Kind = StepKind.Event,
            Deservingness = -0.6f,
            PresumedDesirabilityForOther = 0.2f,
        };

        row.Kind = StepKind.Observation;

        Assert.Equal(-0.6f, row.Deservingness!.Value, precision: 5);
        Assert.Equal(0.2f, row.PresumedDesirabilityForOther!.Value, precision: 5);
    }

    [Fact]
    public void RunScenario_OverridesOnNonEventSteps_ErrorWithRowNumber_StateUnchanged()
    {
        // §6/§8.2: заданные переопределения на Observation/InformationTransfer/
        // ObjectPerception — понятная ошибка с номером строки; атомарность: состояние и
        // ранее посчитанные события не меняются (валидация до применения).
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click");   // NPC 1
            InvokePrivate(window, "AddNpc_Click");   // NPC 2
            InvokePrivate(window, "AddAction_Click"); // действие 1 (effect = 0)
            window.Praises.Add(new PraiseRow(window.Session.Engine, 1, 1) { Praise = 0.8f });
            window.Events.Add(new EventRow
            {
                Kind = StepKind.Event, PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 2,
                Status = EventStatus.Occurred, Certainty = 1f, Time = 0f,
            });

            InvokePrivate(window, "RunScenario_Click");
            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(window, "ResultsText");
            Assert.DoesNotContain("Ошибка", resultsText.Text);
            float admirationBefore = window.Session.Engine.GetState(1).Emotions[EmotionKind.Admiration];
            Assert.Equal(0.8f, admirationBefore, precision: 4);
            int replayBefore = window.Session.ReplayEventCount;
            Assert.Equal(1, replayBefore);

            foreach (var kind in new[] { StepKind.Observation, StepKind.InformationTransfer, StepKind.ObjectPerception })
            {
                var bad = new EventRow
                {
                    Kind = kind, PerceiverId = 1, PatientId = 2, Time = 1f,
                    Deservingness = 0.5f,
                };
                window.Events.Add(bad);

                InvokePrivate(window, "ContinueScenario_Click");

                Assert.StartsWith("Ошибка", resultsText.Text);
                Assert.Contains("Строка 2", resultsText.Text);
                Assert.Contains("только у шага Event", resultsText.Text);
                // Атомарность: эмоции и накопленные события прежние — частичного прогона нет.
                Assert.Equal(admirationBefore, window.Session.Engine.GetState(1).Emotions[EmotionKind.Admiration], precision: 5);
                Assert.Equal(replayBefore, window.Session.ReplayEventCount);

                window.Events.Remove(bad);
            }
        });
    }

    [Fact]
    public void SaveLoad_MeritsAndOverrides_RoundTripThroughUi()
    {
        // §7/§8.2: Merits и оба override переживают Save/Load через принятые механизмы GLM
        // (снапшот v12); строгое различие null и явного 0f сохраняется; после Restore строки
        // привязаны к текущему движку, reset-прогон не теряет данных.
        RunInSta(() =>
        {
            using var hostA = new WindowHost();
            var windowA = hostA.Window;
            windowA.Show();

            InvokePrivate(windowA, "AddNpc_Click");    // NPC 1
            InvokePrivate(windowA, "AddNpc_Click");    // NPC 2
            InvokePrivate(windowA, "AddAction_Click"); // действие 1
            windowA.Merits.Add(new MeritRow(windowA.Session.Engine, 1, 2) { Merit = 0.7f });
            windowA.Events.Add(new EventRow
            {
                Kind = StepKind.Event, PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 2,
                Status = EventStatus.Occurred, Certainty = 1f, Time = 0f,
                Deservingness = null, PresumedDesirabilityForOther = 0f, // строго: пусто и явный ноль
            });

            InvokePrivate(windowA, "RunScenario_Click");
            var resultsTextA = (System.Windows.Controls.TextBox)GetPrivateField(windowA, "ResultsText");
            Assert.DoesNotContain("Ошибка", resultsTextA.Text);

            using var tempFile = new TempFile();
            windowA.Session.SaveToAsync(tempFile.Path, windowA.Events).GetAwaiter().GetResult();

            using var hostB = new WindowHost();
            var windowB = hostB.Window;
            windowB.Show();

            var result = windowB.Session.LoadFromAsync(tempFile.Path).GetAwaiter().GetResult();
            Assert.True(result.Success, result.Error);
            windowB.RestoreCollectionsFromSnapshot(result.Snapshot!, result.Events);

            var meritRow = Assert.Single(windowB.Merits);
            Assert.Equal((1, 2), (meritRow.OwnerId, meritRow.TargetEntityId));
            Assert.Equal(0.7f, meritRow.Merit, precision: 5);

            var evtRow = Assert.Single(windowB.Events);
            Assert.Null(evtRow.Deservingness);                              // пусто осталось null
            Assert.NotNull(evtRow.PresumedDesirabilityForOther);            // явный ноль остался 0f
            Assert.Equal(0f, evtRow.PresumedDesirabilityForOther!.Value, precision: 5);

            // Reset-прогон после загрузки: merits не потеряны, ошибки нет.
            InvokePrivate(windowB, "RunScenario_Click");
            var resultsTextB = (System.Windows.Controls.TextBox)GetPrivateField(windowB, "ResultsText");
            Assert.DoesNotContain("Ошибка", resultsTextB.Text);
            Assert.Equal(0.7f, windowB.Session.Engine.GetState(1).Appraisal.GetMerit(2), precision: 5);
        });
    }

    [Fact]
    public void ContinueAfterLoad_OverrideChange_BreaksPrefix_NoDuplication()
    {
        // §7/§8.2: «Продолжить» после Load не дублирует события (префикс распознан —
        // состояние не меняется); изменение override обрывает префикс — шаг применяется
        // заново поверх загруженного состояния (принятый контракт GLM).
        RunInSta(() =>
        {
            using var hostA = new WindowHost();
            var windowA = hostA.Window;
            windowA.Show();
            SetupCReferenceScenario(windowA);
            InvokePrivate(windowA, "RunScenario_Click");

            using var tempFile = new TempFile();
            windowA.Session.SaveToAsync(tempFile.Path, windowA.Events).GetAwaiter().GetResult();

            using var hostB = new WindowHost();
            var windowB = hostB.Window;
            windowB.Show();
            var result = windowB.Session.LoadFromAsync(tempFile.Path).GetAwaiter().GetResult();
            Assert.True(result.Success, result.Error);
            windowB.RestoreCollectionsFromSnapshot(result.Snapshot!, result.Events);

            // Первый Continue: таблица не тронута — префикс распознан, nothing re-applied.
            string beforeJson = SnapshotJson.Serialize(SnapshotMapper.Capture(windowB.Session.Engine));
            InvokePrivate(windowB, "ContinueScenario_Click");
            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(windowB, "ResultsText");
            Assert.Contains("[Новых событий нет: все строки уже применены — состояние не изменено]", resultsText.Text);
            Assert.Equal(0, windowB.Session.ReplayEventCount);
            Assert.Equal(beforeJson, SnapshotJson.Serialize(SnapshotMapper.Capture(windowB.Session.Engine)));

            // Изменение override обрывает префикс — шаг применяется заново.
            windowB.Events[0].Deservingness = -0.3f;
            InvokePrivate(windowB, "ContinueScenario_Click");

            Assert.DoesNotContain("Новых событий нет", resultsText.Text);
            Assert.Contains("Продолжить: состояние накоплено поверх текущего", resultsText.Text);
            Assert.Equal(1, windowB.Session.ReplayEventCount); // ровно одна новая копия
            // Повторное применение с D = −0.3: канал справедливости ослаб (mD = √(0.3·0.8) ≈ 0.49
            // вместо 0.692820), а конфликтное ослабление канала симпатии снизилось (×0.775 вместо
            // ×0.55) → потенциал HappyFor ≈ 0.537 перебивает прежнее 0.381051 (Merge = max,
            // DecayRules), а Resentment остаётся на загруженном значении (новый потенциал слабее).
            var state = windowB.Session.Engine.GetState(1);
            Assert.True(state.Emotions[EmotionKind.HappyFor] > 0.381051f + 1e-4f,
                $"HappyFor обязан вырасти после повторного применения, факт: {state.Emotions[EmotionKind.HappyFor]}");
            Assert.Equal(0.692820f, state.Emotions[EmotionKind.Resentment], precision: 5);
            // Merit не потерялся загрузкой и переподключением.
            Assert.Equal(0.5f, windowB.Session.Engine.GetState(1).Appraisal.GetMerit(2), precision: 5);
        });
    }

    [Fact]
    public void RunScenario_CReferenceScenario_FortunesNumbersThroughUi()
    {
        // §8.3: сквозной эталонный C-сценарий через реальный MainWindow в STA — числа
        // Fortunes-of-others, сопутствующего Well-being и Attribution (см. AssertCReferenceEmotions).
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();
            SetupCReferenceScenario(window);

            InvokePrivate(window, "RunScenario_Click");

            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(window, "ResultsText");
            Assert.DoesNotContain("Ошибка", resultsText.Text);
            AssertCReferenceEmotions(window.Session.Engine.GetState(1));

            // Merit пережил reset-прогон; строка переподключена к новому движку.
            Assert.Equal(0.5f, window.Session.Engine.GetState(1).Appraisal.GetMerit(2), precision: 5);
            Assert.Equal(0.5f, Assert.Single(window.Merits).Merit, precision: 5);
        });
    }

    [Fact]
    public void SaveLoadResetContinue_CReferenceScenario_ReproducesWithoutDoubleApplication()
    {
        // §8.3: Save → Load → Reset-прогон → Continue — те же значения воспроизводятся,
        // Merits/override не теряются, ReplayEventCount/состояние не показывают повторного
        // применения (трейсы ядра этой UI-работой не меняются — их сторожит полный прогон
        // RelationshipCore.Tests).
        RunInSta(() =>
        {
            using var hostA = new WindowHost();
            var windowA = hostA.Window;
            windowA.Show();
            SetupCReferenceScenario(windowA);
            InvokePrivate(windowA, "RunScenario_Click");
            AssertCReferenceEmotions(windowA.Session.Engine.GetState(1));

            using var tempFile = new TempFile();
            windowA.Session.SaveToAsync(tempFile.Path, windowA.Events).GetAwaiter().GetResult();

            using var hostB = new WindowHost();
            var windowB = hostB.Window;
            windowB.Show();
            var result = windowB.Session.LoadFromAsync(tempFile.Path).GetAwaiter().GetResult();
            Assert.True(result.Success, result.Error);
            windowB.RestoreCollectionsFromSnapshot(result.Snapshot!, result.Events);

            // Override и merits восстановлены в таблицы.
            var evtRow = Assert.Single(windowB.Events);
            Assert.Equal(-0.6f, evtRow.Deservingness!.Value, precision: 5);
            Assert.Null(evtRow.PresumedDesirabilityForOther);
            Assert.Equal(0.5f, Assert.Single(windowB.Merits).Merit, precision: 5);

            // Reset-прогон из таблиц: те же числа (Liking — из начального значения ребра).
            InvokePrivate(windowB, "RunScenario_Click");
            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(windowB, "ResultsText");
            Assert.DoesNotContain("Ошибка", resultsText.Text);
            AssertCReferenceEmotions(windowB.Session.Engine.GetState(1));
            Assert.Equal(0.5f, windowB.Session.Engine.GetState(1).Appraisal.GetMerit(2), precision: 5);
            Assert.Equal(1, windowB.Session.ReplayEventCount);

            // Continue: префикс распознан — повторного применения нет.
            string beforeJson = SnapshotJson.Serialize(SnapshotMapper.Capture(windowB.Session.Engine));
            InvokePrivate(windowB, "ContinueScenario_Click");
            Assert.Contains("[Новых событий нет: все строки уже применены — состояние не изменено]", resultsText.Text);
            Assert.Equal(1, windowB.Session.ReplayEventCount); // второй копии события нет
            AssertCReferenceEmotions(windowB.Session.Engine.GetState(1)); // числа не дрейфовали
            Assert.Equal(beforeJson, SnapshotJson.Serialize(SnapshotMapper.Capture(windowB.Session.Engine)));
        });
    }

    [Fact]
    public void RunScenario_PresumedZero_FortunesAndWellBeingZero_AttributionKept()
    {
        // §8.3 (дополнительно): явный PresumedDesirabilityForOther = 0f — осознанная
        // нейтральность для другого: Fortunes-of-others и соответствующий Well-being равны
        // нулю (EngineDesirabilitySource.Evaluate возвращает default при явном 0f),
        // а Attribution по Praise сохраняется; составной Anger при этом НЕ возникает —
        // у него нулевой родитель Distress (см. ассерты ниже).
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();
            SetupCReferenceScenario(window, deservingness: null, presumed: 0f);

            InvokePrivate(window, "RunScenario_Click");

            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(window, "ResultsText");
            Assert.DoesNotContain("Ошибка", resultsText.Text);
            var state = window.Session.Engine.GetState(1);
            Assert.Equal(0f, state.Emotions[EmotionKind.HappyFor], precision: 5);
            Assert.Equal(0f, state.Emotions[EmotionKind.SorryFor], precision: 5);
            Assert.Equal(0f, state.Emotions[EmotionKind.Resentment], precision: 5);
            Assert.Equal(0f, state.Emotions[EmotionKind.Schadenfreude], precision: 5);
            Assert.Equal(0f, state.Emotions[EmotionKind.Joy], precision: 5);
            Assert.Equal(0f, state.Emotions[EmotionKind.Distress], precision: 5);
            // Attribution: praise = −0.6 → Reproach = 0.6 сохраняется (атрибутивная ветвь
            // ComputeStimulus не зависит от d_other). Составной Anger (Reproach + Distress,
            // табл. 7.2 OCC-2e) не возникает: AddCompounds требует ОБА родителя строго > 0
            // (ADR-010), а Distress = 0 из-за явной нейтральности.
            Assert.Equal(0.6f, state.Emotions[EmotionKind.Reproach], precision: 5);
            Assert.Equal(0f, state.Emotions[EmotionKind.Anger], precision: 5);
        });
    }

    [Fact]
    public void LoadLegacyV9_MeritsEmptyAndOverrideCellsNull()
    {
        // §7: старые файлы v1–v11 открываются — Merits пусты, обе nullable-ячейки событий
        // пусты (null), а не «ноль по умолчанию».
        const string json = """
        {
          "version": 9,
          "nodeIds": [1, 100],
          "edges": [],
          "npcs": [
            {
              "entityId": 1,
              "extraversion": 0,
              "neuroticism": 0,
              "emotions": [0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0],
              "lastUpdateTime": 0,
              "attitudes": [ { "targetEntityId": 100, "value": 0.8 } ],
              "praises": []
            }
          ],
          "actions": [ { "actionId": 1, "effect": 0.5 } ],
          "rumors": [],
          "events": [ { "perceiverId": 1, "agentId": 1, "actionId": 1, "patientId": 100, "dc": 1, "time": 0 } ]
        }
        """;

        RunInSta(() =>
        {
            using var tempFile = new TempFile();
            File.WriteAllText(tempFile.Path, json);

            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            var result = window.Session.LoadFromAsync(tempFile.Path).GetAwaiter().GetResult();
            Assert.True(result.Success, result.Error);
            window.RestoreCollectionsFromSnapshot(result.Snapshot!, result.Events);

            Assert.Empty(window.Merits);
            var evt = Assert.Single(window.Events);
            Assert.Null(evt.Deservingness);
            Assert.Null(evt.PresumedDesirabilityForOther);
            Assert.Empty(window.Session.Engine.GetState(1).Appraisal.ToMeritsSnapshot());
        });
    }
}
