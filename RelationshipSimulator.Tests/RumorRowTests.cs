using RelationshipCore.Dynamics;
using RelationshipCore.Learning;

namespace RelationshipSimulator.Tests;

public class RumorRowTests
{
    [Fact]
    public void TryBuildKnowledgeItem_ValidJson_ReturnsItem()
    {
        var row = new RumorRow
        {
            SourceId = 5,
            ListenerId = 6,
            Certainty = 0.75f,
            Time = 3.5f,
            Knowledge = "{\"fromId\":1,\"toId\":2,\"relationship\":{\"type\":\"SocialRelation\",\"liking\":0.5,\"dominance\":-0.2,\"familiarity\":0.1,\"solidarity\":0.3}}",
        };

        bool ok = row.TryBuildKnowledgeItem(out var item, out string error);

        Assert.True(ok);
        Assert.NotNull(item);
        Assert.Equal(1, item!.FromId);
        Assert.Equal(2, item.ToId);
        Assert.Equal(5, item.SourceId);
        Assert.Equal(0.75f, item.Certainty);
        Assert.Equal(3.5f, item.Time);
        Assert.IsType<SocialRelation>(item.Relationship);
        var sr = (SocialRelation)item.Relationship;
        Assert.Equal(0.5f, sr.Liking, 3);
        Assert.Equal(-0.2f, sr.Dominance, 3);
        Assert.Equal(0.1f, sr.Familiarity, 3);
        Assert.Equal(0.3f, sr.Solidarity, 3);
        Assert.Empty(error);
    }

    [Theory]
    [InlineData("", "Поле 'Знание' не может быть пустым.")]
    [InlineData("not json", "Некорректный JSON")]
    [InlineData("{\"toId\":2,\"relationship\":{}}", "Ожидаются поля fromId, toId и relationship.")]
    [InlineData("{\"fromId\":\"x\",\"toId\":2,\"relationship\":{}}", "Поле fromId должно быть целым числом.")]
    [InlineData("{\"fromId\":1,\"toId\":2,\"relationship\":{\"type\":\"Other\"}}", "Поле relationship.type должно быть 'SocialRelation'.")]
    public void TryBuildKnowledgeItem_InvalidJson_ReturnsError(string knowledge, string expectedFragment)
    {
        var row = new RumorRow { Knowledge = knowledge };

        bool ok = row.TryBuildKnowledgeItem(out var item, out string error);

        Assert.False(ok);
        Assert.Null(item);
        Assert.Contains(expectedFragment, error);
    }

    [Fact]
    public void FormatStoredKnowledge_SocialRelation_ReturnsCompactJson()
    {
        var item = new KnowledgeItem(
            1,
            2,
            new SocialRelation(0.5f, -0.25f, 0.1f, 0.3f),
            0.6f,
            3,
            2f);

        string text = RumorRow.FormatStoredKnowledge(item);

        Assert.Contains("\"type\":\"SocialRelation\"", text);
        Assert.Contains("\"liking\":0.50", text);
        Assert.Contains("\"dominance\":-0.25", text);
        Assert.Contains("\"familiarity\":0.10", text);
        Assert.Contains("\"solidarity\":0.30", text);
    }
}
