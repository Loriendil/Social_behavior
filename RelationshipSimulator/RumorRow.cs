using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using RelationshipCore;
using RelationshipCore.Dynamics;
using RelationshipCore.Learning;

namespace RelationshipSimulator;

/// <summary>
/// Строка DataGrid для одного слуха, который пользователь хочет передать от источника к получателю.
/// Хранит исходный JSON знания, certainty, время и метаданные для вызова передачи слуха в движке.
/// Тип знания (п. 3.1 задания): «Действие» — слух о событии (ActionKnowledge, JSON генерируется
/// из трёх ComboBox: Агент/Действие/Пациент); «Отношение» — ручной JSON SocialRelation, как раньше.
/// </summary>
public sealed class RumorRow : INotifyPropertyChanged
{
    /// <summary>Тип знания «Действие» — слух вида «агент совершил действие над пациентом».</summary>
    public const string KindAction = "Действие";

    /// <summary>Тип знания «Отношение» — слух о чужом отношении (JSON SocialRelation).</summary>
    public const string KindRelation = "Отношение";

    /// <summary>Варианты для колонки «Тип знания»; по умолчанию — «Действие» (основной сценарий).</summary>
    public static IReadOnlyList<string> KnowledgeKinds { get; } = new[] { KindAction, KindRelation };

    /// <summary>Шаблон JSON для типа «Отношение» (тот же, что подставлялся раньше при добавлении строки).</summary>
    public const string RelationTemplate =
        "{\"fromId\":1,\"toId\":2,\"relationship\":{\"type\":\"SocialRelation\",\"liking\":0.0,\"dominance\":0.0,\"familiarity\":0.0,\"solidarity\":0.0}}";

    private int _sourceId;
    private int _listenerId;
    private string _knowledge = "";
    private float _certainty = 1f;
    private float _time;
    private string _knowledgeKind = KindAction;
    private int _agentId;
    private int _actionId;
    private int _patientId;

    public RumorRow()
    {
        RegenerateActionKnowledgeJson();
    }

    public int SourceId
    {
        get => _sourceId;
        set
        {
            _sourceId = value;
            OnPropertyChanged();
        }
    }

    public int ListenerId
    {
        get => _listenerId;
        set
        {
            _listenerId = value;
            OnPropertyChanged();
        }
    }

    public string Knowledge
    {
        get => _knowledge;
        set
        {
            _knowledge = value;
            OnPropertyChanged();
        }
    }

    public float Certainty
    {
        get => _certainty;
        set
        {
            _certainty = value;
            OnPropertyChanged();
        }
    }

    public float Time
    {
        get => _time;
        set
        {
            _time = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Тип знания: <see cref="KindAction"/> или <see cref="KindRelation"/>.</summary>
    public string KnowledgeKind
    {
        get => _knowledgeKind;
        set
        {
            _knowledgeKind = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsActionKnowledge));

            if (IsActionKnowledge)
            {
                RegenerateActionKnowledgeJson();
            }
            else if (_knowledge.Contains("\"kind\":\"action\""))
            {
                // Переключение на «Отношение»: автогенерированный JSON действия заменяем шаблоном
                // отношения, чтобы пользователь не передал случайно устаревшее знание-действие.
                Knowledge = RelationTemplate;
            }
        }
    }

    /// <summary>True, если выбран тип «Действие»: ComboBox агента/действия/пациента активны, «Знание» read-only.</summary>
    public bool IsActionKnowledge => _knowledgeKind == KindAction;

    /// <summary>Агент слуха-действия (кто совершил действие).</summary>
    public int AgentId
    {
        get => _agentId;
        set
        {
            _agentId = value;
            OnPropertyChanged();
            if (IsActionKnowledge)
            {
                RegenerateActionKnowledgeJson();
            }
        }
    }

    /// <summary>Идентификатор действия из словаря игры.</summary>
    public int ActionId
    {
        get => _actionId;
        set
        {
            _actionId = value;
            OnPropertyChanged();
            if (IsActionKnowledge)
            {
                RegenerateActionKnowledgeJson();
            }
        }
    }

    /// <summary>Пациент слуха-действия (над кем совершено действие).</summary>
    public int PatientId
    {
        get => _patientId;
        set
        {
            _patientId = value;
            OnPropertyChanged();
            if (IsActionKnowledge)
            {
                RegenerateActionKnowledgeJson();
            }
        }
    }

    /// <summary>Пересобирает JSON знания-действия из выбранных Агент/Действие/Пациент.</summary>
    private void RegenerateActionKnowledgeJson() =>
        Knowledge = string.Format(
            CultureInfo.InvariantCulture,
            "{{\"kind\":\"action\",\"agentId\":{0},\"actionId\":{1},\"patientId\":{2}}}",
            _agentId,
            _actionId,
            _patientId);

    /// <summary>
    /// Пытается построить <see cref="KnowledgeItem"/> из полей строки.
    /// При ошибке парсинга возвращает <c>false</c> и сообщение об ошибке.
    /// </summary>
    public bool TryBuildKnowledgeItem(out KnowledgeItem? item, out string error)
    {
        item = null;

        if (string.IsNullOrWhiteSpace(_knowledge))
        {
            error = "Поле 'Знание' не может быть пустым.";
            return false;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(_knowledge);
        }
        catch (JsonException ex)
        {
            error = $"Некорректный JSON: {ex.Message}";
            return false;
        }

        var root = document.RootElement;

        // Если в JSON есть "kind":"action" — строим знание-действие (ActionKnowledge);
        // иначе — прежний путь (знание-отношение SocialRelation).
        if (root.TryGetProperty("kind", out var kindElement) && kindElement.GetString() == "action")
        {
            return TryBuildActionKnowledgeItem(root, out item, out error);
        }

        if (!root.TryGetProperty("fromId", out var fromIdElement) ||
            !root.TryGetProperty("toId", out var toIdElement) ||
            !root.TryGetProperty("relationship", out var relationshipElement))
        {
            error = "Ожидаются поля fromId, toId и relationship.";
            return false;
        }

        if (fromIdElement.ValueKind != JsonValueKind.Number || !fromIdElement.TryGetInt32(out int fromId))
        {
            error = "Поле fromId должно быть целым числом.";
            return false;
        }

        if (toIdElement.ValueKind != JsonValueKind.Number || !toIdElement.TryGetInt32(out int toId))
        {
            error = "Поле toId должно быть целым числом.";
            return false;
        }

        if (!TryParseRelationship(relationshipElement, out var relationship, out error))
        {
            return false;
        }

        item = new KnowledgeItem(fromId, toId, relationship!, _certainty, _sourceId, _time);
        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Форматирует принятый слух в читаемую строку для панели «Слухи NPC».
    /// </summary>
    public static string FormatStoredKnowledge(KnowledgeItem item)
    {
        if (item.Relationship is ActionKnowledge actionKnowledge)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "{{\"type\":\"ActionKnowledge\",\"agentId\":{0},\"actionId\":{1},\"patientId\":{2}}}",
                actionKnowledge.AgentId,
                actionKnowledge.ActionValue,
                actionKnowledge.PatientId);
        }

        if (item.Relationship is SocialRelation sr)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "{{\"type\":\"SocialRelation\",\"liking\":{0:F2},\"dominance\":{1:F2},\"familiarity\":{2:F2},\"solidarity\":{3:F2}}}",
                sr.Liking,
                sr.Dominance,
                sr.Familiarity,
                sr.Solidarity);
        }

        return item.Relationship.GetType().Name;
    }

    /// <summary>
    /// Строит <see cref="KnowledgeItem"/> со знанием-действием из JSON вида
    /// {"kind":"action","agentId":N,"actionId":M,"patientId":K}.
    /// Пара (FromId, ToId) знания — (agentId, patientId): косвенное ребро владельца
    /// будет «знание о событии agent → patient», как в тестах ядра на ActionKnowledge.
    /// </summary>
    private bool TryBuildActionKnowledgeItem(JsonElement root, out KnowledgeItem? item, out string error)
    {
        item = null;

        if (!TryGetInt(root, "agentId", out int agentId, out error) ||
            !TryGetInt(root, "actionId", out int actionId, out error) ||
            !TryGetInt(root, "patientId", out int patientId, out error))
        {
            return false;
        }

        item = new KnowledgeItem(
            agentId,
            patientId,
            new ActionKnowledge(agentId, actionId, patientId),
            _certainty,
            _sourceId,
            _time);
        error = string.Empty;
        return true;
    }

    private static bool TryGetInt(JsonElement element, string propertyName, out int value, out string error)
    {
        if (!element.TryGetProperty(propertyName, out var property))
        {
            value = 0;
            error = $"Для kind=action ожидаются поля agentId, actionId и patientId (нет '{propertyName}').";
            return false;
        }

        if (property.ValueKind != JsonValueKind.Number || !property.TryGetInt32(out value))
        {
            value = 0;
            error = $"Поле {propertyName} должно быть целым числом.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static bool TryParseRelationship(JsonElement element, out RelationshipCore.IRelationship? relationship, out string error)
    {
        relationship = null;

        if (element.ValueKind != JsonValueKind.Object)
        {
            error = "Поле relationship должно быть объектом.";
            return false;
        }

        if (!element.TryGetProperty("type", out var typeElement) ||
            typeElement.GetString() is not "SocialRelation")
        {
            error = "Поле relationship.type должно быть 'SocialRelation'.";
            return false;
        }

        if (!TryGetSingle(element, "liking", out float liking, out error) ||
            !TryGetSingle(element, "dominance", out float dominance, out error) ||
            !TryGetSingle(element, "familiarity", out float familiarity, out error) ||
            !TryGetSingle(element, "solidarity", out float solidarity, out error))
        {
            return false;
        }

        relationship = new SocialRelation(liking, dominance, familiarity, solidarity);
        error = string.Empty;
        return true;
    }

    private static bool TryGetSingle(JsonElement element, string propertyName, out float value, out string error)
    {
        if (!element.TryGetProperty(propertyName, out var property))
        {
            value = 0f;
            error = $"В relationship отсутствует поле '{propertyName}'.";
            return false;
        }

        if (!property.TryGetSingle(out value))
        {
            error = $"Поле relationship.{propertyName} должно быть числом.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
