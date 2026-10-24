# RelationshipCore

Библиотека на C# (.NET 10), моделирующая отношения и эмоции NPC в играх. Объединяет идеи двух научных работ:

1. **O'Connor, "A Relationship Model for Believable Social Dynamics of Characters in Games"**
   (диссертация, Trinity College Dublin, 2015; [код автора на GitHub](https://github.com/pandaboy/RelationshipGraph)) — модель **RelationshipGraph**: направленный
   граф отношений между сущностями (персонажи, группы, предметы, локации).
2. **Ochs, Sabouret, Corruble, "Simulation of the Dynamics of Nonplayer Characters' Emotions
   and Social Relations in Games"** (IEEE TCIAIG, 2009) — динамика: события порождают эмоции
   (упрощённая OCC-модель), личность масштабирует их интенсивность, эмоции обновляют
   социальные отношения.

**Идея объединения:** граф O'Connor — это хранилище и API; модель Ochs — правила обновления
значений на рёбрах этого графа. Атрибут `Relationship` на ребре — не enum вида `"FRIEND"`,
а объект `SocialRelation` с четырьмя числовыми измерениями (liking, dominance, familiarity,
solidarity) из статьи Ochs.

Архитектурные решения задокументированы в [`docs/adr/`](docs/adr/). Ключевые упрощения по
сравнению с оригинальными работами — в [`docs/adr/ADR-007-simplifications.md`](docs/adr/ADR-007-simplifications.md).

## Структура кода

```
RelationshipCore/
├── Interfaces/         — INode, IEdge, IRelationship (ядро контрактов)
├── Nodes/              — Node : INode
├── Edges/              — Edge : IEdge, HistoryEdge
├── Graphs/             — Graph (хранилище по EntityId), DeepGraph (прямые/косвенные рёбра)
├── Dynamics/           — модель Ochs: EmotionVector, Personality, GameEvent,
│                         ActionDictionary, Appraisal, SocialRelation, ActionKnowledge
├── Dynamics/Rules/     — чистые формулы: EmotionRules, PersonalityRules, DecayRules,
│                         SocialRelationRules
├── Learning/           — слухи, KnowledgeItem, ConnectionMessage
├── Groups/             — группы и роли (минимальный API)
├── Persistence/        — снапшот состояния и сериализация JSON
└── Simulation/         — SocialDynamicsEngine, связывающий граф и формулы

RelationshipCore.Tests/      — юнит-тесты ядра (xUnit)
RelationshipSimulator/       — WPF-редактор сценариев и визуализация
RelationshipSimulator.Tests/ — тесты сессии и WPF
```

## Текущий статус

- ✅ Граф и косвенные рёбра (`Graph`/`DeepGraph`).
- ✅ Модель Ochs: типы-значения, формулы и `SocialDynamicsEngine`.
- ✅ WPF-редактор: персонажи, действия, attitudes, praise, начальные отношения,
  сценарии событий/наблюдений/передачи информации, слухи, графики эмоций,
  визуализация графа отношений.
- ✅ Сериализация снапшота (текущая версия формата — 9, читаются версии 1–9) с сохранением событий сценария.

## Сборка и тесты

```powershell
dotnet build RelationshipCore.slnx
dotnet test RelationshipCore.slnx --no-build
```

Все тесты обоих тестовых проектов должны быть зелёными.

## Воспроизведение сценариев

1. Откройте `RelationshipSimulator` (WPF) и запустите проект:
   ```powershell
   dotnet run --project RelationshipSimulator
   ```
2. Добавьте NPC на вкладке «Персонажи».
3. Задайте действия и их объективный эффект на вкладке «Словарь действий».
4. Настройте attitudes, praise и начальные отношения во вкладках
   «Субъективные оценки» и «Начальные отношения».
5. На вкладке «Сценарий» добавьте шаги: события, наблюдения или передачу информации.
6. Нажмите «Запустить сценарий» — движок сбросится в состояние таблиц и прогонит шаги.
   «Продолжить с текущего состояния» добавит шаги поверх уже накопленного состояния.
7. Результаты: эмоции на вкладке «График эмоций», отношения — на вкладке «Граф отношений».

Сценарии можно сохранять и загружать через «Файл → Сохранить/Загрузить симуляцию».

## Справочные материалы

Теоретическая основа проекта (PDF лежат в `docs/`, в репозиторий не публикуются — см.
`.gitignore`):

1. **O'Connor, "A Relationship Model for Believable Social Dynamics of Characters in Games"**
   (диссертация, Trinity College Dublin, 2015) — граф отношений, косвенные рёбра, слухи.
   Исходный код автора: [github.com/pandaboy/RelationshipGraph](https://github.com/pandaboy/RelationshipGraph).
   Именно эта диссертация вдохновила автора проекта на тему.
2. **Ochs, Sabouret, Corruble, "Simulation of the Dynamics of Nonplayer Characters'
   Emotions and Social Relations in Games"** (IEEE TCIAIG, 2009) — динамика эмоций и
   социальных отношений, личность (Айзенк), эталонные сценарии.
3. **Ortony, Clore, Collins, "The Cognitive Structure of Emotions", 2nd ed. (2022)** —
   канон типов эмоций: 24 типа, составные эмоции, потенциал против интенсивности.
4. **Steunebrink, Dastani, Meyer, "The OCC Model Revisited" (KI 2009)** — формализация
   и иерархия наследования OCC.
5. **Gebhard, "ALMA — A Layered Model of Affect" (AAMAS 2005)** — слой настроения (PAD);
   основа планируемого этапа настроения.
6. **Chowanda et al., "ERiSA: Building Emotionally Realistic Social Game-Agent Companions"
   (IVA 2014) и "Computational Models of Emotion, Personality and Social Relationships for
   Interactions in Games" (AAMAS 2016)** — эмоции + личность + отношения в одном игровом
   движке; обзорные источники и внешняя валидация концепции.
7. **Osuna et al., "Development of Computational Models of Emotions: A Software Engineering
   Perspective" (2020)** — методология разработки вычислительных моделей эмоций;
   обоснование практики ADR и эталонных сценариев.
8. **Mirza, "Development of an Emotion Engine for Games" (магистерская, TUM, 2021)** —
   обзор существующих emotion engines.

Оригинальный код O'Connor — локально, в репозиторий не закоммичен (авторские права).

## Лицензия

Код распространяется под лицензией [PolyForm Noncommercial 1.0.0](LICENSE.md):
разрешено любое некоммерческое использование (исследования, учёба, личные проекты),
коммерческое использование требует отдельной договорённости с правообладателем.

© Kirill Krylov (https://github.com/Loriendil)
