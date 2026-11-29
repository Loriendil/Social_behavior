using System.ComponentModel;
using System.Runtime.CompilerServices;
using RelationshipCore.Dynamics;
using RelationshipCore.Simulation;

namespace RelationshipSimulator;

/// <summary>
/// Строка DataGrid для одной записи attitude(владелец, целевая сущность) — задача 1
/// (attitudes к произвольным сущностям, не только к себе; owner==target — это attitude "к себе",
/// единственное хранилище для него после задачи 3 раунда правок 2 — колонка "Attitude к себе" на
/// вкладке "Персонажи" удалена). OwnerId и TargetEntityId редактируемы, поэтому NpcState
/// владельца ищется через движок в момент чтения/записи Attitude, а не хранится захваченной
/// ссылкой. <paramref name="isDuplicate"/> — обратный вызов в MainWindow, проверяющий, не
/// совпадёт ли пара (OwnerId, TargetEntityId) с уже существующей строкой; если совпадёт, edit
/// отклоняется (значение возвращается к прежнему) — задача 3, "запретить дублирующие строки".
/// </summary>
public sealed class AttitudeRow : INotifyPropertyChanged
{
    // Не readonly: Rebind переподключает строку к новому движку после сброса (R6-A2).
    private SocialDynamicsEngine _engine;
    private readonly Func<AttitudeRow, int, int, bool>? _isDuplicate;
    private int _ownerId;
    private int _targetEntityId;

    public AttitudeRow(SocialDynamicsEngine engine, int ownerId, int targetEntityId, Func<AttitudeRow, int, int, bool>? isDuplicate = null)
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
        OnPropertyChanged(nameof(Attitude));
        OnPropertyChanged(nameof(IsReadOnly));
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

            // Утечка (дефект 7): запись по старой паре (владелец, цель) удаляем до смены
            // ключа, иначе она останется в Appraisal прежнего владельца записью-призраком
            // (см. RemoveOwnedAttitude).
            RemoveOwnedAttitude();
            _ownerId = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Attitude));
            OnPropertyChanged(nameof(IsUnbound));
            OnPropertyChanged(nameof(IsReadOnly)); // триггер колонки Attitude (R5-B2)
        }
    }

    public int TargetEntityId
    {
        get => _targetEntityId;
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
                    new Action(() => OnPropertyChanged(nameof(TargetEntityId))));
                return;
            }

            // Утечка (дефект 7): запись по старой цели удаляем до смены ключа
            // (см. RemoveOwnedAttitude).
            RemoveOwnedAttitude();
            _targetEntityId = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Attitude));
            OnPropertyChanged(nameof(IsUnbound));
            OnPropertyChanged(nameof(IsReadOnly)); // триггер колонки Attitude (R5-B2)
        }
    }

    /// <summary>
    /// Удаляет запись attitude по текущему ключу (владелец, цель) из Appraisal владельца,
    /// если такая запись вообще принадлежит строке: attitude к ДРУГОМУ NPC живёт в Liking
    /// ребра графа, а не в Appraisal, и удалять там нечего.
    /// </summary>
    internal void RemoveOwnedAttitude()
    {
        // По ключу непривязанной строки (цель 0) записей быть не должно: сеттер Attitude
        // их не создаёт. AttitudeWouldDuplicate такой ключ не покрывает (при цели 0
        // возвращает false), поэтому удаление по нему запрещаем явно.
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

        if ((_targetEntityId == _ownerId || !_engine.TryGetState(_targetEntityId, out _)) &&
            TryGetOwner(out var owner))
        {
            owner.Appraisal.RemoveAttitude(_targetEntityId);
        }
    }

    /// <summary>
    /// True, если строка не привязана к конкретной цели (целевой EntityId == 0).
    /// Такие строки подсвечиваются в UI и блокируют запуск сценария.
    /// </summary>
    public bool IsUnbound => _targetEntityId == 0;

    /// <summary>
    /// True, если цель — другой зарегистрированный NPC (не сам владелец). Attitude к другому NPC
    /// выводится из Liking прямого ребра (статья, III-A-2) и недоступно для редактирования в этой
    /// таблице. Attitude к себе и к не-NPC сущностям берётся из Appraisal.
    /// </summary>
    public bool IsReadOnly => _targetEntityId != _ownerId && _engine.TryGetState(_targetEntityId, out _);

    public float Attitude
    {
        get
        {
            // Attitude к другому NPC — из Liking прямого ребра; к себе и не-NPC — из Appraisal.
            if (_targetEntityId != _ownerId && _engine.TryGetState(_targetEntityId, out _))
            {
                var from = _engine.Graph.GetNode(_ownerId);
                var to = _engine.Graph.GetNode(_targetEntityId);
                if (from is not null && to is not null)
                {
                    var edge = _engine.Graph.GetEdge<SocialRelation>(from, to);
                    if (edge is not null)
                    {
                        return ((SocialRelation)edge.Relationship).Liking;
                    }
                }

                return SocialRelation.Neutral.Liking;
            }

            return TryGetOwner(out var owner) ? owner.Appraisal.GetAttitude(_targetEntityId) : 0f;
        }
        set
        {
            // Attitude к другому NPC живёт в SocialRelation на ребре графа и не редактируется здесь.
            // По ключу непривязанной строки (цель 0) в Appraisal не пишем: запись легла бы
            // по ключу 0 и делилась бы всеми непривязанными строками одного владельца.
            if (!IsUnbound &&
                (_targetEntityId == _ownerId || !_engine.TryGetState(_targetEntityId, out _)) && TryGetOwner(out var owner))
            {
                owner.Appraisal.SetAttitude(_targetEntityId, value);
            }

            OnPropertyChanged();
        }
    }

    private bool TryGetOwner([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out NpcState? owner) => _engine.TryGetState(_ownerId, out owner);

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
