using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;

namespace RelationshipCore.Simulation;

/// <summary>
/// Начальные значения SocialRelation по паре социальных ролей (cop/gangster и т.п., раздел IV-B
/// статьи Ochs). Роль — генератор стартового состояния, не часть текущего SocialRelation и не
/// хранится на ребре; при нескольких общих ролях между двумя сущностями подходящие пары усредняются.
/// </summary>
public sealed class SocialRoleTable
{
    // OrdinalIgnoreCase + Trim ролей при Set (E4-K12): «Cop»/«COP »/«cop» — одна и та же роль,
    // иначе тихие опечатки в регистре/пробелах расщепляли бы одну роль на несколько записей.
    private readonly Dictionary<(string From, string To), SocialRelation> _baselines = new(RoleTupleComparer.Instance);

    /// <summary>Задаёт стартовое SocialRelation "с точки зрения" fromRole по отношению к toRole.</summary>
    public void Set(string fromRole, string toRole, SocialRelation relation)
    {
        ArgumentNullException.ThrowIfNull(fromRole);
        ArgumentNullException.ThrowIfNull(toRole);
        ArgumentNullException.ThrowIfNull(relation);
        _baselines[(Normalize(fromRole), Normalize(toRole))] = relation;
    }

    private static string Normalize(string role) => role.Trim();

    private sealed class RoleTupleComparer : IEqualityComparer<(string From, string To)>
    {
        public static readonly RoleTupleComparer Instance = new();

        public bool Equals((string From, string To) x, (string From, string To) y) =>
            StringComparer.OrdinalIgnoreCase.Equals(x.From, y.From) &&
            StringComparer.OrdinalIgnoreCase.Equals(x.To, y.To);

        public int GetHashCode((string From, string To) obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.From),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.To));
    }

    /// <summary>
    /// Усредняет SocialRelation по всем известным парам (одна роль из fromRoles) × (одна роль из
    /// toRoles). Возвращает SocialRelation.Neutral, если ни одна пара ролей не задана в таблице.
    /// </summary>
    public SocialRelation Resolve(IEnumerable<string> fromRoles, IEnumerable<string> toRoles)
    {
        float liking = 0f, dominance = 0f, familiarity = 0f, solidarity = 0f;
        int count = 0;

        foreach (var fromRole in fromRoles)
        {
            foreach (var toRole in toRoles)
            {
                if (!_baselines.TryGetValue((Normalize(fromRole), Normalize(toRole)), out var relation))
                {
                    continue;
                }

                liking += relation.Liking;
                dominance += relation.Dominance;
                familiarity += relation.Familiarity;
                solidarity += relation.Solidarity;
                count++;
            }
        }

        return count == 0
            ? SocialRelation.Neutral
            : new SocialRelation(liking / count, dominance / count, familiarity / count, solidarity / count);
    }

    /// <summary>
    /// Разрешает стартовое отношение с нормировкой solidarity по локальному социальному
    /// окружению (статья, III-D-2: «all members of the social local universe must be assigned
    /// a place across the entire scale of social distance»): значение делится на максимальную
    /// солидарность роли fromRoles с ролями любого персонажа из localUniverse, поэтому самый
    /// солидарный контрагент окружения всегда занимает верх шкалы (solidarity = 1.0).
    /// Нормировка ВСЕГДА меняет масштаб: перегрузка с localUniverse не эквивалентна перегрузке
    /// без него даже для окружения из одного контрагента.
    /// </summary>
    public SocialRelation Resolve(
        IEnumerable<string> fromRoles,
        IEnumerable<string> toRoles,
        IEnumerable<IEnumerable<string>> localUniverse)
    {
        var baseRelation = Resolve(fromRoles, toRoles);
        float maxSolidarity = 0f;
        foreach (var counterpartRoles in localUniverse)
        {
            var relation = Resolve(fromRoles, counterpartRoles);
            if (relation.Solidarity > maxSolidarity)
            {
                maxSolidarity = relation.Solidarity;
            }
        }

        // Делить не на что: ни один контрагент окружения не имеет положительной solidarity.
        if (maxSolidarity <= 0f)
        {
            return baseRelation;
        }

        return new SocialRelation(
            baseRelation.Liking,
            baseRelation.Dominance,
            baseRelation.Familiarity,
            MathF.Min(1f, baseRelation.Solidarity / maxSolidarity));
    }

    /// <summary>
    /// Инициализирует пару встречных прямых рёбер from&lt;-&gt;to значениями, усреднёнными из
    /// таблицы ролей независимо для каждого направления (SocialRelation несимметричен), через
    /// DeepGraph.AddCommonEdge.
    /// </summary>
    public void ApplyTo(
        DeepGraph graph, INode from, INode to, IEnumerable<string> fromRoles, IEnumerable<string> toRoles)
    {
        var forward = Resolve(fromRoles, toRoles);
        var backward = Resolve(toRoles, fromRoles);
        graph.AddCommonEdge(from, to, forward, backward);
    }

    /// <summary>
    /// Инициализирует пару встречных прямых рёбер from&lt;-&gt;to с нормировкой solidarity по
    /// локальному социальному окружению.
    /// </summary>
    public void ApplyTo(
        DeepGraph graph,
        INode from,
        INode to,
        IEnumerable<string> fromRoles,
        IEnumerable<string> toRoles,
        IEnumerable<IEnumerable<string>> localUniverse)
    {
        var forward = Resolve(fromRoles, toRoles, localUniverse);
        var backward = Resolve(toRoles, fromRoles, localUniverse);
        graph.AddCommonEdge(from, to, forward, backward);
    }
}
