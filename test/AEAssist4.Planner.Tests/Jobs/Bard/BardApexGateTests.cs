using AEAssist.ACR.Shared;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// <see cref="BardApexGate"/> 的回归：绝峰箭只在灵魂之声攒满、且爆发窗开着时才进候选域。
///
/// <para>
/// 手算预期：事实表里 16496（绝峰箭）自身的门槛是 <c>gauge-at-least soul-voice 20</c>，
/// 但它挂的 2692（爆破箭预备）是**带条件**的：同样 <c>gauge-at-least soul-voice 80</c>。
/// 门槛要按 2692 那条取 80，不是按 20——只到 20 就交等于白烧 100 灵魂之声换 140 威力。
/// </para>
///
/// <para>
/// 另一个判据是窗：2692 的真实价值是让 700 威力的爆破箭落进增益窗，
/// 所以窗口外交出同样不划算（实测四发里三发落窗外时 `own-buff-align-share` 掉到 0.743）。
/// </para>
/// </summary>
public sealed class BardApexGateTests
{
    private const long HorizonMs = 60_000;
    private const uint TargetObjectId = 7u;
    private const int ApexArrow = 16_496;
    private const int BlastArrow = 25_784;
    private const int BurstShot = 16_495;

    [Fact]
    public void TheThresholdIsTheOneOnTheStatusTheActionApplies()
    {
        // 20 是动作自己的前置，80 才是它挂的 2692 的门槛；取大的那个。
        Assert.Equal(ApexArrow, BardApexGate.ActionId);
        Assert.Equal(80, BardApexGate.GaugeThreshold);
    }

    [Fact]
    public void TheApexIsNotOfferedBelowTheThresholdAndIsOfferedAtIt()
    {
        var kernel = new BardPlanningKernel(HorizonMs);
        var spec = Spec(ApexArrow);

        var below = State(kernel, soulVoice: 79);
        var at = State(kernel, soulVoice: 80);
        var full = State(kernel, soulVoice: 100);

        Assert.False(BardApexGate.ShouldOffer(in below, in spec));
        Assert.True(BardApexGate.ShouldOffer(in at, in spec));
        Assert.True(BardApexGate.ShouldOffer(in full, in spec));
    }

    [Fact]
    public void AnUnreadableGaugeDoesNotBlockTheAction()
    {
        // 离线夹具（教师、内核测试）只有一部分填量谱；"读不到"必须等于"不判"，
        // 否则那些路径会一夜之间失去绝峰箭。
        //
        // 注意：`CreateStart()` 会预先铺一层量谱槽，所以这里要的是**没有那一槽**的状态，
        // 不是"跑过一条世界线"的状态——用默认值最直接。
        var bare = default(PlannerState);
        Assert.False(bare.TryGetGauge(PlanGaugeField.SoulVoice, out _));

        Assert.True(BardApexGate.ShouldOffer(in bare, Spec(ApexArrow)));
    }

    [Fact]
    public void TheApexIsNotOfferedOutsideAnOpenBurstWindow()
    {
        var kernel = new BardPlanningKernel(HorizonMs);
        var spec = Spec(ApexArrow);

        var outside = State(kernel, soulVoice: 100, burstWindowKnown: true, inBurstWindow: false);
        Assert.False(BardApexGate.ShouldOffer(in outside, in spec));

        var inside = State(kernel, soulVoice: 100, burstWindowKnown: true, inBurstWindow: true);
        Assert.True(BardApexGate.ShouldOffer(in inside, in spec));

        // 没报窗口 ⇒ 按"开着"处理（同上一条的理由）。
        var unknown = State(kernel, soulVoice: 100);
        Assert.True(BardApexGate.ShouldOffer(in unknown, in spec));
    }

    [Fact]
    public void TheGateNeverSpeaksAboutOtherActions()
    {
        var kernel = new BardPlanningKernel(HorizonMs);
        var empty = State(kernel, soulVoice: 0, burstWindowKnown: true, inBurstWindow: false);

        // 爆破箭自己只看 2692，绝峰箭的门不该顺手把它也剪掉。
        Assert.True(BardApexGate.ShouldOffer(in empty, Spec(BlastArrow)));
        Assert.True(BardApexGate.ShouldOffer(in empty, Spec(BurstShot)));
    }

    private static BardActionSpec Spec(int actionId)
    {
        var spec = BardActionTable.Find(actionId);
        Assert.NotNull(spec);
        return spec!;
    }

    private static PlannerState State(
        BardPlanningKernel kernel,
        int soulVoice,
        bool burstWindowKnown = false,
        bool inBurstWindow = false)
    {
        var state = Engaged(kernel);
        Assert.True(state.SetGauge(PlanGaugeField.SoulVoice, soulVoice, expiresAtMs: 0, PlanFactStamp.Applied));
        state.BurstWindowKnown = burstWindowKnown;
        state.InBurstWindow = inBurstWindow;
        return state;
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
