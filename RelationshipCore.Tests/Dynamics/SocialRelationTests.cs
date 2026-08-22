using RelationshipCore.Dynamics;

namespace RelationshipCore.Tests.Dynamics;

public class SocialRelationTests
{
    [Fact]
    public void Constructor_ClampsLikingAndDominanceToSignedRange()
    {
        var relation = new SocialRelation(liking: 1.5f, dominance: -1.5f, familiarity: 0f, solidarity: 0f);

        Assert.Equal(1f, relation.Liking);
        Assert.Equal(-1f, relation.Dominance);
    }

    [Fact]
    public void Constructor_ClampsFamiliarityAndSolidarityToUnitRange()
    {
        // Статья определяет familiarity и solidarity как ∈[0,1] — не [-1,1], в отличие от liking/dominance.
        var relation = new SocialRelation(liking: 0f, dominance: 0f, familiarity: -0.5f, solidarity: 1.5f);

        Assert.Equal(0f, relation.Familiarity);
        Assert.Equal(1f, relation.Solidarity);
    }

    [Fact]
    public void Matches_AnotherSocialRelation_UsesEpsilonTolerance()
    {
        var a = new SocialRelation(0.5f, 0.1f, 0.2f, 0.3f);
        var b = new SocialRelation(0.5f, 0.1f, 0.2f, 0.3f);
        var c = new SocialRelation(0.9f, 0.1f, 0.2f, 0.3f);

        Assert.True(a.Matches(b));
        Assert.False(a.Matches(c));
    }

    [Fact]
    public void Matches_Pattern_ChecksRangesPerDimension()
    {
        var friend = new SocialRelation(liking: 0.8f, dominance: 0f, familiarity: 0.5f, solidarity: 0.5f);
        var enemy = new SocialRelation(liking: -0.8f, dominance: 0f, familiarity: 0.5f, solidarity: 0.5f);
        var friendsPattern = new SocialRelationPattern { Liking = FloatRange.AtLeast(0.3f) };

        Assert.True(friend.Matches(friendsPattern));
        Assert.False(enemy.Matches(friendsPattern));
    }

    [Fact]
    public void Matches_PatternWithNullDimension_TreatsItAsAnyValue()
    {
        var relation = new SocialRelation(liking: -0.9f, dominance: 0.9f, familiarity: 0f, solidarity: 0f);
        var dominanceOnlyPattern = new SocialRelationPattern { Dominance = FloatRange.AtLeast(0.5f) };

        Assert.True(relation.Matches(dominanceOnlyPattern));
    }

    [Fact]
    public void Equals_IsExactComponentwise()
    {
        // E4-K2: Equals — точное покомпонентное равенство (без эпсилон), в отличие от Matches.
        var a = new SocialRelation(0.5f, -0.3f, 0.1f, 0.2f);
        var same = new SocialRelation(0.5f, -0.3f, 0.1f, 0.2f);
        var diff = new SocialRelation(0.5f, -0.3f, 0.1f, 0.25f);

        Assert.Equal(a, same);
        Assert.NotEqual(a, diff);
        Assert.True(a.Equals(same));
        Assert.False(a.Equals(diff));
        Assert.True(a.Equals((object)same));
        Assert.False(a.Equals((object?)null));
    }

    [Fact]
    public void Equals_DiffersFromMatches_ForTinyDelta()
    {
        // E4-K2: Matches использует эпсилон ≈0.001, Equals — точное. Различие на 5e-6:
        // Matches=true (внутри эпсилон), Equals=false (не точно равно).
        var a = new SocialRelation(0.5f, 0f, 0f, 0f);
        var tiny = new SocialRelation(0.500005f, 0f, 0f, 0f);

        Assert.True(a.Matches(tiny));    // эпсилон-допуск
        Assert.False(a.Equals(tiny));    // точное равенство
    }

    [Fact]
    public void GetHashCode_ConsistentWithEquals()
    {
        var a = new SocialRelation(0.5f, -0.3f, 0.1f, 0.2f);
        var same = new SocialRelation(0.5f, -0.3f, 0.1f, 0.2f);

        Assert.Equal(a.GetHashCode(), same.GetHashCode());
    }
}
