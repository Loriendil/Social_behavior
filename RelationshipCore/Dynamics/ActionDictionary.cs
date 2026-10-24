namespace RelationshipCore.Dynamics;

/// <summary>
/// Объективный эффект действий — общий для всех NPC словарь игры (раздел IV статьи Ochs).
/// В отличие от Appraisal (attitude/praise), effect не зависит от того, кто его воспринимает.
/// </summary>
public sealed class ActionDictionary
{
    private readonly Dictionary<int, float> _effects = new();

    /// <summary>
    /// Конечный эффект вне [-1,1] клампится; нефинитный (NaN, ±∞) отклоняется
    /// ArgumentOutOfRangeException (§5.2 TASK_implementation_state_integrity_rev1.md).
    /// </summary>
    public void SetEffect(ActionId action, float effect)
    {
        if (!float.IsFinite(effect))
        {
            throw new ArgumentOutOfRangeException(nameof(effect), effect, "Эффект действия должен быть конечным числом.");
        }

        _effects[action.Value] = Math.Clamp(effect, -1f, 1f);
    }

    /// <summary>Объективный эффект действия ∈ [-1,1]; 0, если действие не описано в словаре.</summary>
    public float GetEffect(ActionId action) => _effects.TryGetValue(action.Value, out var effect) ? effect : 0f;

    /// <summary>Удаляет действие из словаря. Возвращает <c>false</c>, если действия не было.</summary>
    public bool Remove(ActionId action) => _effects.Remove(action.Value);

    /// <summary>Копия словаря эффектов (actionId → effect) только для чтения — для сериализации снапшота.</summary>
    public IReadOnlyDictionary<int, float> ToEffectsSnapshot() => new Dictionary<int, float>(_effects);
}
