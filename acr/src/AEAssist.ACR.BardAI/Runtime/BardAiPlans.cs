using AEAssist.ACR.BardAI.Bard;
using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 本包声明的起手 plan：序列在 `Bard/BardOpeners.cs`，这里翻成 `PlanDefinition`（目录换成本包的
/// <see cref="BardActions"/>）。生产装配不声明它们（`BardOpenerGate` 只表达「第 N 拍开完双团辅」
/// 这个期望），它们只服务离线对照与训练器。
/// </summary>
internal static class BardAiPlans
{
    /// <summary>起手整段的截止时间：与手写包同一口径（一段起手最长 45 秒）。</summary>
    private const long OpenerDeadlineMs = 45_000;

    /// <summary>
    /// 构建全部内置起手，不带每步复检；只用于「列 plan 清单」这类与执行无关的场合。
    /// 显式零参重载是因为有地方按名字反射取 `Build`：可选参数在反射里不算零参。
    /// </summary>
    public static IReadOnlyList<PlanDefinition> Build() => Build(control: null);

    /// <summary>构建全部内置起手，并把 <paramref name="control"/> 作为每一步的复检判据。</summary>
    /// <param name="control">玩家控制面；null = 一律放行。</param>
    /// <param name="includePotion">
    /// false = 整场禁用爆发药（训练器 `--potion=off`）：药水步不经过候选域，plan 执行面也不看药水判据，
    /// 所以只能在这里剔除。
    /// </param>
    /// <remarks>
    /// 不追加 `opener.prepull`：预拉由规划器按落地延迟自己算（`PlannerState.InCountdown` +
    /// `BardPlanningKernel` 的预拉门），写死 id 的 plan 会在规划器已决定「这一发不该拉」时照样按出去。
    /// </remarks>
    public static IReadOnlyList<PlanDefinition> Build(BardControl? control, bool includePotion = true)
    {
        var plans = new List<PlanDefinition>(BardOpeners.All.Count);
        foreach (var openerKey in BardOpeners.All)
        {
            if (BardOpeners.Sequence(openerKey) is not { } sequence)
                continue;

            var steps = includePotion
                ? sequence
                : Array.FindAll(sequence, step => step.Action?.Value != "potion");
            plans.Add(PlanSequence.BuildOpener(
                openerKey, OpenerDeadlineMs, steps, BardActions.Entries, GuardFor(control)));
        }

        return plans;
    }

    /// <summary>
    /// 每一步提交前的复检判据：只在请求 plan 之前问一遍的话，起手跑到第 3 步时按下热键挡不住第 4 步。
    /// <paramref name="control"/> 为 null 时返回一律放行的守卫（构建 plan 与执行 plan 是两件事）。
    /// 药水/道具由宿主解析（`CanonicalId = 0`），不在 <see cref="BardAction"/> 决策空间里，这一层没有它们的判据。
    /// </summary>
    private static Func<ActionCatalogKey, bool> GuardFor(BardControl? control)
    {
        if (control is null)
            return static _ => true;

        return key =>
            key.Value == "potion"
            || !BardActions.TryParseKey(key.Value, out var actionId)
            || !control.IsBlocked(actionId);
    }

    /// <summary>
    /// 玩家手动控制是否允许这一套起手整段跑完：序列里每一步的动作都不在禁用名单/类别开关里。
    /// 固定序列不走策略的候选集，mask 拦不住，所以必须在请求 plan 之前挡住。
    /// </summary>
    public static bool AllowedBy(string openerKey, BardControl control)
    {
        if (BardOpeners.Sequence(openerKey) is not { } sequence)
            return false;
        foreach (var step in sequence)
        {
            if (step.Action is not { } actionKey)
                continue;
            var key = actionKey.Value;
            if (key == "potion")
                continue;
            if (BardActions.TryParseKey(key, out var actionId) && control.IsBlocked(actionId))
                return false;
        }

        return true;
    }
}
