using RelationshipCore.Dynamics;

namespace RelationshipCore.Tests.Dynamics;

public class ActionKnowledgeTests
{
    [Fact]
    public void ActionKnowledge_ToEvent()
    {
        var knowledge = new ActionKnowledge(agentId: 1, actionId: 1, patientId: 2);

        // E4-K10: ToEvent больше не принимает time — момент симуляции задаётся вызывающей стороной.
        // R4-C4: знание о совершённом действии — событие Occurred, certainty слуха идёт
        // в Certainty (масштаб интенсивности), а Dc остаётся 1 как у любого Occurred.
        var evt = knowledge.ToEvent(0.8f);

        Assert.True(evt.HasValue);
        Assert.Equal(1, evt.Value.AgentId);
        Assert.Equal(new ActionId(1), evt.Value.Action);
        Assert.Equal(2, evt.Value.PatientId);
        Assert.Equal(EventStatus.Occurred, evt.Value.Status);
        Assert.Equal(0.8f, evt.Value.Certainty, precision: 5);
        Assert.Equal(1f, evt.Value.Dc, precision: 5);
    }

    [Fact]
    public void ActionKnowledge_ActionValue_DoesNotShadowType()
    {
        // E4-K9: свойство переименовано из ActionId в ActionValue, чтобы не затенять тип ActionId.
        var knowledge = new ActionKnowledge(agentId: 1, actionId: 3, patientId: 2);

        Assert.Equal(3, knowledge.ActionValue);
    }

    [Fact]
    public void ActionKnowledge_Matches_StructuralEqualityByThreeIds()
    {
        var knowledge = new ActionKnowledge(1, 1, 2);

        Assert.True(knowledge.Matches(new ActionKnowledge(1, 1, 2)));
        Assert.False(knowledge.Matches(new ActionKnowledge(2, 1, 2)));
        Assert.False(knowledge.Matches(new ActionKnowledge(1, 2, 2)));
        Assert.False(knowledge.Matches(new ActionKnowledge(1, 1, 1)));
        Assert.False(knowledge.Matches(new SocialRelation(0f, 0f, 0f, 0f)));

        Assert.Equal(new ActionKnowledge(1, 1, 2), knowledge);
        Assert.Equal(new ActionKnowledge(1, 1, 2).GetHashCode(), knowledge.GetHashCode());
    }
}
