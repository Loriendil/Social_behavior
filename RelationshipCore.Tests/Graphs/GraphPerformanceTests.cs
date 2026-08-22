using System.Diagnostics;
using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Graphs;

/// <summary>
/// Перф-тесты графа (E7-T2.3). Замеры времени шумные, поэтому весь класс помечен
/// категорией Performance — при нестабильности в CI его можно исключить фильтром,
/// не удаляя тесты.
/// </summary>
[Trait("Category", "Performance")]
public class GraphPerformanceTests
{
    private const int NodeCount = 1000;

    // Два замера вставки (N и 2N рёбер); отношение времён должно быть меньше 3 —
    // запас на шум JIT/GC. Прогрев перед замерами обязателен.
    [Fact]
    public void Graph_EdgeInsertion_ScalesLinearly()
    {
        const int smallEdgeCount = 5000;
        const int largeEdgeCount = 2 * smallEdgeCount;

        // Прогрев JIT и первичных структур графа.
        BuildGraph(smallEdgeCount);

        long smallTicks = MeasureInsertionTicks(smallEdgeCount);
        long largeTicks = MeasureInsertionTicks(largeEdgeCount);

        double ratio = (double)largeTicks / smallTicks;
        Assert.True(
            ratio < 3.0,
            $"Вставка {largeEdgeCount} рёбер заняла {largeTicks} тиков против {smallTicks} для {smallEdgeCount} (×{ratio:F2} >= 3).");
    }

    // Поиск по обратному индексу не должен зависеть от размера графа: время WithRelationshipTo
    // на графах 1000 и 10 000 рёбер отличается не более чем в 3 раза. Число узлов масштабируем
    // вместе с рёбрами (средняя степень цели ~1 в обоих замерах), иначе на графе 1000 узлов /
    // 10 000 рёбер рос бы не поиск, а материализация списка результата (по ~10 рёбер на цель).
    [Fact]
    public void WithRelationshipTo_DoesNotDegradeWithGraphSize()
    {
        var small = BuildGraph(nodeCount: 1000, edgeCount: 1000);
        var large = BuildGraph(nodeCount: 10000, edgeCount: 10000);

        // Прогрев.
        MeasureLookupsTicks(small, nodeCount: 1000, iterations: 2000);

        const int iterations = 20000;
        long smallTicks = MeasureLookupsTicks(small, nodeCount: 1000, iterations);
        long largeTicks = MeasureLookupsTicks(large, nodeCount: 10000, iterations);

        double ratio = (double)largeTicks / smallTicks;
        Assert.True(
            ratio < 3.0,
            $"Поиск на графе с 10000 рёбер занял {largeTicks} тиков против {smallTicks} на графе с 1000 (×{ratio:F2} >= 3).");
    }

    // RemoveNpc есть только у SocialDynamicsEngine (у DeepGraph — лишь RemoveNode без каскада
    // входящих рёбер), поэтому замеряем движок. Реализация заведомо O(E): обходит все узлы
    // графа и фильтрует их рёбра. Это сознательный компромисс — удаление NPC операция редкая,
    // а полный обратный индекс по всем (включая косвенные) рёбрам усложнил бы горячие пути
    // вставки. Порог зафиксирован по факту замера (локально < 1 мс) с большим запасом под CI —
    // тест ловит грубую регрессию (например, O(E²)), а не мелкий шум.
    [Fact]
    public void RemoveNpc_OnLargeGraph_CompletesWithinBudget()
    {
        const int edgeCount = 10000;
        const int maxMilliseconds = 500;

        var graph = BuildGraph(edgeCount, out var nodes);
        var engine = new SocialDynamicsEngine(graph, new ActionDictionary());
        engine.RegisterNpc(nodes[0].EntityId);

        // Прогрев на отдельном движке, чтобы замер не платил за JIT.
        var warmupGraph = BuildGraph(edgeCount, out var warmupNodes);
        var warmupEngine = new SocialDynamicsEngine(warmupGraph, new ActionDictionary());
        warmupEngine.RegisterNpc(warmupNodes[0].EntityId);
        warmupEngine.RemoveNpc(warmupNodes[0].EntityId);

        var stopwatch = Stopwatch.StartNew();
        Assert.True(engine.RemoveNpc(nodes[0].EntityId));
        stopwatch.Stop();

        Assert.True(
            stopwatch.ElapsedMilliseconds < maxMilliseconds,
            $"RemoveNpc на графе из {NodeCount} узлов и {edgeCount} рёбер занял {stopwatch.ElapsedMilliseconds} мс, что больше порога {maxMilliseconds} мс.");
    }

    private static long MeasureInsertionTicks(int edgeCount)
    {
        // Минимум из трёх прогонов — гасим случайные выбросы GC и планировщика.
        long best = long.MaxValue;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var graph = CreateEmptyGraph(NodeCount, out var nodes);
            var rng = new Random(42); // фиксированное зерно: обе точки замера идут по одной последовательности

            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < edgeCount; i++)
            {
                graph.AddDirectEdge(new Edge(
                    nodes[rng.Next(NodeCount)],
                    nodes[rng.Next(NodeCount)],
                    SocialRelation.Neutral));
            }

            best = Math.Min(best, Stopwatch.GetTimestamp() - start);
        }

        return best;
    }

    private static long MeasureLookupsTicks(DeepGraph graph, int nodeCount, int iterations)
    {
        long best = long.MaxValue;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < iterations; i++)
            {
                var target = graph.GetNode(i % nodeCount + 1)!;
                _ = graph.WithRelationshipTo(target, SocialRelation.Neutral);
            }

            best = Math.Min(best, Stopwatch.GetTimestamp() - start);
        }

        return best;
    }

    private static DeepGraph BuildGraph(int edgeCount) => BuildGraph(NodeCount, edgeCount, out _);

    private static DeepGraph BuildGraph(int nodeCount, int edgeCount) => BuildGraph(nodeCount, edgeCount, out _);

    private static DeepGraph BuildGraph(int edgeCount, out Node[] nodes) => BuildGraph(NodeCount, edgeCount, out nodes);

    private static DeepGraph BuildGraph(int nodeCount, int edgeCount, out Node[] nodes)
    {
        var graph = CreateEmptyGraph(nodeCount, out nodes);
        var rng = new Random(42);
        for (int i = 0; i < edgeCount; i++)
        {
            graph.AddDirectEdge(new Edge(
                nodes[rng.Next(nodeCount)],
                nodes[rng.Next(nodeCount)],
                SocialRelation.Neutral));
        }

        return graph;
    }

    private static DeepGraph CreateEmptyGraph(int nodeCount, out Node[] nodes)
    {
        var graph = new DeepGraph();
        nodes = new Node[nodeCount];
        for (int i = 0; i < nodeCount; i++)
        {
            nodes[i] = new Node(i + 1);
            graph.AddNode(nodes[i]);
        }

        return graph;
    }
}
