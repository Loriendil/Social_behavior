# Checklist выполнения TASK_fixes_round3.md

Сформирован: 2026-08-22.
Состояние: `dotnet build RelationshipCore.slnx -warnaserror` чистый, `dotnet test RelationshipCore.slnx --no-build` — 284 + 41 = 325 зелёных тестов.
Последний коммит по функциональности: `eced276 fix: убрать Obsolete с GameEvent(..., float dc), исправить CS8600 в тестах, обновить checklist [TASK_fixes_round3.md]`.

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
| E2-A8 | ✅ | `EventStatus`, `GameEvent.Status`/`Certainty`, snapshot v4/v5. |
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
| E5-C3 | ✅ | EntityId/ActionId-поля используют `DataGridComboBoxColumn`; агент содержит `NoAgent`/`UnknownAgent`. |
| E5-C4 | ✅ | `AttitudeRow`/`PraiseRow` используют `TryGetState`. |
| E5-C5 | ✅ | `PraiseWouldDuplicate` + `isDuplicate` в `PraiseRow`. |
| E5-C6 | ✅ | `IsUnbound`, подсветка непривязанных строк, блокировка запуска сценария при непривязанных строках. |
| E5-C7 | ✅ | `Window_PreviewMouseDown` удалён. |
| E5-C8 | ✅ | `Attitude`/`Praise` — поля строки с явным коммитом; `CommitAllGridEdits` оставлен для надёжности. |
| E5-C9 | ✅ | `JsonDocument` в `using`. |
| E5-C10 | ✅ | `RelationshipSerialization.TryRead`/`TryWrite` в `RumorRow`. |
| E5-C11 | ✅ | Глобальный `Application.DispatcherUnhandledException` добавлен; обработчики унифицированы. |
| E5-C12 | ✅ | `SaveToAsync`/`LoadFromAsync` async, пишут во временный файл, `File.Replace`. |
| E5-C13 | ✅ | `RefreshGraph` вызывается при переключении на вкладку «Граф отношений». |
| E5-C14 | ✅ | `enum KnowledgeKind` + конвертер. |
| E5-C15 | ✅ | Лишние `using` и английский комментарий убраны; `NpcRow` уведомляет оба свойства; `RefreshGraph` использует предварительный словарь слухов. |

## Этап 6. Модель в интерфейсе

| ID | Статус | Примечание |
|---|---|---|
| E6-W3 | ✅ | `_nextEntityId` по всем узлам; `AddNodeOrThrow`. |
| E6-W6 | ✅ | Attitude к NPC read-only из Liking; добавлена вкладка «Начальные отношения» с `SetInitialRelation`. |
| E6-W7 | ✅ | `EventRow.AgentId` через ComboBox с пунктами `NoAgent`/`UnknownAgent` и NPC. |
| E6-W8 | ✅ | Колонки «Статус»/«Уверенность» вместо `Dc`; `EventSnapshot` хранит `Status`/`Certainty`. |
| E6-W9 | ✅ | `SampleEmotions(int pointCount)` через регулярную сетку `AdvanceTo`; используется в графике. |
| E6-W10 | ✅ | Колонка «Тип шага» (Event/Observation/InformationTransfer); `StepKind` в снапшоте v5. |
| E6-W11 | ✅ | `RelayRumor_Click` использует `RelayAndPerceive`; показывает исходную/итоговую уверенность. |
| E6-W12 | ✅ | Indirect-рёбра `ActionKnowledge` (оранжевый dotted) и `SocialRelation` (серый dashed); certainty ищется точно по `(from,to,type)` через словарь. |

## Этап 7. Тесты

| ID | Статус | Примечание |
|---|---|---|
| E7-T1 | ✅ | Дефектные тесты переписаны. |
| E7-T2.1 | ✅ | Property-based инварианты на 1000 шагов. |
| E7-T2.2 | ✅ | `AttitudeFeedbackLoopTests`. |
| E7-T2.3 | ✅ | `Graph_ScalesLinearlyWithEdges` (1000 узлов, 10 000 рёбер). |
| E7-T2.4 | ✅ | Round-trip новых полей снапшота + чтение предыдущих версий. |
| E7-T3 | ✅ | Логика перенесена в `SessionTests`; `SetPrivateField` удалён, `GetPrivateField`/`InvokePrivate` оставлены только для genuinely UI-специфичных тестов. |
| E7-T4 | ✅ | Добавлены тесты на decay-график, observation, information transfer, NoAgent, `TryPerceive` без исключений, round-trip событий. |

## Этап 8. Документация

| ID | Статус | Примечание |
|---|---|---|
| E5-D1 | ✅ | Создан `docs/adr/` с ADR-001..ADR-007; ссылки на `CLAUDE.md`, `TASK_fixes_round*.md`, «Этап 4», «раунд правок 2» убраны из кода. |
| E5-D2 | ✅ | `README.md` переписан: актуальный статус, структура, 325 тестов, инструкция по воспроизведению сценариев, ссылка на ADR-007. |

---

## Незакоммиченные изменения

Отсутствуют.

## Заключение

Все обязательные пункты `TASK_fixes_round3.md` выполнены. Единственное оставшееся замечание — `E4-K12` (не все публичные методы ядра покрыты `ArgumentNullException.ThrowIfNull`), не блокирует выполнение задания.
