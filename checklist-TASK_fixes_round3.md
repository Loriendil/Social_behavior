# Checklist выполнения TASK_fixes_round3.md

Сформирован: 2026-08-22.
Состояние: `dotnet build` чистый, `dotnet test` — 283 + 36 = 319 зелёных тестов.
Последний коммит по функциональности: `d26f062 fix(simulator): _nextEntityId считается по всем узлам графа + AddNodeOrThrow [E6-W3]`.

## Легенда

- ✅ done — реализовано и покрыто тестами.
- ⚠️ partial — частично реализовано, есть замечания.
- ❌ not done — не реализовано.

---

## Этап 0. Тестовая инфраструктура

| ID | Статус | Примечание |
|---|---|---|
| E0-T1 | ✅ | `RunInSta` захватывает и пробрасывает исключения; тест `RunInSta_PropagatesAssertionFailure`. |
| E0-T2 | ✅ | `Debug.Assert` убраны, используются `Assert.NotNull`/`Assert.True`. |
| E0-T3 | ✅ | `TempFile : IDisposable` с `Path.GetRandomFileName()`. |
| E0-T4 | ✅ | `WindowHost : IDisposable` закрывает окно в `Dispose`. |

## Этап 1. Критические дефекты логики

| ID | Статус | Примечание |
|---|---|---|
| E1-A1 | ✅ | `IAttitudeSource`, `EngineAttitudeSource`, `SetInitialRelation`; тесты `AttitudeFeedbackLoopTests`. |
| E1-A2 | ✅ | `GameEvent.NoAgent`/`UnknownAgent`, `HasIdentifiedAgent`; `UpdateRelation` пропускается. |
| E1-B1 | ✅ | `RelationshipWeights.Trust` знакочувствителен; `LearnWithTrust` принимает `weight` и `trustOf`. |
| E1-B2 | ✅ | `item.Certainty` участвует в `receivedWeight`. |
| E1-B3 | ✅ | `ActionKnowledge` вес = 1; `Default` весовая функция; замена по паре+тип. |
| E1-W2 | ✅ | `SocialDynamicsEngine.RemoveNpc`, `ActionDictionary.Remove`; каскад в UI. |
| E1-W4 | ✅ | `RunScenario_Click` всегда сбрасывает; добавлен `ContinueScenario_Click`. |

## Этап 2. Полнота модели

| ID | Статус | Примечание |
|---|---|---|
| E2-A3 | ✅ | `TransferInformation`, `MaxDisclosureLevel`; тест `BurglarInterrogation_ConfessionThreshold`. |
| E2-A4 | ✅ | `NpcState.ExpressionFilter`, `ExpressionFilters.Suppress`/`Mask`; `ObserveExpression` использует `ExpressedEmotions`. |
| E2-A5 | ✅ | `EmotionThresholds`, `VisibleEmotions`, `IsOverwhelmed`, `EmotionVector.Gate`; snapshot v3. |
| E2-A6 | ✅ | XML-комментарии + тест `PrideAndShame_NeverReachSocialUpdate_ByConstruction`. |
| E2-A7 | ✅ | Praise ветка масштабируется на `evt.Certainty`. |
| E2-A8 | ✅ | `EventStatus`, `GameEvent.Status`/`Certainty`, snapshot v4. |
| E2-A9 | ✅ | `SocialRoleTable.Resolve`/`ApplyTo` с `localUniverse`. |
| E2-A10 | ✅ | `NpcState.LastEmotionCauseId`, корректное правило конгруэнтности. |
| E2-B4 | ✅ | `KnowledgeSource`, `MemberBelief` по умолчанию. |
| E2-B5 | ✅ | `Learn` всегда копирует ребро. |
| E2-B6 | ✅ | Замена слуха по паре+тип, валидация `RelayRumor`, `MaxRumorsPerNpc`. |

## Этап 3. Недостающее API ядра

| ID | Статус | Примечание |
|---|---|---|
| E3-API1 | ✅ | `TryGetState`. |
| E3-API2 | ✅ | `AdvanceTo`. |
| E3-API3 | ✅ | `RemoveNpc` + `ActionDictionary.Remove`. |
| E3-API4 | ✅ | `TryPerceive`. |
| E3-API5 | ✅ | `RelayAndPerceive`. |
| E3-API6 | ✅ | `RelationshipSerialization.TryRead`. |
| E3-API7 | ✅ | `SetInitialRelation`. |
| E3-API8 | ✅ | `RegisteredNpcIds`. |

## Этап 4. Качество кода ядра

| ID | Статус | Примечание |
|---|---|---|
| E4-P1 | ✅ | `EmotionVector.Count`/`AllKinds`, циклы по `Count`. |
| E4-P2 | ✅ | `EmotionVector.Builder`, `FromBuffer`. |
| E4-P3 | ✅ | `GetNpcsOrdered`/`GetAllRumors` вместо свойств, `RegisteredNpcIds`. |
| E4-P4 | ✅ | `GetDirectEdges`/`GetIndirectEdges` возвращают `IEnumerable<IEdge>`. |
| E4-P5 | ✅ | Кэш `JsonSerializerOptions`, singleton `Default` реестра. |
| E4-K1 | ✅ | `EmotionVector` — `IEquatable`, `ApproximatelyEquals`. |
| E4-K2 | ✅ | `SocialRelation` — `IEquatable`, `Matches` с epsilon. |
| E4-K3 | ✅ | `DecayRules.Decay` клампит отрицательный `deltaTime`. |
| E4-K4 | ✅ | `RemoveEdge`/`RemoveEdges` по `(from,to,type)`. |
| E4-K5 | ✅ | `AddNode` возвращает `bool`, `AddNodeOrThrow`. |
| E4-K6 | ✅ | Единая политика неявной регистрации узла; XML-комментарии. |
| E4-K7 | ✅ | `HistoryEdge.MaxHistory` с вытеснением. |
| E4-K8 | ✅ | `SimulationSnapshot.Rumors`/`Events` — nullable. |
| E4-K9 | ✅ | `ActionKnowledge.ActionValue`; `ToEvent(float dc)`. |
| E4-K10 | ✅ | `IActionCarrying.ToEvent(float dc)` без `time`. |
| E4-K11 | ✅ | `MaxSocialRelationWeight` удалена. |
| E4-K12 | ⚠️ | Кламп `RumorParameters`, `SocialRoleTable` нормализует роли, часть `null`-проверок есть. Не все публичные методы со ссылочными параметрами покрыты `ThrowIfNull`. |
| E4-K13 | ✅ | `Edge` sealed, лишние `using` убраны, guard пустой истории. |

## Этап 5. Качество кода WPF

| ID | Статус | Примечание |
|---|---|---|
| E5-W1 | ✅ | `SimulationSession` вынесен; `MainWindow` — тонкий слой. |
| E5-W5 | ✅ | `LoadFrom` транзакционный. |
| E5-C1 | ✅ | `FloatConverter` возвращает `UnsetValue`, `sealed`, nullable. |
| E5-C2 | ✅ | Убраны `StringFormat`/`ValidatesOnExceptions` в биндингах с `FloatConverter`. |
| E5-C3 | ❌ | EntityId-поля остались `DataGridTextColumn`; требуются `DataGridComboBoxColumn` + служебные пункты агента. |
| E5-C4 | ✅ | `AttitudeRow`/`PraiseRow` используют `TryGetState`. |
| E5-C5 | ✅ | `PraiseWouldDuplicate` + `isDuplicate` в `PraiseRow`. |
| E5-C6 | ❌ | Отрицательный `placeholderTarget` остался; нет `IsUnbound` и блокировки запуска. |
| E5-C7 | ✅ | `Window_PreviewMouseDown` удалён. |
| E5-C8 | ⚠️ | `CrossFieldGrid_CellEditEnding` и `CommitAllGridEdits` остались; `Attitude`/`Praise` всё ещё читают движок. |
| E5-C9 | ✅ | `JsonDocument` в `using`. |
| E5-C10 | ✅ | `RelationshipSerialization.TryRead`/`TryWrite` в `RumorRow`. |
| E5-C11 | ⚠️ | Обработчики ловят разные исключения; глобального `DispatcherUnhandledException` нет. |
| E5-C12 | ❌ | `SaveTo`/`LoadFrom` синхронные, без временного файла и `File.Replace`. |
| E5-C13 | ⚠️ | `RefreshGraph` вызывается после прогона, но не при переключении на вкладку графа. |
| E5-C14 | ✅ | `enum KnowledgeKind` + конвертер. |
| E5-C15 | ⚠️ | Лишние `using` и английский комментарий в `App.xaml.cs`; пустой `<Application.Resources>`; `NpcRow` не уведомляет оба свойства; `RefreshGraph` вызывает `RumorsOf` в цикле. |

## Этап 6. Модель в интерфейсе

| ID | Статус | Примечание |
|---|---|---|
| E6-W3 | ✅ | `_nextEntityId` по всем узлам; `AddNodeOrThrow`. |
| E6-W6 | ❌ | Attitude к NPC не read-only, нет колонки «источник», нет таблицы начальных отношений. |
| E6-W7 | ❌ | `EventRow.AgentId` — текст; нет пунктов `NoAgent`/`UnknownAgent`. |
| E6-W8 | ❌ | `EventRow.Dc` — текст; нет колонок «Статус»/«Уверенность». |
| E6-W9 | ❌ | `SampleEmotions()` возвращает сырые семплы; нет сетки по `AdvanceTo`. |
| E6-W10 | ❌ | Нет вкладки/таблицы «Взаимодействия», `EventRow` не имеет типа шага. |
| E6-W11 | ❌ | `RelayRumor_Click` вручную делает `ForRelay + PerceiveRumor`; не использует `RelayAndPerceive`. |
| E6-W12 | ❌ | Indirect-рёбра рисуются одним стилем; `FirstOrDefault` по типу; нет предварительного словаря. |

## Этап 7. Тесты

| ID | Статус | Примечание |
|---|---|---|
| E7-T1 | ✅ | Дефектные тесты переписаны. |
| E7-T2.1 | ✅ | Property-based инварианты на 1000 шагов. |
| E7-T2.2 | ✅ | `AttitudeFeedbackLoopTests`. |
| E7-T2.3 | ❌ | Нагрузочный тест `Graph_ScalesLinearlyWithEdges` не добавлен. |
| E7-T2.4 | ✅ | Round-trip новых полей снапшота + чтение предыдущих версий. |
| E7-T3 | ⚠️ | `SessionTests` добавлены, но `MainWindowTests` всё ещё активно использует рефлексию (`GetPrivateField`, `InvokePrivate`). |
| E7-T4 | ⚠️ | Часть WPF-тестов есть; не хватает тестов на decay, observation, information transfer, NoAgent, `TryPerceive` без исключений. |

## Этап 8. Документация

| ID | Статус | Примечание |
|---|---|---|
| E5-D1 | ❌ | Каталог `docs/adr/` отсутствует; в коде остались ссылки на `CLAUDE.md`, `TASK_fixes_round*.md`, «Этап 4», «раунд правок 2». |
| E5-D2 | ❌ | `README.md` описывает устаревший статус (64 теста, «Этап 3 — следующий»). |

---

## Незакоммиченные изменения

На момент проверки в рабочей директории есть изменения по файлам:

- `RelationshipCore/Persistence/RelationshipSerialization.cs`
- `RelationshipSimulator.Tests/MainWindowTests.cs`
- `RelationshipSimulator.Tests/RumorRowTests.cs`
- `RelationshipSimulator/AttitudeRow.cs`
- `RelationshipSimulator/FloatConverter.cs`
- `RelationshipSimulator/MainWindow.xaml`
- `RelationshipSimulator/MainWindow.xaml.cs`
- `RelationshipSimulator/PraiseRow.cs`
- `RelationshipSimulator/RumorRow.cs`
- `RelationshipSimulator/SimulationSession.cs`

Рекомендуется либо закоммитить их как продолжение текущего задания, либо откатить, если они не относятся к `TASK_fixes_round3.md`.

## Рекомендуемый порядок доделки

1. **Разобрать незакоммиченные изменения** — commit или revert.
2. **Этап 5-C*** — UI-шлифовка: комбобоксы для ID (`E5-C3`), placeholder-логика (`E5-C6`), сохранение через временный файл (`E5-C12`), обновление графа при переключении вкладки (`E5-C13`), мелочи (`E5-C15`).
3. **Этап 6** — вывод модели в UI: статус события (`E6-W8`), NoAgent/UnknownAgent (`E6-W7`), attitude из liking (`E6-W6`), sampling графика (`E6-W9`), вкладка взаимодействий (`E6-W10`), `RelayAndPerceive` (`E6-W11`), визуализация indirect-рёбер (`E6-W12`).
4. **Этап 7** — недостающие тесты (`E7-T2.3`, `E7-T3` до конца, `E7-T4`).
5. **Этап 8** — ADR и README.
6. **E4-K12** — добить `ThrowIfNull` в оставшихся публичных методах, если критично.
