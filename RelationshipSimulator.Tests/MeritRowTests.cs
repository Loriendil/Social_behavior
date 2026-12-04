using System.Runtime.ExceptionServices;
using System.Threading;
using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;

namespace RelationshipSimulator.Tests;

/// <summary>
/// Строка MeritRow вне окна (этап C, TASK_QWEN_stageC_fortunes_ui_rev1.md §5, §8.1):
/// чтение/запись через фактический Appraisal API, запрет записи по непривязанному ключу,
/// очистка старой записи при смене ключа (без записей-призраков), страховка от удаления
/// чужой записи на общем ключе, откат дубля пары через диспетчер (R5-B3) и Rebind к
/// новому движку. UI-интеграция (таблица, каскады, Save/Load) — в MainWindowTests.
/// </summary>
public class MeritRowTests
{
    /// <summary>Запускает делегат в STA-потоке, как того требует WPF (паттерн MainWindowTests).</summary>
    private static void RunInSta(Action action)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { captured = ex; }
            finally
            {
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvokeShutdown(
                    System.Windows.Threading.DispatcherPriority.Background);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();

        bool finished = thread.Join(TimeSpan.FromSeconds(10));
        if (captured is not null)
        {
            ExceptionDispatchInfo.Capture(captured).Throw();
        }

        Assert.True(finished, "STA-поток не завершился вовремя.");
    }

    private static void PumpDispatcher() =>
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
            System.Windows.Threading.DispatcherPriority.Background, new Action(() => { }));

    private static (SocialDynamicsEngine Engine, DeepGraph Graph) CreateEngineWithTwoNpcs()
    {
        var graph = new DeepGraph();
        var engine = new SocialDynamicsEngine(graph, new ActionDictionary());
        foreach (int id in new[] { 1, 2 })
        {
            graph.AddNode(new Node(id));
            engine.RegisterNpc(id, new Personality(0f, 0f));
        }

        return (engine, graph);
    }

    [Fact]
    public void MeritRow_DefaultIsZero_SetWritesOwnerAppraisal()
    {
        // §5: значение по умолчанию 0 (записи нет); ввод пишется в Appraisal владельца
        // через фактический API ядра (GetMerit/SetMerit), а не в кэш строки.
        var (engine, _) = CreateEngineWithTwoNpcs();
        var row = new MeritRow(engine, 1, 2);

        Assert.Equal(0f, row.Merit, precision: 5);
        Assert.Empty(engine.GetState(1).Appraisal.ToMeritsSnapshot());

        row.Merit = 0.7f;

        Assert.Equal(0.7f, row.Merit, precision: 5);
        Assert.Equal(0.7f, engine.GetState(1).Appraisal.GetMerit(2), precision: 5);
        // Запись только у владельца: у цели собственного мнения о себе строка не создаёт.
        Assert.Empty(engine.GetState(2).Appraisal.ToMeritsSnapshot());
    }

    [Fact]
    public void MeritRow_Unbound_DoesNotWriteToAppraisal()
    {
        // По образцу §6.8 AttitudeRow/PraiseRow: непривязанная строка (цель 0) записи
        // по нулевому ключу не создаёт.
        var (engine, _) = CreateEngineWithTwoNpcs();
        var row = new MeritRow(engine, 1, 0) { Merit = 0.5f };

        Assert.True(row.IsUnbound);
        Assert.Empty(engine.GetState(1).Appraisal.ToMeritsSnapshot());
    }

    [Fact]
    public void MeritRow_RemoveOwnedMerit_ClearsAppraisalEntry()
    {
        // §5: удаление строки обязано чистить запись RemoveMerit, а не только строку.
        var (engine, _) = CreateEngineWithTwoNpcs();
        var row = new MeritRow(engine, 1, 2) { Merit = -0.4f };

        row.RemoveOwnedMerit();

        Assert.Equal(0f, engine.GetState(1).Appraisal.GetMerit(2), precision: 5);
        Assert.Empty(engine.GetState(1).Appraisal.ToMeritsSnapshot());
    }

    [Fact]
    public void MeritRow_TargetChange_RemovesEntryAtOldKey()
    {
        // Утечка (по образцу дефекта 8): смена цели удаляет запись по старой паре —
        // запись-призрак в Appraisal не остаётся.
        var (engine, _) = CreateEngineWithTwoNpcs();
        var row = new MeritRow(engine, 1, 2) { Merit = 0.7f };

        row.TargetEntityId = 1; // цель — сам владелец (пара (1,1) допустима)

        Assert.Equal(0f, engine.GetState(1).Appraisal.GetMerit(2), precision: 5); // старая запись удалена
        Assert.Equal(0f, row.Merit, precision: 5); // новая пара записи ещё не имеет
        Assert.Empty(engine.GetState(1).Appraisal.ToMeritsSnapshot());
    }

    [Fact]
    public void MeritRow_SharedKey_ChangeOnOtherRow_PreservesEntry()
    {
        // Страховка от удаления чужой записи (§6.1 praise-дефекта): две строки на одном
        // ключе; смена владельца у второй не удаляет запись, которую показывает первая.
        var (engine, _) = CreateEngineWithTwoNpcs();
        var rows = new List<MeritRow>();
        bool IsDuplicate(MeritRow self, int ownerId, int targetId) =>
            rows.Any(r => !ReferenceEquals(r, self) && r.OwnerId == ownerId && r.TargetEntityId == targetId);

        var first = new MeritRow(engine, 1, 2, IsDuplicate);
        rows.Add(first);
        var second = new MeritRow(engine, 1, 2, IsDuplicate);
        rows.Add(second);

        first.Merit = 0.9f;
        second.OwnerId = 2;

        Assert.Equal(0.9f, engine.GetState(1).Appraisal.GetMerit(2), precision: 5);
        Assert.Equal(0.9f, first.Merit, precision: 5);
        Assert.Empty(engine.GetState(2).Appraisal.ToMeritsSnapshot());
    }

    [Fact]
    public void MeritRow_DuplicatePair_RejectsAndRevertsViaDispatcher()
    {
        // R5-B3: дубль пары отклоняется — модель не меняется, а уведомление об откате
        // приходит на следующем проходе диспетчера (привязка игнорирует уведомление
        // внутри собственного сеттера).
        RunInSta(() =>
        {
            var (engine, _) = CreateEngineWithTwoNpcs();
            var rows = new List<MeritRow>();
            bool IsDuplicate(MeritRow self, int ownerId, int targetId) =>
                rows.Any(r => !ReferenceEquals(r, self) && r.OwnerId == ownerId && r.TargetEntityId == targetId);

            var first = new MeritRow(engine, 1, 2, IsDuplicate);
            rows.Add(first);
            var second = new MeritRow(engine, 2, 2, IsDuplicate);
            rows.Add(second);

            var notified = new List<string?>();
            second.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

            second.OwnerId = 1; // дубль пары (1,2) первой строки

            Assert.Equal(2, second.OwnerId); // модель отклонила
            Assert.DoesNotContain(nameof(MeritRow.OwnerId), notified);
            PumpDispatcher();
            Assert.Contains(nameof(MeritRow.OwnerId), notified); // откат отображения
        });
    }

    [Fact]
    public void MeritRow_Rebind_ReadsAndWritesNewEngine()
    {
        // §5: после успешного RunScenario строки переподключаются к новому движку —
        // геттер читает актуальный Appraisal, сеттер пишет в него же; старый не трогается.
        var (oldEngine, _) = CreateEngineWithTwoNpcs();
        var (newEngine, _) = CreateEngineWithTwoNpcs();
        var row = new MeritRow(oldEngine, 1, 2) { Merit = 0.7f };

        row.Rebind(newEngine);

        Assert.Equal(0f, row.Merit, precision: 5); // в новом движке записи ещё нет
        row.Merit = -0.3f;
        Assert.Equal(-0.3f, newEngine.GetState(1).Appraisal.GetMerit(2), precision: 5);
        Assert.Equal(0.7f, oldEngine.GetState(1).Appraisal.GetMerit(2), precision: 5); // старый не тронут
    }

    [Fact]
    public void MeritRow_NonFiniteValue_RejectedByCoreApi()
    {
        // §8.2 (модельная сторона): нефинитный ввод не проходит молча — политика ядра
        // (Appraisal.SetMerit) отклоняет NaN/±∞ исключением; UI-сторону блокирует
        // RangeValidationRule до записи в модель.
        var (engine, _) = CreateEngineWithTwoNpcs();
        var row = new MeritRow(engine, 1, 2);

        Assert.Throws<ArgumentOutOfRangeException>(() => row.Merit = float.NaN);
        Assert.Throws<ArgumentOutOfRangeException>(() => row.Merit = float.PositiveInfinity);
        Assert.Empty(engine.GetState(1).Appraisal.ToMeritsSnapshot());

        // Конечное вне [-1,1] клампится (прежняя политика ядра).
        row.Merit = 1.5f;
        Assert.Equal(1f, engine.GetState(1).Appraisal.GetMerit(2), precision: 5);
    }
}
