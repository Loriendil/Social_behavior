using System.Diagnostics;
using System.Threading;
using System.Windows;
using RelationshipCore.Dynamics;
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
        var thread = new Thread(() =>
        {
            action();
            // Явно завершаем Dispatcher WPF, иначе поток не остановится.
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvokeShutdown(
                System.Windows.Threading.DispatcherPriority.Background);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(10));
        Assert.False(thread.IsAlive, "STA-поток не завершился вовремя.");
    }

    [Fact]
    public void BuildResultsSummary_NoEvents_ShowsAllEmotionsAsZero()
    {
        RunInSta(() =>
        {
            var window = new MainWindow();
            window.Show();

            // Добавляем NPC, но не запускаем сценарий — все эмоции должны быть нулевыми.
            var addMethod = typeof(MainWindow).GetMethod("AddNpc_Click", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Debug.Assert(addMethod != null);
            addMethod.Invoke(window, new object?[] { null, null });
            addMethod.Invoke(window, new object?[] { null, null });

            var buildMethod = typeof(MainWindow).GetMethod("BuildResultsSummary", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Debug.Assert(buildMethod != null);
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

            window.Close();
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

            var window = new MainWindow();
            window.Show();

            // Подменяем движок окна на подготовленный, как это делает LoadSimulation_Click.
            var engineField = typeof(MainWindow).GetField("_engine", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var graphField = typeof(MainWindow).GetField("_graph", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var actionsField = typeof(MainWindow).GetField("_actions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Debug.Assert(engineField != null && graphField != null && actionsField != null);
            engineField.SetValue(window, engine);
            graphField.SetValue(window, engine.Graph);
            actionsField.SetValue(window, engine.Actions);

            var restoreMethod = typeof(MainWindow).GetMethod(
                "RestoreCollectionsFromSnapshot",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Debug.Assert(restoreMethod != null);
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

            window.Close();
        });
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
}
