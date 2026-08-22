using System.Diagnostics;
using RelationshipCore.Dynamics;
using RelationshipCore.Edges;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;

namespace RelationshipCore.Tests.Graphs;

public class GraphPerformanceTests
{
    [Fact]
    public void Graph_ScalesLinearlyWithEdges()
    {
        // E7-T2.3: граф с 1000 узлами и 10 000 рёбрами должен строиться за разумное время.
        const int nodeCount = 1000;
        const int edgeCount = 10000;
        const int maxMilliseconds = 5000;

        var graph = new DeepGraph();
        var nodes = new Node[nodeCount];
        for (int i = 0; i < nodeCount; i++)
        {
            nodes[i] = new Node(i + 1);
            graph.AddNode(nodes[i]);
        }

        var stopwatch = Stopwatch.StartNew();

        for (int i = 0; i < edgeCount; i++)
        {
            int fromIndex = i % nodeCount;
            int toIndex = (i * 7 + 13) % nodeCount;
            graph.AddDirectEdge(new Edge(nodes[fromIndex], nodes[toIndex], SocialRelation.Neutral));
        }

        stopwatch.Stop();

        Assert.Equal(nodeCount, graph.Count);
        Assert.True(
            stopwatch.ElapsedMilliseconds < maxMilliseconds,
            $"Создание графа заняло {stopwatch.ElapsedMilliseconds} мс, что больше порога {maxMilliseconds} мс.");
    }
}
