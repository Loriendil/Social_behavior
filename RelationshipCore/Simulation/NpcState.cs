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
