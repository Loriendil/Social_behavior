namespace RelationshipCore.Dynamics.Rules;

/// <summary>
/// Правила триггера эмоций (рис. 2 статьи Ochs) и интенсивности стимула (раздел IV-A).
/// Чистые функции: вход — событие + объективный/субъективный словарь, выход — вектор стимула
/// (ещё не модулированный личностью — см. PersonalityRules).
/// </summary>
public static class EmotionRules
{
    /// <summary>
    /// Конкурентное ослабление конфликтующего канала симпатии при противоположной
    /// заслуженности (этап C, «Н2»): attenuation = 1 − ConflictAttenuation·|D| ∈ [0.25, 1].
    /// Проектная калибровка [П] (Этап_C_проектирование_итог.md §4.1), не число OCC-2e.
    /// </summary>
    public const float ConflictAttenuation = 0.75f;

    /// <summary>
    /// Вычисляет вектор эмоционального стимула события через источник желательности
    /// (этап C, ADR-019). Well-being/Prospect и Fortunes-of-others оценивает
    /// <paramref name="desirabilitySource"/> (стандарт — EngineDesirabilitySource.Default:
    /// Fortunes при «Occurred + другой NPC + d_other ≠ 0», побитово прежняя логика Ochs
    /// иначе); ветвь атрибуции (praise) остаётся здесь. Отображение Well-being по статусу:
    /// Occurred → Joy/Distress, Prospective → Hope/Fear, Disconfirmed →
    /// Disappointment/Relief; типы Fortunes — по знаку d_other (табл. 5.2 OCC-2e):
    /// d_other &gt; 0 → HappyFor/Resentment, d_other &lt; 0 → Schadenfreude/SorryFor.
    /// Смешанные чувства (Joy и Distress, HappyFor и Resentment) не схлопываются.
    /// </summary>
    public static EmotionVector ComputeStimulus(in DesirabilityContext context, IDesirabilitySource desirabilitySource)
    {
        ArgumentNullException.ThrowIfNull(desirabilitySource);
        var evt = context.Event;

        // Один Builder на весь стимул — одна аллокация буфера вместо цепочки With (E4-P2).
        var builder = new EmotionVector.Builder();

        var assessment = desirabilitySource.Evaluate(in context);

        // Well-being / Prospect: два униполярных канала, статус выбирает тип. Оба канала
        // могут быть ненулевыми одновременно (смешанные чувства, OCC-2e гл. 3, с. 64).
        if (assessment.WellBeingPositive > 0f && WellBeingEmotion(desirable: true, evt.Status) is { } positiveKind)
        {
            builder.Set(positiveKind, assessment.WellBeingPositive);
        }

        if (assessment.WellBeingNegative > 0f && WellBeingEmotion(desirable: false, evt.Status) is { } negativeKind)
        {
            builder.Set(negativeKind, assessment.WellBeingNegative);
        }

        // Fortunes-of-others (этап C): тип по знаку d_other — табл. 5.2 OCC-2e, с. 110.
        if (assessment.HasFortunesOfOthers)
        {
            if (assessment.PresumedOther > 0f)
            {
                if (assessment.FortunesPositive > 0f)
                {
                    builder.Set(EmotionKind.HappyFor, assessment.FortunesPositive);
                }

                if (assessment.FortunesNegative > 0f)
                {
                    builder.Set(EmotionKind.Resentment, assessment.FortunesNegative);
                }
            }
            else if (assessment.PresumedOther < 0f)
            {
                if (assessment.FortunesPositive > 0f)
                {
                    builder.Set(EmotionKind.Schadenfreude, assessment.FortunesPositive);
                }

                if (assessment.FortunesNegative > 0f)
                {
                    builder.Set(EmotionKind.SorryFor, assessment.FortunesNegative);
                }
            }
        }

        // Рис. 2: ветки pride/admiration/self-reproach/reproach отделены веткой dc=1 от prospect-эмоций,
        // но это НЕ означает, что они доступны только очевидцу. Для слухов certainty<1
        // атрибутивные эмоции должны сохраняться, иначе вся система слухов теряет половину
        // модели атрибуции. Масштабирование на certainty — аналогично hope/fear.
        // При Disconfirmed ожидаемое событие не произошло, похвальное/постыдное действие совершено
        // не было, поэтому attribution-эмоции не порождаются.
        // Astra I: при NoAgent (∅) атрибуции быть не может — действия агента нет.
        // При UnknownAgent (⊥) агент ЕСТЬ, просто неизвестен: атрибуция (и составные)
        // законна — моральная оценка чужого действия не требует знания виновника
        // (OCC-2e, гл. 7, с. 154). При этом ребро отношения и причина эмоции для
        // спецзначений не создаются (узла идентифицированного агента нет).
        float praise = context.PerceiverAppraisal.GetPraise(evt.Action);
        if (praise != 0f && evt.Status != EventStatus.Disconfirmed && evt.Certainty > 0f && evt.AgentId != GameEvent.NoAgent)
        {
            bool perceiverIsAgent = context.PerceiverId == evt.AgentId;
            builder.Set(PraiseEmotion(praise, perceiverIsAgent), MathF.Abs(praise) * evt.Certainty);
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
    /// Определения составных эмоций (OCC-2e, таблица 7.2): (составная, родитель-атрибуция,
    /// родитель-последствие). Используются и <see cref="AddCompounds"/>, и диагностикой шага
    /// на уровне сессии (показать потенциалы родителей возникшей составной).
    /// </summary>
    public static readonly (EmotionKind Compound, EmotionKind AttributionParent, EmotionKind ConsequenceParent)[] CompoundDefinitions =
    {
        (EmotionKind.Gratitude, EmotionKind.Admiration, EmotionKind.Joy),
        (EmotionKind.Anger, EmotionKind.Reproach, EmotionKind.Distress),
        (EmotionKind.SelfSatisfaction, EmotionKind.Pride, EmotionKind.Joy),
        (EmotionKind.SelfAnger, EmotionKind.SelfReproach, EmotionKind.Distress),
    };

    /// <summary>
    /// Достраивает составные эмоции OCC (OCC-2e, таблица 7.2 и характеризации 7.5-7.8).
    /// Составная возникает, когда одно и то же событие породило и эмоцию атрибуции (оценка
    /// действия), и эмоцию последствия (оценка результата): например, Anger — отрицательное
    /// чувство по поводу предосудительного действия другого И СВЯЗАННОГО С НИМ нежелательного
    /// события. Ключевое слово «связанного» и есть причина ограничения из remarks.
    ///
    /// Интенсивность — noisy-OR родителей [П] (см. <see cref="NoisyOr"/>).
    ///
    /// Составные достижимы и для событий, порождённых слухом: обе родительские ветки
    /// масштабированы на уверенность через intensityScale, поэтому пересказанное постыдное
    /// действие даёт ослабленный, но ненулевой Anger. При noisy-OR масштабирование перестаёт
    /// быть пропорциональным: noisy-OR(c·p1, c·p2) − c·noisy-OR(p1, p2) = c·(1−c)·p1·p2 ≥ 0 —
    /// составная из слуха ослабляется меньше, чем одиночные эмоции (ADR-010, ред. 2026-09-30).
    /// Отдельной проверки Status/Certainty здесь НЕ требуется — она уже выполнена в ComputeStimulus.
    /// </summary>
    /// <remarks>
    /// Применяется ТОЛЬКО к вектору, порождённому одним событием, и ДО слияния с накопленным
    /// состоянием. Применение к накопленному состоянию сфабриковало бы гнев из затухшего
    /// Reproach одного события и свежего Distress совсем другого (инвариант И-2).
    /// </remarks>
    public static EmotionVector AddCompounds(EmotionVector triggered)
    {
        // Таблица 7.2 OCC-2e: составная выставляется тогда и только тогда, когда ОБА родительских
        // потенциала строго больше нуля — это условие срабатывания триггера, а не правило о
        // состоянии (ADR-010, ред. 2026-09-30): переживание каждого родителя и составной решает
        // гейт возникновения независимо (ADR-013, п. 4). Один Builder — одна аллокация буфера
        // (бюджеты проверяются тестами, AllocationTests).
        var builder = new EmotionVector.Builder();
        foreach (var kind in EmotionVector.AllKinds)
        {
            builder.Set(kind, triggered[kind]);
        }

        foreach (var (compound, parentA, parentB) in CompoundDefinitions)
        {
            float a = triggered[parentA];
            float c = triggered[parentB];
            if (a > 0f && c > 0f)
            {
                builder.Set(compound, NoisyOr(a, c));
            }
        }

        return builder.Build();
    }

    /// <summary>
    /// Интенсивность составной — noisy-OR p1 + p2 − p1·p2 [П] (ADR-010, ред. 2026-09-30).
    /// Книга формулы не даёт; из качественного утверждения OCC-2e гл. 7 (составная «likely to be
    /// more intense than those arising from only one of the two sources») следует «не слабее
    /// каждого родителя», чему среднее противоречило, а noisy-OR удовлетворяет по построению:
    /// p1 + p2 − p1·p2 − max = min·(1 − max) ≥ 0; за единицу не выходит без клампа:
    /// 1 − noisy-OR = (1 − p1)(1 − p2) ≥ 0; возрастает по каждому аргументу.
    /// internal: тот же noisy-OR использует EngineDesirabilitySource для сонаправленных
    /// каналов желательности (этап C).
    /// </summary>
    internal static float NoisyOr(float p1, float p2) => p1 + p2 - p1 * p2;

    /// <summary>
    /// Occurred → joy/distress; Prospective → hope/fear; Disconfirmed → disappointment/relief.
    /// Возвращает null, если статус не сопоставлен с эмоцией.
    /// </summary>
    private static EmotionKind? WellBeingEmotion(bool desirable, EventStatus status)
    {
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
}
