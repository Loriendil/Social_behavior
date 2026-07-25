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
/// Хранит исходный JSON знания, certainty, время и метаданные для вызова <see cref="SocialDynamicsEngine.RelayRumor"/>.
/// </summary>
public sealed class RumorRow : INotifyPropertyChanged
{
    private int _sourceId;
    private int _listenerId;
    private string _knowledge = "";
    private float _certainty = 1f;
    private float _time;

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
