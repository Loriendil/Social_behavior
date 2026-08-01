using RelationshipCore.Dynamics;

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
        var result = EmotionVector.Zero;

        float effect = actions.GetEffect(evt.Action);
        float attitude = attitudeSource.GetAttitude(evt.PatientId);

        // Рис. 2: верхняя ветка — (effect >= 0 И attitude > 0) ИЛИ (effect < 0 И attitude < 0);
        // effect = 0 считается "положительным" наравне с effect > 0 — это НЕ обычный знак (sign(0) = 0),
        // поэтому нельзя использовать MathF.Sign(effect) напрямую.
        if (attitude != 0f)
        {
            float effectSign = effect >= 0f ? 1f : -1f;
            float attitudeSign = attitude > 0f ? 1f : -1f;
            float desirability = effectSign * attitudeSign;

            float intensity = Average(MathF.Abs(attitude), MathF.Abs(effect));
            result = ApplyDesirabilityTrigger(result, desirability, evt.Dc, intensity);
        }

        // Рис. 2: ветки pride/admiration/shame/anger отделены веткой dc=1 от prospect-эмоций,
        // но это НЕ означает, что они доступны только очевидцу. Для слухов dc=certainty<1
        // атрибутивные эмоции должны сохраняться, иначе вся система слухов теряет половину
        // модели атрибуции. Масштабирование на dc — аналогично hope/fear.
        // При dc=0 ожидаемое событие не произошло, похвальное/постыдное действие совершено
        // не было, поэтому attribution-эмоции не порождаются.
        float praise = perceiverAppraisal.GetPraise(evt.Action);
        if (praise != 0f && evt.Dc > 0f)
        {
            bool perceiverIsAgent = perceiverId == evt.AgentId;
            result = ApplyPraiseTrigger(result, praise, perceiverIsAgent, evt.Dc);
        }

        return result;
    }

    /// <summary>
    /// dc=1 (очевидец) → joy/distress; dc∈(0,1) (ожидание) → hope/fear, масштабировано dc;
    /// dc=0 (ожидаемое не случилось) → disappointment (не случилось хорошее) / relief (не случилось плохое).
    /// </summary>
    private static EmotionVector ApplyDesirabilityTrigger(
        EmotionVector vector, float desirability, float dc, float intensity)
    {
        bool desirable = desirability > 0f;

        if (dc >= 1f)
        {
            return vector.With(desirable ? EmotionKind.Joy : EmotionKind.Distress, intensity);
        }

        if (dc > 0f)
        {
            return vector.With(desirable ? EmotionKind.Hope : EmotionKind.Fear, intensity * dc);
        }

        return vector.With(desirable ? EmotionKind.Disappointment : EmotionKind.Relief, intensity);
    }

    /// <summary>
    /// praise + роль воспринимающего в событии: сам совершил похвальное/постыдное
    /// действие → pride/shame; чужое похвальное/постыдное действие → admiration/anger.
    /// Интенсивность масштабируется на достоверность события dc, чтобы слухи с certainty<1
    /// порождали атрибутивные эмоции, но слабее очевидческого восприятия.
    /// </summary>
    private static EmotionVector ApplyPraiseTrigger(EmotionVector vector, float praise, bool perceiverIsAgent, float dc)
    {
        bool praiseworthy = praise > 0f;
        float intensity = MathF.Abs(praise) * dc;

        EmotionKind kind = (perceiverIsAgent, praiseworthy) switch
        {
            (true, true) => EmotionKind.Pride,
            (true, false) => EmotionKind.Shame,
            (false, true) => EmotionKind.Admiration,
            (false, false) => EmotionKind.Anger,
        };

        return vector.With(kind, intensity);
    }

    private static float Average(float a, float b) => (a + b) / 2f;
}
