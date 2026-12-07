using System.IO;
using RelationshipCore.Dynamics;
using RelationshipCore.Groups;
using RelationshipCore.Learning;

namespace RelationshipCore.Persistence;

/// <summary>
/// Явная валидация снапшота (§10 TASK_implementation_state_integrity_rev1.md): структурная
/// целостность, дубли по ключам, согласованность ActionKnowledge с координатами ребра/слуха,
/// версионные ворота, конечность и диапазоны чисел. Вызывается из
/// <see cref="SnapshotJson.Deserialize(string)"/> и <see cref="SnapshotMapper.Restore"/> —
/// ДО создания или модификации восстановленного состояния. Любое нарушение — осмысленное
/// <see cref="InvalidDataException"/> с JSON-секцией, индексом записи и идентификаторами,
/// а не низкоуровневое NullReferenceException/LINQ-падение в глубине Restore.
/// </summary>
internal static class SnapshotValidator
{
    /// <summary>Версии 1–5 хранили 10 эмоций, версии 6+ — 24 (позиционный формат, ADR-016, И-3).</summary>
    private const int LegacyEmotionCount = 10;

    /// <summary>Проверяет снапшот; при нарушении бросает <see cref="InvalidDataException"/>.</summary>
    public static void Validate(SimulationSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        int version = snapshot.Version;

        // §10.1: обязательные секции не равны null (дефект: {"version":8} падал с NRE в Restore).
        if (snapshot.NodeIds is null)
        {
            throw Section("nodeIds", "обязательная секция отсутствует (null).");
        }

        if (snapshot.Edges is null)
        {
            throw Section("edges", "обязательная секция отсутствует (null).");
        }

        if (snapshot.Npcs is null)
        {
            throw Section("npcs", "обязательная секция отсутствует (null).");
        }

        if (snapshot.Actions is null)
        {
            throw Section("actions", "обязательная секция отсутствует (null).");
        }

        // §10.8: данные вопреки версионным воротам не исчезают молча — файл отклоняется.
        if (snapshot.Rumors is not null && version < 2)
        {
            throw Section("rumors", $"секция появилась в версии 2, но файл помечен версией {version}.");
        }

        if (snapshot.Events is not null && version < 2)
        {
            throw Section("events", $"секция появилась в версии 2, но файл помечен версией {version}.");
        }

        if (snapshot.Thresholds is not null && version < 3)
        {
            throw Section("thresholds", $"секция появилась в версии 3, но файл помечен версией {version}.");
        }

        // §10.8: поля версии 11 (TASK_cleanup_pre_stageC_rev1.md) в файле более ранней версии.
        if (snapshot.MaxRumorsPerNpc is not null && version < 11)
        {
            throw Section("maxRumorsPerNpc", $"поле появилось в версии 11, но файл помечен версией {version}.");
        }

        if (snapshot.MaxRumorsPerNpc is < 0)
        {
            throw Section("maxRumorsPerNpc", "лимит слухов не может быть отрицательным.");
        }

        // Подэтап S2 (ADR-021): секция ролевых ожиданий появилась в версии 14 — данные
        // вопреки воротам не исчезают молча. Проверки самой секции — ниже, после общих.
        if (snapshot.RoleExpectations is not null && version < 14)
        {
            throw Section("roleExpectations", $"секция появилась в версии 14, но файл помечен версией {version}.");
        }

        // §10.7: служебные идентификаторы недопустимы как реальные узлы (симметрично Capture).
        ValidateNodeIds(snapshot.NodeIds);

        var nodeIdSet = new HashSet<int>(snapshot.NodeIds);
        ValidateEdges(snapshot.Edges, version, nodeIdSet);
        ValidateNpcs(snapshot.Npcs, version);
        ValidateActions(snapshot.Actions);
        if (snapshot.Thresholds is not null)
        {
            ValidateThresholds(snapshot.Thresholds);
        }

        if (snapshot.Rumors is not null)
        {
            ValidateRumors(snapshot.Rumors, version);
        }

        if (snapshot.Events is not null)
        {
            ValidateEvents(snapshot.Events, version);
        }

        if (snapshot.RoleExpectations is not null)
        {
            ValidateRoleExpectations(snapshot.RoleExpectations);
        }
    }

    private static void ValidateNodeIds(IReadOnlyList<int> nodeIds)
    {
        var seen = new HashSet<int>();
        for (int i = 0; i < nodeIds.Count; i++)
        {
            int id = nodeIds[i];
            if (id is GameEvent.NoAgent or GameEvent.UnknownAgent)
            {
                throw Section("nodeIds", $"запись {i}: служебный идентификатор {id} (NoAgent/UnknownAgent) не может быть узлом графа.");
            }

            if (!seen.Add(id))
            {
                throw Section("nodeIds", $"запись {i}: дублирующийся идентификатор узла {id}.");
            }
        }
    }

    private static void ValidateEdges(IReadOnlyList<EdgeSnapshot> edges, int version, HashSet<int> nodeIdSet)
    {
        var seenKeys = new HashSet<(int OwnerId, KnowledgeKey Key)>();
        for (int i = 0; i < edges.Count; i++)
        {
            var edge = edges[i];
            string where = $"запись {i} (owner={edge.OwnerId}, from={edge.FromId}, to={edge.ToId})";

            if (edge.Relationships is null)
            {
                throw Section("edges", $"{where}: список relationships отсутствует (null).");
            }

            if (edge.Relationships.Count == 0)
            {
                throw Section("edges", $"{where}: список relationships пуст.");
            }

            // Ссылки на узлы проверяются до Restore: там тот же случай падал бы глубже.
            if (!nodeIdSet.Contains(edge.OwnerId) || !nodeIdSet.Contains(edge.FromId) || !nodeIdSet.Contains(edge.ToId))
            {
                throw Section("edges", $"{where}: ребро ссылается на узел, отсутствующий в nodeIds.");
            }

            if (!edge.IsHistory && edge.Relationships.Count != 1)
            {
                throw Section("edges", $"{where}: ребро без истории обязано содержать ровно один Relationship, получено {edge.Relationships.Count}.");
            }

            if (edge.MaxHistory is int maxHistory && maxHistory < edge.Relationships.Count)
            {
                throw Section("edges", $"{where}: maxHistory={maxHistory} меньше числа записей истории ({edge.Relationships.Count}).");
            }

            // §10.8: поля версии 9 в файле более ранней версии.
            if (version < 9 && (edge.Initial is not null || edge.MaxHistory is not null))
            {
                throw Section("edges", $"{where}: поля initial/maxHistory появились в версии 9, но файл помечен версией {version}.");
            }

            foreach (var relationship in edge.Relationships)
            {
                ValidateRelationship(relationship, "edges", where);
            }

            if (edge.Initial is not null)
            {
                ValidateRelationship(edge.Initial, "edges", $"{where}, поле initial");
            }

            // §10.3: согласованность факта действия с координатами ребра.
            ValidateActionKnowledgeCoordinates(edge.Relationships[0], edge.FromId, edge.ToId, "edges", where);

            // Подэтап S1 (ADR-020): субъективное убеждение о членстве появилось в версии 13 —
            // файлы v1–v12 с MembershipBelief в edges противоречат своей версии (по образцу
            // ворот merits версии 12; поле initial истории убеждением быть не может, но
            // проверяем и его — данные вопреки воротам не исчезают молча).
            if (version < 13 &&
                (edge.Relationships.Any(r => r is MembershipBelief) || edge.Initial is MembershipBelief))
            {
                throw Section("edges", $"{where}: MembershipBelief появился в версии 13, но файл помечен версией {version}.");
            }

            // §10.2: дубли рёбер по ключу знания (владелец + ключ) отклоняются; одно и то же
            // знание у РАЗНЫХ владельцев (косвенные рёбра) — не дубль.
            var key = (edge.OwnerId, EdgeKey(edge));
            if (!seenKeys.Add(key))
            {
                throw Section("edges", $"{where}: дублирующееся ребро с тем же ключом знания.");
            }
        }
    }

    private static void ValidateNpcs(IReadOnlyList<NpcSnapshot> npcs, int version)
    {
        var npcIds = npcs.Select(n => n.EntityId).ToHashSet();
        var seenIds = new HashSet<int>();
        for (int i = 0; i < npcs.Count; i++)
        {
            var npc = npcs[i];
            string where = $"запись {i} (entityId={npc.EntityId})";

            if (npc.EntityId is GameEvent.NoAgent or GameEvent.UnknownAgent)
            {
                throw Section("npcs", $"{where}: служебный идентификатор (NoAgent/UnknownAgent) не может быть NPC.");
            }

            if (!seenIds.Add(npc.EntityId))
            {
                throw Section("npcs", $"{where}: дублирующийся NPC.");
            }

            if (npc.Emotions is null)
            {
                throw Section("npcs", $"{where}: список emotions отсутствует (null).");
            }

            // §10.4: ровно 10 эмоций в версиях 1–5, ровно 24 в версиях 6+.
            int expectedEmotions = version < 6 ? LegacyEmotionCount : EmotionVector.Count;
            if (npc.Emotions.Count != expectedEmotions)
            {
                throw Section("npcs", $"{where}: для версии {version} ожидалось ровно {expectedEmotions} эмоций, получено {npc.Emotions.Count}.");
            }

            for (int e = 0; e < npc.Emotions.Count; e++)
            {
                ValidateUnit(npc.Emotions[e], "npcs", $"{where}, emotions[{e}]");
            }

            if (npc.EmotionCauses is not null)
            {
                if (version < 8)
                {
                    throw Section("npcs", $"{where}: поле emotionCauses появилось в версии 8, но файл помечен версией {version}.");
                }

                if (npc.EmotionCauses.Count != EmotionVector.Count)
                {
                    throw Section("npcs", $"{where}: ожидался массив из {EmotionVector.Count} причин эмоций, получено {npc.EmotionCauses.Count}.");
                }
            }

            // Ворота и структура фильтра выражения (версия 11).
            if (npc.ExpressionFilter is not null)
            {
                if (version < 11)
                {
                    throw Section("npcs", $"{where}: поле expressionFilter появилось в версии 11, но файл помечен версией {version}.");
                }

                ValidateExpressionFilter(npc.ExpressionFilter, where);
            }

            // Подэтап S2 (ADR-021): социальные роли — ворота версии 14, null-элементы,
            // пустые/пробельные строки и case-insensitive дубли («Police» vs «police »).
            if (npc.Roles is not null)
            {
                if (version < 14)
                {
                    throw Section("npcs", $"{where}: поле roles появилось в версии 14, но файл помечен версией {version}.");
                }

                var roleKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int r = 0; r < npc.Roles.Count; r++)
                {
                    var role = npc.Roles[r];
                    if (role is null)
                    {
                        throw Section("npcs", $"{where}, roles[{r}]: null-элемент списка ролей.");
                    }

                    if (role.Trim().Length == 0)
                    {
                        throw Section("npcs", $"{where}, roles[{r}]: пустая или пробельная роль.");
                    }

                    // Дубликат — по НОРМАЛИЗОВАННОЙ роли (Trim + регистронезависимо):
                    // «Police» и «police » — одна роль (спецификация S2 §4.2), как и в
                    // NpcState.AddRole; иначе Restore тихо схлопнул бы их в одну.
                    if (!roleKeys.Add(role.Trim()))
                    {
                        throw Section("npcs", $"{where}, roles[{r}]: дублирующаяся роль «{role}» (сравнение регистронезависимое).");
                    }
                }
            }

            // Этап C (ADR-019): фоновая заслуженность — ворота версии 12, дубли, спец-id, диапазоны.
            if (npc.Merits is not null)
            {
                if (version < 12)
                {
                    throw Section("npcs", $"{where}: поле merits появилось в версии 12, но файл помечен версией {version}.");
                }

                var meritKeys = new HashSet<int>();
                for (int m = 0; m < npc.Merits.Count; m++)
                {
                    var merit = npc.Merits[m];
                    if (merit.TargetEntityId is GameEvent.NoAgent or GameEvent.UnknownAgent)
                    {
                        throw Section("npcs", $"{where}, merits[{m}]: служебный идентификатор {merit.TargetEntityId} (NoAgent/UnknownAgent) не может быть целью Merit.");
                    }

                    if (!meritKeys.Add(merit.TargetEntityId))
                    {
                        throw Section("npcs", $"{where}, merits[{m}]: дублирующийся targetEntityId={merit.TargetEntityId}.");
                    }

                    ValidateSigned(merit.Value, "npcs", $"{where}, merits[{m}] (targetEntityId={merit.TargetEntityId})");
                }

                // Принадлежность проверяем после дублей/диапазона, чтобы не маскировать
                // более конкретную ошибку в уже записанных данных.
                foreach (var merit in npc.Merits)
                {
                    if (!npcIds.Contains(merit.TargetEntityId))
                    {
                        throw Section("npcs", $"{where}: цель Merit {merit.TargetEntityId} не является зарегистрированным NPC.");
                    }
                }
            }

            ValidateSigned(npc.Extraversion, "npcs", $"{where}, поле extraversion");
            ValidateSigned(npc.Neuroticism, "npcs", $"{where}, поле neuroticism");
            ValidateFinite(npc.LastUpdateTime, "npcs", $"{where}, поле lastUpdateTime");

            if (npc.Attitudes is null)
            {
                throw Section("npcs", $"{where}: список attitudes отсутствует (null).");
            }

            if (npc.Praises is null)
            {
                throw Section("npcs", $"{where}: список praises отсутствует (null).");
            }

            var attitudeKeys = new HashSet<int>();
            for (int a = 0; a < npc.Attitudes.Count; a++)
            {
                var attitude = npc.Attitudes[a];
                if (!attitudeKeys.Add(attitude.TargetEntityId))
                {
                    throw Section("npcs", $"{where}, attitudes[{a}]: дублирующийся targetEntityId={attitude.TargetEntityId}.");
                }

                ValidateSigned(attitude.Value, "npcs", $"{where}, attitudes[{a}] (targetEntityId={attitude.TargetEntityId})");
            }

            var praiseKeys = new HashSet<int>();
            for (int p = 0; p < npc.Praises.Count; p++)
            {
                var praise = npc.Praises[p];
                if (!praiseKeys.Add(praise.ActionId))
                {
                    throw Section("npcs", $"{where}, praises[{p}]: дублирующийся actionId={praise.ActionId}.");
                }

                ValidateSigned(praise.Value, "npcs", $"{where}, praises[{p}] (actionId={praise.ActionId})");
            }
        }
    }

    private static void ValidateActions(IReadOnlyList<ActionSnapshot> actions)
    {
        var seenIds = new HashSet<int>();
        for (int i = 0; i < actions.Count; i++)
        {
            var action = actions[i];
            if (!seenIds.Add(action.ActionId))
            {
                throw Section("actions", $"запись {i}: дублирующийся actionId={action.ActionId}.");
            }

            ValidateSigned(action.Effect, "actions", $"запись {i} (actionId={action.ActionId}), поле effect");
        }
    }

    private static void ValidateThresholds(EmotionThresholds thresholds)
    {
        ValidateUnit(thresholds.Activation, "thresholds", "поле activation");
        ValidateUnit(thresholds.Saturation, "thresholds", "поле saturation");
    }

    private static void ValidateRumors(IReadOnlyList<RumorSnapshot> rumors, int version)
    {
        var seenKeys = new HashSet<(int OwnerId, KnowledgeKey Key)>();
        for (int i = 0; i < rumors.Count; i++)
        {
            var rumor = rumors[i];
            string where = $"запись {i} (owner={rumor.OwnerId}, from={rumor.FromId}, to={rumor.ToId})";

            if (rumor.Relationship is null)
            {
                throw Section("rumors", $"{where}: relationship отсутствует (null).");
            }

            ValidateRelationship(rumor.Relationship, "rumors", where);
            ValidateActionKnowledgeCoordinates(rumor.Relationship, rumor.FromId, rumor.ToId, "rumors", where);
            ValidateUnit(rumor.Certainty, "rumors", $"{where}, поле certainty");
            ValidateFinite(rumor.Time, "rumors", $"{where}, поле time");

            var key = (rumor.OwnerId, RumorKey(rumor));
            if (!seenKeys.Add(key))
            {
                throw Section("rumors", $"{where}: дублирующийся слух с тем же ключом знания.");
            }

            // Подэтап S1 (ADR-020): ворота версии 13 для убеждений о членстве; участники
            // убеждения (субъект и группа) — не служебные идентификаторы (для рёбер это
            // покрывает ValidateNodeIds; слухи узлами не адресуются — проверяем здесь).
            if (rumor.Relationship is MembershipBelief)
            {
                if (version < 13)
                {
                    throw Section("rumors", $"{where}: MembershipBelief появился в версии 13, но файл помечен версией {version}.");
                }

                if (rumor.FromId is GameEvent.NoAgent or GameEvent.UnknownAgent ||
                    rumor.ToId is GameEvent.NoAgent or GameEvent.UnknownAgent)
                {
                    throw Section("rumors", $"{where}: служебный идентификатор (NoAgent/UnknownAgent) не может быть участником MembershipBelief.");
                }
            }
        }
    }

    private static void ValidateEvents(IReadOnlyList<EventSnapshot> events, int version)
    {
        for (int i = 0; i < events.Count; i++)
        {
            var evt = events[i];
            string where = $"запись {i} (perceiver={evt.PerceiverId}, agent={evt.AgentId}, patient={evt.PatientId}, time={evt.Time})";

            // Неизвестные значения enum — явная ошибка (C3 аудита).
            if (!Enum.IsDefined(evt.Kind))
            {
                throw Section("events", $"{where}: неизвестный тип шага kind={(int)evt.Kind}.");
            }

            if (!Enum.IsDefined(evt.Status))
            {
                throw Section("events", $"{where}: неизвестный статус события status={(int)evt.Status}.");
            }

            ValidateFinite(evt.Time, "events", $"{where}, поле time");
            if (evt.Time < 0f)
            {
                throw Section("events", $"{where}: время {evt.Time} отрицательно.");
            }

            ValidateFinite(evt.Dc, "events", $"{where}, поле dc");
            ValidateFinite(evt.Certainty, "events", $"{where}, поле certainty");

            // §10.6: свершившееся событие с нулевой уверенностью противоречит контракту GameEvent.
            // Ограничение — только для StepKind.Event: у InformationTransfer в Certainty хранится
            // конфиденциальность (0 — публичная информация, валидна), у Observation/ObjectPerception
            // поле Certainty игнорируется.
            if (evt.Kind == StepKind.Event && evt.Status == EventStatus.Occurred && evt.Certainty <= 0f)
            {
                throw Section("events", $"{where}: статус Occurred требует certainty > 0, получено {evt.Certainty} (ноль — это Disconfirmed).");
            }

            if (evt.Certainty is < 0f or > 1f)
            {
                throw Section("events", $"{where}: certainty {evt.Certainty} вне [0,1].");
            }

            // §10.8: поля, появившиеся в версиях 4 (status/certainty) и 5 (kind).
            if (version < 4 && (evt.Status != EventStatus.Occurred || evt.Certainty != 1f))
            {
                throw Section("events", $"{where}: поля status/certainty появились в версии 4, но файл помечен версией {version}.");
            }

            if (version < 5 && evt.Kind != StepKind.Event)
            {
                throw Section("events", $"{where}: поле kind появилось в версии 5, но файл помечен версией {version}.");
            }

            // Этап B (ADR-018): шаг ObjectPerception появился в версии 10 — снапшоты 1–9 с таким
            // шагом противоречат своей версии и не читаются молча (по образцу ворот kind выше).
            if (version < 10 && evt.Kind == StepKind.ObjectPerception)
            {
                throw Section("events", $"{where}: шаг ObjectPerception (ветвь Attraction) появился в версии 10, но файл помечен версией {version}.");
            }

            // Этап C (ADR-019): контекстные переопределения появились в версии 12 и допустимы
            // только у шага события — данные вопреки воротам или типу шага не исчезают молча.
            if (version < 12 && (evt.Deservingness is not null || evt.PresumedDesirabilityForOther is not null))
            {
                throw Section("events", $"{where}: поля deservingness/presumedDesirabilityForOther появились в версии 12, но файл помечен версией {version}.");
            }

            if (evt.Kind != StepKind.Event && (evt.Deservingness is not null || evt.PresumedDesirabilityForOther is not null))
            {
                throw Section("events", $"{where}: контекстные переопределения допустимы только у шага Event, но шаг имеет kind={evt.Kind}.");
            }

            if (evt.Deservingness is { } deservingness)
            {
                ValidateSigned(deservingness, "events", $"{where}, поле deservingness");
            }

            if (evt.PresumedDesirabilityForOther is { } presumed)
            {
                ValidateSigned(presumed, "events", $"{where}, поле presumedDesirabilityForOther");
            }

            // Подэтап S2 (ADR-021): контекстная роль агента появилась в версии 14,
            // допустима только у шага события; пустая/пробельная строка — ошибка данных
            // (отсутствие роли кодируется null, а не пустой строкой).
            if (version < 14 && evt.ActiveAgentRole is not null)
            {
                throw Section("events", $"{where}: поле activeAgentRole появилось в версии 14, но файл помечен версией {version}.");
            }

            if (evt.ActiveAgentRole is not null)
            {
                if (evt.ActiveAgentRole.Trim().Length == 0)
                {
                    throw Section("events", $"{where}: activeAgentRole пуста или состоит из пробелов; отсутствие роли задаётся null.");
                }

                if (evt.Kind != StepKind.Event)
                {
                    throw Section("events", $"{where}: контекстная роль агента допустима только у шага Event, но шаг имеет kind={evt.Kind}.");
                }
            }
        }
    }

    /// <summary>
    /// Подэтап S2 (ADR-021): валидация секции ролевых ожиданий — null/пустая/пробельная
    /// роль, нефинитная или вне [-1,1] ожидаемость, case-insensitive дубли пары
    /// (role, actionId). Ссылочная целостность actionId с snapshot.Actions НЕ проверяется:
    /// ActionDictionary — необязательный разреженный словарь эффектов, чисто атрибутивное
    /// действие без записи в нём валидно (спецификация S2 §4.2, явный отказ от R2 —
    /// жёсткая проверка сломала бы Save/Load и атомарный RunScenario).
    /// </summary>
    private static void ValidateRoleExpectations(IReadOnlyList<RoleExpectationSnapshot> expectations)
    {
        var seenKeys = new HashSet<(string Role, int ActionId)>(RoleKeyComparer.Instance);
        for (int i = 0; i < expectations.Count; i++)
        {
            var expectation = expectations[i];
            string where = $"запись {i} (role={expectation.Role}, actionId={expectation.ActionId})";

            if (expectation.Role is null)
            {
                throw Section("roleExpectations", $"{where}: роль отсутствует (null).");
            }

            if (expectation.Role.Trim().Length == 0)
            {
                throw Section("roleExpectations", $"{where}: роль пуста или состоит из пробелов.");
            }

            ValidateSigned(expectation.Expectedness, "roleExpectations", $"{where}, поле expectedness");

            // Дубликат — по НОРМАЛИЗОВАННОЙ роли (Trim + регистронезависимо): Restore
            // пропускает роль через NormalizeRoleName → Trim, поэтому записи («Police», 4,
            // −0.8) и («police », 4, +0.6) неизбежно схлопнулись бы в один ключ таблицы —
            // последнее значение молча перезаписало бы первое. Отклоняем ДО создания
            // состояния, по образцу npc.Roles (спецификация S2 §4.2;
            // TASK_GLM_role_incongruity_s2_snapshot_trim_fix.md §3.2).
            if (!seenKeys.Add((expectation.Role.Trim(), expectation.ActionId)))
            {
                throw Section("roleExpectations", $"{where}: дублирующаяся пара (role, actionId) — сравнение ролей регистронезависимое.");
            }
        }
    }

    /// <summary>Регистронезависимый компаратор пары (роль, действие) — симметрично RoleExpectationTable.</summary>
    private sealed class RoleKeyComparer : IEqualityComparer<(string Role, int ActionId)>
    {
        public static readonly RoleKeyComparer Instance = new();

        public bool Equals((string Role, int ActionId) x, (string Role, int ActionId) y) =>
            x.ActionId == y.ActionId &&
            StringComparer.OrdinalIgnoreCase.Equals(x.Role, y.Role);

        public int GetHashCode((string Role, int ActionId) obj) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Role), obj.ActionId);
    }

    /// <summary>
    /// §10.3: для ActionKnowledge координаты ребра/слуха обязаны совпадать с фактом
    /// (from == agent, to == patient) — иначе знание противоречиво.
    /// </summary>
    private static void ValidateActionKnowledgeCoordinates(
        IRelationship relationship, int fromId, int toId, string section, string where)
    {
        if (relationship is ActionKnowledge action && (action.AgentId != fromId || action.PatientId != toId))
        {
            throw Section(section, $"{where}: ActionKnowledge(agent={action.AgentId}, patient={action.PatientId}) противоречит координатам (from={fromId}, to={toId}).");
        }
    }

    /// <summary>Диапазоны известных типов Relationship; нефинитные значения отклоняются всегда.</summary>
    private static void ValidateRelationship(IRelationship relationship, string section, string where)
    {
        if (relationship is SocialRelation relation)
        {
            ValidateSigned(relation.Liking, section, $"{where}, liking");
            ValidateSigned(relation.Dominance, section, $"{where}, dominance");
            ValidateUnit(relation.Familiarity, section, $"{where}, familiarity");
            ValidateUnit(relation.Solidarity, section, $"{where}, solidarity");
        }
    }

    private static KnowledgeKey EdgeKey(EdgeSnapshot edge) =>
        KnowledgeKeyOf(edge.FromId, edge.ToId, edge.Relationships[0]);

    private static KnowledgeKey RumorKey(RumorSnapshot rumor) =>
        KnowledgeKeyOf(rumor.FromId, rumor.ToId, rumor.Relationship);

    /// <summary>
    /// Ключ знания записи (§6): для ActionKnowledge включает тройку факта, иначе — тип.
    /// Владелец записи в ключ не входит: у рёбер он — часть адресации (учитывается в вызывающем
    /// множестве), у слухов добавляется вызывающим в составной ключ.
    /// </summary>
    private static KnowledgeKey KnowledgeKeyOf(int fromId, int toId, IRelationship relationship) =>
        relationship is ActionKnowledge action
            ? new KnowledgeKey(fromId, toId, relationship.GetType(), action.AgentId, action.ActionValue, action.PatientId)
            : new KnowledgeKey(fromId, toId, relationship.GetType(), 0, 0, 0);

    private static void ValidateUnit(float value, string section, string where)
    {
        if (!float.IsFinite(value) || value is < 0f or > 1f)
        {
            throw Section(section, $"{where}: значение {value} вне [0,1] или не конечно.");
        }
    }

    private static void ValidateSigned(float value, string section, string where)
    {
        if (!float.IsFinite(value) || value is < -1f or > 1f)
        {
            throw Section(section, $"{where}: значение {value} вне [-1,1] или не конечно.");
        }
    }

    private static void ValidateFinite(float value, string section, string where)
    {
        if (!float.IsFinite(value))
        {
            throw Section(section, $"{where}: значение не конечно (NaN или бесконечность).");
        }
    }

    private static void ValidateExpressionFilter(ExpressionFilterSnapshot filter, string where)
    {
        switch (filter.Kind)
        {
            case "suppress":
                if (filter.Kinds is null)
                {
                    throw Section("npcs", $"{where}: фильтр suppress требует список kinds.");
                }

                foreach (int kind in filter.Kinds)
                {
                    if (kind < 0 || kind >= EmotionVector.Count)
                    {
                        throw Section("npcs", $"{where}: фильтр suppress содержит недопустимый EmotionKind {kind}.");
                    }
                }

                break;

            case "mask":
                if (filter.Hidden is null || filter.Shown is null || filter.Intensity is null)
                {
                    throw Section("npcs", $"{where}: фильтр mask требует hidden, shown и intensity.");
                }

                if (filter.Hidden < 0 || filter.Hidden >= EmotionVector.Count ||
                    filter.Shown < 0 || filter.Shown >= EmotionVector.Count)
                {
                    throw Section("npcs", $"{where}: hidden/shown фильтра mask вне диапазона [0, {EmotionVector.Count}).");
                }

                if (!float.IsFinite(filter.Intensity.Value) || filter.Intensity is < 0f or > 1f)
                {
                    throw Section("npcs", $"{where}: intensity фильтра mask вне [0,1] или не конечна.");
                }

                break;

            default:
                throw Section("npcs", $"{where}: неизвестный вид фильтра выражения «{filter.Kind}» (поддерживаются suppress и mask).");
        }
    }

    private static InvalidDataException Section(string section, string message) =>
        new($"Некорректный снапшот, секция \"{section}\": {message}");
}
