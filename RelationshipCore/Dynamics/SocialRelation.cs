namespace RelationshipCore.Dynamics;

/// <summary>
/// Социальное отношение по модели Ochs: четыре несимметричных измерения (раздел IV-D статьи
/// Ochs). Liking и dominance ∈ [-1,1]; familiarity и solidarity ∈ [0,1] — диапазоны РАЗНЫЕ,
/// это явно указано в определении квадруплета social_relation в статье.
/// Immutable: обновление ребра графа выполняется присваиванием нового значения в
/// IEdge.Relationship, а не мутацией полей (важно для HistoryEdge).
/// </summary>
public sealed class SocialRelation : IRelationship, IEquatable<SocialRelation>
{
    /// <summary>
    /// Конечные значения вне диапазонов клампятся; нефинитные (NaN, ±∞) отклоняются
    /// ArgumentOutOfRangeException — NaN в состоянии недопустим (§5.2
    /// TASK_implementation_state_integrity_rev1.md).
    /// </summary>
    public SocialRelation(float liking, float dominance, float familiarity, float solidarity)
    {
        Liking = ClampSigned(liking);
        Dominance = ClampSigned(dominance);
        Familiarity = ClampUnit(familiarity);
        Solidarity = ClampUnit(solidarity);
    }

    public float Liking { get; }

    public float Dominance { get; }

    public float Familiarity { get; }

    public float Solidarity { get; }

    public static readonly SocialRelation Neutral = new(0f, 0f, 0f, 0f);

    /// <summary>
    /// SocialRelationPattern сопоставляется по диапазонам измерений; другой SocialRelation —
    /// по приблизительному числовому совпадению (эпсилон нужен, т.к. значения — результат
    /// вещественной арифметики затухания/обновления).
    /// </summary>
    /// <remarks>
    /// <b>Внимание: Matches ≠ Equals.</b> <see cref="Matches"/> использует эпсилон-допуск
    /// (≈0.001) — для сравнения «одна ли это пара отношений» в логике графа (наследование
    /// групп, поиск рёбер). <see cref="Equals(SocialRelation)"/> — точное покомпонентное
    /// равенство без допуска, для коллекций/словарей и asserts. Не путайте: два отношения,
    /// различающихся на 1e-5, дадут Equals=false, но Matches=true.
    /// </remarks>
    public bool Matches(IRelationship other) => other switch
    {
        SocialRelationPattern pattern => pattern.Matches(this),
        SocialRelation relation => IsCloseTo(relation),
        _ => false,
    };

    private bool IsCloseTo(SocialRelation other, float epsilon = 0.001f) =>
        MathF.Abs(Liking - other.Liking) < epsilon &&
        MathF.Abs(Dominance - other.Dominance) < epsilon &&
        MathF.Abs(Familiarity - other.Familiarity) < epsilon &&
        MathF.Abs(Solidarity - other.Solidarity) < epsilon;

    /// <summary>
    /// Точное покомпонентное равенство (без эпсилон-допуска). См. замечание о различии с
    /// <see cref="Matches"/> в XML-комментарии выше.
    /// </summary>
    public bool Equals(SocialRelation? other) =>
        other is not null &&
        Liking == other.Liking &&
        Dominance == other.Dominance &&
        Familiarity == other.Familiarity &&
        Solidarity == other.Solidarity;

    public override bool Equals(object? obj) => obj is SocialRelation other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Liking, Dominance, Familiarity, Solidarity);

    // Конечные вне диапазона клампятся (прежняя политика); нефинитные отклоняются явным
    // исключением — молчаливая подмена NaN запрещена (§5.2).
    private static float ClampSigned(float v)
    {
        if (!float.IsFinite(v))
        {
            throw new ArgumentOutOfRangeException(nameof(v), v, "Измерение отношения должно быть конечным числом (NaN и ±∞ недопустимы).");
        }

        return Math.Clamp(v, -1f, 1f);
    }

    private static float ClampUnit(float v)
    {
        if (!float.IsFinite(v))
        {
            throw new ArgumentOutOfRangeException(nameof(v), v, "Измерение отношения должно быть конечным числом (NaN и ±∞ недопустимы).");
        }

        return Math.Clamp(v, 0f, 1f);
    }
}
