using System.Globalization;
using System.Text;
using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Simulation;

/// <summary>
/// ВРЕМЕННЫЙ харнесс численной проверки §6 задания TASK_occ24_stageA_rev5.md.
/// Прогоняет эталонные сценарии Ochs и дампит после каждого шага отношения и вектор
/// эмоций в текстовый файл для побитового сравнения между редакциями кода.
/// Не является ассерт-тестом; удаляется после завершения этапа A.
/// </summary>
public class ScenarioTraceDump
{
    [Fact]
    public void DumpTraces()
    {
        var sb = new StringBuilder();
        DumpBurglarScenario(sb);
        DumpJobInterviewScenario(sb);
        DumpCompoundScenario(sb);

        string dir = Path.Combine(FindRepoRoot(), "tasks", "occ24_traces");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "trace.txt"), sb.ToString());
    }

    private static void DumpBurglarScenario(StringBuilder sb)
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

        sb.AppendLine("== burglar ==");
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
    }

    private static void DumpJobInterviewScenario(StringBuilder sb)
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

        sb.AppendLine("== job-interview ==");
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
    }

    /// <summary>
    /// Сценарий 3 (CompoundEmotionScenarioTests): составная эмоция в дельте отношения.
    /// Добавлен в раунде 6 для проверки численной нейтральности R6-A1.
    /// </summary>
    private static void DumpCompoundScenario(StringBuilder sb)
    {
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

            sb.AppendLine($"== compound-{label} ==");
            DumpStep(sb, "init", engine, 1, Rel());
            engine.Perceive(1, GameEvent.Occurred(agentId: 2, action, patientId: 1), time: 0f);
            DumpStep(sb, "perceive t=0", engine, 1, Rel());
        }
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
