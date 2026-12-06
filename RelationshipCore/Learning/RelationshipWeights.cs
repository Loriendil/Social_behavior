using RelationshipCore.Dynamics;
using RelationshipCore.Groups;

namespace RelationshipCore.Learning;

/// <summary>Готовые функции веса и доверия для ConnectionLearning.Learn/LearnWithTrust.</summary>
public static class RelationshipWeights
{
    /// <summary>
    /// Вес SocialRelation — сумма модулей всех четырёх измерений. Чем сильнее выражено мнение
    /// (в любую сторону) и чем выше знакомство/солидарность, тем больше вес — такое отношение
    /// вытесняет более слабое/неопределённое при конфликте знаний о паре.
    /// </summary>
    public static float SocialRelation(IRelationship relationship) =>
        relationship is SocialRelation sr
            ? MathF.Abs(sr.Liking) + MathF.Abs(sr.Dominance) + sr.Familiarity + sr.Solidarity
            : 0f;

    /// <summary>
    /// Вес знания о действии. Само по себе ActionKnowledge не несёт «силы» (это факт,
    /// а не мнение), поэтому за силу принимается константа: сравнение двух слухов
    /// о ОДНОМ И ТОМ ЖЕ действии решается множителями trust × certainty в
    /// <see cref="ConnectionLearning.LearnWithTrust"/>.
    /// </summary>
    public static float ActionKnowledge(IRelationship relationship) =>
        relationship is ActionKnowledge ? 1f : 0f;

    /// <summary>
    /// Вес субъективного убеждения о членстве (подэтап S1, ADR-020): базовая константа для
    /// ОБОИХ значений (true и false) — сравнение конкурирующих убеждений решается
    /// множителями trust × certainty, а не разницей весов (спецификация S1 §4.1.5).
    /// </summary>
    public static float MembershipBelief(IRelationship relationship) =>
        relationship is MembershipBelief ? 1f : 0f;

    /// <summary>
    /// Вес по умолчанию: SocialRelation, ActionKnowledge или MembershipBelief; для прочих типов — 0.
    /// </summary>
    public static float Default(IRelationship relationship)
    {
        if (relationship is SocialRelation)
        {
            return SocialRelation(relationship);
        }

        if (relationship is ActionKnowledge)
        {
            return ActionKnowledge(relationship);
        }

        if (relationship is MembershipBelief)
        {
            return MembershipBelief(relationship);
        }

        return 0f;
    }

    // Коэффициенты доверия — расширение модели (диссертация О'Коннора формулу не даёт),
    // но знакочувствительность требуется: друг доверяет, враг — нет.
    private const float TrustLikingCoefficient = 0.6f;
    private const float TrustFamiliarityCoefficient = 0.2f;
    private const float TrustSolidarityCoefficient = 0.2f;

    /// <summary>
    /// Доверие к источнику по отношению learner → source (дисс., 4.4.2, 6.2.1: «believe a
    /// friend, ignore an enemy»). Знакочувствительно: liking = -1 → 0; liking = +1 при нулевых
    /// familiarity/solidarity → 0.6; полное доверие 1.0 достижимо только при максимуме всех
    /// трёх измерений. Familiarity и solidarity приподнимают доверие, dominance не участвует.
    /// </summary>
    public static float Trust(IRelationship relationship) =>
        relationship is SocialRelation sr
            ? Math.Clamp(
                0.5f * (sr.Liking + 1f) * TrustLikingCoefficient
                + sr.Familiarity * TrustFamiliarityCoefficient
                + sr.Solidarity * TrustSolidarityCoefficient,
                0f, 1f)
            : 0f;
}
