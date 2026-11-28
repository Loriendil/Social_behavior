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

    /// <summary>
    /// Встреча/фокус на объекте (ветвь Attraction OCC-2e, этап B) — вызов PerceiveObject.
    /// Появился в формате снапшота с версии 10: не-NPC узлы и attitude к ним сериализуются
    /// и в более ранних версиях, поэтому новые СЕКЦИИ не вводились — ворота нужны только
    /// для этого значения <see cref="EventSnapshot.Kind"/> (снапшоты версий 1–9 с таким
    /// шагом отклоняются как данные, противоречащие своей версии).
    /// </summary>
    ObjectPerception,
}
