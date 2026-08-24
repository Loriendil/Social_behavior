namespace RelationshipCore.Dynamics;

/// <summary>
/// Полный набор из 24 типов эмоций модели OCC в редакции второго издания
/// (Ortony, Clore, Collins, «The Cognitive Structure of Emotions», 2nd ed., 2022).
/// Имена — канонические по OCC-2e; синонимы первого издания, используемые вторичной
/// литературой (Ochs, Steunebrink, ALMA, Gebhard), указаны в комментариях к членам.
///
/// В перечислении представлены ТОЛЬКО листовые типы иерархии (OCC-2e, рис. 2.1).
/// Обобщённые узлы — pleased/displeased, approving/disapproving, liking/disliking —
/// типами эмоций не являются, их интенсивность выводима как максимум по потомкам
/// и отдельно не хранится (инвариант И-OCC).
///
/// Порядок членов append-only: индексы 0..9 неизменны, потому что снапшот сериализует
/// эмоции позиционным безымянным массивом, и переупорядочивание сломало бы чтение
/// файлов версий 1-5. Группировка по ветвям OCC выражена комментариями, а не порядком.
/// </summary>
public enum EmotionKind
{
    // ===== Индексы 0..9 зафиксированы форматом снапшота. =====

    // --- Ветвь событий: Well-being (центральная переменная desirability) ---
    Joy,              // 0
    Distress,         // 1

    // --- Ветвь событий: Prospect-based ---
    Hope,             // 2
    Fear,             // 3
    Relief,           // 4  опровержение нежелательной перспективы
    Disappointment,   // 5  опровержение желательной перспективы

    // --- Ветвь агентов: Attribution (центральная переменная praiseworthiness) ---
    Pride,            // 6
    SelfReproach,     // 7  OCC-1e и вторичная литература: shame
    Admiration,       // 8
    Reproach,         // 9  у Ochs ошибочно назван anger

    // ===== Добавлено на этапе A, индексы 10..23. =====

    // --- Prospect-based: подтверждение перспективы. [этап C] всегда 0 ---
    Gratification,    // 10 OCC-1e: satisfaction. ВНИМАНИЕ: в 1e слово gratification
                      //    означало компаунд pride+joy, который здесь называется
                      //    SelfSatisfaction (индекс 18).
    FearsConfirmed,   // 11

    // --- Fortunes-of-others. [этап D] всегда 0 ---
    HappyFor,         // 12
    SorryFor,         // 13 OCC-1e: pity
    Resentment,       // 14
    Schadenfreude,    // 15 OCC-1e: gloating

    // --- Составные (обе центральные переменные). Вычисляются на этапе A. ---
    Gratitude,        // 16 admiration + joy
    Anger,            // 17 reproach + distress
    SelfSatisfaction, // 18 pride + joy;             OCC-1e: gratification
    SelfAnger,        // 19 selfReproach + distress; OCC-1e: remorse

    // --- Ветвь объектов: Attraction (центральная переменная appealingness). [этап B] всегда 0 ---
    Affection,        // 20 OCC-1e: love.  Объект СПОСОБЕН испытывать эмоции
    Enmity,           // 21 OCC-1e: hate.  Объект способен испытывать эмоции
    Appreciation,     // 22 нет в OCC-1e.  Объект НЕ способен испытывать эмоции
    Distaste,         // 23 нет в OCC-1e.  Объект не способен испытывать эмоции
}
