namespace RelationshipCore.Persistence;

/// <summary>Тип шага сценария (E6-W10).</summary>
public enum StepKind
{
    /// <summary>Событие модели Ochs — вызов Perceive.</summary>
    Event,

    /// <summary>Наблюдение за эмоцией другого NPC — вызов ObserveExpression.</summary>
    Observation,

    /// <summary>Передача конфиденциальной информации — вызов TransferInformation.</summary>
    InformationTransfer,
}
