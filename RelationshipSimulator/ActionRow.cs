using System.ComponentModel;
using System.Runtime.CompilerServices;
using RelationshipCore.Dynamics;

namespace RelationshipSimulator;

/// <summary>Строка DataGrid для одного действия в словаре игры — тонкая обёртка над ActionDictionary.</summary>
public sealed class ActionRow : INotifyPropertyChanged
{
    // Не readonly: Rebind переподключает строку к словарю нового движка после сброса (R6-A2).
    private ActionDictionary _actions;
    private readonly ActionId _actionId;

    public ActionRow(ActionDictionary actions, int actionId)
    {
        _actions = actions;
        _actionId = new ActionId(actionId);
    }

    /// <summary>
    /// Переподключает строку к словарю действий новой сессии (R6-A2): при сбросе движка строки
    /// обновляются на месте, чтобы ComboBox в CellTemplate не теряли выделение.
    /// </summary>
    public void Rebind(ActionDictionary actions)
    {
        _actions = actions;
        OnPropertyChanged(nameof(Effect));
    }

    public int ActionId => _actionId.Value;

    public float Effect
    {
        get => _actions.GetEffect(_actionId);
        set
        {
            _actions.SetEffect(_actionId, value);
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
