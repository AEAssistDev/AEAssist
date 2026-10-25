using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// W1 的两个实验钩子（窗内序号强制 + 时段禁用）合在一起的那一份状态（§4）。
///
/// 一份实例同时交给 `PolicyRotationHost`（决策侧：查窗口、查 ban 名单）与 `BardEpisodeRunner`
/// （记账侧：世界回执里喂 `NoteSubmitted`）。**两侧必须是同一个对象**——计划里的提交槽位只在
/// 世界真的接受了那一发时前进，而那是 runner 才看得到的读数（§12.4 第 1 条）。
///
/// 构造时把两条结构性约束挡在这里：计划窗口两两不许重叠（同一时刻最多一个计划，
/// `PlanAt` 才有唯一答案）；**同一动作**的 ban 区间两两不许重叠（同一发不要被两条规则各禁一次，
/// 否则"这条 ban 生效了吗"没法归因）。
/// </summary>
public sealed class GcdInterventions
{
    private readonly ForcedGcdPlan[] _plans;
    private readonly BannedGcdWindow[] _bans;

    /// <summary>构造。两个参数都可以为 null（= 没有这类干预）。</summary>
    /// <param name="plans">窗内序号强制计划；窗口不得两两重叠。</param>
    /// <param name="bans">时段禁用；同一动作的区间不得两两重叠。</param>
    public GcdInterventions(
        IReadOnlyList<ForcedGcdPlan>? plans = null,
        IReadOnlyList<BannedGcdWindow>? bans = null)
    {
        _plans = plans is null ? [] : [.. plans];
        foreach (var plan in _plans)
            ArgumentNullException.ThrowIfNull(plan, nameof(plans));
        for (var left = 0; left < _plans.Length; left++)
            for (var right = left + 1; right < _plans.Length; right++)
                if (Overlaps(_plans[left].WindowStartMs, _plans[left].WindowEndMs,
                        _plans[right].WindowStartMs, _plans[right].WindowEndMs))
                {
                    throw new ArgumentException(
                        $"Forced GCD plans overlap: [{_plans[left].WindowStartMs}, {_plans[left].WindowEndMs}) "
                        + $"and [{_plans[right].WindowStartMs}, {_plans[right].WindowEndMs}).",
                        nameof(plans));
                }

        _bans = bans is null ? [] : [.. bans];
        foreach (var ban in _bans)
            ArgumentNullException.ThrowIfNull(ban, nameof(bans));
        for (var left = 0; left < _bans.Length; left++)
            for (var right = left + 1; right < _bans.Length; right++)
            {
                if (!Overlaps(_bans[left].FromMs, _bans[left].ToMs, _bans[right].FromMs, _bans[right].ToMs))
                    continue;
                if (!SharesAction(_bans[left], _bans[right]))
                    continue;
                throw new ArgumentException(
                    $"Banned GCD windows overlap for the same action: [{_bans[left].FromMs}, {_bans[left].ToMs}) "
                    + $"and [{_bans[right].FromMs}, {_bans[right].ToMs}).",
                    nameof(bans));
            }
    }

    /// <summary>声明过的强制计划（诊断用）。</summary>
    public IReadOnlyList<ForcedGcdPlan> Plans => _plans;

    /// <summary>声明过的时段禁用（诊断用）。</summary>
    public IReadOnlyList<BannedGcdWindow> Bans => _bans;

    /// <summary>这个时刻落在哪份计划里；没有就是 null（构造校验保证最多一份）。</summary>
    public ForcedGcdPlan? PlanAt(long atMs)
    {
        foreach (var plan in _plans)
            if (plan.Contains(atMs))
                return plan;
        return null;
    }

    /// <summary>这一发在这个时刻是否被禁（任一条 ban 命中即可）。</summary>
    public bool IsBanned(BardAction action, long atMs)
    {
        foreach (var ban in _bans)
            if (ban.Contains(action, atMs))
                return true;
        return false;
    }

    /// <summary>
    /// 世界刚刚接受了一发（由 `BardEpisodeRunner.ObserveSubmissions` 调用）。
    ///
    /// 这里同时算两件事，顺序不能反：
    /// 1. 先抓"这一槽本来要强制谁"（`NextForced` 在推进之前就是要被替换的那一槽）；
    /// 2. 再推进提交槽位；然后拿**世界回执里的动作 id** 与 1 比对——只有真的交出去的就是它，
    ///    才记 <see cref="ForcedGcdPlan.ForcedApplied"/>。
    ///
    /// 为什么 `ForcedApplied` 不记在返回 intent 的地方：返回 intent 不等于交出去了（宿主可能拒掉这一发，
    /// 同一格里也可能先交了别的），那会把"打算强制"高报成"强制生效"（§12.4 第 1 条）。
    ///
    /// 只有 GCD 才推进计划槽位：oGCD 不占 GCD 槽，数进来会把"第 k 个 GCD"整条算错。
    /// </summary>
    public void NoteSubmitted(long atMs, bool isGcd, uint actionId)
    {
        if (!isGcd)
            return;
        if (PlanAt(atMs) is not { } plan)
            return;
        var expected = plan.NextForced;
        plan.NoteSubmitted();
        if (expected is not { } forced)
            return;
        if (!BardActions.TryFindByCanonicalId(actionId, out var actual))
            return;
        if (actual == forced)
            plan.NoteForcedApplied();
    }

    // 半开区间相交：[a0, a1) 与 [b0, b1) 有公共时刻 iff a0 < b1 且 b0 < a1（首尾相接不算重叠）。
    private static bool Overlaps(long leftStart, long leftEnd, long rightStart, long rightEnd) =>
        leftStart < rightEnd && rightStart < leftEnd;

    private static bool SharesAction(BannedGcdWindow left, BannedGcdWindow right)
    {
        foreach (var action in left.Actions)
            foreach (var other in right.Actions)
                if (action == other)
                    return true;
        return false;
    }
}
