using System.ComponentModel;
using System.Runtime.CompilerServices;
using RelationshipCore.Dynamics;
using RelationshipCore.Simulation;

namespace RelationshipSimulator;

/// <summary>Строка DataGrid для одного NPC — тонкая обёртка над NpcState, пишет изменения сразу в движок.</summary>
public sealed class NpcRow : INotifyPropertyChanged
{
    // Не readonly: Rebind переподключает строку к состоянию нового движка после сброса (R6-A2).
    private NpcState _state;

    public NpcRow(NpcState state)
    {
        _state = state;
    }

    /// <summary>
    /// Переподключает строку к состоянию нового движка (R6-A2): при сбросе движка строки
    /// обновляются на месте, чтобы ComboBox в CellTemplate не теряли выделение.
    /// </summary>
    public void Rebind(NpcState state)
    {
        _state = state;
        OnPropertyChanged(nameof(Extraversion));
        OnPropertyChanged(nameof(Neuroticism));
    }

    public int EntityId => _state.EntityId;

    public float Extraversion
    {
        get => _state.Personality.Extraversion;
        set
        {
            _state.Personality = new Personality(Math.Clamp(value, -1f, 1f), _state.Personality.Neuroticism);
            OnPropertyChanged();
        }
    }

    public float Neuroticism
    {
        get => _state.Personality.Neuroticism;
        set
        {
            _state.Personality = new Personality(_state.Personality.Extraversion, Math.Clamp(value, -1f, 1f));
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
