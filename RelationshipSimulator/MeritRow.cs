using System.ComponentModel;
using System.Runtime.CompilerServices;
using RelationshipCore.Dynamics;
using RelationshipCore.Simulation;

namespace RelationshipSimulator;

/// <summary>
/// Строка DataGrid для одной записи merit(владелец, цель) — этап C (Fortunes-of-others):
/// фоновая субъективная добропорядочность NPC ∈ [-1,1] (глоссарий: Merit — проектный термин,
/// источник фоновой Deservingness). Merit субъективен (Appraisal.GetMerit на NpcState
/// владельца); цель — всегда NPC (в отличие от AttitudeRow, чья цель может быть объектом).
/// Поведение повторяет устойчивые паттерны AttitudeRow/PraiseRow (R5-B3, дефекты 7/8):
/// дубли пары (OwnerId, TargetEntityId) отклоняются с откатом отображения, смена ключа
/// удаляет прежнюю запись (без записей-призраков), Rebind переподключает строку к новому
/// движку после сброса/прогона.
/// </summary>
public sealed class MeritRow : INotifyPropertyChanged
{
    // Не readonly: Rebind переподключает строку к новому движку после сброса (R6-A2).
    private SocialDynamicsEngine _engine;
    private readonly Func<MeritRow, int, int, bool>? _isDuplicate;
    private int _ownerId;
    private int _targetEntityId;

    public MeritRow(SocialDynamicsEngine engine, int ownerId, int targetEntityId, Func<MeritRow, int, int, bool>? isDuplicate = null)
    {
        _engine = engine;
        _ownerId = ownerId;
        _targetEntityId = targetEntityId;
        _isDuplicate = isDuplicate;
    }

    /// <summary>
    /// Переподключает строку к новому движку (R6-A2): при сбросе движка строки обновляются
    /// на месте, чтобы ComboBox в CellTemplate не теряли выделение.
    /// </summary>
    public void Rebind(SocialDynamicsEngine engine)
    {
        _engine = engine;
        OnPropertyChanged(nameof(Merit));
    }

    public int OwnerId
    {
        get => _ownerId;
        set
        {
            if (_isDuplicate?.Invoke(this, value, _targetEntityId) == true)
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

            // Утечка (по образцу дефекта 8): запись merit по старому владельцу удаляем до
            // смены ключа, иначе она останется записью-призраком (см. RemoveOwnedMerit).
            RemoveOwnedMerit();
            _ownerId = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Merit));
            OnPropertyChanged(nameof(IsUnbound));
        }
    }

    public int TargetEntityId
    {
        get => _targetEntityId;
        set
        {
            if (_isDuplicate?.Invoke(this, _ownerId, value) == true)
            {
                // Откат дубля — как у OwnerId (R5-B3).
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
                    new Action(() => OnPropertyChanged(nameof(TargetEntityId))));
                return;
            }

            // Утечка (по образцу дефекта 8): запись merit по старой цели удаляем до смены
            // ключа (см. RemoveOwnedMerit).
            RemoveOwnedMerit();
            _targetEntityId = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Merit));
            OnPropertyChanged(nameof(IsUnbound));
        }
    }

    /// <summary>Удаляет запись merit по текущему ключу (владелец, цель) из Appraisal владельца.</summary>
    internal void RemoveOwnedMerit()
    {
        // По ключу непривязанной строки (цель 0) записей быть не должно: сеттер Merit их
        // не создаёт (запрет записи по непривязанному ключу — как у AttitudeRow/PraiseRow).
        if (_targetEntityId == 0)
        {
            return;
        }

        // Ключ могут показывать несколько строк: удалять запись можно, только когда её
        // больше никто не показывает, иначе строка сотрёт чужие данные.
        if (_isDuplicate?.Invoke(this, _ownerId, _targetEntityId) == true)
        {
            return;
        }

        if (TryGetOwner(out var owner))
        {
            owner.Appraisal.RemoveMerit(_targetEntityId);
        }
    }

    /// <summary>
    /// True, если строка не привязана (OwnerId == 0 или TargetEntityId == 0).
    /// Такие строки подсвечиваются в UI и блокируют запуск сценария.
    /// </summary>
    public bool IsUnbound => _ownerId == 0 || _targetEntityId == 0;

    /// <summary>
    /// Фоновая добропорядочность цели ∈ [-1,1]; 0 (нет оценки), если запись не задана.
    /// Хранение — Appraisal владельца (GetMerit/SetMerit); нефинитные значения отклоняет
    /// API ядра, а ввод в таблице — RangeValidationRule до записи в модель.
    /// </summary>
    public float Merit
    {
        get => TryGetOwner(out var owner) ? owner.Appraisal.GetMerit(_targetEntityId) : 0f;
        set
        {
            // По ключу непривязанной строки (OwnerId == 0 или TargetEntityId == 0) в Appraisal
            // не пишем: запись легла бы по нулевому ключу и делилась бы всеми непривязанными
            // строками одного владельца.
            if (!IsUnbound && TryGetOwner(out var owner))
            {
                owner.Appraisal.SetMerit(_targetEntityId, value);
            }

            OnPropertyChanged();
        }
    }

    private bool TryGetOwner([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out NpcState? owner) => _engine.TryGetState(_ownerId, out owner);

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
