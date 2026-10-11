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

    // ADR-013, п. 6: вычитание порога («интенсивность = потенциал − порог», OCC-2e гл. 9)
    // введено структурно, но константа равна нулю — осознанное отклонение от OCC-2e:
    // калибровка Ochs (стимулы, усиление 0.3, эталонные трейсы) настроена на «сырую»
    // интенсивность. Переход к ненулевому вычитанию — предварительное условие этапа E
    // (модуляция порога настроением меняет и силу возникшей эмоции только через вычитание).
    public const float ActivationSubtraction = 0f;

    /// <summary>
    /// Гейт возникновения эмоции (ADR-013): потенциал становится переживаемой эмоцией, только
    /// если СТРОГО превышает порог активации («exceeds the threshold», OCC-2e гл. 9) — потенциал,
    /// равный порогу, эмоцию не порождает. Применяется к вектору одного события после
    /// <see cref="AddCompounds"/> и до слияния с накопленным состоянием; накопленное состояние
    /// (в т.ч. затухшие ниже порога остатки) не перегейчивается (ADR-013, п. 5).
    /// Не путать с <see cref="EmotionVector.Gate"/>: тот — фильтр отображения/выражения
    /// накопленного состояния, этот — фазовый переход потенциала в переживание.
    /// </summary>
    public static EmotionVector GateActivation(EmotionVector potential, EmotionThresholds thresholds, Personality personality)
    {
        var values = new float[EmotionVector.Count];
        for (int i = 0; i < EmotionVector.Count; i++)
        {
            var kind = (EmotionKind)i;
            float p = potential[kind];
            values[i] = p > thresholds.ActivationThreshold(kind, personality) ? p - ActivationSubtraction : 0f;
        }

        return EmotionVector.FromBuffer(values);
    }

    /// <summary>
    /// Достраивает составные эмоции OCC (OCC-2e, таблица 7.2 и характеризации 7.5-7.8).
    /// Составная возникает, когда одно и то же событие породило и эмоцию атрибуции (оценка
    /// действия), и эмоцию последствия (оценка результата): например, Anger — отрицательное
    /// чувство по поводу предосудительного действия другого И СВЯЗАННОГО С НИМ нежелательного
    /// события. Ключевое слово «связанного» и есть причина ограничения из remarks.
    ///
    /// Интенсивность — среднее интенсивностей родителей [П]: сумма выходит за [0,1] и требует
    /// клампа, обнуляющего различия при насыщении; максимум делает составную неотличимой от
    /// сильнейшего родителя. Среднее по аналогии с av() из статьи Ochs (раздел IV-A), где
    /// оно применяется для свёртки двух факторов интенсивности одной эмоции; для слияния
    /// двух эмоций это проектный выбор, зафиксированный числами сценария 3 (§6.2).
    ///
    /// Родители в векторе СОХРАНЯЮТСЯ: по OCC условия составной эмоции являются надмножеством
    /// условий родительских, значит родительские эмоции тоже вызваны.
    ///
    /// Составные достижимы и для событий, порождённых слухом: обе родительские ветки
    /// масштабированы на уверенность через intensityScale, поэтому пересказанное постыдное
    /// действие даёт ослабленный, но ненулевой Anger. Отдельной проверки Status/Certainty
    /// здесь НЕ требуется — она уже выполнена в ComputeStimulus.
    /// </summary>
    /// <remarks>
    /// Применяется ТОЛЬКО к вектору, порождённому одним событием, и ДО слияния с накопленным
    /// состоянием. Применение к накопленному состоянию сфабриковало бы гнев из затухшего
    /// Reproach одного события и свежего Distress совсем другого (инвариант И-2).
    /// </remarks>
    public static EmotionVector AddCompounds(EmotionVector triggered)
    {
        // Таблица 7.2 OCC-2e: (составная, родитель-атрибуция, родитель-последствие).
        // Составная выставляется тогда и только тогда, когда ОБЕ родительские компоненты
        // строго больше нуля; значение — среднее интенсивностей родителей. Один Builder —
        // одна аллокация буфера вместо цепочки With (бюджеты проверяются тестами, шаг 6).
        var builder = new EmotionVector.Builder();
        foreach (var kind in EmotionVector.AllKinds)
        {
            builder.Set(kind, triggered[kind]);
        }

        AddCompound(builder, EmotionKind.Gratitude, EmotionKind.Admiration, EmotionKind.Joy);
        AddCompound(builder, EmotionKind.Anger, EmotionKind.Reproach, EmotionKind.Distress);
        AddCompound(builder, EmotionKind.SelfSatisfaction, EmotionKind.Pride, EmotionKind.Joy);
        AddCompound(builder, EmotionKind.SelfAnger, EmotionKind.SelfReproach, EmotionKind.Distress);

        return builder.Build();

        void AddCompound(EmotionVector.Builder b, EmotionKind compound, EmotionKind parentA, EmotionKind parentB)
        {
            float a = triggered[parentA];
            float c = triggered[parentB];
            if (a > 0f && c > 0f)
            {
                b.Set(compound, (a + c) / 2f);
            }
        }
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
