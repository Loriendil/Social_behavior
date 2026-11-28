# RelationshipCore

[English](README.md) · [Русская версия](README.ru.md)

RelationshipCore is a C# / .NET 10 library for modeling NPC emotions and social relationships in games. The repository also includes **RelationshipSimulator**, a Windows WPF application for building scenarios, running them, and inspecting the resulting emotions and relationships.

The project is a research prototype. It combines three complementary sources:

1. **O'Connor, “A Relationship Model for Believable Social Dynamics of Characters in Games”** (MSc dissertation, Trinity College Dublin, 2015; [author's code on GitHub](https://github.com/pandaboy/RelationshipGraph)) — the **RelationshipGraph** approach: a directed graph of entities, direct and indirect edges, and knowledge propagation.
2. **Ochs, Sabouret, Corruble, “Simulation of the Dynamics of Nonplayer Characters' Emotions and Social Relations in Games”** (IEEE TCIAIG, 2009) — event appraisal, emotion dynamics, personality modulation, and updates to social relationships.
3. **Ortony, Clore, Collins, “The Cognitive Structure of Emotions”, 2nd ed. (2022)** — the canonical **OCC-2e** emotion taxonomy and terminology.

O'Connor's graph provides storage and structural APIs; Ochs' model drives changes on its edges; OCC-2e supplies the emotion names and the full target taxonomy. A relationship is not a fixed label such as `FRIEND`: it is a numeric `SocialRelation` value attached to a directed edge.

## Features

- **Directed, asymmetric relationships.** The relation from A to B is independent of the relation from B to A.
- **Four-dimensional social state.** Each `SocialRelation` contains `Liking`, `Dominance`, `Familiarity`, and `Solidarity`.
- **Direct and indirect edges.** The graph can hold both directly established relationships and learned knowledge about other entities.
- **Event-driven emotion dynamics.** Occurred, prospective, and disconfirmed events are appraised using objective action effects, subjective attitudes, and action praise.
- **Personality modulation.** The implemented personality model uses `Extraversion` and `Neuroticism`.
- **Emotion decay and activation gating.** Emotional state persists, decays over time, and is updated through a staged processing pipeline.
- **Observations, information transfer, and rumors.** Characters can acquire and relay knowledge; rumor certainty and trust affect acceptance.
- **Scenario editor and visualization.** The WPF simulator provides tables for scenario input, emotion plots, and a relationship graph view.
- **JSON snapshots.** Simulation state and scenario steps can be saved and restored.

### Social relation dimensions

| Dimension | Range | Meaning |
|---|---:|---|
| `Liking` | [-1, 1] | Dispositional liking of the target; not the OCC emotion `Affection` |
| `Dominance` | [-1, 1] | Power of the source over the target; not the PAD dimension of the same name |
| `Familiarity` | [0, 1] | Relational familiarity, including the confidentiality of shared information |
| `Solidarity` | [0, 1] | Perceived social closeness and support |

## OCC-2e implementation status

`EmotionKind` and `EmotionVector` represent all **24 OCC-2e leaf emotion types**. This does **not** mean that triggers for all 24 types are already implemented.

| Status | Types |
|---|---|
| **10 primary types computed by the current appraisal rules** | `Joy`, `Distress`, `Hope`, `Fear`, `Relief`, `Disappointment`, `Pride`, `SelfReproach`, `Admiration`, `Reproach` |
| **4 compound types computed from their parents** | `Gratitude`, `Anger`, `SelfSatisfaction`, `SelfAnger` |
| **10 reserved types without triggers yet** | `Gratification`, `FearsConfirmed`, `HappyFor`, `SorryFor`, `Resentment`, `Schadenfreude`, `Affection`, `Enmity`, `Appreciation`, `Distaste` |

The reserved types remain zero until their respective OCC branches are implemented. In particular, OCC-2e `Gratification` is the confirmation of an expected desirable event; the Pride + Joy compound is named `SelfSatisfaction`.

The current processing pipeline is:

```text
ComputeStimulus → Modulate → AddCompounds → GateActivation → Merge
```

The resulting emotions can then update the appropriate directed social relation.

## Project structure

```text
RelationshipCore/
├── Interfaces/         — INode, IEdge, IRelationship contracts
├── Nodes/              — graph nodes
├── Edges/              — Edge and HistoryEdge
├── Graphs/             — Graph and DeepGraph (direct/indirect edges)
├── Dynamics/           — EmotionVector, Personality, GameEvent, SocialRelation,
│                         action dictionary, appraisal, and knowledge types
├── Dynamics/Rules/     — emotion, personality, decay, and social-relation rules
├── Learning/           — knowledge items, connection learning, and rumors
├── Groups/             — group membership and inherited group relations
├── Persistence/        — versioned JSON snapshots
└── Simulation/         — SocialDynamicsEngine orchestration

RelationshipCore.Tests/      — xUnit tests for the core library
RelationshipSimulator/       — WPF scenario editor and visualization
RelationshipSimulator.Tests/ — xUnit tests for simulator sessions and WPF behavior
```

## Requirements

- **.NET 10 SDK**
- **Windows** for RelationshipSimulator and for building the complete solution, because the simulator and its tests target `net10.0-windows`

The core library itself targets `net10.0`.

## Build and test

Run these commands from the repository root:

```powershell
dotnet build RelationshipCore.slnx
dotnet test RelationshipCore.slnx --no-build
```

The test command covers both `RelationshipCore.Tests` and `RelationshipSimulator.Tests`.

## Run the simulator

```powershell
dotnet run --project RelationshipSimulator
```

The simulator UI is currently in Russian. A typical workflow is:

1. **«Персонажи»** — add NPCs and set `Extraversion` and `Neuroticism`.
2. **«Словарь действий»** — define actions and their objective effects.
3. **«Субъективные оценки»** — configure attitudes toward entities and praise for actions.
4. **«Начальные отношения»** — configure the initial directed relationships between characters.
5. **«Сценарий»** — add event, observation, or information-transfer steps and set their time, status, and certainty where applicable.
6. Choose **«Запустить сценарий»** to reset the engine from the current tables and run the complete step list, or **«Продолжить с текущего состояния»** to run the list on top of the accumulated state.
7. Optionally use **«Слухи»** to seed knowledge and relay rumors between characters.
8. Inspect **«Графики эмоций»** for emotion plots and **«Граф отношений»** for the relationship visualization.

Use **«Файл → Сохранить симуляцию…»** and **«Файл → Загрузить симуляцию…»** to save and load a simulation.

### Snapshot compatibility

The current snapshot format version is **9**. The reader accepts versions **1–9** and applies the corresponding migration rules. Snapshots can include scenario steps as well as graph, NPC, action, knowledge, rumor, and emotion-threshold state.

## Current limitations and future directions

- The ten reserved OCC-2e types listed above do not yet have appraisal triggers.
- `Agreeableness`, a full Big Five personality model, and ALMA/PAD mood dynamics are not implemented.
- The simulator is a Windows-only research and prototyping tool, not a production-ready game middleware package.
- No claim is made that the computational model is a psychologically validated model of human behavior.

## Scientific background

1. **O'Connor, “A Relationship Model for Believable Social Dynamics of Characters in Games”** (Trinity College Dublin, 2015) — relationship graphs, indirect edges, and knowledge propagation. [Original author's code](https://github.com/pandaboy/RelationshipGraph). This thesis was the initial inspiration for the project.
2. **Ochs, Sabouret, Corruble, “Simulation of the Dynamics of Nonplayer Characters' Emotions and Social Relations in Games”** (IEEE TCIAIG, 2009) — emotion and social-relation dynamics, Eysenck personality traits, and reference scenarios.
3. **Ortony, Clore, Collins, “The Cognitive Structure of Emotions”, 2nd ed. (2022)** — the 24-type OCC-2e taxonomy, compound emotions, and the distinction between emotion potential and intensity.
4. **Steunebrink, Dastani, Meyer, “The OCC Model Revisited”** (KI 2009) — formalization and inheritance hierarchy of OCC.
5. **Gebhard, “ALMA — A Layered Model of Affect”** (AAMAS 2005) — PAD mood layers; background for a possible future mood stage.
6. **Chowanda et al., “ERiSA: Building Emotionally Realistic Social Game-Agent Companions”** (IVA 2014) and **“Computational Models of Emotion, Personality and Social Relationships for Interactions in Games”** (AAMAS 2016) — integrated emotion, personality, and social-relationship models for game agents.
7. **Osuna et al., “Development of Computational Models of Emotions: A Software Engineering Perspective”** (2020) — software-engineering methodology for computational emotion models.
8. **Mirza, “Development of an Emotion Engine for Games”** (master's thesis, TUM, 2021) — a survey of existing emotion engines.

Reference PDFs and O'Connor's original source code are not redistributed in this repository.

## License

The code is distributed under the [PolyForm Noncommercial 1.0.0](LICENSE.md) license. Noncommercial use is permitted under the license terms; commercial use requires a separate agreement with the copyright holder. See the license text for the authoritative terms.

© Kirill Krylov — [github.com/Loriendil](https://github.com/Loriendil)
