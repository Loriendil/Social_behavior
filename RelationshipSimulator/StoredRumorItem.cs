namespace RelationshipSimulator;

/// <summary>
/// Представление принятого слуха для панели «Слухи NPC» на вкладке «Слухи».
/// </summary>
public sealed class StoredRumorItem
{
    public StoredRumorItem(int sourceId, float certainty, float time, string kind, string knowledge)
    {
        SourceId = sourceId;
        Certainty = certainty;
        Time = time;
        Kind = kind;
        Knowledge = knowledge;
    }

    public int SourceId { get; }

    public float Certainty { get; }

    public float Time { get; }

    /// <summary>Происхождение записи (R6-B2): «из первых рук» (владелец — очевидец) или «пересказ от N».</summary>
    public string Kind { get; }

    public string Knowledge { get; }
}
