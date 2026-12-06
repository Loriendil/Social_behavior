namespace RelationshipCore.Groups;

/// <summary>
/// Субъективное убеждение воспринимающего о членстве ДРУГОГО узла в группе (подэтап S1
/// «O'Connor-синергия», ADR-020): косвенное ребро <c>agent --MembershipBelief(isMember)--> G</c>,
/// хранящееся у владельца-воспринимающего. Три состояния знания: ребра нет — <c>Unknown</c>;
/// <c>IsMember = true</c> — <c>BelievedMember</c>; <c>IsMember = false</c> —
/// <c>BelievedNotMember</c>.
/// НЕ реализует <see cref="Interfaces.IKnowledgeIdentity"/> — сознательно: ключ слота
/// <see cref="Learning.KnowledgeKey.Of"/> и <see cref="Graphs.DeepGraph"/> остаётся
/// <c>(FromId, ToId, typeof(MembershipBelief))</c>, поэтому <c>true</c> и <c>false</c> делят
/// один upsert-слот, заменяют друг друга и не сосуществуют (спецификация S1 §4.1.4).
/// Убеждение субъективно и может быть ложным (самозванец): объективное членство —
/// <see cref="MemberRelationship"/> у самого агента — опровержением не затрагивается.
/// </summary>
public sealed class MembershipBelief : IRelationship
{
    public MembershipBelief(bool isMember)
    {
        IsMember = isMember;
    }

    /// <summary>Считает ли воспринимающий, что субъект состоит в группе.</summary>
    public bool IsMember { get; }

    /// <summary>
    /// Совпадение с учётом <see cref="IsMember"/>: положительное и отрицательное убеждения
    /// не тождественны по содержанию (спецификация S1 §4.1.4).
    /// </summary>
    public bool Matches(IRelationship other) => other is MembershipBelief belief && belief.IsMember == IsMember;

    public override string ToString() => IsMember ? "BelievedMember" : "BelievedNotMember";
}
