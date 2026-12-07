namespace RelationshipCore.Dynamics;

/// <summary>
/// Источник ролевых ожиданий (подэтап S2, ADR-021; OCC-2e гл. 4, с. 93–94 — роли несут
/// наборы ожиданий о типах действий, и именно они — критерий оценки конкретного действия
/// агента). Ожидаемость — знаковая локальная переменная Attribution: +1 — действие
/// предписано/рутинно для роли (ролевая конгруэнтность, OCC-2e гл. 7, с. 161 — писатель
/// меньше гордится «очередным» романом), 0 — ролевого ожидания нет, −1 — действие резко
/// противоречит роли (incongruity, OCC-2e гл. 7, с. 160 — «deviation of the agent’s
/// action from what might be expected»).
/// </summary>
public interface IRoleExpectationSource
{
    /// <summary>
    /// Ожидаемость действия <paramref name="action"/> от носителя роли <paramref name="role"/>
    /// с точки зрения <paramref name="perceiverId"/> ∈ [-1, 1]: +1 — предписано/рутинно для
    /// роли, 0 — нет ролевого ожидания, −1 — резко противоречит роли (высокая incongruity).
    /// Встроенная <see cref="RoleExpectationTable"/> игнорирует <paramref name="perceiverId"/>
    /// и моделирует разделяемые социальные нормы [П]; внешний источник может реализовать
    /// субъективные нормы конкретного наблюдателя (граница субъективности — спецификация
    /// S2 §2.2: в базовой реализации субъективен выбор роли агента, а не норма).
    /// Каждый ответ немедленно нормализуется вызывающей стороной через
    /// <see cref="RoleExpectations.NormalizeExpectedness"/> — NaN/±∞ отклоняются, конечное
    /// значение клампится в [-1,1].
    /// </summary>
    float GetExpectedness(int perceiverId, string role, ActionId action);
}

/// <summary>
/// Общие helpers ролевых ожиданий подэтапа S2 (единая точка нормализации B2 — спецификация
/// S2 §2.3): каждый ответ <see cref="IRoleExpectationSource.GetExpectedness"/> пропускается
/// через <see cref="NormalizeExpectedness"/> ДО проверки нуля и сравнений A2, чтобы
/// невалидное значение не-первой роли не могло быть пропущено.
/// </summary>
public static class RoleExpectations
{
    /// <summary>
    /// Нормализация ожидаемости: NaN, +∞, −∞ → <see cref="ArgumentOutOfRangeException"/>
    /// (политика чисел проекта, §5.2 TASK_implementation_state_integrity_rev1.md); конечное
    /// значение → <see cref="Math.Clamp"/> в [-1,1]. Значение 0 остаётся 0 — «нет ожидания».
    /// </summary>
    public static float NormalizeExpectedness(float value)
    {
        if (!float.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(
                nameof(value), value, "Ожидаемость роли должна быть конечным числом (NaN и ±∞ недопустимы).");
        }

        return Math.Clamp(value, -1f, 1f);
    }

    /// <summary>
    /// Нормализация имени роли: null → <see cref="ArgumentNullException"/>, Trim(),
    /// пустая/пробельная строка → <see cref="ArgumentException"/>. Единая политика для
    /// таблицы ожиданий (симметрично NpcState.AddRole).
    /// </summary>
    public static string NormalizeRoleName(string role)
    {
        ArgumentNullException.ThrowIfNull(role);
        var trimmed = role.Trim();
        if (trimmed.Length == 0)
        {
            throw new ArgumentException(
                "Имя роли не может быть пустым или состоять из одних пробелов.", nameof(role));
        }

        return trimmed;
    }
}

/// <summary>
/// Встроенная таблица ролевых ожиданий (подэтап S2, ADR-021): разделяемые социальные
/// нормы [П] — ожидаемость действия для носителя роли, общая для всех наблюдателей
/// (<c>perceiverId</c> игнорируется; субъективным в базовой реализации остаётся выбор
/// роли агента <c>ActiveAgentRole</c>). Отдельна от Ochs-таблицы
/// <see cref="SocialRoleTable"/> начальных отношений: та — генератор стартового
/// SocialRelation по ПАРЕ ролей, эта — знаковая норма ожидаемости по (роль, действие);
/// смешивание запрещено (спецификация S2 §2.2).
/// Ключи регистронезависимы («Police» и «police» — одна запись; при конфликте написаний
/// сохраняется первое, значение перезаписывается), поэтому case-insensitive дубли в
/// снапшоте невозможны по построению.
/// </summary>
public sealed class RoleExpectationTable : IRoleExpectationSource
{
    private readonly Dictionary<(string Role, int ActionId), float> _expectations = new(RoleActionComparer.Instance);

    /// <summary>
    /// Общая норма ожидаемости действия <paramref name="action"/> для носителя роли
    /// <paramref name="role"/>; 0 — нормы нет. <paramref name="perceiverId"/> игнорируется
    /// (разделяемые нормы [П], спецификация S2 §2.2). Роль нормализуется Trim'ом.
    /// </summary>
    public float GetExpectedness(int perceiverId, string role, ActionId action) =>
        GetExpectedness(role, action);

    /// <summary>Удобная перегрузка без наблюдателя — сама таблица норм не субъектна.</summary>
    public float GetExpectedness(string role, ActionId action) =>
        _expectations.TryGetValue((RoleExpectations.NormalizeRoleName(role), action.Value), out var value)
            ? value
            : 0f;

    /// <summary>
    /// Задаёт норму: роль нормализуется Trim'ом (null/пустая/пробельная →
    /// <see cref="ArgumentException"/>); нефинитная <paramref name="expectedness"/> →
    /// <see cref="ArgumentOutOfRangeException"/>; конечное значение клампится в [-1,1].
    /// </summary>
    public void SetExpectedness(string role, ActionId action, float expectedness)
    {
        _expectations[(RoleExpectations.NormalizeRoleName(role), action.Value)] =
            RoleExpectations.NormalizeExpectedness(expectedness);
    }

    /// <summary>Удаляет норму (роль — регистронезависимо). Возвращает false, если нормы не было.</summary>
    public bool RemoveExpectedness(string role, ActionId action) =>
        _expectations.Remove((RoleExpectations.NormalizeRoleName(role), action.Value));

    /// <summary>
    /// Удаляет все нормы действия <paramref name="action"/> (каскад RemoveAction сессии).
    /// Возвращает число фактически удалённых записей.
    /// </summary>
    public int RemoveAction(ActionId action)
    {
        var keysToRemove = new List<(string Role, int ActionId)>();
        foreach (var key in _expectations.Keys)
        {
            if (key.ActionId == action.Value)
            {
                keysToRemove.Add(key);
            }
        }

        foreach (var key in keysToRemove)
        {
            _expectations.Remove(key);
        }

        return keysToRemove.Count;
    }

    /// <summary>
    /// Детерминированный снимок норм, отсортированный по
    /// (<see cref="StringComparer.OrdinalIgnoreCase"/> роли, ActionId) — для сериализации
    /// снапшота v14. Аллокация допустима: холодный путь.
    /// </summary>
    public IReadOnlyList<(string Role, int ActionId, float Expectedness)> ToSnapshot() =>
        _expectations
            .Select(kv => (kv.Key.Role, kv.Key.ActionId, kv.Value))
            .OrderBy(e => e.Role, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Role, StringComparer.Ordinal)
            .ThenBy(e => e.ActionId)
            .ToList();

    /// <summary>Регистронезависимый компаратор ключей (роль, действие) — по образцу SocialRoleTable (E4-K12).</summary>
    private sealed class RoleActionComparer : IEqualityComparer<(string Role, int ActionId)>
    {
        public static readonly RoleActionComparer Instance = new();

        public bool Equals((string Role, int ActionId) x, (string Role, int ActionId) y) =>
            x.ActionId == y.ActionId &&
            StringComparer.OrdinalIgnoreCase.Equals(x.Role, y.Role);

        public int GetHashCode((string Role, int ActionId) obj) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Role), obj.ActionId);
    }
}
