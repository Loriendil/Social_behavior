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
        Assert.Equal(0.75f, item.Certainty, precision: 5);
        Assert.Equal(3.5f, item.Time, precision: 5);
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
    public void TryBuildKnowledgeItem_ActionKind_ReturnsActionKnowledge()
    {
        var row = new RumorRow
        {
            SourceId = 4,
            ListenerId = 5,
            Certainty = 0.5f,
            Time = 2f,
            Knowledge = "{\"kind\":\"action\",\"agentId\":1,\"actionId\":1,\"patientId\":2}",
        };

        bool ok = row.TryBuildKnowledgeItem(out var item, out string error);

        Assert.True(ok);
        Assert.NotNull(item);
        // Пара (FromId, ToId) — (агент, пациент): косвенное ребро «знание о событии 1 → 2».
        Assert.Equal(1, item!.FromId);
        Assert.Equal(2, item.ToId);
        Assert.Equal(4, item.SourceId);
        Assert.Equal(0.5f, item.Certainty, precision: 5);
        Assert.Equal(2f, item.Time, precision: 5);
        var knowledge = Assert.IsType<ActionKnowledge>(item.Relationship);
        Assert.Equal(1, knowledge.AgentId);
        Assert.Equal(1, knowledge.ActionValue);
        Assert.Equal(2, knowledge.PatientId);
        Assert.Empty(error);
    }

    [Theory]
    [InlineData("{\"kind\":\"action\",\"actionId\":1,\"patientId\":2}", "agentId")]
    [InlineData("{\"kind\":\"action\",\"agentId\":1,\"patientId\":2}", "actionId")]
    [InlineData("{\"kind\":\"action\",\"agentId\":1,\"actionId\":1}", "patientId")]
    [InlineData("{\"kind\":\"action\",\"agentId\":\"x\",\"actionId\":1,\"patientId\":2}", "Поле agentId должно быть целым числом.")]
    public void TryBuildKnowledgeItem_InvalidActionJson_ReturnsError(string knowledge, string expectedFragment)
    {
        var row = new RumorRow { Knowledge = knowledge };

        bool ok = row.TryBuildKnowledgeItem(out var item, out string error);

        Assert.False(ok);
        Assert.Null(item);
        Assert.Contains(expectedFragment, error);
    }

    [Fact]
    public void ActionKnowledgeJson_IsGeneratedFromAgentActionPatient()
    {
        var row = new RumorRow();

        // По умолчанию — тип «Действие», JSON генерируется автоматически.
        Assert.Equal(RumorRow.KindAction, row.KnowledgeKind);
        Assert.True(row.IsActionKnowledge);
        Assert.Equal("{\"kind\":\"action\",\"agentId\":0,\"actionId\":0,\"patientId\":0}", row.Knowledge);

        row.AgentId = 1;
        row.ActionId = 2;
        row.PatientId = 3;

        Assert.Equal("{\"kind\":\"action\",\"agentId\":1,\"actionId\":2,\"patientId\":3}", row.Knowledge);
    }

    [Fact]
    public void KnowledgeKind_SwitchToRelation_ReplacesGeneratedJsonWithTemplate()
    {
        var row = new RumorRow { AgentId = 1, ActionId = 2, PatientId = 3 };

        row.KnowledgeKind = RumorRow.KindRelation;

        Assert.False(row.IsActionKnowledge);
        Assert.Equal(RumorRow.RelationTemplate, row.Knowledge);

        // Переключение обратно — снова автогенерация из полей Агент/Действие/Пациент.
        row.KnowledgeKind = RumorRow.KindAction;
        Assert.Equal("{\"kind\":\"action\",\"agentId\":1,\"actionId\":2,\"patientId\":3}", row.Knowledge);
    }

    [Fact]
    public void FormatStoredKnowledge_ActionKnowledge_ReturnsCompactJson()
    {
        var item = new KnowledgeItem(
            1,
            2,
            new ActionKnowledge(1, 7, 2),
            0.4f,
            4,
            0f);

        string text = RumorRow.FormatStoredKnowledge(item);

        Assert.Contains("\"type\":\"ActionKnowledge\"", text);
        Assert.Contains("\"agentId\":1", text);
        Assert.Contains("\"actionId\":7", text);
        Assert.Contains("\"patientId\":2", text);
    }
}
