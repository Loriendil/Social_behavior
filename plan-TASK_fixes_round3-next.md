# План доделки TASK_fixes_round3.md

Состояние на старт: `dotnet build` чистый, `dotnet test` — 319 зелёных тестов.
Незакоммиченные изменения относятся к заданию и закрывают: `E3-API6`, `E4-P1`, `E5-C1/C2/C4/C5/C7/C9/C10/C14`.

---

## Шаг 0. Привести рабочую директорию в порядок

1. Перепроверить тесты: `dotnet test RelationshipCore.slnx --no-build`.
2. Закоммитить незакоммиченные изменения раздельно:
   - `feat(core): RelationshipSerialization.TryWrite [E3-API6][E5-C10]`
   - `fix(simulator): KnowledgeKind enum + converter, FloatConverter, duplicate praise checks, TryGetState [E5-C1][E5-C2][E5-C4][E5-C5][E5-C7][E5-C9][E5-C14]`
   - `perf(simulator): EmotionVector.AllKinds вместо Enum.GetValues [E4-P1]`
3. Удалить артефакты генерации (если не нужны):
   - `RelationshipCore.Tests/codebase_RC_test.md`
   - `RelationshipCore.Tests/script.py`
   - `RelationshipSimulator.Tests/codebase_RC_sim_test.md`
   - `RelationshipSimulator.Tests/script.py`
   - `RelationshipSimulator/codebase_RC_sim.md`
   - `RelationshipSimulator/script.py`
4. При необходимости добавить `*.py` и `codebase_*.md` в `.gitignore`.

---

## Шаг 1. Этап 5-C — UI-шлифовка

| ID | Что сделать | Ключевые файлы |
|---|---|---|
| E5-C3 | Заменить `DataGridTextColumn` на `DataGridComboBoxColumn` для всех EntityId/ActionId-полей. Для AgentId добавить пункты `NoAgent`/`UnknownAgent`. | `MainWindow.xaml` |
| E5-C6 | Убрать отрицательный `placeholderTarget`. Ввести `IsUnbound` в `AttitudeRow`/`PraiseRow`, подсветку и запрет запуска сценария. | `AttitudeRow.cs`, `PraiseRow.cs`, `MainWindow.xaml.cs` |
| E5-C8 | Либо сделать `Attitude`/`Praise` полями строки с явным коммитом, либо задокументировать причину и сузить `CommitAllGridEdits`. | `MainWindow.xaml.cs`, `AttitudeRow.cs`, `PraiseRow.cs` |
| E5-C11 | Унифицировать обработку исключений; добавить `Application.DispatcherUnhandledException`. | `MainWindow.xaml.cs`, `App.xaml.cs` |
| E5-C12 | Сделать `SaveTo`/`LoadFrom` async, писать во временный файл, `File.Replace`. | `SimulationSession.cs` |
| E5-C13 | Обновлять граф при переключении на вкладку «Граф». | `MainWindow.xaml.cs` |
| E5-C15 | Убрать лишние `using` и английский комментарий из `App.xaml.cs`; убрать пустой `<Application.Resources>`; уведомлять оба свойства `NpcRow` после клампа; вынести `RumorsOf` из цикла `RefreshGraph`. | `App.xaml`, `App.xaml.cs`, `NpcRow.cs`, `MainWindow.xaml.cs` |
| E4-K12 | Добавить `ArgumentNullException.ThrowIfNull` в оставшиеся публичные методы со ссылочными параметрами. | `DeepGraph`, `ConnectionLearning`, `GroupRelations`, `SocialDynamicsEngine` |

---

## Шаг 2. Этап 6 — модель в интерфейсе

| ID | Что сделать | Ключевые файлы |
|---|---|---|
| E6-W6 | Attitude к NPC — read-only из Liking; добавить таблицу «Начальные отношения» через `SetInitialRelation`. | `AttitudeRow.cs`, `MainWindow.xaml`, `MainWindow.xaml.cs` |
| E6-W7 | В комбобоксе агента добавить `NoAgent`/`UnknownAgent` (и для слухов-действий). | `MainWindow.xaml`, `MainWindow.xaml.cs`, `EventRow.cs` |
| E6-W8 | Заменить колонку `Dc` на «Статус» + «Уверенность»; расширить `EventSnapshot`. | `EventRow.cs`, `MainWindow.xaml`, `Persistence/SnapshotMapper` |
| E6-W9 | Реализовать `SampleEmotions(int pointCount)` через `AdvanceTo` на регулярной сетке. | `SimulationSession.cs`, `MainWindow.xaml.cs` |
| E6-W10 | Добавить тип шага «Событие/Наблюдение/Передача информации»; реализовать `StepSnapshot`. | `EventRow.cs`, `SimulationSessionTypes.cs`, `MainWindow.xaml`, `Persistence/SnapshotMapper` |
| E6-W11 | `RelayRumor_Click` заменить на `RelayAndPerceive`; показывать исходную/итоговую уверенность. | `MainWindow.xaml.cs` |
| E6-W12 | Различать стили indirect-рёбер ActionKnowledge vs SocialRelation; искать certainty точно по паре+тип; предварительный словарь. | `MainWindow.xaml.cs` |

---

## Шаг 3. Этап 7 — тесты

| ID | Что сделать | Ключевые файлы |
|---|---|---|
| E7-T2.3 | Добавить `Graph_ScalesLinearlyWithEdges` (1000 узлов, 10 000 рёбер). | `RelationshipCore.Tests/Graphs/GraphPerformanceTests.cs` |
| E7-T3 | Перенести логику из `MainWindowTests` в `SessionTests`; убрать `GetPrivateField`/`InvokePrivate`/`SetPrivateField` где возможно. | `SessionTests.cs`, `MainWindowTests.cs` |
| E7-T4 | Добавить недостающие WPF-тесты: decay графика, observation, information transfer, NoAgent, `TryPerceive` без исключений. | `SessionTests.cs`, `MainWindowTests.cs` |

---

## Шаг 4. Этап 8 — документация

| ID | Что сделать | Ключевые файлы |
|---|---|---|
| E5-D1 | Создать `docs/adr/` с ADR-001..ADR-007. Убрать из XML-комментариев ссылки на `CLAUDE.md`, `TASK_fixes_round*.md`, «Этап 4», «раунд правок 2». | `docs/adr/`, весь `RelationshipCore` |
| E5-D2 | Переписать `README.md`: актуальный статус, соответствие источникам, что упрощено (ADR-007), как собрать и воспроизвести сценарии. | `README.md` |

---

## Шаг 5. Финальная проверка

1. `dotnet build RelationshipCore.slnx`
2. `dotnet test RelationshipCore.slnx --no-build`
3. Проверить checklist: `.zcode/plans/checklist-TASK_fixes_round3.md`
4. Проверить отсутствие ссылок на внутренние документы в коде.
5. Проверить `SnapshotMapper.CurrentVersion` и round-trip всех предыдущих версий.
