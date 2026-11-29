using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;
using RelationshipCore.Tests.Dynamics;
using Xunit.Abstractions;

namespace RelationshipCore.Tests.Simulation;

/// <summary>
/// Сценарий 3 (§6.2 задания этапа A): вклад составной эмоции в дельту отношения.
/// Эталонные сценарии Ochs не задают praise, поэтому составная в них не рождается и
/// правило §4.6 ими не проверяется — этот сценарий фиксирует его напрямую.
/// </summary>
public class CompoundEmotionScenarioTests(ITestOutputHelper output)
{
    private static (SocialDynamicsEngine Engine, DeepGraph Graph, NpcState Perceiver) CreateScenario(float effect, float praise)
    {
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);

        var action = new ActionId(11);
        actions.SetEffect(action, effect);

        var perceiver = engine.RegisterNpc(1);
        engine.RegisterNpc(2);

        // RegisterNpc не создаёт узел графа — узлы заводятся явно.
        // AddNodeOrThrow вместо AddNode: AddNode молча игнорирует дубликат по EntityId,
        // и при будущей правке CreateScenario локальный экземпляр тихо отбросился бы.
        graph.AddNodeOrThrow(new Node(1));
        graph.AddNodeOrThrow(new Node(2));
        graph.AddCommonEdge(graph.GetNode(1)!, graph.GetNode(2)!, SocialRelation.Neutral, SocialRelation.Neutral);

        perceiver.Appraisal.SetAttitude(1, 0.9f);   // самоуважение: событие задевает самого перцевера
        perceiver.Appraisal.SetPraise(action, praise);

        return (engine, graph, perceiver);
    }

    private static SocialRelation RelationOf(DeepGraph graph) =>
        (SocialRelation)graph.GetEdge(graph.GetNode(1)!, graph.GetNode(2)!)!.Relationship;

    [Fact]
    public void BlameworthyActionAgainstPerceiver_AngerFlipsDominanceDeltaSign()
    {
        // Агент 2 совершает предосудительное действие ПРОТИВ перцевера 1:
        // distress (effect<0, attitude к себе>0) + reproach (praise<0) → anger = noisy-OR.
        var (engine, graph, perceiver) = CreateScenario(effect: -0.8f, praise: -0.7f);
        var action = new ActionId(11);

        engine.Perceive(1, GameEvent.Occurred(agentId: 2, action, patientId: 1), time: 0f);

        var emotions = perceiver.Emotions;
        var relation = RelationOf(graph);
        output.WriteLine(
            $"Distress={emotions[EmotionKind.Distress]:F4} Reproach={emotions[EmotionKind.Reproach]:F4} " +
            $"Anger={emotions[EmotionKind.Anger]:F4} | Liking={relation.Liking:F4} " +
            $"Dominance={relation.Dominance:F4} Solidarity={relation.Solidarity:F4}");

        // Утверждение 1: составная возникла, оба родителя ненулевые и сохранились.
        FloatAssert.Approximately(0.85f, emotions[EmotionKind.Distress]);
        FloatAssert.Approximately(0.7f, emotions[EmotionKind.Reproach]);
        FloatAssert.Approximately(0.955f, emotions[EmotionKind.Anger]);

        // Утверждение 2 (обновлено по аудиту П1, TASK_audit_fixes_pre_stageC_rev1.md):
        // вклад anger в DominancePositive ЗАМЕЩАЕТ конфликтную пару reproach − distress,
        // поэтому дельта dominance = +Anger = +0.955 (а не reproach − distress + anger = +0.805,
        // где reproach засчитывался дважды). Знак дельты остаётся положительным.
        Assert.True(relation.Dominance > 0f);
        FloatAssert.Approximately(0.2865f, relation.Dominance);

        // Утверждение 3: liking НЕ изменился вкладом составной (конфликт родителей только
        // по dominance, §4.6): значение равно этому же сценарию без шага 4 (−1.55 × 0.3).
        FloatAssert.Approximately(-0.465f, relation.Liking);

        // Solidarity остаётся нулём из-за клампа [0,1] на нижней границе (дельта −0.465 есть,
        // но отношение стартует с 0), а не из-за отсутствия дельты.
        Assert.Equal(0f, relation.Solidarity);
    }

    [Fact]
    public void PraiseworthyActionForPerceiver_GratitudeAddsNothingToDominance()
    {
        // Зеркальная часть (§6.2): те же величины с обратными знаками →
        // admiration = 0.7, joy = 0.85, gratitude = noisy-OR(0.7, 0.85) = 0.955. Родители
        // gratitude по dominance не конфликтуют (admiration «−», joy отсутствует), поэтому
        // gratitude ничего не добавляет: дельта dominance равна вкладу одного admiration (−0.7 × gain 0.3).
        var (engine, graph, perceiver) = CreateScenario(effect: 0.8f, praise: 0.7f);
        var action = new ActionId(11);

        engine.Perceive(1, GameEvent.Occurred(agentId: 2, action, patientId: 1), time: 0f);

        var emotions = perceiver.Emotions;
        var relation = RelationOf(graph);
        output.WriteLine(
            $"Admiration={emotions[EmotionKind.Admiration]:F4} Joy={emotions[EmotionKind.Joy]:F4} " +
            $"Gratitude={emotions[EmotionKind.Gratitude]:F4} | Liking={relation.Liking:F4} " +
            $"Dominance={relation.Dominance:F4} Solidarity={relation.Solidarity:F4}");

        FloatAssert.Approximately(0.7f, emotions[EmotionKind.Admiration]);
        FloatAssert.Approximately(0.85f, emotions[EmotionKind.Joy]);
        FloatAssert.Approximately(0.955f, emotions[EmotionKind.Gratitude]);

        // Дельта dominance = −admiration = −0.7; gain 0.3 → −0.21; gratitude не добавила ничего.
        FloatAssert.Approximately(-0.21f, relation.Dominance);
    }
}
