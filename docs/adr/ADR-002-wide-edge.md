# ADR-002: WideEdge — параллельные relationship разных типов

## Контекст

Между одной парой сущностей может сосуществовать несколько семантически разных отношений: структурное (MEMBER, LOCATION) и динамическое (`SocialRelation`). Перезапись одного другим приводит к потере информации.

## Решение

`DeepGraph.AddEdge` перезаписывает ребро только если у существующего ребра тот же рантайм-тип `IRelationship`. Ребро с другим типом добавляется параллельно.

## Последствия

- Поиск рёбер типизирован: `GetEdge<T>`.
- Узел может хранить одновременно `SocialRelation` и `ActionKnowledge` к одной и той же паре (косвенные знания).
- Расширение (TASK_implementation_state_integrity_rev1.md, §6): типы, реализующие
  `IKnowledgeIdentity`, имеют идентичность шире рантайм-типа — upsert по ключу знания
  (`SameKnowledge`), поэтому два `ActionKnowledge` о разных действиях одной пары сосуществуют.
  Типы без `IKnowledgeIdentity` (`SocialRelation`, `MemberRelationship`) ведут себя как прежде.
  Однозначный доступ к таким рёбрам — `GetNodeEdge(owner, from, to, relationship)`.
