using AEAssist.ACR.Shared;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// <see cref="BardBurstAnchor"/> 的回归：锚从事实表推出来，非锚开关只在锚挂着时才进候选域。
///
/// <para>
/// 手算预期：事实表里能当锚的只有"自身状态增伤倍率 &gt; 1"的开关。按
/// <see cref="BardDamageModifiers.MultiplierOf"/> 排：猛者强击 101 挂 125（×1.15）最大；
/// 光明神的最终乐章 25785 挂 2964（按 1 层尾声 ×1.02）；三首歌 ×1.01 且压根不算开关。
/// 战斗之声 118 挂的是 141，而 141 改的是**判定概率**不是增伤倍率 ⇒ 它当不了锚。
/// </para>
/// </summary>
public sealed class BardBurstAnchorTests
{
    private const long HorizonMs = 60_000;
    private const uint TargetObjectId = 7u;
    private const int RagingStrikes = 101;
    private const int BattleVoice = 118;
    private const int RadiantFinale = 25_785;
    private const int Barrage = 107;
    private const int BurstShot = 16_495;

    [Fact]
    public void TheAnchorIsTheSwitchWithTheLargestSelfMultiplier()
    {
        Assert.Equal(RagingStrikes, BardBurstAnchor.AnchorActionId);
        Assert.True(BardBurstAnchor.IsAnchor(RagingStrikes));
        Assert.False(BardBurstAnchor.IsAnchor(BattleVoice));
        Assert.False(BardBurstAnchor.IsAnchor(RadiantFinale));
        Assert.False(BardBurstAnchor.IsAnchor(Barrage));
    }

    [Fact]
    public void ANonAnchorSwitchMayNotBeOfferedWhileTheAnchorIsAbsent()
    {
        var kernel = new BardPlanningKernel(HorizonMs);
        var state = Engaged(kernel);

        Assert.False(BardBurstAnchor.IsLive(in state));
        Assert.False(BardBurstAnchor.MayOffer(in state, Spec(BattleVoice)));
        Assert.False(BardBurstAnchor.MayOffer(in state, Spec(RadiantFinale)));
        Assert.False(BardBurstAnchor.MayOffer(in state, Spec(Barrage)));

        // 锚自己必须放行，否则爆发窗永远开不起来。
        Assert.True(BardBurstAnchor.MayOffer(in state, Spec(RagingStrikes)));
    }

    [Fact]
    public void ANonAnchorSwitchIsOfferedOnceTheAnchorIsLive()
    {
        var kernel = new BardPlanningKernel(HorizonMs);
        var state = Apply(kernel, Engaged(kernel), RagingStrikes);

        Assert.True(BardBurstAnchor.IsLive(in state));
        Assert.True(BardBurstAnchor.MayOffer(in state, Spec(BattleVoice)));
        Assert.True(BardBurstAnchor.MayOffer(in state, Spec(RadiantFinale)));
        Assert.True(BardBurstAnchor.MayOffer(in state, Spec(Barrage)));
    }

    [Fact]
    public void TheGateNeverSpeaksAboutActionsThatAreNotSwitches()
    {
        var kernel = new BardPlanningKernel(HorizonMs);
        var state = Engaged(kernel);

        // 普通 GCD 与 oGCD 都不是开关：这一层一律放行，拦它们的是 IsLegal 与各自的域门。
        Assert.True(BardBurstAnchor.MayOffer(in state, Spec(BurstShot)));
        Assert.True(BardBurstAnchor.MayOffer(in state, Spec(7_409)));
        Assert.True(BardBurstAnchor.MayOffer(in state, Spec(7_406)));
    }

    private static BardActionSpec Spec(int actionId)
    {
        var spec = BardActionTable.Find(actionId);
        Assert.NotNull(spec);
        return spec!;
    }

    private static PlannerState Engaged(BardPlanningKernel kernel)
    {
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
