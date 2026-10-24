namespace RelationshipCore.Dynamics;

/// <summary>
/// Субъективная оценка одного NPC (раздел IV статьи Ochs): attitude к сущностям графа
/// (персонажам, предметам, локациям — все они адресуются через EntityId) и praise к действиям.
/// В отличие от ActionDictionary.GetEffect, эти значения свои у каждого NPC.
/// </summary>
public sealed class Appraisal : IAttitudeSource
{
    private readonly Dictionary<int, float> _attitudes = new();
    private readonly Dictionary<int, float> _praises = new();

    /// <summary>Отношение к сущности с данным EntityId ∈ [-1,1]; 0 (безразличие), если не задано.</summary>
    public float GetAttitude(int targetEntityId) =>
        _attitudes.TryGetValue(targetEntityId, out var value) ? value : 0f;

    /// <summary>
    /// Конечное значение вне [-1,1] клампится; нефинитное (NaN, ±∞) отклоняется
    /// ArgumentOutOfRangeException (§5.2 TASK_implementation_state_integrity_rev1.md).
    /// </summary>
    public void SetAttitude(int targetEntityId, float value) =>
        _attitudes[targetEntityId] = ClampSigned(value);

    /// <summary>
    /// Удаляет запись attitude к сущности. Возвращает false, если записи не было.
    /// Нужно редактору UI: при смене ключа строки (цели или владельца) запись по старому
    /// ключу удаляется, иначе в словаре остаётся запись-призрак, не отображённая ни в одной
    /// строке (TASK_initial_relations_ui.md, шаг 9).
    /// </summary>
    public bool RemoveAttitude(int targetEntityId) => _attitudes.Remove(targetEntityId);

    /// <summary>Оценка действия ∈ [-1,1]; 0 (безразлично), если не задано.</summary>
    public float GetPraise(ActionId action) =>
        _praises.TryGetValue(action.Value, out var value) ? value : 0f;

    /// <summary>Политика чисел — как у <see cref="SetAttitude"/> (кламп конечных, отказ нефинитных).</summary>
    public void SetPraise(ActionId action, float value) =>
        _praises[action.Value] = ClampSigned(value);

    /// <summary>
    /// Удаляет запись praise к действию. Возвращает false, если записи не было.
    /// Причина введения — та же, что у <see cref="RemoveAttitude"/>.
    /// </summary>
    public bool RemovePraise(ActionId action) => _praises.Remove(action.Value);

    /// <summary>Копия словаря attitude (targetEntityId → value) только для чтения — для сериализации снапшота.</summary>
    public IReadOnlyDictionary<int, float> ToAttitudesSnapshot() => new Dictionary<int, float>(_attitudes);

    /// <summary>Копия словаря praise (actionId → value) только для чтения — для сериализации снапшота.</summary>
    public IReadOnlyDictionary<int, float> ToPraisesSnapshot() => new Dictionary<int, float>(_praises);

    // Конечные вне [-1,1] клампятся (прежняя политика); нефинитные отклоняются явным
    // исключением — молчаливая подмена NaN запрещена (§5.2).
    private static float ClampSigned(float v)
    {
        if (!float.IsFinite(v))
        {
            throw new ArgumentOutOfRangeException(nameof(v), v, "Оценка должна быть конечным числом (NaN и ±∞ недопустимы).");
        }

        return Math.Clamp(v, -1f, 1f);
    }
}
