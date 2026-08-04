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
    public void BuildResultsSummary_NoEvents_ShowsAllEmotionsAsZero()
    {
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            // Добавляем NPC, но не запускаем сценарий — все эмоции должны быть нулевыми.
            var addMethod = typeof(MainWindow).GetMethod("AddNpc_Click", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.NotNull(addMethod);
            addMethod.Invoke(window, new object?[] { null, null });
            addMethod.Invoke(window, new object?[] { null, null });

            var buildMethod = typeof(MainWindow).GetMethod("BuildResultsSummary", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.NotNull(buildMethod);
            string summary = (string)buildMethod.Invoke(window, null)!;

            Assert.Contains("Joy=0.00", summary);
            Assert.Contains("Distress=0.00", summary);
            Assert.Contains("Hope=0.00", summary);
            Assert.Contains("Fear=0.00", summary);
            Assert.Contains("Relief=0.00", summary);
            Assert.Contains("Disappointment=0.00", summary);
            Assert.Contains("Pride=0.00", summary);
            Assert.Contains("Shame=0.00", summary);
            Assert.Contains("Admiration=0.00", summary);
            Assert.Contains("Anger=0.00", summary);
        });
    }

    [Fact]
    public void RestoreCollectionsFromSnapshot_RestoresNpcsActionsAttitudesPraisesAndRumors()
    {
        RunInSta(() =>
        {
            // Готовим снапшот вручную.
            var engine = CreateEngineWithData();
            var snapshot = SnapshotMapper.Capture(engine);

            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            // Подменяем движок окна на подготовленный, как это делает LoadSimulation_Click.
            var engineField = typeof(MainWindow).GetField("_engine", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var graphField = typeof(MainWindow).GetField("_graph", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var actionsField = typeof(MainWindow).GetField("_actions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.NotNull(engineField);
            Assert.NotNull(graphField);
            Assert.NotNull(actionsField);
            engineField.SetValue(window, engine);
            graphField.SetValue(window, engine.Graph);
            actionsField.SetValue(window, engine.Actions);

            var restoreMethod = typeof(MainWindow).GetMethod(
                "RestoreCollectionsFromSnapshot",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.NotNull(restoreMethod);
            restoreMethod.Invoke(window, new object?[] { snapshot });

            var npcsProp = typeof(MainWindow).GetProperty("Npcs");
            var actionsProp = typeof(MainWindow).GetProperty("Actions");
            var attitudesProp = typeof(MainWindow).GetProperty("Attitudes");
            var praisesProp = typeof(MainWindow).GetProperty("Praises");
            var rumorsProp = typeof(MainWindow).GetProperty("Rumors");

            var npcs = (System.Collections.IEnumerable)npcsProp!.GetValue(window)!;
            var actions = (System.Collections.IEnumerable)actionsProp!.GetValue(window)!;
            var attitudes = (System.Collections.IEnumerable)attitudesProp!.GetValue(window)!;
            var praises = (System.Collections.IEnumerable)praisesProp!.GetValue(window)!;
            var rumors = (System.Collections.IEnumerable)rumorsProp!.GetValue(window)!;

            Assert.Equal(1, Enumerate(npcs));
            Assert.Equal(1, Enumerate(actions));
            Assert.Equal(1, Enumerate(attitudes));
            Assert.Equal(1, Enumerate(praises));
            Assert.Equal(0, Enumerate(rumors)); // исходящие слухи не сохраняются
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

            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            var engineField = typeof(MainWindow).GetField("_engine", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var graphField = typeof(MainWindow).GetField("_graph", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var actionsField = typeof(MainWindow).GetField("_actions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.NotNull(engineField);
            Assert.NotNull(graphField);
            Assert.NotNull(actionsField);
            engineField.SetValue(window, engine);
            graphField.SetValue(window, engine.Graph);
            actionsField.SetValue(window, engine.Actions);

            var restoreMethod = typeof(MainWindow).GetMethod(
                "RestoreCollectionsFromSnapshot",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.NotNull(restoreMethod);
            restoreMethod.Invoke(window, new object?[] { snapshot });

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
            var engine = (SocialDynamicsEngine)GetPrivateField(window, "_engine");
            window.Attitudes.Add(new AttitudeRow(engine, 1, 1, (_, _, _) => false) { Attitude = 0.8f });

            // Событие: NPC 1 сам себе вредит (effect = -1, dc = 1) → Distress > 0.
            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 1, ActionId = 1, PatientId = 1, Dc = 1f });
            InvokePrivate(window, "RunScenario_Click");

            var usedEngine = (SocialDynamicsEngine)GetPrivateField(window, "_engine");
            Assert.True(usedEngine.GetState(1).Emotions[EmotionKind.Distress] > 0f);

            // Удаляем событие и запускаем снова — движок обязан сброситься.
            window.Events.Clear();
            InvokePrivate(window, "RunScenario_Click");

            var freshEngine = (SocialDynamicsEngine)GetPrivateField(window, "_engine");
            Assert.NotSame(usedEngine, freshEngine);
            foreach (EmotionKind kind in Enum.GetValues<EmotionKind>())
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

            SetPrivateField(window, "_currentFilePath", tempFile.Path);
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
            SetPrivateField(window, "_currentFilePath", "dummy.json");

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
            var engine = (SocialDynamicsEngine)GetPrivateField(window, "_engine");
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

            var engine = (SocialDynamicsEngine)GetPrivateField(window, "_engine");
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

            var engine = (SocialDynamicsEngine)GetPrivateField(window, "_engine");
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

            var engine = (SocialDynamicsEngine)GetPrivateField(window, "_engine");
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
    public void RunScenario_Twice_ProducesIdenticalState()
    {
        // E1-W4: повторный запуск сценария даёт то же состояние, что и первый (идемпотентность).
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddAction_Click"); // действие 1
            window.Actions[0].Effect = -1f;

            var engine = (SocialDynamicsEngine)GetPrivateField(window, "_engine");
            engine.GetState(1).Appraisal.SetAttitude(1, 0.8f);

            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 1, ActionId = 1, PatientId = 1, Dc = 1f, Time = 0f });

            InvokePrivate(window, "RunScenario_Click");
            var json1 = SnapshotJson.Serialize(SnapshotMapper.Capture(engine));

            InvokePrivate(window, "RunScenario_Click");
            var json2 = SnapshotJson.Serialize(SnapshotMapper.Capture(engine));

            Assert.Equal(json1, json2);
        });
    }

    [Fact]
    public void ContinueScenario_AccumulatesState()
    {
        // E1-W4: «Продолжить» прогоняет события поверх накопленного состояния.
        RunInSta(() =>
        {
            using var host = new WindowHost();
            var window = host.Window;
            window.Show();

            InvokePrivate(window, "AddNpc_Click"); // NPC 1
            InvokePrivate(window, "AddNpc_Click"); // NPC 2
            InvokePrivate(window, "AddAction_Click"); // действие 1
            window.Actions[0].Effect = -1f;

            var engine = (SocialDynamicsEngine)GetPrivateField(window, "_engine");
            window.Attitudes.Add(new AttitudeRow(engine, 1, 1, (_, _, _) => false) { Attitude = 0.8f });

            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 1, ActionId = 1, PatientId = 1, Dc = 1f, Time = 0f });
            InvokePrivate(window, "RunScenario_Click");
            var jsonAfterRun = SnapshotJson.Serialize(SnapshotMapper.Capture((SocialDynamicsEngine)GetPrivateField(window, "_engine")));

            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1, Dc = 1f, Time = 1f });
            InvokePrivate(window, "ContinueScenario_Click");
            var jsonAfterContinue = SnapshotJson.Serialize(SnapshotMapper.Capture((SocialDynamicsEngine)GetPrivateField(window, "_engine")));

            Assert.NotEqual(jsonAfterRun, jsonAfterContinue);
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

            var engine = (SocialDynamicsEngine)GetPrivateField(window, "_engine");
            engine.GetState(1).Appraisal.SetAttitude(1, 0.8f);

            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 1, ActionId = 1, PatientId = 1, Dc = 1f, Time = 0f });
            window.Events.Add(new EventRow { PerceiverId = 1, AgentId = 1, ActionId = 1, PatientId = 1, Dc = 1f, Time = 2f });

            InvokePrivate(window, "RunScenario_Click");

            var samples = (System.Collections.IList)GetPrivateField(window, "_emotionSamples");
            Assert.Equal(2, samples.Count);

            var resultsText = (System.Windows.Controls.TextBox)GetPrivateField(window, "ResultsText");
            Assert.Contains("[Запуск сценария: состояние сброшено перед прогоном]", resultsText.Text);
        });
    }

    private static object GetPrivateField(MainWindow window, string name)
    {
        var field = typeof(MainWindow).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.True(field is not null, $"Поле {name} не найдено.");
        return field!.GetValue(window)!;
    }

    private static void SetPrivateField(MainWindow window, string name, object? value)
    {
        var field = typeof(MainWindow).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.True(field is not null, $"Поле {name} не найдено.");
        field!.SetValue(window, value);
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

            // Эмоции NPC 5 ненулевые (Fear > 0 при effect < 0 и attitude > 0).
            Assert.True(engine.GetState(5).Emotions[EmotionKind.Fear] > 0f);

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

        var engine = (SocialDynamicsEngine)GetPrivateField(window, "_engine");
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

        return (engine, (DeepGraph)GetPrivateField(window, "_graph"));
    }
}
