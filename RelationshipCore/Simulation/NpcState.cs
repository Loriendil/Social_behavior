using RelationshipCore.Dynamics;

namespace RelationshipCore.Simulation;

/// <summary>
/// Состояние одного NPC для динамики Ochs: личность, текущий вектор эмоций и субъективные
/// оценки (Appraisal). Не хранится в Node — не у всех узлов графа есть личность (предметы,
/// локации); живёт в реестре <see cref="SocialDynamicsEngine"/>, адресуется по EntityId.
/// </summary>
public sealed class NpcState
{
    public NpcState(int entityId, Personality personality = default)
    {
        EntityId = entityId;
        Personality = personality;
        Appraisal = new Appraisal();
        Emotions = EmotionVector.Zero;
        LastUpdateTime = 0f;
    }

    public int EntityId { get; }

    /// <summary>
    /// Набор социальных ролей NPC (подэтап S2, ADR-021; OCC-2e гл. 3, с. 57 — role-based
    /// standards of performance, и гл. 4, с. 93–94 — роли несут ожидания о действиях).
    /// Роль — конфигурационные данные персонажа, а не состояние динамики: задаётся
    /// сценарием/редактором и переживает Reset/Replay через конфиг сессии. Сравнение
    /// регистронезависимое (<see cref="StringComparer.OrdinalIgnoreCase"/>), хранение —
    /// после <c>Trim()</c>; «Police», «police» и « police » — одна роль. При
    /// <see cref="SocialDynamicsEngine.RemoveNpc"/> роли удаляются вместе с состоянием.
    /// </summary>
    private readonly HashSet<string> _roles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Добавляет роль. null, пустая и пробельная строка отклоняются
    /// (<see cref="ArgumentException"/>); повторное добавление той же роли в любом
    /// регистре/с пробелами — идемпотентный no-op. Роль нормализуется <c>Trim()</c>.
    /// </summary>
    public void AddRole(string role)
    {
        var normalized = NormalizeRole(role);
        _roles.Add(normalized);
    }

    /// <summary>
    /// Удаляет роль (регистронезависимо, с нормализацией пробелов). Возвращает false,
    /// если роли не было; null/пустая/пробельная строка отклоняются
    /// <see cref="ArgumentException"/> — это не имя роли, а ошибка вызывающего кода.
    /// </summary>
    public bool RemoveRole(string role) => _roles.Remove(NormalizeRole(role));

    /// <summary>Есть ли у NPC такая роль (регистронезависимо, с нормализацией пробелов).</summary>
    public bool HasRole(string role) => _roles.Contains(NormalizeRole(role));

    /// <summary>
    /// Детерминированный снимок ролей, отсортированный по
    /// <see cref="StringComparer.OrdinalIgnoreCase"/> (затем <see cref="StringComparer.Ordinal"/>
    /// как полный tie-break) — для сериализации и отображения. Аллокация допустима: холодный путь.
    /// </summary>
    public IReadOnlyList<string> ToRolesSnapshot() =>
        _roles
            .OrderBy(r => r, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r, StringComparer.Ordinal)
            .ToList();

    /// <summary>Число ролей NPC — быстрый гейт для горячего пути A2 без аллокаций.</summary>
    internal int RoleCount => _roles.Count;

    /// <summary>
    /// Внутренний доступ к множеству ролей для горячего пути A2 движка: итерация по
    /// конкретному <see cref="HashSet{T}"/> использует struct-перечислитель — без аллокаций
    /// в куче. Порядок итерации не детерминирован, но правило выбора роли (максимальный
    /// |e|, при равенстве — нарушение, затем лексикографический минимум) не зависит от него.
    /// </summary>
    internal HashSet<string> RolesInternal => _roles;

    private static string NormalizeRole(string role)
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

    /// <summary>
    /// Изменяемо (как и Emotions/LastUpdateTime — NpcState реестровая запись, а не immutable
    /// value-объект): редактор персонажей должен уметь менять личность уже созданного NPC.
    /// Сам Personality остаётся immutable-структурой — меняется лишь то, на какое значение
    /// ссылается контейнер.
    /// </summary>
    public Personality Personality { get; set; }

    public Appraisal Appraisal { get; }

    public EmotionVector Emotions { get; set; }

    /// <summary>
    /// Причина каждой эмоции по типам (ADR-016): EntityId агента события, вызвавшего
    /// компоненту, либо null — причина неизвестна (событие без агента: NoAgent/UnknownAgent,
    /// либо состояние восстановлено из снапшота версии 1–7). Обновляется в
    /// <see cref="SocialDynamicsEngine.Perceive"/> только для компонент, чьё значение события
    /// перебило затухший остаток; читается каналом конгруэнтности (статья, рис. 6:
    /// условие «not caused by j» — по типу эмоции, а не одним флагом на весь вектор).
    /// </summary>
    public int?[] EmotionCauses { get; } = new int?[EmotionVector.Count];

    /// <summary>Причина эмоции указанного типа, либо null, если она неизвестна.</summary>
    public int? CauseOf(EmotionKind kind) => EmotionCauses[(int)kind];

    /// <summary>
    /// Фильтр выражения эмоций (статья, III-B): персонаж может выражать не то, что чувствует.
    /// null — выражается всё, что переживается (после порога активации).
    /// Типизированный <see cref="ExpressionFilter"/> (не Func), чтобы состояние фильтра
    /// сериализовалось в снапшот (TASK_cleanup_pre_stageC_rev1.md, §2.3).
    /// </summary>
    public ExpressionFilter? ExpressionFilter { get; set; }

    /// <summary>
    /// Выражаемые эмоции: переживаемые, прошедшие порог активации, и затем фильтр
    /// <see cref="ExpressionFilter"/>.
    /// </summary>
    public EmotionVector ExpressedEmotions(EmotionThresholds thresholds) =>
        ExpressionFilter is null
            ? Emotions.Gate(thresholds.Activation)
            : ExpressionFilter.Apply(Emotions.Gate(thresholds.Activation));

    /// <summary>Момент времени, к которому уже применено затухание Emotions — опора для ленивого decay при следующем обращении.</summary>
    public float LastUpdateTime { get; set; }
}
