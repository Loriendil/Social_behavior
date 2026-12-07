namespace RelationshipCore.Dynamics.Rules;

/// <summary>
/// Точные наборы эмоций по измерениям SocialRelation — рис. 4 (liking), рис. 5 (dominance) и
/// рис. 6 (solidarity) статьи Ochs. Наборы для разных измерений НЕ совпадают (например,
/// relief/disappointment не входят в набор liking, admiration не входит в набор solidarity) —
/// поэтому это отдельные списки, а не один общий "позитив/негатив".
/// </summary>
internal static class EmotionValence
{
    /// <summary>
    /// Рис. 4: "emotions of i caused by j" → +liking.
    /// Членство <see cref="EmotionKind.Pride"/> в наборе сохраняется. С подэтапа S1
    /// (ADR-020, п. 6–7) Pride возникает и при ЧУЖОМ опознанном агенте — через
    /// когнитивную единицу «формальное Я» — и реально достигает
    /// <see cref="SocialRelationRules.FromOwnEmotion"/>; его дополнительный вклад при
    /// живой базовой атрибуции централизованно снимается там, чтобы не было двойного
    /// счёта (при нулевой базовой атрибуции поведение прежнее). Историческое
    /// примечание E2-A6 описывало состояние ДО S1: Pride — только при
    /// <c>perceiver == agent</c>, а самопричинённые эмоции не обновляют ребро.
    /// </summary>
    public static readonly EmotionKind[] LikingPositive =
    {
        EmotionKind.Joy, EmotionKind.Hope, EmotionKind.Admiration, EmotionKind.Pride,
    };

    /// <summary>
    /// Рис. 4: "emotions of i caused by j" → -liking.
    /// Членство <see cref="EmotionKind.SelfReproach"/> сохраняется: с подэтапа S1
    /// (ADR-020) он достижим при чужом опознанном агенте через когнитивную единицу;
    /// коррекция дополнительного вклада — централизованно в
    /// <see cref="SocialRelationRules.FromOwnEmotion"/> (см. LikingPositive выше).
    /// </summary>
    public static readonly EmotionKind[] LikingNegative =
    {
        EmotionKind.Distress, EmotionKind.Fear, EmotionKind.Reproach, EmotionKind.SelfReproach,
    };

    /// <summary>
    /// Рис. 5 статьи Ochs: "emotions of i caused by j" → +dominance. Anger добавлен по правилу
    /// разрешения конфликта родителей (см. ADR-010): Reproach даёт +dominance, Distress даёт
    /// -dominance, вклады взаимно гасятся; конфликт решается в пользу родителя из ветви
    /// атрибуции, потому что именно он несёт социальную направленность на виновника.
    /// Членство <see cref="EmotionKind.Pride"/> сохраняется: с подэтапа S1 (ADR-020) достижим
    /// при чужом опознанном агенте через когнитивную единицу; дополнительный вклад снимается
    /// централизованно в <see cref="SocialRelationRules.FromOwnEmotion"/>.
    /// </summary>
    public static readonly EmotionKind[] DominancePositive =
    {
        EmotionKind.Pride, EmotionKind.Reproach, EmotionKind.Anger,
    };

    /// <summary>
    /// Рис. 5: "emotions of i caused by j" → -dominance. Текст статьи (раздел IV-D-2) явно
    /// перечисляет 4 эмоции: fear, distress, admiration и четвёртую, которую статья называет
    /// термином OCC-1e (в OCC-2e это <see cref="EmotionKind.SelfReproach"/>), хотя на самой
    /// диаграмме она визуально отсутствует (вероятно, опечатка в оригинале) — доверяем тексту.
    /// Членство <see cref="EmotionKind.SelfReproach"/> сохраняется: с подэтапа S1 (ADR-020)
    /// достижим при чужом опознанном агенте через когнитивную единицу; коррекция
    /// дополнительного вклада — централизованно в
    /// <see cref="SocialRelationRules.FromOwnEmotion"/>.
    /// </summary>
    public static readonly EmotionKind[] DominanceNegative =
    {
        EmotionKind.Fear, EmotionKind.Distress, EmotionKind.Admiration, EmotionKind.SelfReproach,
    };

    /// <summary>Рис. 5: "emotions expressed by j" → +dominance у наблюдателя i. Только эти две.</summary>
    public static readonly EmotionKind[] DominanceExpressedPositive = { EmotionKind.Fear, EmotionKind.Distress };

    /// <summary>
    /// Рис. 6: "emotions of i caused by j" → -solidarity.
    /// Членство <see cref="EmotionKind.SelfReproach"/> сохраняется: с подэтапа S1 (ADR-020)
    /// достижим при чужом опознанном агенте через когнитивную единицу; коррекция
    /// дополнительного вклада — централизованно в
    /// <see cref="SocialRelationRules.FromOwnEmotion"/>. <see cref="EmotionKind.Reproach"/>
    /// достижим через слухи или чужие действия.
    /// </summary>
    public static readonly EmotionKind[] SolidarityNegative =
    {
        EmotionKind.Distress, EmotionKind.Fear, EmotionKind.Disappointment, EmotionKind.SelfReproach, EmotionKind.Reproach,
    };

    /// <summary>Рис. 6: типы эмоций, участвующие в сравнении "совпадение/несовпадение" для solidarity.</summary>
    public static readonly EmotionKind[] CoincidenceKinds =
    {
        EmotionKind.Joy, EmotionKind.Hope, EmotionKind.Distress, EmotionKind.Fear,
    };

    /// <summary>
    /// Рис. 6: несовпадающие (противоположные по желательности) пары (i, j) → -solidarity.
    /// Например, joy у i и distress у j одновременно — несовпадение.
    /// </summary>
    public static readonly (EmotionKind Own, EmotionKind Other)[] IncongruentPairs =
    {
        (EmotionKind.Joy, EmotionKind.Distress),
        (EmotionKind.Hope, EmotionKind.Fear),
        (EmotionKind.Distress, EmotionKind.Joy),
        (EmotionKind.Fear, EmotionKind.Hope),
    };

    public static float Sum(EmotionVector emotions, EmotionKind[] kinds)
    {
        float total = 0f;
        foreach (var kind in kinds)
        {
            total += emotions[kind];
        }

        return total;
    }
}
