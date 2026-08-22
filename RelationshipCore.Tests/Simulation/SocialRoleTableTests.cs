using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Simulation;
using RelationshipCore.Tests.Dynamics;

namespace RelationshipCore.Tests.Simulation;

public class SocialRoleTableTests
{
    [Fact]
    public void Resolve_NoMatchingRoles_ReturnsNeutral()
    {
        var table = new SocialRoleTable();

        var relation = table.Resolve(new[] { "cop" }, new[] { "gangster" });

        FloatAssert.Approximately(0f, relation.Liking);
        FloatAssert.Approximately(0f, relation.Dominance);
        FloatAssert.Approximately(0f, relation.Familiarity);
        FloatAssert.Approximately(0f, relation.Solidarity);
    }

    [Fact]
    public void Resolve_SingleMatchingPair_ReturnsExactRelation()
    {
        var table = new SocialRoleTable();
        table.Set("cop", "gangster", new SocialRelation(liking: -0.5f, dominance: 0.3f, familiarity: 0.2f, solidarity: 0f));

        var relation = table.Resolve(new[] { "cop" }, new[] { "gangster" });

        FloatAssert.Approximately(-0.5f, relation.Liking);
        FloatAssert.Approximately(0.3f, relation.Dominance);
    }

    [Fact]
    public void Resolve_MultipleRoles_AveragesApplicablePairs()
    {
        var table = new SocialRoleTable();
        table.Set("cop", "gangster", new SocialRelation(liking: -0.6f, dominance: 0f, familiarity: 0f, solidarity: 0f));
        table.Set("veteran", "gangster", new SocialRelation(liking: -0.2f, dominance: 0f, familiarity: 0f, solidarity: 0f));

        var relation = table.Resolve(new[] { "cop", "veteran" }, new[] { "gangster" });

        FloatAssert.Approximately(-0.4f, relation.Liking);
    }

    [Fact]
    public void Resolve_WithLocalUniverse_NormalisesSolidarity()
    {
        // Тот же француз за границей (в окружении иностранцев) даёт большую нормированную
        // solidarity, чем во Франции, где есть более близкие соотечественники.
        var table = new SocialRoleTable();
        table.Set("french", "french", new SocialRelation(0f, 0f, 0f, 0.5f));
        table.Set("french", "close_friend", new SocialRelation(0f, 0f, 0f, 0.8f));
        table.Set("french", "foreigner", new SocialRelation(0f, 0f, 0f, 0.1f));

        var abroad = new[] { new[] { "foreigner" }, new[] { "foreigner" } };
        var inFrance = new[] { new[] { "french" }, new[] { "close_friend" } };

        var abroadRelation = table.Resolve(new[] { "french" }, new[] { "french" }, abroad);
        var franceRelation = table.Resolve(new[] { "french" }, new[] { "french" }, inFrance);

        Assert.True(abroadRelation.Solidarity > franceRelation.Solidarity);
        Assert.Equal(1f, abroadRelation.Solidarity, precision: 5);
        Assert.Equal(0.625f, franceRelation.Solidarity, precision: 5);
    }

    [Fact]
    public void Resolve_SingleCounterpartUniverse_RaisesSolidarityToTopOfScale()
    {
        // Окружение из одного контрагента с ненулевой solidarity: он и есть максимум
        // окружения, поэтому нормировка поднимает его к верху шкалы (1.0), даже если
        // базовое значение меньше. Нормировка ВСЕГДА меняет масштаб — перегрузка с
        // localUniverse не эквивалентна перегрузке без него.
        var table = new SocialRoleTable();
        table.Set("cop", "gangster", new SocialRelation(0.5f, 0f, 0f, 0.4f));

        var relation = table.Resolve(new[] { "cop" }, new[] { "gangster" }, new[] { new[] { "gangster" } });

        Assert.Equal(1f, relation.Solidarity, precision: 5);
        Assert.Equal(0.5f, relation.Liking, precision: 5);
    }

    [Fact]
    public void Resolve_ClosestCounterpartGetsTopOfScale()
    {
        // Три роли в окружении; самая солидарная пара занимает верх шкалы.
        var table = new SocialRoleTable();
        table.Set("french", "french", new SocialRelation(0f, 0f, 0f, 0.5f));
        table.Set("french", "close_friend", new SocialRelation(0f, 0f, 0f, 0.8f));
        table.Set("french", "foreigner", new SocialRelation(0f, 0f, 0f, 0.1f));

        var universe = new[] { new[] { "french" }, new[] { "close_friend" }, new[] { "foreigner" } };
        var relation = table.Resolve(new[] { "french" }, new[] { "close_friend" }, universe);

        Assert.Equal(1f, relation.Solidarity, precision: 5);
    }

    [Fact]
    public void Resolve_DistantCounterpart_ScaledDownRelativeToClosest()
    {
        // Дальний контрагент того же окружения масштабируется относительно ближайшего:
        // 0.1 / 0.8 = 0.125.
        var table = new SocialRoleTable();
        table.Set("french", "french", new SocialRelation(0f, 0f, 0f, 0.5f));
        table.Set("french", "close_friend", new SocialRelation(0f, 0f, 0f, 0.8f));
        table.Set("french", "foreigner", new SocialRelation(0f, 0f, 0f, 0.1f));

        var universe = new[] { new[] { "french" }, new[] { "close_friend" }, new[] { "foreigner" } };
        var relation = table.Resolve(new[] { "french" }, new[] { "foreigner" }, universe);

        Assert.Equal(0.125f, relation.Solidarity, precision: 5);
    }

    [Fact]
    public void Resolve_TwoCompatriotsAbroad_AreMoreSolidaryThanAtHome()
    {
        // Иллюстрация из статьи (III-D-2): одна и та же пара «француз-француз» среди
        // иностранцев солидарнее, чем та же пара на родине, где есть более близкие
        // соотечественники.
        var table = new SocialRoleTable();
        table.Set("french", "french", new SocialRelation(0f, 0f, 0f, 0.5f));
        table.Set("french", "close_friend", new SocialRelation(0f, 0f, 0f, 0.8f));
        table.Set("french", "foreigner", new SocialRelation(0f, 0f, 0f, 0.1f));

        var abroad = table.Resolve(new[] { "french" }, new[] { "french" }, new[] { new[] { "foreigner" }, new[] { "foreigner" } });
        var atHome = table.Resolve(new[] { "french" }, new[] { "french" }, new[] { new[] { "french" }, new[] { "close_friend" } });

        Assert.NotEqual(atHome.Solidarity, abroad.Solidarity, precision: 5);
        Assert.True(abroad.Solidarity > atHome.Solidarity);
    }

    [Fact]
    public void Resolve_ZeroMaxSolidarity_DoesNotDivideByZero()
    {
        var table = new SocialRoleTable();
        table.Set("cop", "gangster", new SocialRelation(0f, 0f, 0f, 0f));

        var relation = table.Resolve(
            new[] { "cop" },
            new[] { "gangster" },
            new[] { new[] { "gangster" } });

        Assert.Equal(0f, relation.Solidarity, precision: 5);
    }

    [Fact]
    public void ApplyTo_CreatesIndependentEdgesInBothDirections()
    {
        var table = new SocialRoleTable();
        table.Set("cop", "gangster", new SocialRelation(liking: -0.5f, dominance: 0.3f, familiarity: 0f, solidarity: 0f));
        table.Set("gangster", "cop", new SocialRelation(liking: -0.5f, dominance: -0.3f, familiarity: 0f, solidarity: 0f));

        var graph = new DeepGraph();
        var cop = new Node(1);
        var gangster = new Node(2);
        graph.AddNode(cop);
        graph.AddNode(gangster);

        table.ApplyTo(graph, cop, gangster, new[] { "cop" }, new[] { "gangster" });

        var copToGangster = (SocialRelation)graph.GetEdge(cop, gangster)!.Relationship;
        var gangsterToCop = (SocialRelation)graph.GetEdge(gangster, cop)!.Relationship;

        FloatAssert.Approximately(0.3f, copToGangster.Dominance);
        FloatAssert.Approximately(-0.3f, gangsterToCop.Dominance);
    }

    [Fact]
    public void Set_NormalizesRoleCaseAndWhitespace()
    {
        // E4-K12: роли сравниваются case-insensitively и с Trim — «Cop »/«COP»/«cop» одна роль,
        // иначе тихая опечатка расщепляла бы одну роль на несколько записей таблицы.
        var table = new SocialRoleTable();
        table.Set("Cop ", "gangster", new SocialRelation(-0.8f, 0f, 0f, 0f));

        // Lookup с другим регистром и без пробелов находит ту же запись.
        var relation = table.Resolve(new[] { "COP" }, new[] { "Gangster" });

        FloatAssert.Approximately(-0.8f, relation.Liking);
    }
}
