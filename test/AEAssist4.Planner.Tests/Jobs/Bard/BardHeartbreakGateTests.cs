using AEAssist.ACR.Shared;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// <see cref="BardHeartbreakGate"/> 的回归：军神期间充能没满时，碎心箭不进候选域，留给下一轮放浪神窗。
///
/// <para>
/// 手算预期：军神 34 秒（8.6 万毫秒起点，切口在剩余 11 秒），碎心箭/死亡箭雨共用 3 层、15 秒一层。
/// 窗口就是下一轮放浪神的起点，所以"离窗口多远" = 12 万 − 当前周期位置。
/// </para>
/// </summary>
public sealed class BardHeartbreakGateTests
{
    private const long HorizonMs = 60_000;
    private const uint TargetObjectId = 7u;
    private const int ArmysPaeon = 116;
    private const int WanderersMinuet = 3_559;
    private const int MagesBallad = 114;
    private const int HeartbreakShot = 36_975;
    private const int BurstShot = 16_495;
    private const int RainOfDeath = 117;

    [Fact]
    public void TheGateIsAboutTheSharedChargeGroup()
    {
        // 判据挂在事实表的共享复唱组上：碎心箭与死亡箭雨同组（攒的是同一份资源），
        // 而普通 GCD 不在这一组里。组键从事实表读，不写死 id 或组号。
        Assert.Equal(
            BardActionTable.GroupKeyOf(Spec(HeartbreakShot)),
            BardActionTable.GroupKeyOf(Spec(RainOfDeath)));
        Assert.NotEqual(
            BardActionTable.GroupKeyOf(Spec(HeartbreakShot)),
            BardActionTable.GroupKeyOf(Spec(BurstShot)));

        // 不在这一组的动作，无论歌与充能都不受这门影响。
        var kernel = new BardPlanningKernel(HorizonMs);
        var state = Sing(kernel, ArmysPaeon, remainingMs: 30_000, charges: 1);
        Assert.True(BardHeartbreakGate.ShouldOffer(in state, Spec(BurstShot)));
    }

    [Fact]
    public void OutsideArmysItDoesNotHold()
    {
        // 放浪神自己就是窗口；贤者在窗口之后——两处都没有"留给下一窗"的意义。
        var kernel = new BardPlanningKernel(HorizonMs);

        var wanderers = Sing(kernel, WanderersMinuet, remainingMs: 30_000, charges: 1);
        Assert.True(BardHeartbreakGate.ShouldOffer(in wanderers, Spec(HeartbreakShot)));

        var mages = Sing(kernel, MagesBallad, remainingMs: 30_000, charges: 1);
        Assert.True(BardHeartbreakGate.ShouldOffer(in mages, Spec(HeartbreakShot)));
    }

    [Fact]
    public void BelowFullChargesItHoldsForTheNextWanderers()
    {
        // 军神已唱 15 秒（剩余 30 秒），离下一轮放浪神 19 秒：攒着。
        var kernel = new BardPlanningKernel(HorizonMs);
        var state = Sing(kernel, ArmysPaeon, remainingMs: 30_000, charges: 1);

        Assert.False(BardHeartbreakGate.ShouldOffer(in state, Spec(HeartbreakShot)));
    }

    [Fact]
    public void AtFullChargesItSpendsSoTheRechargeKeepsRunning()
    {
        // 满层时复唱停走：窗口还有 19 秒、一层复唱只要 15 秒 ⇒ 现在交，交完还能在窗口前转回来。
        var kernel = new BardPlanningKernel(HorizonMs);
        var state = Sing(kernel, ArmysPaeon, remainingMs: 30_000, charges: 3);

        Assert.True(BardHeartbreakGate.ShouldOffer(in state, Spec(HeartbreakShot)));
    }

    [Fact]
    public void AtFullChargesItStillHoldsWhenTheWindowIsCloserThanOneRecharge()
    {
        // 军神已唱 33 秒（剩余 12 秒），窗口在 1 秒后：这时交出等于把一发便宜的换成贵的，
        // 而交出去的那一层也来不及转回来 ⇒ 留到窗口里打。
        var kernel = new BardPlanningKernel(HorizonMs);
        var state = Sing(kernel, ArmysPaeon, remainingMs: 12_000, charges: 3);

        Assert.False(BardHeartbreakGate.ShouldOffer(in state, Spec(HeartbreakShot)));
    }

    [Fact]
    public void AnUnreadableStateDoesNotBlockTheAction()
    {
        var bare = default(PlannerState);
        Assert.True(BardHeartbreakGate.ShouldOffer(in bare, Spec(HeartbreakShot)));
    }

    [Fact]
    public void TheKernelDropsTheHeldShotFromTheCandidateDomain()
    {
        var kernel = new BardPlanningKernel(HorizonMs);

        var held = Sing(kernel, ArmysPaeon, remainingMs: 30_000, charges: 1);
        Assert.DoesNotContain(Candidates(kernel, held), action => action.ActionId == HeartbreakShot);

        var capped = Sing(kernel, ArmysPaeon, remainingMs: 30_000, charges: 3);
        Assert.Contains(Candidates(kernel, capped), action => action.ActionId == HeartbreakShot);
    }

    private static List<PlanAction> Candidates(BardPlanningKernel kernel, PlannerState state)
    {
        Span<PlanAction> buffer = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(in state, buffer, out _);
        var list = new List<PlanAction>(count);
        for (var index = 0; index < count; index++)
            list.Add(buffer[index]);
        return list;
    }

    private static BardActionSpec Spec(int actionId)
    {
        var spec = BardActionTable.Find(actionId);
        Assert.NotNull(spec);
        return spec!;
    }

    private static BardSong SongOf(int actionId) => actionId switch
    {
        MagesBallad => BardSong.MagesBallad,
        ArmysPaeon => BardSong.ArmysPaeon,
        _ => BardSong.WanderersMinuet,
    };

    private static PlannerState Sing(BardPlanningKernel kernel, int song, long remainingMs, int charges)
    {
        var state = Engaged(kernel);
        if (BardMechanics.SongOf(in state) != (int)SongOf(song))
        {
            state = Apply(kernel, state, song);

            // 换歌那一下自己也带动画锁：不推过去的话后面读到的每一发都是"锁还在跑"。
            var cleared = kernel.AdvanceTo(state, state.NowMs + 3_000, source: null, events: null);
            Assert.True(cleared.IsValid);
            state = cleared.NextState;
        }

        Assert.True(state.SetGauge(PlanGaugeField.SongRemainingMs, (int)remainingMs, 0, PlanFactStamp.Applied));

        var groupKey = BardActionTable.GroupKeyOf(Spec(HeartbreakShot));
        var index = state.IndexOfRecastGroup(groupKey);
        Assert.True(index >= 0, "the facts table must declare the shared heartbreak charge group");
        var slot = state.RecastGroups[index];
        slot.Charges = (byte)charges;
        slot.NextChargeAtMs = PlannerClock.UnknownMs;
        slot.Stamp = PlanFactStamp.Applied;
        state.RecastGroups[index] = slot;
        return state;
    }

    private static PlannerState Engaged(BardPlanningKernel kernel)
    {
        // 与其余各门同一套起点：先铺贤者、打一发、推进到 GCD 就绪。
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(TargetObjectId, 1));
        state = Apply(kernel, state, 114);
        state = Apply(kernel, state, 7_406);
        var advanced = kernel.AdvanceTo(state, 9_000, source: null, events: null);
        Assert.True(advanced.IsValid);
        return advanced.NextState;
    }

    private static PlannerState Apply(BardPlanningKernel kernel, PlannerState state, int actionId)
    {
        var spec = Spec(actionId);
        var target = spec.IsGcd ? PlanTarget.EnemyOf(TargetObjectId, 1) : PlanTarget.Self;
        var action = PlanAction.Of(actionId, spec.Kind, target);
        Assert.True(kernel.Apply(state, action, source: null, out var next, out _));
        return next;
    }
}
