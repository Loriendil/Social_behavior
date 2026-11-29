using System.ComponentModel;
using System.Runtime.CompilerServices;
using RelationshipCore.Dynamics;
using RelationshipCore.Simulation;

namespace RelationshipSimulator;

/// <summary>
/// Строка DataGrid для одной записи praise(владелец, действие) — задача 2 (praiseworthiness
/// действий). Praise субъективен (Appraisal.GetPraise на NpcState владельца), а не часть
/// ActionDictionary.
/// </summary>
public sealed class PraiseRow : INotifyPropertyChanged
{
    // Не readonly: Rebind переподключает строку к новому движку после сброса (R6-A2).
    private SocialDynamicsEngine _engine;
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

    /// <summary>
    /// Переподключает строку к новому движку (R6-A2): при сбросе движка строки обновляются
    /// на месте, чтобы ComboBox в CellTemplate не теряли выделение.
    /// </summary>
    public void Rebind(SocialDynamicsEngine engine)
    {
        _engine = engine;
        OnPropertyChanged(nameof(Praise));
    }

    public int OwnerId
    {
        get => _ownerId;
        set
        {
            if (_isDuplicate?.Invoke(this, value, _actionId) == true)
            {
                // Уведомление внутри сеттера привязка игнорирует (она сама — источник изменения),
                // поэтому откат откладывается на следующий проход диспетчера (R5-B3).
                // CurrentDispatcher, а не Application.Current?.Dispatcher: правки приходят
                // с UI-потока, а в модульных тестах Application может отсутствовать или
                // принадлежать уже завершённому STA-потоку.
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
                    new Action(() => OnPropertyChanged(nameof(OwnerId))));
                return;
            }

            // Утечка (дефект 8): запись praise по старому владельцу удаляем до смены
            // ключа, иначе она останется записью-призраком (см. RemoveOwnedPraise).
            RemoveOwnedPraise();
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
                // Уведомление внутри сеттера привязка игнорирует (она сама — источник изменения),
                // поэтому откат откладывается на следующий проход диспетчера (R5-B3).
                // CurrentDispatcher, а не Application.Current?.Dispatcher: правки приходят
                // с UI-потока, а в модульных тестах Application может отсутствовать или
                // принадлежать уже завершённому STA-потоку.
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
                    new Action(() => OnPropertyChanged(nameof(ActionId))));
                return;
            }

            // Утечка (дефект 8): запись praise по старому действию удаляем до смены
            // ключа (см. RemoveOwnedPraise).
            RemoveOwnedPraise();
            _actionId = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Praise));
            OnPropertyChanged(nameof(IsUnbound));
        }
    }

    /// <summary>Удаляет запись praise по текущему ключу (владелец, действие) из Appraisal владельца.</summary>
    internal void RemoveOwnedPraise()
    {
        // Ключ может принадлежать нескольким строкам сразу (исторически новая строка
        // создавалась с ключом по умолчанию без проверки дублей). Удалять запись можно,
        // только когда её больше никто не показывает, иначе строка сотрёт чужие данные.
        if (_isDuplicate?.Invoke(this, _ownerId, _actionId) == true)
        {
            return;
        }

        if (TryGetOwner(out var owner))
        {
            owner.Appraisal.RemovePraise(new ActionId(_actionId));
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
            // По ключу непривязанной строки (OwnerId == 0 или ActionId == 0) в Appraisal
            // не пишем: запись легла бы по нулевому ключу и делилась бы всеми
            // непривязанными строками.
            if (!IsUnbound && TryGetOwner(out var owner))
            {
                owner.Appraisal.SetPraise(new ActionId(_actionId), value);
            }

            OnPropertyChanged();
        }
    }

    private bool TryGetOwner([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out NpcState? owner) => _engine.TryGetState(_ownerId, out owner);

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
