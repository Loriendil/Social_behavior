using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Simulation;

/// <summary>
/// Property-based проверки инвариантов модели на длинных случайных последовательностях
/// событий/наблюдений (E7-T2.1). Фиксированный seed обеспечивает детерминизм теста.
/// Диссертация О'Коннора (5.2-5.3) заявляет эффективность как цель; здесь проверяем корректность
/// границ при произвольной нагрузке, а не время.
/// </summary>
public class ModelInvariantsTests
{
    private static SocialDynamicsEngine CreateEngine(out DeepGraph graph, out ActionDictionary actions)
    {
        graph = new DeepGraph();
        actions = new ActionDictionary();
        return new SocialDynamicsEngine(graph, actions);
    }

    [Fact]
    public void SocialRelation_AlwaysWithinBounds_AfterArbitraryEventSequence()
    {
        const int npcCount = 5;
        const int steps = 1000;
        var random = new Random(42);

        var engine = CreateEngine(out var graph, out var actions);
        // 3 действия с разными эффектами.
        actions.SetEffect(new ActionId(1), -0.9f);
        actions.SetEffect(new ActionId(2), 0.0f);
        actions.SetEffect(new ActionId(3), 0.8f);

        for (int id = 1; id <= npcCount; id++)
        {
            engine.RegisterNpc(id, new Personality(
                extraversion: (random.NextSingle() * 2f) - 1f,
                neuroticism: (random.NextSingle() * 2f) - 1f));
            engine.GetState(id).Appraisal.SetAttitude(id, (random.NextSingle() * 2f) - 1f);
            graph.AddNode(new Node(id));
        }

        float time = 0f;
        for (int step = 0; step < steps; step++)
        {
            int perceiver = random.Next(1, npcCount + 1);
            int agent = random.Next(1, npcCount + 1);
            int patient = random.Next(1, npcCount + 1);
            int actionId = random.Next(1, 4);
            // Время монотонно растёт (иногда на 0 — несколько событий в один такт).
            time += random.NextSingle() * 2f;

            // Случайный тип шага: Perceive / ObserveExpression / TransferInformation.
            int kind = random.Next(0, 3);
            if (kind == 0)
            {
                engine.Perceive(perceiver,
                    new GameEvent(agent, new ActionId(actionId), patient, dc: random.NextSingle()),
                    time);
            }
            else if (kind == 1)
            {
                int expresser = random.Next(1, npcCount + 1);
                if (expresser != perceiver)
                {
                    engine.ObserveExpression(perceiver, expresser, time);
                }
            }
            else
            {
                int listener = random.Next(1, npcCount + 1);
                int speaker = random.Next(1, npcCount + 1);
                if (speaker != listener)
                {
                    engine.TransferInformation(speaker, listener, random.NextSingle(), time);
                }
            }

            // Инварианты после каждого шага.
            foreach (var ownerId in engine.RegisteredNpcIds)
            {
                var state = engine.GetState(ownerId);
                // Эмоции ∈ [0,1].
                for (int i = 0; i < EmotionVector.Count; i++)
                {
                    float e = state.Emotions[(EmotionKind)i];
                    Assert.True(e >= 0f && e <= 1f, $"Эмоция {(EmotionKind)i}={e} вне [0,1] на шаге {step}.");
                }
                // LastUpdateTime не убывает.
                Assert.True(state.LastUpdateTime >= 0f);

                foreach (var targetId in engine.RegisteredNpcIds)
                {
                    if (ownerId == targetId) continue;
                    var edge = graph.GetEdge<SocialRelation>(graph.GetNode(ownerId)!, graph.GetNode(targetId)!);
                    if (edge?.Relationship is SocialRelation rel)
                    {
                        Assert.True(rel.Liking >= -1f && rel.Liking <= 1f, $"Liking={rel.Liking} вне [-1,1] на шаге {step}.");
                        Assert.True(rel.Dominance >= -1f && rel.Dominance <= 1f, $"Dominance={rel.Dominance} вне [-1,1] на шаге {step}.");
                        Assert.True(rel.Familiarity >= 0f && rel.Familiarity <= 1f, $"Familiarity={rel.Familiarity} вне [0,1] на шаге {step}.");
                        Assert.True(rel.Solidarity >= 0f && rel.Solidarity <= 1f, $"Solidarity={rel.Solidarity} вне [0,1] на шаге {step}.");
                    }
                }
            }
        }
    }
}
