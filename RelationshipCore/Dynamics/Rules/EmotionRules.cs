namespace RelationshipCore.Dynamics.Rules;

/// <summary>
/// Правила триггера эмоций (рис. 2 статьи Ochs) и интенсивности стимула (раздел IV-A).
/// Чистые функции: вход — событие + объективный/субъективный словарь, выход — вектор стимула
/// (ещё не модулированный личностью — см. PersonalityRules).
/// </summary>
public static class EmotionRules
{
    /// <summary>
    /// Вычисляет вектор эмоционального стимула, вызванного событием evt у сущности perceiverId.
    /// Attitude к целевой сущности берётся из <paramref name="attitudeSource"/>
    /// (статья, III-A-2: для NPC — из Liking социального отношения),
    /// praise действия — из <paramref name="perceiverAppraisal"/>.
    /// </summary>
    public static EmotionVector ComputeStimulus(
        GameEvent evt, ActionDictionary actions, IAttitudeSource attitudeSource, Appraisal perceiverAppraisal, int perceiverId)
    {
        // Один Builder на весь стимул — одна аллокация буфера вместо цепочки With (E4-P2).
        var builder = new EmotionVector.Builder();

        float effect = actions.GetEffect(evt.Action);
        float attitude = attitudeSource.GetAttitude(evt.PatientId);

        // Единый множитель интенсивности для всех веток (R4-C4): слух о свершившемся
        // действии (Occurred с Certainty < 1) даёт joy/distress, ослабленные неуверенностью,
        // а не hope/fear. Disconfirmed: Certainty по определению 0, но интенсивность
        // relief/disappointment не должна обнуляться — она определяется силой
        // несбывшегося ожидания.
        float intensityScale = evt.Status == EventStatus.Disconfirmed ? 1f : evt.Certainty;

        // Рис. 2: верхняя ветка — (effect >= 0 И attitude > 0) ИЛИ (effect < 0 И attitude < 0);
        // effect = 0 считается "положительным" наравне с effect > 0 — это НЕ обычный знак (sign(0) = 0),
        // поэтому нельзя использовать MathF.Sign(effect) напрямую.
        if (attitude != 0f)
        {
            float effectSign = effect >= 0f ? 1f : -1f;
            float attitudeSign = attitude > 0f ? 1f : -1f;
            float desirability = effectSign * attitudeSign;

            float intensity = Average(MathF.Abs(attitude), MathF.Abs(effect));
            var desirabilityKind = DesirabilityEmotion(desirability, evt.Status);
            if (desirabilityKind is { } kind)
            {
                builder.Set(kind, intensity * intensityScale);
            }
        }

        // Рис. 2: ветки pride/admiration/self-reproach/reproach отделены веткой dc=1 от prospect-эмоций,
        // но это НЕ означает, что они доступны только очевидцу. Для слухов certainty<1
        // атрибутивные эмоции должны сохраняться, иначе вся система слухов теряет половину
        // модели атрибуции. Масштабирование на certainty — аналогично hope/fear.
        // При Disconfirmed ожидаемое событие не произошло, похвальное/постыдное действие совершено
        // не было, поэтому attribution-эмоции не порождаются.
        float praise = perceiverAppraisal.GetPraise(evt.Action);
        if (praise != 0f && evt.Status != EventStatus.Disconfirmed && evt.Certainty > 0f)
        {
            bool perceiverIsAgent = perceiverId == evt.AgentId;
            builder.Set(PraiseEmotion(praise, perceiverIsAgent), MathF.Abs(praise) * intensityScale);
        }

        return builder.Build();
    }

    /// <summary>
    /// Occurred → joy/distress; Prospective → hope/fear; Disconfirmed → disappointment/relief.
    /// Возвращает null, если статус не сопоставлен с эмоцией.
    /// </summary>
    private static EmotionKind? DesirabilityEmotion(float desirability, EventStatus status)
    {
        bool desirable = desirability > 0f;

        return status switch
        {
            EventStatus.Occurred => desirable ? EmotionKind.Joy : EmotionKind.Distress,
            EventStatus.Prospective => desirable ? EmotionKind.Hope : EmotionKind.Fear,
            EventStatus.Disconfirmed => desirable ? EmotionKind.Disappointment : EmotionKind.Relief,
            _ => null,
        };
    }

    /// <summary>
    /// praise + роль воспринимающего в событии: сам совершил похвальное/постыдное
    /// действие → pride/self-reproach; чужое похвальное/постыдное действие → admiration/reproach.
    /// </summary>
    private static EmotionKind PraiseEmotion(float praise, bool perceiverIsAgent)
    {
        bool praiseworthy = praise > 0f;

        return (perceiverIsAgent, praiseworthy) switch
        {
            (true, true) => EmotionKind.Pride,
            (true, false) => EmotionKind.SelfReproach,
            (false, true) => EmotionKind.Admiration,
            (false, false) => EmotionKind.Reproach,
        };
    }

    private static float Average(float a, float b) => (a + b) / 2f;
}
