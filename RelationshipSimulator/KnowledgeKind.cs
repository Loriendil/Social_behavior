using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace RelationshipSimulator;

/// <summary>Тип знания в слухе (E5-C14): не локализованная строка, а enum модели.</summary>
public enum KnowledgeKind
{
    /// <summary>Слух о событии: агент совершил действие над пациентом.</summary>
    Action,

    /// <summary>Слух о чужом отношении (SocialRelation).</summary>
    Relation,
}

/// <summary>Конвертер для локализованного отображения <see cref="KnowledgeKind"/> в UI.</summary>
public sealed class KnowledgeKindConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is KnowledgeKind kind
            ? kind switch
            {
                KnowledgeKind.Action => "Действие",
                KnowledgeKind.Relation => "Отношение",
                _ => value,
            }
            : DependencyProperty.UnsetValue;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string s
            ? s switch
            {
                "Действие" => KnowledgeKind.Action,
                "Отношение" => KnowledgeKind.Relation,
                _ => DependencyProperty.UnsetValue,
            }
            : DependencyProperty.UnsetValue;
}
