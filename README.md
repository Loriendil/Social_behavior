# RelationshipCore

Библиотека на C# (.NET 10), моделирующая отношения и эмоции NPC в играх. Объединяет идеи двух научных работ:

1. **O'Connor, "A Relationship Model for Believable Social Dynamics of Characters in Games"**
   (диссертация, Trinity College Dublin, 2015) — модель **RelationshipGraph**: направленный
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
- ✅ Сериализация снапшота (версия 5) с сохранением событий сценария.

## Сборка и тесты

```powershell
dotnet build RelationshipCore.slnx
dotnet test RelationshipCore.slnx --no-build
```

На момент последнего коммита: **325 тестов**, все проходят.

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

PDF обеих статей лежат в `docs/`. Оригинальный код O'Connor — локально, в репозиторий не
закоммичен (авторские права), см. `.gitignore`.
