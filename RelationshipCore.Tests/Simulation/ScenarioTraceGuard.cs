using System.Globalization;
using System.Text;
using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Groups;
using RelationshipCore.Learning;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Simulation;

/// <summary>
/// Страж трейсов эталонных сценариев (восстановлен по заданию TASK_restore_trace_guard_rev1.md
/// из временного дампера этапа A, удалённого коммитом c23197f). Прогоняет пять эталонных
/// сценариев (допрос грабителя, собеседование, составные эмоции, ветвь Attraction этапа B,
/// Fortunes-of-others этапа C) и построчно сравнивает фактический трейс с эталоном из
/// <c>Simulation/Traces/*.txt</c>; при первом расхождении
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

    [Fact]
    public void FortunesScenario_MatchesBaseline() => Check("fortunes", BuildFortunesTrace);

    [Fact]
    public void OConnorSynergyScenario_MatchesBaseline() => Check("oconnor-synergy", BuildOConnorSynergyTrace);

    [Fact]
    public void RoleIncongruityScenario_MatchesBaseline() => Check("role-incongruity", BuildRoleIncongruityTrace);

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

    /// <summary>
    /// Сценарий C-1 этапа Fortunes-of-others (FortunesEngineTests/FortunesOfOthersTests,
    /// TASK_GLM_stageC_fortunes_rev1.md §8.3): четыре квадранта (заслуженная победа друга,
    /// нечестная беда друга, незаслуженный успех врага, заслуженное поражение врага),
    /// эталон полицейского, незнакомец, смешанные чувства с Anger на агента, чрезмерная кара,
    /// шахматы, ошибочная d_other (Саул, override), NoAgent, UnknownAgent и слух с фоновым
    /// Merit слушателя. Смотрит эмоции читателя (NPC 1) и его отношение к актёру (NPC 3).
    /// </summary>
    private static StringBuilder BuildFortunesTrace()
    {
        const int Reader = 1, Friend = 2, Actor = 3, Enemy = 4, Stranger = 5;
        var win = new ActionId(1);          // +0.8: победа друга
        var suffer = new ActionId(2);       // −0.8: беда
        var arrest = new ActionId(3);       // −0.9: арест (эталон полицейского)
        var overPunish = new ActionId(4);    // −0.95: чрезмерная кара
        var loseChess = new ActionId(5);     // −0.4: проигрыш в шахматы
        var promote = new ActionId(6);      // +0.8: премия коллеги

        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        actions.SetEffect(win, 0.8f);
        actions.SetEffect(suffer, -0.8f);
        actions.SetEffect(arrest, -0.9f);
        actions.SetEffect(overPunish, -0.95f);
        actions.SetEffect(loseChess, -0.4f);
        actions.SetEffect(promote, 0.8f);

        var engine = new SocialDynamicsEngine(graph, actions);
        foreach (var id in new[] { Reader, Friend, Actor, Enemy, Stranger })
        {
            graph.AddNode(new Node(id));
            engine.RegisterNpc(id);
        }

        // Отношение читателя к актёру (начальнику/исполнителю) — то, что двигают дельты
        // Well-being/Attribution/Compounds (Fortunes в дельты не входят — 7A).
        graph.AddCommonEdge(
            graph.GetNode(Reader)!, graph.GetNode(Actor)!, SocialRelation.Neutral, SocialRelation.Neutral);

        var reader = engine.GetState(Reader);
        SocialRelation Rel() => (SocialRelation)graph.GetEdge(graph.GetNode(Reader)!, graph.GetNode(Actor)!)!.Relationship;

        var sb = new StringBuilder();
        DumpStep(sb, "init", engine, Reader, Rel());

        // Квадрант 1: заслуженная победа друга (L=+0.6, d=+0.8, D=+0.6).
        engine.SetInitialRelation(Reader, Friend, new SocialRelation(liking: 0.6f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        reader.Appraisal.SetMerit(Friend, 0.6f);
        engine.Perceive(Reader, GameEvent.Occurred(Actor, win, Friend), 0f);
        DumpStep(sb, "quadrant1-friend-deserved-win t=0", engine, Reader, Rel());

        // Квадрант 2: нечестная беда друга (L=+0.6, d=−0.8, D=−0.6).
        engine.Perceive(Reader, GameEvent.Occurred(Actor, suffer, Friend), 1f);
        DumpStep(sb, "quadrant2-friend-undeserved-loss t=1", engine, Reader, Rel());

        // Квадрант 3: незаслуженный успех врага (L=−0.6, d=+0.8, D=−0.6).
        engine.SetInitialRelation(Reader, Enemy, new SocialRelation(liking: -0.6f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        reader.Appraisal.SetMerit(Enemy, -0.6f);
        engine.Perceive(Reader, GameEvent.Occurred(Actor, win, Enemy), 2f);
        DumpStep(sb, "quadrant3-enemy-undeserved-win t=2", engine, Reader, Rel());

        // Квадрант 4: заслуженное поражение врага (L=−0.6, d=−0.8, D=+0.6).
        engine.Perceive(Reader, GameEvent.Occurred(Actor, suffer, Enemy), 3f);
        DumpStep(sb, "quadrant4-enemy-deserved-loss t=3", engine, Reader, Rel());

        // Эталон полицейского (L=+0.3, d=−0.9, D=0).
        engine.SetInitialRelation(Reader, Friend, new SocialRelation(liking: 0.3f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        reader.Appraisal.SetMerit(Friend, 0f);
        engine.Perceive(Reader, GameEvent.Occurred(Actor, arrest, Friend), 4f);
        DumpStep(sb, "police-like-arrest t=4", engine, Reader, Rel());

        // Незнакомец в несправедливой беде (L=0, d=−0.8, D=−0.7): Merit=+0.7 —
        // добропорядочный незнакомец не заслужил беды.
        reader.Appraisal.SetMerit(Stranger, 0.7f);
        engine.Perceive(Reader, GameEvent.Occurred(Actor, suffer, Stranger), 5f);
        DumpStep(sb, "stranger-undeserved-suffering t=5", engine, Reader, Rel());

        // Смешанные чувства (OCC-2e с. 118, 120): друг (L=+0.6) получает незаслуженную
        // премию (D=−0.6 из Merit=−0.6); praise=−0.6 на действие даёт Reproach и Anger
        // на агента-начальника. HappyFor ослаблен конфликтом, но не схлопнут.
        engine.SetInitialRelation(Reader, Friend, new SocialRelation(liking: 0.6f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        reader.Appraisal.SetMerit(Friend, -0.6f);
        reader.Appraisal.SetPraise(promote, -0.6f);
        engine.Perceive(Reader, GameEvent.Occurred(Actor, promote, Friend), 6f);
        DumpStep(sb, "mixed-feelings-unearned-raise t=6", engine, Reader, Rel());

        // Чрезмерная кара (OCC-2e с. 121): даже враг (L=−0.6) не заслужил ТАКОГО
        // (D=−1 из Merit=+1) — Schadenfreude гаснет ниже порога, остаётся SorryFor.
        engine.SetInitialRelation(Reader, Enemy, new SocialRelation(liking: -0.6f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        reader.Appraisal.SetMerit(Enemy, 1f);
        engine.Perceive(Reader, GameEvent.Occurred(Actor, overPunish, Enemy), 7f);
        DumpStep(sb, "excessive-punishment t=7", engine, Reader, Rel());

        // Шахматы (OCC-2e с. 121): друг ошибся в дружеской партии (L=+0.5, d=−0.4,
        // D=+0.8 из Merit=−0.8 — проигрыш «заслужен») — чистая Schadenfreude, жалость
        // ниже порога.
        engine.SetInitialRelation(Reader, Friend, new SocialRelation(liking: 0.5f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        reader.Appraisal.SetMerit(Friend, -0.8f);
        engine.Perceive(Reader, GameEvent.Occurred(Actor, loseChess, Friend), 8f);
        DumpStep(sb, "friendly-chess-blunder t=8", engine, Reader, Rel());

        // Ошибочная d_other (Саул, 1 Цар 18): объективно победа (+0.7), но для ревнивого
        // царя песня — удар (PresumedDesirabilityForOther=−0.8); симпатия читателя к нему
        // ещё есть (L=+0.3), а «переигрывает» — заслуженно (Deservingness=+0.5).
        engine.SetInitialRelation(Reader, Friend, new SocialRelation(liking: 0.3f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        var song = new ActionId(7);
        actions.SetEffect(song, 0.7f);
        engine.Perceive(
            Reader, GameEvent.Occurred(Actor, song, Friend), 9f,
            new EventAppraisalOverride(deservingness: 0.5f, presumedDesirabilityForOther: -0.8f));
        DumpStep(sb, "saul-wrong-d-other t=9", engine, Reader, Rel());

        // NoAgent (∅): «кто-то пострадал» — жалость к пострадавшему, причина = пациент.
        reader.Appraisal.SetMerit(Stranger, 0.7f);
        engine.Perceive(Reader, new GameEvent(GameEvent.NoAgent, suffer, Stranger, dc: 1f), 10f);
        DumpStep(sb, "noagent-suffering t=10", engine, Reader, Rel());

        // UnknownAgent (⊥): виновник есть, но неизвестен — жалость сохраняется.
        engine.Perceive(Reader, new GameEvent(GameEvent.UnknownAgent, suffer, Friend, dc: 1f), 11f);
        DumpStep(sb, "unknownagent-suffering t=11", engine, Reader, Rel());

        // Слух с фоновым Merit слушателя: актёр рассказывает читателю о НОВОЙ беде
        // незнакомца (другое действие — читатель не был очевидцем, правило владения и
        // доверия не отвергают пересказ). Уверенность после хопа 0.75 × 0.8 = 0.6 —
        // ровно однократное масштабирование; Merit слушателя (+0.7) даёт D=−0.7, как в
        // примере 8 итоговой спецификации (0.748331 × 0.6 = 0.448999).
        var rob = new ActionId(8);
        actions.SetEffect(rob, -0.8f);
        var rumor = new KnowledgeItem(
            fromId: Actor, toId: Stranger,
            relationship: new ActionKnowledge(agentId: Actor, actionId: rob.Value, patientId: Stranger),
            certainty: 0.75f, sourceId: Actor, time: 20f);
        Assert.True(engine.ReceiveRumor(Actor, rumor, 20f));
        Assert.True(engine.RelayAndPerceive(Actor, Reader, rumor, 20f, out bool accepted, new RumorParameters()));
        sb.AppendLine(CultureInfo.InvariantCulture, $"rumor-accepted={accepted}");
        DumpStep(sb, "rumor-with-background-merit t=20", engine, Reader, Rel());
        return sb;
    }

    /// <summary>
    /// Сценарий C-S1 подэтапа «O'Connor-синергия» (TASK_GLM_oconnor_synergy_s1.md §6):
    /// муж-тиран до/после опровержения, разбитая ваза с тремя кандидатами и составной
    /// Anger, следователь/умеренный/формальный прокурор (асимметрия Pride/SelfReproach),
    /// КПП с самозванцем (три состояния членства), различающий тест u. Смотрит эмоции
    /// читателя (NPC 1) и его отношение к актуару (агент сцен 1–3 — NPC 10).
    /// </summary>
    private static StringBuilder BuildOConnorSynergyTrace()
    {
        const int Vasya = 1, Alisa = 2, Husband = 3, S1 = 4, S2 = 5, Petya = 6, Igor = 7, Hooligan = 8, Vase = 100;

        var sb = new StringBuilder();
        for (int scene = 1; scene <= 6; scene++)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"-- scene {scene} --");
            switch (scene)
            {
                case 1 or 2:
                {
                    // Муж-тиран (OCC-2e, с. 86): Вася знает косвенное L(Алиса→Муж) из слуха.
                    var actions = new ActionDictionary();
                    var death = new ActionId(1);
                    actions.SetEffect(death, -0.9f);
                    var graph = new DeepGraph();
                    var engine = new SocialDynamicsEngine(graph, actions);
                    foreach (var id in new[] { Vasya, Alisa, Husband, S1, S2 })
                    {
                        graph.AddNode(new Node(id));
                        engine.RegisterNpc(id);
                    }

                    engine.SetInitialRelation(Vasya, Alisa, new SocialRelation(0.7f, 0f, 0f, 0f));
                    engine.GetState(Vasya).Appraisal.SetMerit(Alisa, 0.5f);
                    engine.SetInitialRelation(Vasya, S1, SocialRelation.Neutral);
                    engine.SetInitialRelation(Vasya, S2, new SocialRelation(0.8f, 0f, 0.5f, 0.5f));

                    var weakRumor = new KnowledgeItem(
                        Alisa, Husband, new SocialRelation(0.8f, 0f, 0f, 0f), 0.6f, S1, 0f);
                    Assert.True(engine.ReceiveRumor(Vasya, weakRumor, 0f, new RumorParameters { TrustFloor = 0.05f }));
                    SocialRelation Rel() => (SocialRelation)graph.GetEdge(graph.GetNode(Vasya)!, graph.GetNode(Alisa)!)!.Relationship;
                    DumpStep(sb, "init", engine, Vasya, Rel());
                    engine.Perceive(Vasya, new GameEvent(GameEvent.NoAgent, death, Husband, EventStatus.Occurred, 1f), 1f);
                    DumpStep(sb, scene == 1 ? "tyrant-stranger-rumor t=1" : "pre-disproof t=1", engine, Vasya, Rel());

                    if (scene == 2)
                    {
                        // Друг S2 опровергает: L(Алиса→Муж)=−0.8 сильнее (вес 0.592 > 0.144).
                        var strongRumor = new KnowledgeItem(
                            Alisa, Husband, new SocialRelation(-0.8f, 0f, 0f, 0f), 1.0f, S2, 1f);
                        Assert.True(engine.ReceiveRumor(Vasya, strongRumor, 2f, new RumorParameters { TrustFloor = 0.05f }));
                        engine.Perceive(Vasya, new GameEvent(GameEvent.NoAgent, death, Husband, EventStatus.Occurred, 1f), 3f);
                        DumpStep(sb, "tyrant-friend-disproof t=3", engine, Vasya, Rel());
                    }

                    break;
                }

                case 3:
                {
                    // Разбитая ваза: три косвенных кандидата у Васи + атрибуция к Хулигану.
                    var actions = new ActionDictionary();
                    var smash = new ActionId(2);
                    actions.SetEffect(smash, -0.9f);
                    var graph = new DeepGraph();
                    var engine = new SocialDynamicsEngine(graph, actions);
                    foreach (var id in new[] { Vasya, Alisa, Petya, Igor, Hooligan })
                    {
                        graph.AddNode(new Node(id));
                        engine.RegisterNpc(id);
                    }

                    graph.AddNode(new Node(Vase));
                    engine.SetInitialRelation(Vasya, Alisa, new SocialRelation(0.8f, 0f, 0f, 0f));
                    engine.SetInitialRelation(Vasya, Petya, new SocialRelation(0.3f, 0f, 0f, 0f));
                    engine.SetInitialRelation(Vasya, Igor, new SocialRelation(-0.7f, 0f, 0f, 0f));
                    engine.SetInitialRelation(Vasya, Hooligan, SocialRelation.Neutral);
                    var owner = graph.GetNode(Vasya)!;
                    graph.AddEdge(owner, new Edge(graph.GetNode(Alisa)!, graph.GetNode(Vase)!, new SocialRelation(0.9f, 0f, 0f, 0f)));
                    graph.AddEdge(owner, new Edge(graph.GetNode(Petya)!, graph.GetNode(Vase)!, new SocialRelation(0.6f, 0f, 0f, 0f)));
                    graph.AddEdge(owner, new Edge(graph.GetNode(Igor)!, graph.GetNode(Vase)!, new SocialRelation(0.8f, 0f, 0f, 0f)));
                    engine.GetState(Vasya).Appraisal.SetPraise(smash, -0.7f);

                    SocialRelation Rel() => (SocialRelation)graph.GetEdge(graph.GetNode(Vasya)!, graph.GetNode(Hooligan)!)!.Relationship;
                    DumpStep(sb, "init", engine, Vasya, Rel());
                    engine.Perceive(Vasya, GameEvent.Occurred(Hooligan, smash, Vase), 0f);
                    DumpStep(sb, "broken-vase t=0", engine, Vasya, Rel());
                    break;
                }

                case 4:
                {
                    // Следователь (u=0.85), умеренный (u=0.40), формальный прокурор (u=0):
                    // асимметрия Pride/SelfReproach и строгий порог.
                    var actions = new ActionDictionary();
                    var deed = new ActionId(3);
                    var graph = new DeepGraph();
                    var engine = new SocialDynamicsEngine(graph, actions);
                    foreach (float solidarity in new[] { 0.85f, 0.40f, 0f })
                    {
                        int investigator = solidarity == 0.85f ? 20 : solidarity == 0.40f ? 21 : 22;
                        int prosecutor = investigator + 1;
                        int prosecution = investigator + 2;
                        foreach (var id in new[] { investigator, prosecutor, prosecution })
                        {
                            if (graph.GetNode(id) is null)
                            {
                                graph.AddNode(new Node(id));
                                engine.RegisterNpc(id);
                            }
                        }

                        graph.AddDirectEdge(new Edge(graph.GetNode(investigator)!, graph.GetNode(prosecution)!, MemberRelationship.Instance));
                        engine.SetInitialRelation(investigator, prosecutor, new SocialRelation(0f, 0f, 0f, solidarity));
                        if (solidarity != 0f)
                        {
                            Assert.True(engine.KnowMembership(investigator, prosecutor, prosecution, true, 1f, investigator, 0f));
                        }

                        engine.GetState(investigator).Appraisal.SetPraise(deed, 0.8f);
                        engine.GetState(investigator).Appraisal.SetPraise(deed, -0.8f);
                        // Сбросим praise обратно, чтобы каждый прогон шёл с одним знаком:
                        engine.GetState(investigator).Appraisal.SetPraise(deed, 0.8f);
                        engine.Perceive(investigator, GameEvent.Occurred(prosecutor, deed, investigator), 0f);
                        sb.AppendLine(CultureInfo.InvariantCulture,
                            $"investigator={investigator} solidarity={solidarity.ToString("R", CultureInfo.InvariantCulture)}");
                        DumpStep(sb, "pride-t=0", engine, investigator, SocialRelation.Neutral);
                        engine.GetState(investigator).Appraisal.SetPraise(deed, -0.8f);
                        engine.Perceive(investigator, GameEvent.Occurred(prosecutor, deed, investigator), 1f);
                        DumpStep(sb, "self-reproach-t=1", engine, investigator, SocialRelation.Neutral);
                    }

                    break;
                }

                case 5:
                {
                    // КПП: Рядовой (u-источник — solidarity к группе 0.8), самозванец-агент.
                    var actions = new ActionDictionary();
                    var flash = new ActionId(4);
                    var graph = new DeepGraph();
                    var engine = new SocialDynamicsEngine(graph, actions);
                    const int Soldier = 30, Impostor = 31, Army = 32;
                    foreach (var id in new[] { Soldier, Impostor, Army })
                    {
                        graph.AddNode(new Node(id));
                        engine.RegisterNpc(id);
                    }

                    graph.AddDirectEdge(new Edge(graph.GetNode(Soldier)!, graph.GetNode(Army)!, MemberRelationship.Instance));
                    engine.SetInitialRelation(Soldier, Army, new SocialRelation(0f, 0f, 0f, 0.8f));
                    engine.GetState(Soldier).Appraisal.SetPraise(flash, 0.8f);
                    var evt = GameEvent.Occurred(Impostor, flash, Soldier);

                    engine.Perceive(Soldier, evt, 0f);
                    DumpStep(sb, "unknown t=0", engine, Soldier, SocialRelation.Neutral);

                    Assert.True(engine.KnowMembership(Soldier, Impostor, Army, true, 1f, Soldier, 0f));
                    engine.Perceive(Soldier, evt, 1f);
                    DumpStep(sb, "believed-member t=1", engine, Soldier, SocialRelation.Neutral);

                    Assert.True(engine.KnowMembership(Soldier, Impostor, Army, false, 1f, Soldier, 1f));
                    engine.Perceive(Soldier, evt, 2f);
                    DumpStep(sb, "exposed t=2", engine, Soldier, SocialRelation.Neutral);
                    break;
                }

                case 6:
                {
                    // Различающий тест u: Solidarity(→G)=0, Solidarity(→agent)=0.9.
                    var actions = new ActionDictionary();
                    var deed = new ActionId(5);
                    var graph = new DeepGraph();
                    var engine = new SocialDynamicsEngine(graph, actions);
                    const int Officer = 40, Ace = 41, Squadron = 42;
                    foreach (var id in new[] { Officer, Ace, Squadron })
                    {
                        graph.AddNode(new Node(id));
                        engine.RegisterNpc(id);
                    }

                    graph.AddDirectEdge(new Edge(graph.GetNode(Officer)!, graph.GetNode(Squadron)!, MemberRelationship.Instance));
                    engine.SetInitialRelation(Officer, Ace, new SocialRelation(0f, 0f, 0f, 0.9f));
                    Assert.True(engine.KnowMembership(Officer, Ace, Squadron, true, 1f, Officer, 0f));
                    engine.GetState(Officer).Appraisal.SetPraise(deed, 0.8f);

                    engine.Perceive(Officer, GameEvent.Occurred(Ace, deed, Officer), 0f);
                    DumpStep(sb, "u=max(0,0.9) t=0", engine, Officer, SocialRelation.Neutral);
                    break;
                }
            }
        }

        return sb;
    }

    /// <summary>
    /// Сценарии подэтапа S2 «Роли и Incongruity» (TASK_GLM_role_incongruity_s2.md §6,
    /// ADR-021): десять контрольных случаев OCC-2e — полицейский-вор (Reproach + Anger),
    /// хрупкий старик (Admiration), священник (порог), боксёр на ринге/дома (Explicit),
    /// рутина полицейского (демпфирование), собственный SelfReproach спасателя, стыковка
    /// S1+S2 (когнитивная единица), слух о воре (Certainty один раз), неизвестный в форме
    /// (UnknownAgent + Explicit). Везде нейтральная личность (0,0), Certainty = 1, если
    /// не указано иное. Смотрит эмоции перцепиента (NPC 1) и его отношение к агенту.
    /// </summary>
    private static StringBuilder BuildRoleIncongruityTrace()
    {
        var sb = new StringBuilder();
        for (int scene = 1; scene <= 10; scene++)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"-- scenario {scene} --");
            switch (scene)
            {
                case 1:
                {
                    // Полицейский украл: e = −0.8 → p_mod = NoisyOr(0.6, 0.4) = 0.76;
                    // Distress = avg(0.5, 0.9) = 0.7; Anger = NoisyOr(0.76, 0.7) = 0.928.
                    var actions = new ActionDictionary();
                    var steal = new ActionId(1);
                    actions.SetEffect(steal, -0.9f);
                    var graph = new DeepGraph();
                    var engine = new SocialDynamicsEngine(graph, actions);
                    foreach (var id in new[] { 1, 2 })
                    {
                        graph.AddNode(new Node(id));
                        engine.RegisterNpc(id);
                    }

                    engine.SetInitialRelation(1, 2, new SocialRelation(0f, 0f, 0f, 0f));
                    engine.GetState(1).Appraisal.SetAttitude(1, 0.5f);
                    engine.GetState(1).Appraisal.SetPraise(steal, -0.6f);
                    engine.GetState(2).AddRole("police");
                    engine.RoleExpectations.SetExpectedness("police", steal, -0.8f);

                    SocialRelation Rel() => (SocialRelation)graph.GetEdge(graph.GetNode(1)!, graph.GetNode(2)!)!.Relationship;
                    DumpStep(sb, "init", engine, 1, Rel());
                    engine.Perceive(1, GameEvent.Occurred(2, steal, 1), 0f);
                    DumpStep(sb, "police-stole t=0", engine, 1, Rel());
                    break;
                }

                case 2:
                {
                    // Хрупкий старик спас ребёнка: e = −1 → Admiration = NoisyOr(0.7, 0.5) = 0.85.
                    var actions = new ActionDictionary();
                    var save = new ActionId(1);
                    actions.SetEffect(save, 0.6f);
                    var graph = new DeepGraph();
                    var engine = new SocialDynamicsEngine(graph, actions);
                    foreach (var id in new[] { 1, 2, 3 })
                    {
                        graph.AddNode(new Node(id));
                        engine.RegisterNpc(id);
                    }

                    engine.SetInitialRelation(1, 2, new SocialRelation(0f, 0f, 0f, 0f));
                    engine.GetState(1).Appraisal.SetPraise(save, 0.7f);
                    engine.GetState(2).AddRole("frail_senior");
                    engine.RoleExpectations.SetExpectedness("frail_senior", save, -1f);

                    SocialRelation Rel() => (SocialRelation)graph.GetEdge(graph.GetNode(1)!, graph.GetNode(2)!)!.Relationship;
                    DumpStep(sb, "init", engine, 1, Rel());
                    engine.Perceive(1, GameEvent.Occurred(2, save, 3), 0f);
                    DumpStep(sb, "frail-senior-saves t=0", engine, 1, Rel());
                    break;
                }

                case 3:
                {
                    // Священник, мелкий проступок: praise −0.15 ниже порога, e = −1 →
                    // p_mod = NoisyOr(0.15, 0.5) = 0.575 — Reproach пробивает порог 0.2.
                    var actions = new ActionDictionary();
                    var transgress = new ActionId(1);
                    actions.SetEffect(transgress, 0f);
                    var graph = new DeepGraph();
                    var engine = new SocialDynamicsEngine(graph, actions);
                    foreach (var id in new[] { 1, 2, 3 })
                    {
                        graph.AddNode(new Node(id));
                        engine.RegisterNpc(id);
                    }

                    engine.SetInitialRelation(1, 2, new SocialRelation(0f, 0f, 0f, 0f));
                    engine.GetState(1).Appraisal.SetPraise(transgress, -0.15f);
                    engine.GetState(2).AddRole("priest");
                    engine.RoleExpectations.SetExpectedness("priest", transgress, -1f);

                    SocialRelation Rel() => (SocialRelation)graph.GetEdge(graph.GetNode(1)!, graph.GetNode(2)!)!.Relationship;
                    DumpStep(sb, "init", engine, 1, Rel());
                    engine.Perceive(1, GameEvent.Occurred(2, transgress, 3), 0f);
                    DumpStep(sb, "priest-minor-misdeed t=0", engine, 1, Rel());
                    break;
                }

                case 4 or 5:
                {
                    // Боксёр на ринге (Explicit «boxer», e = +1 → 0.175 ниже порога) и
                    // дома (Explicit «father», e = −0.9 → 0.78).
                    var actions = new ActionDictionary();
                    var punch = new ActionId(1);
                    actions.SetEffect(punch, 0f);
                    var graph = new DeepGraph();
                    var engine = new SocialDynamicsEngine(graph, actions);
                    foreach (var id in new[] { 1, 2, 3 })
                    {
                        graph.AddNode(new Node(id));
                        engine.RegisterNpc(id);
                    }

                    engine.SetInitialRelation(1, 2, new SocialRelation(0f, 0f, 0f, 0f));
                    engine.GetState(1).Appraisal.SetPraise(punch, scene == 4 ? -0.35f : -0.6f);
                    engine.GetState(2).AddRole("boxer");
                    engine.GetState(2).AddRole("father");
                    engine.RoleExpectations.SetExpectedness("boxer", punch, 1f);
                    engine.RoleExpectations.SetExpectedness("father", punch, -0.9f);

                    SocialRelation Rel() => (SocialRelation)graph.GetEdge(graph.GetNode(1)!, graph.GetNode(2)!)!.Relationship;
                    DumpStep(sb, "init", engine, 1, Rel());
                    engine.Perceive(
                        1, GameEvent.Occurred(2, punch, 3), 0f,
                        new EventAppraisalOverride(activeAgentRole: scene == 4 ? "boxer" : "father"));
                    DumpStep(sb, scene == 4 ? "boxer-ring t=0" : "boxer-home t=0", engine, 1, Rel());
                    break;
                }

                case 6:
                {
                    // Полицейский рутинно выполнил долг: e = +0.8 → Admiration = 0.36.
                    var actions = new ActionDictionary();
                    var duty = new ActionId(1);
                    actions.SetEffect(duty, 0.7f);
                    var graph = new DeepGraph();
                    var engine = new SocialDynamicsEngine(graph, actions);
                    foreach (var id in new[] { 1, 2, 3 })
                    {
                        graph.AddNode(new Node(id));
                        engine.RegisterNpc(id);
                    }

                    engine.SetInitialRelation(1, 2, new SocialRelation(0f, 0f, 0f, 0f));
                    engine.GetState(1).Appraisal.SetPraise(duty, 0.6f);
                    engine.GetState(2).AddRole("police");
                    engine.RoleExpectations.SetExpectedness("police", duty, 0.8f);

                    SocialRelation Rel() => (SocialRelation)graph.GetEdge(graph.GetNode(1)!, graph.GetNode(2)!)!.Relationship;
                    DumpStep(sb, "init", engine, 1, Rel());
                    engine.Perceive(1, GameEvent.Occurred(2, duty, 3), 0f);
                    DumpStep(sb, "police-routine t=0", engine, 1, Rel());
                    break;
                }

                case 7:
                {
                    // Спасатель не спас — собственный SelfReproach: agent == perceiver,
                    // A2 по собственным ролям, e = −0.9 → SelfReproach = 0.78.
                    var actions = new ActionDictionary();
                    var fail = new ActionId(1);
                    actions.SetEffect(fail, 0f);
                    var graph = new DeepGraph();
                    var engine = new SocialDynamicsEngine(graph, actions);
                    foreach (var id in new[] { 1, 2, 3 })
                    {
                        graph.AddNode(new Node(id));
                        engine.RegisterNpc(id);
                    }

                    engine.SetInitialRelation(1, 2, new SocialRelation(0f, 0f, 0f, 0f));
                    engine.GetState(1).Appraisal.SetPraise(fail, -0.6f);
                    engine.GetState(1).AddRole("lifeguard");
                    engine.RoleExpectations.SetExpectedness("lifeguard", fail, -0.9f);

                    SocialRelation Rel() => (SocialRelation)graph.GetEdge(graph.GetNode(1)!, graph.GetNode(2)!)!.Relationship;
                    DumpStep(sb, "init", engine, 1, Rel());
                    engine.Perceive(1, GameEvent.Occurred(1, fail, 3), 0f);
                    DumpStep(sb, "lifeguard-own-failure t=0", engine, 1, Rel());
                    break;
                }

                case 8:
                {
                    // Соратник-полицейский украл (S1+S2): общая группа u = 0.8 →
                    // Reproach = 0.76 и SelfReproach = 0.76·0.8·0.6 = 0.3648.
                    var actions = new ActionDictionary();
                    var steal = new ActionId(1);
                    actions.SetEffect(steal, 0f);
                    var graph = new DeepGraph();
                    var engine = new SocialDynamicsEngine(graph, actions);
                    const int Group = 5;
                    foreach (var id in new[] { 1, 2, 3 })
                    {
                        graph.AddNode(new Node(id));
                        engine.RegisterNpc(id);
                    }

                    graph.AddNode(new Node(Group));
                    graph.AddDirectEdge(new Edge(graph.GetNode(1)!, graph.GetNode(Group)!, MemberRelationship.Instance));
                    engine.SetInitialRelation(1, Group, new SocialRelation(0f, 0f, 0f, 0.8f));
                    Assert.True(engine.KnowMembership(1, 2, Group, isMember: true, 1f, 1, 0f));
                    engine.SetInitialRelation(1, 2, new SocialRelation(0f, 0f, 0f, 0f));
                    engine.GetState(1).Appraisal.SetPraise(steal, -0.6f);
                    engine.GetState(2).AddRole("police");
                    engine.RoleExpectations.SetExpectedness("police", steal, -0.8f);

                    SocialRelation Rel() => (SocialRelation)graph.GetEdge(graph.GetNode(1)!, graph.GetNode(2)!)!.Relationship;
                    DumpStep(sb, "init", engine, 1, Rel());
                    engine.Perceive(1, GameEvent.Occurred(2, steal, 3), 0f);
                    DumpStep(sb, "s1-plus-2 t=0", engine, 1, Rel());
                    break;
                }

                case 9:
                {
                    // Слух о полицейском-воре: Certainty = 0.6 применена один раз —
                    // Reproach = 0.76·0.6 = 0.456; A2 работает через слуховой путь.
                    var actions = new ActionDictionary();
                    var steal = new ActionId(1);
                    actions.SetEffect(steal, -0.9f);
                    var graph = new DeepGraph();
                    var engine = new SocialDynamicsEngine(graph, actions);
                    foreach (var id in new[] { 1, 2, 3 })
                    {
                        graph.AddNode(new Node(id));
                        engine.RegisterNpc(id);
                    }

                    engine.SetInitialRelation(1, 2, new SocialRelation(0f, 0f, 0f, 0f));
                    engine.GetState(1).Appraisal.SetPraise(steal, -0.6f);
                    engine.GetState(2).AddRole("police");
                    engine.RoleExpectations.SetExpectedness("police", steal, -0.8f);

                    var rumor = new KnowledgeItem(
                        fromId: 2, toId: 3,
                        relationship: new ActionKnowledge(agentId: 2, actionId: steal.Value, patientId: 3),
                        certainty: 0.6f, sourceId: 2, time: 0f);
                    Assert.True(engine.PerceiveRumor(1, rumor, 1f));

                    SocialRelation Rel() => (SocialRelation)graph.GetEdge(graph.GetNode(1)!, graph.GetNode(2)!)!.Relationship;
                    DumpStep(sb, "rumor-police-thief t=1", engine, 1, Rel());
                    break;
                }

                case 10:
                {
                    // Неизвестный в форме: UnknownAgent + Explicit «police» →
                    // Reproach = 0.76, причина null.
                    var actions = new ActionDictionary();
                    var steal = new ActionId(1);
                    actions.SetEffect(steal, 0f);
                    var graph = new DeepGraph();
                    var engine = new SocialDynamicsEngine(graph, actions);
                    foreach (var id in new[] { 1, 2, 3 })
                    {
                        graph.AddNode(new Node(id));
                        engine.RegisterNpc(id);
                    }

                    engine.SetInitialRelation(1, 2, new SocialRelation(0f, 0f, 0f, 0f));
                    engine.GetState(1).Appraisal.SetPraise(steal, -0.6f);
                    engine.RoleExpectations.SetExpectedness("police", steal, -0.8f);

                    SocialRelation Rel() => (SocialRelation)graph.GetEdge(graph.GetNode(1)!, graph.GetNode(2)!)!.Relationship;
                    DumpStep(sb, "init", engine, 1, Rel());
                    engine.Perceive(
                        1, new GameEvent(GameEvent.UnknownAgent, steal, 3, EventStatus.Occurred, 1f), 0f,
                        new EventAppraisalOverride(activeAgentRole: "police"));
                    DumpStep(sb, "unknown-in-uniform t=0", engine, 1, Rel());
                    break;
                }
            }
        }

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
