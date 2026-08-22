using System.ComponentModel;
using System.Runtime.CompilerServices;
using RelationshipCore.Dynamics;
using RelationshipCore.Simulation;

namespace RelationshipSimulator;

/// <summary>
/// Строка DataGrid для одной записи praise(владелец, действие) — задача 2 (praiseworthiness
/// действий). Praise субъективен (Appraisal.GetPraise на NpcState владельца), а не часть
/// ActionDictionary — см. CLAUDE.md, «Архитектура объединения слоёв», п.4.
/// </summary>
public sealed class PraiseRow : INotifyPropertyChanged
{
    private readonly SocialDynamicsEngine _engine;
    private readonly Func<PraiseRow, int, int, bool>? _isDuplicate;
    private int _ownerId;
    private int _actionId;

    public PraiseRow(SocialDynamicsEngine engine, int ownerId, int actionId, Func<PraiseRow, int, int, bool>? isDuplicate = null)
    {
        _engine = engine;
        _ownerId = ownerId;
        _actionId = actionId;
        _isDuplicate = isDuplicate;
    }

    public int OwnerId
    {
        get => _ownerId;
        set
        {
            if (_isDuplicate?.Invoke(this, value, _actionId) == true)
            {
                OnPropertyChanged(); // откатить UI к прежнему значению
                return;
            }

            _ownerId = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Praise));
            OnPropertyChanged(nameof(IsUnbound));
        }
    }

    public int ActionId
    {
        get => _actionId;
        set
        {
            if (_isDuplicate?.Invoke(this, _ownerId, value) == true)
            {
                OnPropertyChanged(); // откатить UI к прежнему значению
                return;
            }

            _actionId = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Praise));
            OnPropertyChanged(nameof(IsUnbound));
        }
    }

    /// <summary>
    /// True, если строка не привязана (OwnerId == 0 или ActionId == 0).
    /// </summary>
    public bool IsUnbound => _ownerId == 0 || _actionId == 0;

    public float Praise
    {
        get => TryGetOwner(out var owner) ? owner.Appraisal.GetPraise(new ActionId(_actionId)) : 0f;
        set
        {
            if (TryGetOwner(out var owner))
            {
                owner.Appraisal.SetPraise(new ActionId(_actionId), value);
            }

            OnPropertyChanged();
        }
    }

    private bool TryGetOwner(out NpcState owner) => _engine.TryGetState(_ownerId, out owner);

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
