using System.Globalization;
using System.Text;
using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Simulation;

/// <summary>
/// Страж трейсов эталонных сценариев (восстановлен по заданию TASK_restore_trace_guard_rev1.md
/// из временного дампера этапа A, удалённого коммитом c23197f). Прогоняет три эталонных
/// сценария (допрос грабителя, собеседование, составные эмоции) и построчно сравнивает
/// фактический трейс с эталоном из <c>Simulation/Traces/*.txt</c>; при первом расхождении
/// тест падает с файлом, номером строки, ожидаемой и фактической строкой.
/// Числа — инвариантная культура, формат "R": трейс побитово воспроизводим между машинами.
/// [П] Обычный прогон <c>dotnet test</c> никогда не перезаписывает эталон. Обновление —
/// только явным действием: запуск с переменной окружения <c>TRACE_GUARD_UPDATE=1</c>;
/// в этом режиме эталон перезаписывается, а тест намеренно падает, чтобы акт обновления
/// нельзя было принять за зелёный прогон.
/// </summary>
public class ScenarioTraceGuard
{
    private const string UpdateEnvVar = "TRACE_GUARD_UPDATE";

    [Fact]
    public void BurglarScenario_MatchesBaseline() => Check("burglar", BuildBurglarTrace);

    [Fact]
    public void JobInterviewScenario_MatchesBaseline() => Check("job-interview", BuildJobInterviewTrace);

    [Fact]
    public void CompoundScenario_MatchesBaseline() => Check("compound", BuildCompoundTrace);

    [Fact]
    public void AttractionScenario_MatchesBaseline() => Check("attraction", BuildAttractionTrace);

    private static void Check(string scenarioName, Func<StringBuilder> buildTrace)
    {
        string actual = buildTrace().ToString();
        string baselinePath = Path.Combine(
            FindRepoRoot(), "RelationshipCore.Tests", "Simulation", "Traces", scenarioName + ".txt");

        if (Environment.GetEnvironmentVariable(UpdateEnvVar) == "1")
        {
            // Переводы строк фиксируем как \n независимо от ОС, иначе эталон не был бы
            // побитово воспроизводим между машинами (StringBuilder.AppendLine пишет
            // Environment.NewLine).
            File.WriteAllText(baselinePath, actual.Replace("\r\n", "\n"));
            Assert.Fail(
                $"Эталон '{baselinePath}' перезаписан ({UpdateEnvVar}=1). " +
                "Проверьте diff, закоммитьте эталон и перезапустите тесты без переменной окружения.");
        }

        if (!File.Exists(baselinePath))
        {
            Assert.Fail(
                $"Эталонный трейс '{baselinePath}' не найден. " +
                $"Сгенерируйте его явным прогоном с {UpdateEnvVar}=1.");
        }

        string[] expected = File.ReadAllText(baselinePath).Split('\n');
        string[] actualLines = actual.Split('\n');
        int common = Math.Min(expected.Length, actualLines.Length);
        for (int i = 0; i < common; i++)
        {
            string expectedLine = expected[i].TrimEnd('\r');
            string actualLine = actualLines[i].TrimEnd('\r');
            if (expectedLine != actualLine)
            {
                Assert.Fail(
                    $"Расхождение трейса '{baselinePath}', строка {i + 1}:\n" +
                    $"ожидалось: {expectedLine}\n" +
                    $"фактически: {actualLine}");
            }
        }

        if (expected.Length != actualLines.Length)
        {
            Assert.Fail(
                $"Расхождение трейса '{baselinePath}': в эталоне {expected.Length} строк, " +
                $"фактически {actualLines.Length} строк.");
        }
    }

    private static StringBuilder BuildBurglarTrace()
    {
        const int Burglar = 1, Policeman = 2, Kidnapper = 3;
        var arrest = new ActionId(1);
        var offerCoffee = new ActionId(2);
        var recallKidnapping = new ActionId(3);

        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(arrest, -0.8f);
        actions.SetEffect(offerCoffee, 0.4f);
        actions.SetEffect(recallKidnapping, -0.9f);

        var engine = new SocialDynamicsEngine(graph, actions);
        var burglar = engine.RegisterNpc(Burglar);
        engine.RegisterNpc(Policeman);
        var burglarNode = new Node(Burglar);
        var policemanNode = new Node(Policeman);
        graph.AddNode(burglarNode);
        graph.AddNode(policemanNode);
        graph.AddCommonEdge(
            burglarNode, policemanNode,
            new SocialRelation(liking: -0.4f, dominance: -0.3f, familiarity: 0.1f, solidarity: 0f),
            SocialRelation.Neutral);
        burglar.Appraisal.SetAttitude(Burglar, 0.9f);

        SocialRelation Rel() => (SocialRelation)graph.GetEdge(burglarNode, policemanNode)!.Relationship;

        var sb = new StringBuilder();
        DumpStep(sb, "init", engine, Burglar, Rel());
        engine.Perceive(Burglar, new GameEvent(Policeman, arrest, Burglar, dc: 0.8f), time: 0f);
        DumpStep(sb, "arrest t=0", engine, Burglar, Rel());
        engine.Perceive(Burglar, new GameEvent(Policeman, offerCoffee, Burglar, dc: 0.6f), time: 1f);
        DumpStep(sb, "coffee t=1", engine, Burglar, Rel());

        engine.RegisterNpc(Kidnapper);
        graph.AddNode(new Node(Kidnapper));
        engine.Perceive(Burglar, new GameEvent(Kidnapper, recallKidnapping, Burglar, dc: 1f), time: 2f);
        DumpStep(sb, "recall t=2", engine, Burglar, Rel());

        engine.SetInitialRelation(Policeman, Burglar, new SocialRelation(liking: 0.3f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        engine.Perceive(Policeman, new GameEvent(Kidnapper, recallKidnapping, Burglar, dc: 1f), time: 2f);
        DumpStep(sb, "policeman-perceive t=2", engine, Burglar, Rel());
        DumpStep(sb, "policeman-emotions t=2", engine, Policeman, Rel());

        engine.ObserveExpression(Burglar, Policeman, time: 2f);
        DumpStep(sb, "observe t=2", engine, Burglar, Rel());

        engine.TransferInformation(Policeman, Burglar, confidentiality: 0.8f, time: 3f);
        DumpStep(sb, "transfer1 t=3", engine, Burglar, Rel());
        engine.TransferInformation(Policeman, Burglar, confidentiality: 1.0f, time: 4f);
        DumpStep(sb, "transfer2 t=4", engine, Burglar, Rel());
        return sb;
    }

    private static StringBuilder BuildJobInterviewTrace()
    {
        const int Director = 1, PC = 2, GoodSellerConcept = 100, MoneyConcept = 101;
        var claimExperience = new ActionId(10);
        var expressHardship = new ActionId(11);
        var expressFear = new ActionId(12);
        var offerUnpaidMonth = new ActionId(13);

        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(claimExperience, 0.7f);
        actions.SetEffect(expressHardship, -0.6f);
        actions.SetEffect(expressFear, -0.6f);
        actions.SetEffect(offerUnpaidMonth, 0.8f);

        var engine = new SocialDynamicsEngine(graph, actions);
        var director = engine.RegisterNpc(Director);
        var pc = engine.RegisterNpc(PC);
        var directorNode = new Node(Director);
        var pcNode = new Node(PC);
        graph.AddNode(directorNode);
        graph.AddNode(pcNode);
        graph.AddCommonEdge(
            directorNode, pcNode,
            new SocialRelation(liking: 0f, dominance: -0.3f, familiarity: 0f, solidarity: 0f),
            SocialRelation.Neutral);
        director.Appraisal.SetAttitude(GoodSellerConcept, 0.8f);
        director.Appraisal.SetAttitude(MoneyConcept, 0.6f);

        SocialRelation Rel() => (SocialRelation)graph.GetEdge(directorNode, pcNode)!.Relationship;

        var sb = new StringBuilder();
        DumpStep(sb, "init", engine, Director, Rel());
        engine.Perceive(Director, new GameEvent(PC, claimExperience, GoodSellerConcept, dc: 0.6f), time: 0f);
        DumpStep(sb, "claim t=0", engine, Director, Rel());

        director.Appraisal.SetAttitude(Director, 0.9f);
        pc.Appraisal.SetAttitude(PC, 0.9f);
        engine.Perceive(Director, new GameEvent(GameEvent.NoAgent, expressHardship, Director, dc: 1f), time: 1f);
        engine.Perceive(PC, new GameEvent(GameEvent.NoAgent, expressHardship, PC, dc: 1f), time: 1f);
        DumpStep(sb, "hardship t=1", engine, Director, Rel());
        engine.ObserveExpression(Director, PC, time: 1f);
        DumpStep(sb, "observe-hardship t=1", engine, Director, Rel());

        engine.Perceive(PC, new GameEvent(GameEvent.NoAgent, expressFear, PC, dc: 0.6f), time: 2f);
        engine.ObserveExpression(Director, PC, time: 2f);
        DumpStep(sb, "observe-fear t=2", engine, Director, Rel());

        engine.Perceive(Director, new GameEvent(PC, offerUnpaidMonth, MoneyConcept, dc: 1f), time: 3f);
        DumpStep(sb, "offer t=3", engine, Director, Rel());
        return sb;
    }

    /// <summary>
    /// Сценарий 3 (CompoundEmotionScenarioTests): составная эмоция в дельте отношения,
    /// оба знака — blameworthy и praiseworthy.
    /// </summary>
    private static StringBuilder BuildCompoundTrace()
    {
        var sb = new StringBuilder();
        foreach (var (effect, praise, label) in new[] { (-0.8f, -0.7f, "blameworthy"), (0.8f, 0.7f, "praiseworthy") })
        {
            var action = new ActionId(11);
            var graph = new DeepGraph();
            var actions = new ActionDictionary();
            actions.SetEffect(action, effect);
            var engine = new SocialDynamicsEngine(graph, actions);
            var perceiver = engine.RegisterNpc(1);
            engine.RegisterNpc(2);
            graph.AddNode(new Node(1));
            graph.AddNode(new Node(2));
            graph.AddCommonEdge(graph.GetNode(1)!, graph.GetNode(2)!, SocialRelation.Neutral, SocialRelation.Neutral);
            perceiver.Appraisal.SetAttitude(1, 0.9f);
            perceiver.Appraisal.SetPraise(action, praise);

            SocialRelation Rel() => (SocialRelation)graph.GetEdge(graph.GetNode(1)!, graph.GetNode(2)!)!.Relationship;

            sb.AppendLine($"-- {label} --");
            DumpStep(sb, "init", engine, 1, Rel());
            engine.Perceive(1, GameEvent.Occurred(agentId: 2, action, patientId: 1), time: 0f);
            DumpStep(sb, "perceive t=0", engine, 1, Rel());
        }

        return sb;
    }

    /// <summary>
    /// Сценарий B-1 этапа Attraction (AttractionScenarioTests, TASK_stageB_core_attraction_rev1.md):
    /// встречи с симпатичным/несимпатичным, отсутствие ребра, подпороговый потенциал,
    /// предательства с последующей встречей, двухфазный момент «событие + встреча» и
    /// самовосприятие. Страж этапа B на будущее: замороженный трейс побитово воспроизводим.
    /// </summary>
    private static StringBuilder BuildAttractionTrace()
    {
        var betray = new ActionId(1);
        var help = new ActionId(2);
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(betray, -1f);
        actions.SetEffect(help, 0.6f);
        var engine = new SocialDynamicsEngine(graph, actions);
        engine.RegisterNpc(1);
        foreach (var id in new[] { 2, 3, 4, 5 })
        {
            graph.AddNode(new Node(id));
            engine.RegisterNpc(id);
        }

        graph.AddNode(new Node(1));
        engine.SetInitialRelation(1, 2, new SocialRelation(liking: 0.50f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        engine.SetInitialRelation(1, 3, new SocialRelation(liking: -0.60f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        engine.SetInitialRelation(1, 5, new SocialRelation(liking: 0.15f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        // NPC 4 — узел без ребра (ADR-011).
        engine.GetState(1).Appraisal.SetAttitude(1, 0.90f);
        engine.GetState(1).Appraisal.SetPraise(betray, -1f);

        SocialRelation Rel() => (SocialRelation)graph.GetEdge(graph.GetNode(1)!, graph.GetNode(2)!)!.Relationship;

        var sb = new StringBuilder();
        DumpStep(sb, "init", engine, 1, Rel());
        engine.PerceiveObject(1, 2, 0f);
        DumpStep(sb, "object-2 t=0", engine, 1, Rel());
        engine.PerceiveObject(1, 2, 1f);
        DumpStep(sb, "object-2-again t=1", engine, 1, Rel());
        engine.PerceiveObject(1, 3, 1f);
        DumpStep(sb, "object-3 t=1", engine, 1, Rel());
        engine.PerceiveObject(1, 4, 2f);
        DumpStep(sb, "object-4-noedge t=2", engine, 1, Rel());
        engine.PerceiveObject(1, 5, 2f);
        DumpStep(sb, "object-5-subthreshold t=2", engine, 1, Rel());
        engine.Perceive(1, GameEvent.Occurred(2, betray, 1), 3f);
        DumpStep(sb, "betray-1 t=3", engine, 1, Rel());
        engine.Perceive(1, GameEvent.Occurred(2, betray, 1), 4f);
        DumpStep(sb, "betray-2 t=4", engine, 1, Rel());
        engine.AdvanceTo(25f);
        DumpStep(sb, "advance t=25", engine, 1, Rel());
        engine.PerceiveObject(1, 2, 25f);
        DumpStep(sb, "object-2-after-betrayals t=25", engine, 1, Rel());
        engine.BeginInteractionStep();
        engine.Perceive(1, GameEvent.Occurred(3, help, 1), 30f);
        engine.PerceiveObject(1, 3, 30f);
        engine.EndInteractionStep();
        DumpStep(sb, "step-help-and-object-3 t=30", engine, 1, Rel());
        engine.GetState(1).Appraisal.SetAttitude(1, 0.50f);
        engine.PerceiveObject(1, 1, 31f);
        DumpStep(sb, "object-self-positive t=31", engine, 1, Rel());
        engine.GetState(1).Appraisal.SetAttitude(1, -0.50f);
        engine.PerceiveObject(1, 1, 32f);
        DumpStep(sb, "object-self-negative t=32", engine, 1, Rel());
        return sb;
    }

    private static void DumpStep(StringBuilder sb, string label, SocialDynamicsEngine engine, int npcId, SocialRelation rel)
    {
        var emotions = engine.GetState(npcId).Emotions;
        var parts = new StringBuilder();
        for (int i = 0; i < EmotionVector.Count; i++)
        {
            parts.Append(CultureInfo.InvariantCulture, $" e{i}={R(emotions[(EmotionKind)i])}");
        }

        sb.AppendLine(CultureInfo.InvariantCulture,
            $"{label} | rel L={R(rel.Liking)} D={R(rel.Dominance)} F={R(rel.Familiarity)} S={R(rel.Solidarity)} |{parts}");
    }

    private static string R(float v) => v.ToString("R", CultureInfo.InvariantCulture);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "RelationshipCore.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Корень репозитория не найден.");
    }
}
