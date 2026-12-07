namespace RelationshipCore.Dynamics;

/// <summary>
/// Происхождение эффективной ожидаемости роли события (подэтап S2, спецификация §3.3):
/// <see cref="Explicit"/> — контекстная <c>ActiveAgentRole</c> шага (наблюдатель сам
/// рассматривает агента в этой роли, OCC-2e гл. 4, с. 94: «рассмотрение боксёра в роли
/// отца переключает набор ожиданий»); <see cref="A2"/> — автоматический перебор всех ролей
/// зарегистрированного агента с выбором максимального |e|; <see cref="None"/> — ожидание
/// не вычислялось или не найдено (e = 0).
/// </summary>
public enum RoleExpectationOrigin
{
    None,
    Explicit,
    A2,
}

/// <summary>
/// Диагностический контракт ролевой модуляции Attribution (подэтап S2, спецификация
/// §3.3): value-тип без строк и коллекций — транспорт одного события из
/// <c>EmotionRules.ComputeStimulusDetailed</c> через движок в диагностику сессии.
/// Формируется за один проход вычисления события; повторные вызовы
/// <see cref="IRoleExpectationSource"/>, повторный A2 и пересчёт p_mod ради диагностики
/// запрещены (инвариант S2 §3.3 п. 3).
/// </summary>
public readonly struct RoleModulationTrace
{
    public RoleModulationTrace(
        string? selectedRole,
        RoleExpectationOrigin origin,
        float expectedness,
        float baseAttribution,
        float modulatedAttribution,
        bool isApplied)
    {
        SelectedRole = selectedRole;
        Origin = origin;
        Expectedness = expectedness;
        BaseAttribution = baseAttribution;
        ModulatedAttribution = modulatedAttribution;
        IsApplied = isApplied;
    }

    /// <summary>
    /// Выбранная роль агента — существующая ссылка на строку (из множества ролей агента
    /// или из <c>ActiveAgentRole</c> переопределения), без создания новой строки.
    /// null — модуляция не применялась (нет роли или ветвь атрибуции не активна).
    /// </summary>
    public string? SelectedRole { get; }

    /// <summary>Происхождение ожидания: явная роль шага, автоматический перебор A2 или ничего.</summary>
    public RoleExpectationOrigin Origin { get; }

    /// <summary>Нормализованное ожидание e ∈ [-1,1] (кламп внешних значений, NaN/±∞ отвергнуты ранее).</summary>
    public float Expectedness { get; }

    /// <summary>Базовая атрибуция p = |praise| — до модуляции.</summary>
    public float BaseAttribution { get; }

    /// <summary>Модулированная атрибуция p_mod — после двусторонней ролевой модуляции.</summary>
    public float ModulatedAttribution { get; }

    /// <summary>
    /// true — строго внутри фактической активной ветви Attribution, где применён p_mod
    /// (praise ≠ 0, статус не Disconfirmed, Certainty &gt; 0, агент не NoAgent). При
    /// неактивной атрибуции — false, независимо от вычисленного ожидания.
    /// </summary>
    public bool IsApplied { get; }
}
