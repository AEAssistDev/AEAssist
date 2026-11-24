using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// **动作空间**：诗人这台策略能考虑的每一个动作，以及它们的静态事实（车道、规范 id、目标形状、群体标签）。
///
/// <para>
/// 这个类型的存在就是为了让"哪些动作值得考虑"这个问题在代码里**没有回答者**：候选由这里逐条展开，
/// 每条动作只要事实表里有、没被高级形态替换、机制上合法，就进候选。任何"这个阶段先不要考虑它"的判断
/// 都属于约束（<see cref="BardConstraintRole"/>）或策略（<see cref="IPolicyProvider"/>），不在这里。
/// </para>
/// <para>
/// 它只做三件事：把目录项翻译成 (机制侧 id, 事实规格, 车道)，报告"这一发为什么没有事实"，
/// 以及给出**静态**的群体标记。目标枚举、合法性、估值、选择都不在这里。
/// </para>
/// </summary>
public static class BardCatalog
{
    /// <summary>动作空间大小（= 目录枚举长度）。</summary>
    public static int Count => BardActions.Count;

    /// <summary>按序号取一条目录动作。</summary>
    /// <param name="index">0 到 <see cref="Count"/> 之间。</param>
    public static BardAction At(int index) => (BardAction)index;

    /// <summary>目录序号。</summary>
    /// <param name="catalog">目录动作。</param>
    public static int IndexOf(BardAction catalog) => (int)catalog;

    /// <summary>这一发属于哪条车道（由目录标签这一静态事实决定，不看此刻状态）。</summary>
    /// <param name="catalog">目录动作。</param>
    public static PlanActionKind LaneOf(BardAction catalog)
    {
        ref readonly var definition = ref BardActions.Of(catalog);
        return (definition.Tags & BardActionTag.Gcd) != 0 ? PlanActionKind.Gcd : PlanActionKind.Ogcd;
    }

    /// <summary>这一发是不是AoE 技能（目录标签这一静态事实）。</summary>
    /// <param name="catalog">目录动作。</param>
    public static bool IsAoe(BardAction catalog) => (BardActions.Of(catalog).Tags & BardActionTag.Aoe) != 0;

    /// <summary>
    /// 把一条目录动作翻译成决策面的条目；翻译不出来时给出原因，而不是静默跳过。
    ///
    /// <para>
    /// 三种"没有事实"互不相同：目录项没有机制侧 id（药水这类不在决策域里的东西）、事实表里没有这个 id
    /// （事实缺失）、这一发已经被更高等级形态替换（低级形态不进域，否则同一发会被算两次）。
    /// </para>
    /// </summary>
    /// <param name="catalog">目录动作。</param>
    /// <param name="entry">翻译结果；返回 false 时无意义。</param>
    /// <param name="rejection">翻译不出来的原因。</param>
    public static bool TryDescribe(BardAction catalog, out BardCatalogEntry entry, out BardCandidateRejection rejection)
    {
        entry = default;
        ref readonly var definition = ref BardActions.Of(catalog);
        if (!BardActions.IsRoutineAction(catalog))
        {
            rejection = BardCandidateRejection.FrameworkManaged;
            return false;
        }

        if (definition.CanonicalId == 0 || definition.CanonicalId > int.MaxValue)
        {
            rejection = BardCandidateRejection.NoCanonicalId;
            return false;
        }

        var actionId = (int)definition.CanonicalId;
        var spec = BardActionTable.Find(actionId);
        if (spec is null)
        {
            rejection = BardCandidateRejection.NoFacts;
            return false;
        }

        if (BardActionTable.IsSuperseded(actionId))
        {
            rejection = BardCandidateRejection.Superseded;
            return false;
        }

        entry = new BardCatalogEntry(
            actionId,
            spec,
            LaneOf(catalog),
            IsAoe(catalog),
            BardActionTable.RequiresHostileTarget(spec));
        rejection = BardCandidateRejection.None;
        return true;
    }
}
