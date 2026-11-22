using AEAssist.ACR.BardAI.Bard;
using AEAssist4.JobPack.Bard;
using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 本包声明的起手 plan：序列本身在 `src/AEAssist.ACR.BardAI/Bard/BardOpeners.cs`，
/// 这里只把它翻译成 `PlanDefinition`（目录换成本包的 `<see cref="BardActions"/>`）。
/// 为什么包内仍留这份固定起手（生产装配不声明它）：策略是**每帧独立 argmax**，表达不了"这一发之后立刻接那一发"。
/// 近最优计划愿意拿一点自己的伤害换队友伤害，把爆发压进团辅窗口，
/// 而每帧打分够不到这个顺序——它由每格两个 oGCD 插槽与三件零威力开关的先后定住。
/// 所以起手交给数据（固定序列），起手之后才交回策略。生产装配不声明这些 plan（`BardOpenerGate` 只表达
/// "第 N 拍开完双团辅"这个期望），它们只服务离线对照与训练器。
/// </summary>
internal static class BardAiPlans
{
    /// <summary>起手整段的截止时间：与手写包同一口径（一段起手最长 45 秒）。</summary>
    private const long OpenerDeadlineMs = 45_000;

    /// <summary>
    /// 构建全部内置起手，**不带每步复检**。只用于"列 plan 清单"这类与执行无关的场合——
    /// 生产装配走 <see cref="Build(BardControl?)"/>。
    ///
    /// <para>
    /// 显式写成零参重载（而不是靠可选参数）是因为有地方按名字反射取 `Build`：
    /// 可选参数在**反射**里不算零参，`Type.EmptyTypes` 会取不到方法，
    /// 而那在读数上表现为"plan 构建失败"。
    /// </para>
    /// </summary>
    public static IReadOnlyList<PlanDefinition> Build() => Build(control: null);

    /// <summary>构建全部内置起手，并把 <paramref name="control"/> 作为每一步的复检判据。</summary>
    /// <param name="control">玩家控制面；null = 一律放行。</param>
    /// <param name="includePotion">
    /// false = 整场禁用爆发药（训练器 `--potion=off`）：序列里的药水步不生成。
    /// 药水步不经过候选域，plan 执行面也不看药水判据，所以只能在这里剔除。
    /// </param>
    /// <remarks>
    /// **不追加 `opener.prepull`。** 把"倒计时 1.5 秒预铺狂风蚀箭"钉成一条 plan 会是**第二套预拉逻辑**：
    /// 预拉由规划器按落地延迟自己算（`PlannerState.InCountdown` +
    /// `BardPlanningKernel` 的预拉门），而写死 id 的 plan 会在规划器已经决定"这一发不该拉"时照样把技能按出去。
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
    /// <summary>
    /// **每一步提交前的复检判据**。
    ///
    /// <para>
    /// `<see cref="AllowedBy"/>` 只在**请求 plan 之前**问一遍的话，"起手跑到第 3 步时
    /// 按下热键关爆发"不会挡住第 4 步——一次请求通过之后整段序列不再问任何问题。
    /// 把这个委托交给 `PlanSequence` 的**每一步**，才叫"每一步都被复检"。
    /// </para>
    /// <para>
    /// <paramref name="control"/> 为 null 时返回"一律放行"的守卫：构建 plan 与执行 plan 是两件事，
    /// 而判据要的是"此刻的控制状态"，那只有执行期才有。生产装配
    /// （`BardAiRotationEntry.Create(control, host)`）传入真实 control，于是每步都真的被问一次。
    /// </para>
    /// <para>
    /// 药水/道具由宿主解析（`CanonicalId = 0`），不在 `BardAction` 决策空间里，所以这一层
    /// **没有**关于它们的判据——放行是如实的"我不知道"，而不是"跳过复检"。
    /// 守卫位置仍在药水短路**之前**，判据要加就加在这个位置。
    /// </para>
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
    /// 玩家手动控制是否允许这一套起手整段跑完：序列里**每一步**的动作都不在禁用名单/类别开关里。
    /// 一条被关掉的技能出现在固定序列里，mask 是拦不住的（plan 不走策略的候选集），
    /// 所以"关爆发/关 DoT/禁用某技能"必须在这里挡在**请求 plan 之前**——
    /// 否则玩家关掉爆发，起手照样把猛者/战斗之声/光明神/纷乱箭按出去。
    /// 药水不在 <see cref="BardAction"/> 决策空间里（`CanonicalId = 0`，由宿主解析），不参与这条判据。
    /// </summary>
    public static bool AllowedBy(string openerKey, BardControl control)
    {
        if (SequenceOf(openerKey) is not { } sequence)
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

    private static SequenceStep[]? SequenceOf(string openerKey) => BardOpeners.Sequence(openerKey);
}

