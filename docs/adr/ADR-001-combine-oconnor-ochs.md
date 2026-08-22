# ADR-001: Объединение графа O'Connor и динамики Ochs

## Контекст

Две работы решают смежные, но разные задачи:
- O'Connor (2015) предлагает граф отношений между сущностями (RelationshipGraph).
- Ochs et al. (2009) предлагают динамику эмоций и социальных отношений NPC.

## Решение

Использовать граф O'Connor как хранилище и API, а модель Ochs как правила обновления значений на рёбрах графа. Ребро графа несёт объект `SocialRelation` (liking, dominance, familiarity, solidarity) из статьи Ochs.

## Последствия

- `RelationshipCore.Graphs` отвечает за структуру и поиск рёбер.
- `RelationshipCore.Dynamics` содержит чистые формулы Ochs.
- `RelationshipCore.Simulation` связывает оба слоя через `SocialDynamicsEngine`.
