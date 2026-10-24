using System.ComponentModel;
using System.Runtime.CompilerServices;
using RelationshipCore.Dynamics;
using RelationshipCore.Simulation;

namespace RelationshipSimulator;

/// <summary>
/// Строка таблицы начальных отношений. Пара (FromId, ToId) задаётся при создании и не меняется:
/// строки генерируются по составу персонажей, а не вводятся пользователем. Значения НЕ кэшируются
/// в полях — геттеры читают модель напрямую. Благодаря этому пересоздание строк при изменении
/// состава персонажей ничего не теряет: данные живут в графе, строка — только представление.
/// Так же устроены AttitudeRow и PraiseRow.
/// </summary>
public sealed class InitialRelationRow : INotifyPropertyChanged
{
    private SocialDynamicsEngine _engine;

    public InitialRelationRow(SocialDynamicsEngine engine, int fromId, int toId)
    {
        _engine = engine;
        FromId = fromId;
        ToId = toId;
    }

    /// <summary>
    /// Переподключает строку к новому экземпляру движка после его замены (атомарный коммит
    /// прогона, §8.3): данные живут в графе, поэтому достаточно сменить ссылку на движок —
    /// без пересоздания строки и событий CollectionChanged.
    /// </summary>
    public void Rebind(SocialDynamicsEngine engine)
    {
        _engine = engine;
        NotifyAll();
    }

    public int FromId { get; }

    public int ToId { get; }

    /// <summary>
    /// Есть ли отношение FromId → ToId. Снятый флажок означает, что персонажи не знакомы
    /// и друг о друге не слышали (ребра в графе нет). Поставленный — что отношение существует,
    /// в том числе с нулевыми значениями: это «знакомы, отношусь нейтрально».
    /// Различие содержательно, см. ADR-012.
    /// </summary>
    public bool Exists
    {
        get => _engine.GetInitialRelation(FromId, ToId) is not null;
        set
        {
            if (value)
            {
                // Ребро создаётся с нулевыми значениями, только если его не было:
                // повторная постановка флажка не должна обнулять введённые значения.
                if (_engine.GetInitialRelation(FromId, ToId) is null)
                {
                    _engine.SetInitialRelation(FromId, ToId, SocialRelation.Neutral);
                }
            }
            else
            {
                // Значения при снятии флажка теряются намеренно и безвозвратно: строка покажет
                // нули, потому что читает отсутствующее ребро. Хранить снятые значения «на
                // потом» — значит ввести состояние вне графа, ради устранения которого и
                // затеян этот раунд.
                _engine.RemoveRelation(FromId, ToId);
            }

            NotifyAll();
        }
    }

    public float Liking
    {
        get => Relation?.Liking ?? 0f;
        set => SetValue(rel => new SocialRelation(value, rel.Dominance, rel.Familiarity, rel.Solidarity));
    }

    public float Dominance
    {
        get => Relation?.Dominance ?? 0f;
        set => SetValue(rel => new SocialRelation(rel.Liking, value, rel.Familiarity, rel.Solidarity));
    }

    public float Familiarity
    {
        get => Relation?.Familiarity ?? 0f;
        set => SetValue(rel => new SocialRelation(rel.Liking, rel.Dominance, value, rel.Solidarity));
    }

    public float Solidarity
    {
        get => Relation?.Solidarity ?? 0f;
        set => SetValue(rel => new SocialRelation(rel.Liking, rel.Dominance, rel.Familiarity, value));
    }

    /// <summary>Пересобрать уведомления после внешнего изменения модели.</summary>
    public void Refresh() => NotifyAll();

    private SocialRelation? Relation => _engine.GetInitialRelation(FromId, ToId);

    /// <summary>
    /// Пишет изменённую компоненту в модель. При снятом флажке (ребра нет) ничего не делает —
    /// ввод значения не должен молча создавать отношение.
    /// </summary>
    private void SetValue(Func<SocialRelation, SocialRelation> change)
    {
        var current = Relation;
        if (current is null)
        {
            // Попытка откатить отображение к фактическому (нулевому) значению.
            NotifyAll();
            return;
        }

        // SetInitialRelation сбрасывает историю ребра к одной записи — это и есть правка
        // НАЧАЛЬНОГО значения: результаты прошлого прогона становятся устаревшими.
        _engine.SetInitialRelation(FromId, ToId, change(current));
        NotifyAll();
    }

    /// <summary>
    /// Уведомляем обо всех свойствах: SetInitialRelation сбрасывает историю ребра,
    /// и это может затронуть отображение любой компоненты.
    /// </summary>
    private void NotifyAll()
    {
        OnPropertyChanged(nameof(Exists));
        OnPropertyChanged(nameof(Liking));
        OnPropertyChanged(nameof(Dominance));
        OnPropertyChanged(nameof(Familiarity));
        OnPropertyChanged(nameof(Solidarity));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
