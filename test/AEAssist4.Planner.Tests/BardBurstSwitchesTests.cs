using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **开关层**（用户 2026-11-03 第 ① 条：策略分两层，第一层决定爆发窗的进出时机）。
///
/// <para>
/// 这一组钉三件事：① 名单从事实表的形状推出来，四个开关全中、三首歌全不中；
/// ② 窗的开合由"开关状态在不在身上 + 开关转好没有"回答，不由任何相位常数回答；
/// ③ **窗外开关进不了候选域，但 `IsLegal` 照样说它合法**——这是"域里没有"与"不合法"
/// 两件事的分界，也是玩家手按那一发仍然打得出去的原因。
/// </para>
/// </summary>
public sealed class BardBurstSwitchesTests
{
    /// <summary>
    /// **四个爆发开关被认出，三首歌不被认成开关。**
    ///
    /// <para>
    /// 名字写在这里是**断言**不是实现：实现从 `AppliedStatuses` 的形状推，
    /// 这条用例说的是"按那个形状推出来的确实是这四个"。
    /// </para>
    /// </summary>
    [Fact]
    public void TheFourBurstSwitchesAreRecognizedAndSongsAreNot()
    {
        var switches = new List<string>();
        var songs = new List<string>();
        foreach (var spec in BardActionTable.Actions)
        {
            if (BardBurstSwitches.IsSwitch(in spec))
                switches.Add(spec.Key);
            else if (BardBurstSwitches.IsSongStatus(FirstSelfStatus(in spec)))
                songs.Add(spec.Key);
        }

        switches.Sort(StringComparer.Ordinal);
        Assert.Equal(["barrage", "battle-voice", "radiant-finale", "raging-strikes"], switches);

        songs.Sort(StringComparer.Ordinal);
        Assert.Equal(["armys-paeon", "mages-ballad", "wanderers-minuet"], songs);
    }

    /// <summary>
    /// **有任一开关转好 ⇒ 窗开着；全部在冷却且身上没状态 ⇒ 窗关着。**
    ///
    /// <para>
    /// 这条钉的是"欠着的那一窗"：判据里没有任何相位常数，所以"关爆发 60 秒后解除"
    /// 必然在下一帧就恢复，而不是等下一次队伍支援窗。
    /// </para>
    /// </summary>
    [Fact]
    public void AReadySwitchOpensTheWindowAndFullCooldownClosesIt()
    {
        var kernel = new BardPlanningKernel(long.MaxValue);
        var start = kernel.CreateStart();

        // 起点：所有开关都满层 ⇒ 窗开着。
        var allReady = start;
        allReady.BurstWindowKnown = false;
        Assert.True(BardBurstWindow.IsOpen(in allReady), "a fresh fight must have its first window open");

        // 把每个开关的复唱组都压成"0 层、还要 30 秒" ⇒ 窗关着。
        var cooling = start;
        var cooled = 0;
        for (var index = 0; index < cooling.RecastGroupCount; index++)
        {
            ref var slot = ref cooling.RecastGroups[index];
            if (!slot.IsUsed)
                continue;
            if (!IsSwitchGroup(slot.GroupKey))
                continue;
            slot.Charges = 0;
            slot.MaxCharges = 1;
            slot.NextChargeAtMs = cooling.NowMs + 30_000;
            cooled++;
        }

        Assert.True(cooled > 0, "the start state must carry recast slots for the burst switches");
        Assert.False(BardBurstWindow.IsOpen(in cooling), "every switch on cooldown must close the window");

        // 身上挂着猛者 ⇒ 窗在跑，即使所有开关都在冷却（刚开完的那 20 秒）。
        var bursting = cooling;
        bursting.SelfStatuses[0].StatusId = BardDamageModifiers.RagingStrikes;
        bursting.SelfStatuses[0].ExpiresAtMs = bursting.NowMs + 20_000;
        bursting.SelfStatusCount = Math.Max(1, bursting.SelfStatusCount);
        Assert.True(BardBurstWindow.IsOpen(in bursting), "a live burst status keeps the window open");
    }

    /// <summary>
    /// **窗外：开关不进候选域，但 `IsLegal` 仍然放行。**
    ///
    /// <para>
    /// 两件事必须同时成立。只钉"不在候选里"会让"窗外的开关变成非法动作"也能过，
    /// 而那会让玩家手按的那一发被规划器判成不可行——归属门 G14 的注释里写着同一条理由。
    /// </para>
    /// </summary>
    [Fact]
    public void OutsideTheWindowSwitchesLeaveTheDomainButStayLegal()
    {
        // **只改窗标志，不改复唱。** 复唱压成 0 层会让 `IsLegal` 以"没充能"拒绝，
        // 那条理由与开关层无关，会把"窗外仍然合法"这条判据变成对另一个门的检验。
        var kernel = new BardPlanningKernel(long.MaxValue);
        var closed = kernel.CreateStart();
        closed.BurstWindowKnown = true;
        closed.InBurstWindow = false;

        Span<PlanAction> candidates = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(in closed, candidates, out _);
        for (var index = 0; index < count; index++)
        {
            var spec = BardActionTable.Find(candidates[index].ActionId);
            if (spec is null)
                continue;
            Assert.False(BardBurstSwitches.IsSwitch(spec), $"{spec.Key} entered the domain outside the window");
        }

        Assert.True(
            kernel.IsLegal(in closed, PlanAction.Of(101, PlanActionKind.Ogcd, PlanTarget.Self), out var reason),
            $"a burst switch must stay legal outside the window; the player can still press it (reason: {reason})");

        // 反向对照：窗开着时它必须回到域里，否则这条用例会被"域永远是空的"骗过。
        var open = closed;
        open.InBurstWindow = true;
        var openCount = kernel.CandidateActions(in open, candidates, out _);
        var sawSwitch = false;
        for (var index = 0; index < openCount; index++)
        {
            var spec = BardActionTable.Find(candidates[index].ActionId);
            if (spec is not null && BardBurstSwitches.IsSwitch(spec))
                sawSwitch = true;
        }

        Assert.True(sawSwitch, "inside the window at least one switch must enter the domain");
    }

    /// <summary>没报窗（`BurstWindowKnown == false`）时一律按"开着"处理：教师与夹具不填它。</summary>
    [Fact]
    public void AnUnknownWindowNeverPrunesAnything()
    {
        var kernel = new BardPlanningKernel(long.MaxValue);
        // **不动复唱**：这条用例要验的是"窗未知时不剪"，不是"冷却中的开关也能进域"。
        var state = kernel.CreateStart();
        state.BurstWindowKnown = false;
        state.InBurstWindow = false;

        Span<PlanAction> candidates = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(in state, candidates, out _);
        var switches = 0;
        for (var index = 0; index < count; index++)
        {
            var spec = BardActionTable.Find(candidates[index].ActionId);
            if (spec is not null && BardBurstSwitches.IsSwitch(spec))
                switches++;
        }

        Assert.True(switches > 0, "an unknown window must not prune the burst switches");
    }

    private static uint FirstSelfStatus(in BardActionSpec spec)
    {
        foreach (var applied in spec.AppliedStatuses)
        {
            if (string.Equals(applied.Side, "self", StringComparison.Ordinal))
                return applied.StatusId;
        }

        return 0u;
    }

    private static bool IsSwitchGroup(int groupKey)
    {
        foreach (var spec in BardActionTable.Actions)
        {
            if (BardBurstSwitches.IsSwitch(in spec) && BardActionTable.GroupKeyOf(in spec) == groupKey)
                return true;
        }

        return false;
    }
}
