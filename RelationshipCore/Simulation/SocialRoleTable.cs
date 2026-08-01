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
    private readonly Dictionary<(string From, string To), SocialRelation> _baselines = new();

    /// <summary>Задаёт стартовое SocialRelation "с точки зрения" fromRole по отношению к toRole.</summary>
    public void Set(string fromRole, string toRole, SocialRelation relation) =>
        _baselines[(fromRole, toRole)] = relation;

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
                if (!_baselines.TryGetValue((fromRole, toRole), out var relation))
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
    /// окружению (статья, III-D-2): значение делится на максимальную солидарность роли
    /// fromRoles с ролями любого персонажа из localUniverse.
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

        // Если максимум совпадает с базовым значением (окружение из одного собеседника
        // с той же ролью) или равен нулю — нормировка тождественна/невозможна.
        if (maxSolidarity <= 0f || MathF.Abs(maxSolidarity - baseRelation.Solidarity) < 1e-6f)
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
