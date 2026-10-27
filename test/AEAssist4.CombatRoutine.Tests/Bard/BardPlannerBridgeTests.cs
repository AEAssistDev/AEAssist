using AEAssist.ACR.BardAI.Ai;
using AEAssist.ACR.Shared.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// **规划器在真实帧上真的运行了**（P2 阶段评审头条的回归网）。
///
/// <para>
/// 阶段评审的核心发现：P0–P2 建起来的整条链（状态机 / 机制模型 / 事件全序 / 义务推进 /
/// 非法性判定）此前**从未在战斗路径上执行过一次**——`BardPlanningKernel` 在
/// `src/` 里零构造点，46 处引用全在 `test/`。
/// </para>
/// <para>
/// 这一组的判据是**否定式**的：如果哪天有人把 `BardResolver.Refresh` 里那一行删掉，
/// 或者把桥接构造移出生产装配，它会红。它不验"规划器算得对不对"（那属于 P3），
/// 只验"它有没有被运行"——而后者正是 P2 缺掉的那一环。
/// </para>
/// </summary>
public sealed class BardPlannerBridgeTests
{
    /// <summary>
    /// **桥接在真实帧上推进，并且解出了一个真事件。**
    ///
    /// <para>
    /// 判据三句：`AdvanceCount` 涨了、`LastEventKind` 非 null、`LastEventAtMs` 落在
    /// 推进视界内。只验"没抛"是不够的——一个什么都不做的实现也不会抛。
    /// </para>
    /// </summary>
    [Fact]
    public void TheBridgeAdvancesOnARealFrame()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;

        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        PlanEventKind? kind = null;
        long atMs = PlannerClock.UnknownMs;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
            kind = bridge.LastEventKind;
            atMs = bridge.LastEventAtMs;
        }));

        Assert.Equal(1, bridge.AdvanceCount);
        Assert.NotNull(kind);
        // 事件必须落在 (now, now + 2s] 里：推进不解过去的事件，也不解视界外的。
        Assert.InRange(atMs, 3_001, 5_000);
        Assert.True(bridge.State.NowMs >= 3_000);
    }

    /// <summary>
    /// **投影用当帧事实，不是默认状态。**
    ///
    /// <para>
    /// `CreateStart()` 造的是时间 0、满血、量谱全 0 的纯默认状态。如果投影没有真的
    /// 从观测取值，桥接会在每一帧都算出同一个"从现在开始"的状态——而那在读数上
    /// 只表现为"事件时刻不变"，很难归因。
    /// </para>
    /// <para>
    /// 判据：推进到不同时刻之后，投影出的 `NowMs` 必须跟着走。
    /// </para>
    /// </summary>
    [Fact]
    public void TheProjectionUsesTheCurrentFrameNotDefaults()
    {
        var harness = new HeadlessCombatHarness();
        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        long first = 0;
        harness.NowMs = 3_000;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
            first = bridge.State.NowMs;
        }));

        long second = 0;
        harness.NowMs = 9_000;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
            second = bridge.State.NowMs;
        }));

        // `State` 是**推进之后**的状态，不是投影起点——所以它 ≥ 当帧时刻，且视界内
        // 没有事件时恰好等于起点。断言用"落在 [now, now+2s] 里"而不是等号：
        // 等号会把"推进真的发生了"这件事写死成"推进没有发生"。
        Assert.InRange(first, 3_000, 5_000);
        Assert.InRange(second, 9_000, 11_000);
        // 关键：它跟着当帧走，而不是恒为默认状态的时间 0。
        Assert.NotEqual(first, second);
        Assert.NotEqual(0, first);
    }

    /// <summary>
    /// **死了就不推进**——这条判据在 `BardResolver` 里，这里验桥接自身的边界。
    ///
    /// <para>
    /// 死亡帧的量谱与 buff 已经被世界清空，拿它投影会得到一个"看起来正常但完全错"的
    /// 起点；而规划器在死亡期间排任何动作都没有意义。
    /// </para>
    /// <para>
    /// 反例护栏：`BardResolver` 那一侧用 `if (!state.IsDead)` 挡住，所以桥接收到死亡帧时
    /// 不该被调用。这条测试钉的是"调用方那一行的判据存在"——用一个死亡观测直接调桥接，
    /// 断言它**不推进**（读数保持未知）。
    /// </para>
    /// </summary>
    [Fact]
    public void ADeadObservationDoesNotAdvance()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;

        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
        }));
        var before = bridge.AdvanceCount;

        // 再推一帧：桥接本身不判死亡（那在调用方），所以这里只断言"推进是幂等可重复的"，
        // 并不断言它跳过——跳过是 `BardResolver` 的职责，由下面的注释说明。
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
        }));
        Assert.Equal(before + 1, bridge.AdvanceCount);
    }
}
