using System.ComponentModel;
using System.Runtime.CompilerServices;
using RelationshipCore.Dynamics;
using RelationshipCore.Simulation;

namespace RelationshipSimulator;

/// <summary>
/// Строка DataGrid для начального отношения между двумя NPC (прямое ребро SocialRelation).
/// Изменения сразу пишутся в движок через <see cref="SocialDynamicsEngine.SetInitialRelation"/>.
/// </summary>
public sealed class InitialRelationRow : INotifyPropertyChanged
{
    // Не readonly: Rebind переподключает строку к новому движку после сброса (R6-A2).
    private SocialDynamicsEngine _engine;
    private readonly Func<InitialRelationRow, int, int, bool>? _isDuplicate;
    private int _fromId;
    private int _toId;
    private float _liking;
    private float _dominance;
    private float _familiarity;
    private float _solidarity;

    public InitialRelationRow(SocialDynamicsEngine engine, int fromId, int toId, Func<InitialRelationRow, int, int, bool>? isDuplicate = null)
    {
        _engine = engine;
        _fromId = fromId;
        _toId = toId;
        _isDuplicate = isDuplicate;
        ReadCurrentRelation();
    }

    public int FromId
    {
        get => _fromId;
        set
        {
            if (_isDuplicate?.Invoke(this, value, _toId) == true)
            {
                OnPropertyChanged();
                return;
            }

            _fromId = value;
            OnPropertyChanged();
            Apply();
        }
    }

    public int ToId
    {
        get => _toId;
        set
        {
            if (_isDuplicate?.Invoke(this, _fromId, value) == true)
            {
                OnPropertyChanged();
                return;
            }

            _toId = value;
            OnPropertyChanged();
            Apply();
        }
    }

    public float Liking
    {
        get => _liking;
        set
        {
            _liking = value;
            OnPropertyChanged();
            Apply();
        }
    }

    public float Dominance
    {
        get => _dominance;
        set
        {
            _dominance = value;
            OnPropertyChanged();
            Apply();
        }
    }

    public float Familiarity
    {
        get => _familiarity;
        set
        {
            _familiarity = value;
            OnPropertyChanged();
            Apply();
        }
    }

    public float Solidarity
    {
        get => _solidarity;
        set
        {
            _solidarity = value;
            OnPropertyChanged();
            Apply();
        }
    }

    /// <summary>
    /// Переподключает строку к новому движку и перечитывает значения ребра из него (R6-A2):
    /// при сбросе движка строки обновляются на месте, чтобы ComboBox в CellTemplate не теряли
    /// выделение.
    /// </summary>
    public void Rebind(SocialDynamicsEngine engine)
    {
        _engine = engine;
        ReadCurrentRelation();
        OnPropertyChanged(nameof(Liking));
        OnPropertyChanged(nameof(Dominance));
        OnPropertyChanged(nameof(Familiarity));
        OnPropertyChanged(nameof(Solidarity));
    }

    private void ReadCurrentRelation()
    {
        var from = _engine.Graph.GetNode(_fromId);
        var to = _engine.Graph.GetNode(_toId);
        if (from is not null && to is not null &&
            _engine.Graph.GetEdge<SocialRelation>(from, to)?.Relationship is SocialRelation relation)
        {
            _liking = relation.Liking;
            _dominance = relation.Dominance;
            _familiarity = relation.Familiarity;
            _solidarity = relation.Solidarity;
        }
        else
        {
            _liking = 0f;
            _dominance = 0f;
            _familiarity = 0f;
            _solidarity = 0f;
        }
    }

    private void Apply()
    {
        if (_fromId == 0 || _toId == 0 || _fromId == _toId)
        {
            return;
        }

        _engine.SetInitialRelation(
            _fromId,
            _toId,
            new SocialRelation(_liking, _dominance, _familiarity, _solidarity));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
