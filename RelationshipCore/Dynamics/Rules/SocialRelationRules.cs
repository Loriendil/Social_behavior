namespace RelationshipCore.Dynamics.Rules;

/// <summary>
/// Обновление SocialRelation от эмоций (раздел IV-D статьи Ochs, рис. 4-6). Следует структуре
/// статьи: φ_sr(relation, e_d_i(e), e_exp_j(t)) = g_sr(relation, f_sr(e_d_i(e), e_exp_j(t))) —
/// сначала несколько источников изменения складываются в один вектор дельты (f_sr, методы
/// From*), затем дельта применяется к текущему отношению ОДИН раз (g_sr, метод Apply). Так
/// пологое затухание у краёв диапазона (см. ApplyBoundedSigned/Unit) срабатывает один раз за
/// взаимодействие, а не по разу на каждый источник эмоции.
///
/// Источники (рис. 4-6):
/// 1. FromOwnEmotion — эмоция, которую сам испытал из-за действия j (напр. страх грабителя при
///    аресте): рис. 4 → liking, рис. 5 верхняя часть → dominance, рис. 6 нижняя часть → solidarity.
/// 2. FromObservedExpression — эмоция, которую ВЫРАЖАЕТ j (страх/дистресс собеседника): рис. 5
///    нижняя часть → dominance. Только эти две эмоции, никакой иной связи в статье нет.
/// 3. FromEmotionalCoincidence — совпадение/несовпадение выражаемых joy/hope/distress/fear между
///    сторонами: рис. 6 верхняя часть → solidarity, и (раздел IV-B, текст иллюстративного примера
///    допроса грабителя, сверено также по рис. 10) тем же приращением — побочный эффект на liking.
/// </summary>
public static class SocialRelationRules
{
    public const float DefaultGain = 0.3f;

    /// <summary>
    /// Дельта отношения от собственных эмоций воспринимающего. Точки отсчёта — рис. 4–6
    /// статьи Ochs (этапы A/C). Подэтап S1 (ADR-020, «3-I»): Pride и SelfReproach стали
    /// достижимы для ЧУЖОГО опознанного агента через когнитивную единицу «формальное Я» —
    /// но социальная дельта к агенту несётся только фактической атрибуцией
    /// (Admiration/Reproach и составной Anger), а дополнительный вклад «формального Я»
    /// вычитается: при Admiration &gt; 0 и Pride &gt; 0 вклад Pride снимается с Liking и
    /// Dominance; при Reproach &gt; 0 и SelfReproach &gt; 0 вклад SelfReproach снимается с
    /// Liking, Dominance и Solidarity. Сами эмоции из вектора не удаляются и не гасятся;
    /// при нулевой паре (нет базовой атрибуции) поведение прежнее, побитово.
    /// Вычитание — арифметическое, без массивов и аллокаций (бюджет AllocationTests).
    /// </summary>
    public static SocialRelationDelta FromOwnEmotion(EmotionVector ownEmotion)
    {
        // Базовые суммы: Reproach и Distress взаимно гасятся при вычитании ниже,
        // поэтому составная Anger в Dominance ЗАМЕЩАЕТ конфликтную пару Reproach − Distress
        // (аудит П1) — иначе Reproach засчитывался бы дважды. Без аллокаций и LINQ (C9).
        float dominance = EmotionValence.Sum(ownEmotion, EmotionValence.DominancePositive)
            - EmotionValence.Sum(ownEmotion, EmotionValence.DominanceNegative);
        if (ownEmotion[EmotionKind.Anger] > 0f)
        {
            // Замещаем конфликтную пару (Reproach − Distress) на +Anger
            // (Anger уже входит в DominancePositive).
            dominance = dominance - ownEmotion[EmotionKind.Reproach] + ownEmotion[EmotionKind.Distress];
        }

        float liking =
            EmotionValence.Sum(ownEmotion, EmotionValence.LikingPositive)
            - EmotionValence.Sum(ownEmotion, EmotionValence.LikingNegative);
        float solidarity = -EmotionValence.Sum(ownEmotion, EmotionValence.SolidarityNegative);

        // S1 «3-I»: единица «формального Я» не удваивает социальный эффект — атрибутивная
        // эмоция к фактическому агенту уже несёт дельту (Admiration → +liking/+dominance,
        // Reproach → −liking/−solidarity, +dominance через Anger). Pride ∈ Liking/Dominance
        // Positive, SelfReproach ∈ всех трёх Negative — их вклад снимается только при
        // живой базовой атрибуции.
        float admiration = ownEmotion[EmotionKind.Admiration];
        float pride = ownEmotion[EmotionKind.Pride];
        if (admiration > 0f && pride > 0f)
        {
            liking -= pride;
            dominance -= pride;
        }

        float reproach = ownEmotion[EmotionKind.Reproach];
        float selfReproach = ownEmotion[EmotionKind.SelfReproach];
        if (reproach > 0f && selfReproach > 0f)
        {
            liking += selfReproach;
            dominance += selfReproach;
            solidarity += selfReproach;
        }

        return new SocialRelationDelta(liking: liking, dominance: dominance, solidarity: solidarity);
    }

    public static SocialRelationDelta FromObservedExpression(EmotionVector expresserEmotion) => new(
        dominance: EmotionValence.Sum(expresserEmotion, EmotionValence.DominanceExpressedPositive));

    /// <summary>
    /// Раздел IV-B статьи (иллюстративный сценарий допроса грабителя, стр. 291) прямым текстом:
    /// "the congruence of the triggered emotion of the burglar and the emotion expressed by the
    /// policeman... induce an increase of the solidarity AND, BY SIDE EFFECT, of the degree of
    /// liking" — подтверждено также визуально по рис. 10. Рис. 6 (III-D-3) добавляет условие:
    /// рост solidarity от конгруэнтности возможен, только если переживаемая эмоция i НЕ вызвана j.
    /// Несовпадение эмоций (incongruent pairs) снижает только solidarity; статья не даёт
    /// симметричного правила для liking, поэтому отрицательная часть направляется исключительно
    /// в solidarity (см. задачу E2-A10).
    /// </summary>
    public static SocialRelationDelta FromEmotionalCoincidence(
        EmotionVector ownEmotion,
        EmotionVector otherEmotion,
        bool ownEmotionCausedByExpresser = false)
    {
        float positive = 0f;
        foreach (var kind in EmotionValence.CoincidenceKinds)
        {
            positive += MathF.Min(ownEmotion[kind], otherEmotion[kind]);
        }

        float negative = 0f;
        foreach (var (own, other) in EmotionValence.IncongruentPairs)
        {
            negative += MathF.Min(ownEmotion[own], otherEmotion[other]);
        }

        // Рис. 6: положительная конгруэнтность не начисляется, если эмоция i вызвана самим j.
        float effectivePositive = ownEmotionCausedByExpresser ? 0f : positive;

        // Побочный эффект на liking (IV-B) идёт только от положительной конгруэнтности.
        return new SocialRelationDelta(liking: effectivePositive, solidarity: effectivePositive - negative);
    }

    /// <summary>
    /// Покомпонентная причина (ADR-016): положительная конгруэнтность по типу k не начисляется,
    /// если причина переживаемой эмоции именно этого типа — сам выражающий
    /// (рис. 6: joy/hope «and is not caused by j»). Причина Joy у выражающего НЕ блокирует
    /// конгруэнтность по Distress, как это было при одном флаге на весь вектор.
    /// </summary>
    public static SocialRelationDelta FromEmotionalCoincidence(
        EmotionVector ownEmotion,
        EmotionVector otherEmotion,
        IReadOnlyList<int?> ownEmotionCauses,
        int expresserId)
    {
        ArgumentNullException.ThrowIfNull(ownEmotionCauses);

        float positive = 0f;
        foreach (var kind in EmotionValence.CoincidenceKinds)
        {
            if (ownEmotionCauses[(int)kind] == expresserId)
            {
                continue;
            }

            positive += MathF.Min(ownEmotion[kind], otherEmotion[kind]);
        }

        float negative = 0f;
        foreach (var (own, other) in EmotionValence.IncongruentPairs)
        {
            negative += MathF.Min(ownEmotion[own], otherEmotion[other]);
        }

        // Побочный эффект на liking (IV-B) идёт только от положительной конгруэнтности.
        return new SocialRelationDelta(liking: positive, solidarity: positive - negative);
    }

    /// <summary>
    /// g_sr: применяет накопленную (сложенную из нескольких источников) дельту к текущему отношению.
    /// Familiarity сюда сознательно не входит (раздел IV-D статьи vs. III-D): эмоции на неё не
    /// влияют вообще, ни прямо, ни косвенно через
    /// liking — единственный канал изменения familiarity в этой модели — явная передача информации,
    /// см. <see cref="FamiliarityFromInformationTransfer"/>.
    /// </summary>
    public static SocialRelation Apply(SocialRelation current, SocialRelationDelta delta, float gain = DefaultGain) => new(
        liking: ApplyBoundedSigned(current.Liking, delta.Liking * gain),
        dominance: ApplyBoundedSigned(current.Dominance, delta.Dominance * gain),
        familiarity: current.Familiarity,
        solidarity: ApplyBoundedUnit(current.Solidarity, delta.Solidarity * gain));

    /// <summary>
    /// Рост familiarity от передачи информации (раздел III-D статьи — единственный признанный
    /// статьёй канал изменения familiarity; сама статья говорит, что этот механизм "не представлен
    /// в этой работе", поэтому конкретная формула — расширение, не цитата). Подключён к движку
    /// через <seealso cref="Simulation.SocialDynamicsEngine.TransferInformation"/>.
    /// confidentiality ∈ [0,1] — насколько значимой была раскрытая информация; рост монотонный
    /// и пологий у краёв, как и остальные g_sr-функции.
    /// </summary>
    public static SocialRelation FamiliarityFromInformationTransfer(
        SocialRelation current, float confidentiality, float gain = DefaultGain)
    {
        float clampedConfidentiality = Math.Clamp(confidentiality, 0f, 1f);
        float updatedFamiliarity = ApplyBoundedUnit(current.Familiarity, clampedConfidentiality * gain);

        return new SocialRelation(
            liking: current.Liking,
            dominance: current.Dominance,
            familiarity: updatedFamiliarity,
            solidarity: current.Solidarity);
    }

    /// <summary>
    /// Нижний порог демпфера: без него ApplyBoundedUnit в точке current=0 (типичное стартовое
    /// значение familiarity/solidarity) даёт множитель ровно 0 — отношение никогда не сдвинулось
    /// бы с нейтральной точки. Порог сохраняет качественное свойство "труднее меняться у краёв",
    /// не допуская полной блокировки.
    /// </summary>
    private const float MinDampening = 0.15f;

    /// <summary>
    /// g_sr для liking/dominance ∈[-1,1]: пологая у краёв ±1 (статья прямо предлагает синусоиду
    /// как пример реализации g_sr, не давая точной формулы) — центр диапазона 0.
    /// </summary>
    internal static float ApplyBoundedSigned(float current, float delta)
    {
        float dampening = MathF.Max(MinDampening, MathF.Cos(current * MathF.PI / 2f));
        return Math.Clamp(current + (delta * dampening), -1f, 1f);
    }

    /// <summary>Тот же принцип для familiarity/solidarity ∈[0,1]: пологая у ОБОИХ краёв (0 и 1), центр 0.5.</summary>
    internal static float ApplyBoundedUnit(float current, float delta)
    {
        float dampening = MathF.Max(MinDampening, MathF.Sin(current * MathF.PI));
        return Math.Clamp(current + (delta * dampening), 0f, 1f);
    }
}
