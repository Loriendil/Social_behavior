namespace RelationshipSimulator;

/// <summary>
/// Представление принятого слуха для панели «Слухи NPC» на вкладке «Слухи».
/// </summary>
public sealed class StoredRumorItem
{
    public StoredRumorItem(int sourceId, float certainty, float time, string knowledge)
    {
        SourceId = sourceId;
        Certainty = certainty;
        Time = time;
        Knowledge = knowledge;
    }

    public int SourceId { get; }

    public float Certainty { get; }

    public float Time { get; }

    public string Knowledge { get; }
}
