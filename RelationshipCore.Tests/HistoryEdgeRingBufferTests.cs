using RelationshipCore.Edges;
using RelationshipCore.Nodes;

namespace RelationshipCore.Tests;

/// <summary>
/// Кольцевой буфер истории HistoryEdge (TASK_history_core.md, шаг 1): вытеснение за O(1),
/// порядок от старого к новому после многократного оборота буфера, нулевые аллокации
/// при обращении к History.
/// </summary>
public class HistoryEdgeRingBufferTests
{
    private static NamedRelationship Rel(int i) => new($"R{i}");

    [Fact]
    public void RingBuffer_WritesBeyondMaxHistory_KeepsNewestMaxHistoryEntries()
    {
        var edge = new HistoryEdge(new Node(1), new Node(2), Rel(1)); // MaxHistory = 1024 по умолчанию

        // Всего записей: MaxHistory + 5 (первая из конструктора плюс 1028 присваиваний).
        for (int i = 2; i <= 1024 + 5; i++)
        {
            edge.Relationship = Rel(i);
        }

        Assert.Equal(1024, edge.Count);
        Assert.True(edge.History[0].Matches(Rel(6)));          // первые пять вытеснены
        Assert.True(edge.History[^1].Matches(Rel(1024 + 5)));  // текущее — последнее записанное
    }

    [Fact]
    public void RingBuffer_AfterMultipleWraps_EnumeratesOldestToNewest_ConsistentWithPreviousRelationship()
    {
        const int maxHistory = 32;
        var edge = new HistoryEdge(new Node(1), new Node(2), Rel(1)) { MaxHistory = maxHistory };

        // Не менее 2 x MaxHistory записей — буфер оборачивается минимум дважды.
        const int total = 2 * maxHistory + 7;
        for (int i = 2; i <= total; i++)
        {
            edge.Relationship = Rel(i);
        }

        Assert.Equal(maxHistory, edge.Count);

        // Порядок: от старого (total - maxHistory + 1) к новому (total).
        int expected = total - maxHistory + 1;
        foreach (var entry in edge.History)
        {
            Assert.True(entry.Matches(Rel(expected)), $"Ожидалось R{expected}, получено {entry}");
            expected++;
        }

        // Согласованность с PreviousRelationship на всю глубину.
        for (int k = 0; k < edge.Count; k++)
        {
            Assert.Same(edge.History[edge.Count - 1 - k], edge.PreviousRelationship(k));
        }
    }

    [Fact]
    public void PreviousRelationship_MirrorsHistory_AndReturnsNullBeyondDepth()
    {
        var edge = new HistoryEdge(new Node(1), new Node(2), Rel(1)) { MaxHistory = 8 };
        for (int i = 2; i <= 20; i++)
        {
            edge.Relationship = Rel(i);
        }

        Assert.Equal(8, edge.Count);
        for (int k = 0; k < edge.Count; k++)
        {
            Assert.True(edge.PreviousRelationship(k)!.Matches(edge.History[edge.Count - 1 - k]));
        }

        Assert.Null(edge.PreviousRelationship(8));
        Assert.Null(edge.PreviousRelationship(100));
    }

    [Fact]
    public void History_PropertyAccess_DoesNotAllocate()
    {
        var edge = new HistoryEdge(new Node(1), new Node(2), Rel(1));
        edge.Relationship = Rel(2);
        edge.Relationship = Rel(3);

        // Прогрев (JIT), затем замер двух обращений — тот же механизм, что в AllocationTests.
        _ = edge.History;
        long before = GC.GetAllocatedBytesForCurrentThread();
        var first = edge.History;
        var second = edge.History;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
        Assert.Same(first, second);
    }

    [Fact]
    public void MaxHistory_One_KeepsOnlyLatestValue()
    {
        var edge = new HistoryEdge(new Node(1), new Node(2), Rel(1)) { MaxHistory = 1 };
        edge.Relationship = Rel(2);
        edge.Relationship = Rel(3);

        Assert.Equal(1, edge.Count);
        Assert.Single(edge.History);
        Assert.True(edge.Relationship.Matches(Rel(3)));
        Assert.True(edge.History[0].Matches(Rel(3)));
        Assert.Null(edge.PreviousRelationship(1));
    }
}
