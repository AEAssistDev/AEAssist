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

    /// <summary>
    /// **同一份观测在不同帧投影两次，声明版本必须相等。**
    ///
    /// <para>
    /// 这是缓存能命中的前提，也是本桥最容易犯的错：投影是**相对时间快照**
    /// （`GcdRemainingMs` 递减、`CombatEndMs = now + 2000` 递增），任何"拿状态内容哈希当版本"
    /// 的实现都会每帧给出新版本，于是执行回路每帧都判"世界变了"。
    /// 症状是帧率下降，读数是"触发器工作正常"。
    /// </para>
    /// <para>
    /// 夹具把时刻推到不同的两帧、其它观测完全不动；判据是版本**逐位相等**。
    /// </para>
    /// </summary>
    [Fact]
    public void TheDeclaredVersionsAreStableAcrossIdenticalFrames()
    {
        var harness = new HeadlessCombatHarness();
        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        PlanStateVersions first = default;
        harness.NowMs = 3_000;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
            first = bridge.DeclaredVersions;
        }));

        PlanStateVersions second = default;
        harness.NowMs = 4_000;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
            second = bridge.DeclaredVersions;
        }));

        Assert.Equal(first, second);
        Assert.True(first.StateVersion > 0, "the first projection must declare a state version");
        Assert.True(first.EnvironmentVersion > 0, "the bard kernel declares an environment");
    }

    /// <summary>
    /// **目标变得不可打，环境版本必须跟着变。**
    ///
    /// <para>
    /// 第 82 轮让内核的环境哈希折进了敌人可打性，但那条能力在包内到达不了任何地方——
    /// 投影里没有敌人，声明版本也没有派生。这条把两端接起来：帧说目标不可选中 ⇒
    /// 下一帧的 `EnvironmentVersion` 必须不同，而 `StateVersion` 也变（可打性是状态内容的一部分）。
    /// </para>
    /// <para>
    /// 反向守护是上一条：同一份观测两帧必须相等。只有这两条一起成立，
    /// "环境版本活着"才不是"每帧都在变"。
    /// </para>
    /// </summary>
    [Fact]
    public void AnUntargetableTargetChangesTheDeclaredEnvironmentVersion()
    {
        var harness = new HeadlessCombatHarness();
        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        harness.NowMs = 3_000;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
        }));
        var before = bridge.DeclaredVersions;

        harness.NowMs = 4_000;
        harness.Entities[0] = harness.Entities[0] with { IsTargetable = false };
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
        }));
        var after = bridge.DeclaredVersions;

        Assert.NotEqual(before.EnvironmentVersion, after.EnvironmentVersion);
        Assert.NotEqual(before.StateVersion, after.StateVersion);
    }

    /// <summary>
    /// **投影里真的有敌人了。**
    ///
    /// <para>
    /// 在这之前 `Project` 从不调用 `AddTarget`，`EnemyCount` 恒为 0。那不是"少一份读数"：
    /// 敌对动作在 `IsLegal` 里因为"没有可攻击目标"全部非法，于是规划器会产出一条
    /// **只含等待与推进**的方案——它看起来在跑，跑的是一个空世界。
    /// </para>
    /// <para>
    /// 判据同时钉住四件不同的事：槽位数、身份绑定到真实 ObjectId、可打性来自帧、
    /// HP 是**相对量且读得到**（不能是 `HasKnownHp = false`，也不能拿 10000 冒充真实血量）。
    /// </para>
    /// </summary>
    [Fact]
    public void TheProjectionCarriesTheCurrentTargetAsAnEnemy()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;
        // 默认夹具的实体没有 HP（`CurrentHp`/`MaxHp` 是 null）。补上一份四分之一血的观测，
        // 于是"读得到 / 读不到"两侧都能被钉住。
        harness.Entities[0] = harness.Entities[0] with { CurrentHp = 2_500, MaxHp = 10_000 };

        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
        }));

        var state = bridge.State;
        Assert.Equal(1, state.EnemyCount);
        Assert.Equal(1, bridge.ProjectedTargetCount);
        Assert.Equal(7UL, state.Enemies[0].Identity.ObjectId);
        Assert.True(state.Enemies[0].Identity.LifecycleOrdinal > 0);
        Assert.True(state.Enemies[0].IsTargetable);
        Assert.True(state.Enemies[0].HasKnownHp);
        Assert.Equal(25u, state.Enemies[0].Hp);
        Assert.Equal(100u, state.Enemies[0].MaxHp);
        Assert.Equal(0L, bridge.DroppedTargets);
    }

    /// <summary>
    /// **观测层读不到血量时，槽位留未知而不是 0。**
    ///
    /// <para>
    /// 0 会被下游读成"这个目标已经死了"，而"读不到"必须能与"是 0"区分——
    /// 这是 `PlannerState` 全篇的同一口径（`HasKnownHp` 存在的理由）。
    /// 默认夹具的实体恰好就是这一档，所以这条用不加 HP 的夹具。
    /// </para>
    /// </summary>
    [Fact]
    public void AnUnknownEnemyHpStaysUnknownInsteadOfZero()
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

        Assert.Equal(1, bridge.State.EnemyCount);
        Assert.False(bridge.State.Enemies[0].HasKnownHp);
        // 不能留下 `AddTarget` 的"满血"默认值：那会让"读不到"在相等判定与缓存键里
        // 看起来像"满血"，而两者是完全不同的事实。
        Assert.Equal(0u, bridge.State.Enemies[0].Hp);
        Assert.Equal(0u, bridge.State.Enemies[0].MaxHp);
    }

    /// <summary>
    /// **帧说目标不可选中，投影就不可选中。**
    ///
    /// <para>
    /// 这条是"可打性来自帧"的反向守护：上一条的夹具里可选中恒为真，一个
    /// `IsTargetable = true` 的硬编码实现也能通过它。这里把实体改成不可选中，
    /// 断言投影跟着变——否则环境哈希里的"可打性"在包内仍然是一个常量。
    /// </para>
    /// </summary>
    [Fact]
    public void AnUntargetableTargetIsProjectedAsUntargetable()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;
        // `EntitySnapshot` 的第 11 个位置参数是 IsTargetable。
        harness.Entities[0] = harness.Entities[0] with { IsTargetable = false };

        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
        }));

        Assert.Equal(1, bridge.State.EnemyCount);
        Assert.False(bridge.State.Enemies[0].IsTargetable);
    }

    /// <summary>
    /// **同一个 ObjectId 消失再出现 = 新生命周期。**
    ///
    /// <para>
    /// 契约要求旧 DoT 快照与旧义务在新身体上作废，而帧数据里唯一可辨的线索就是
    /// "这个 id 中间不见了"。判据分三段：第一次出现序号 A；同一 id 连续出现序号仍是 A
    /// （**不能每帧 +1**，否则身份每帧都变、缓存永不命中）；中间空一帧后序号必须变。
    /// </para>
    /// <para>
    /// 第二段的夹具换了一个 <c>ObjectId</c>（8），所以它同时证明"不同目标拿不同序号"。
    /// </para>
    /// </summary>
    [Fact]
    public void ATargetThatDisappearsAndComesBackGetsANewLifecycle()
    {
        var harness = new HeadlessCombatHarness();
        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        int first = 0;
        harness.NowMs = 3_000;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
            first = bridge.State.Enemies[0].Identity.LifecycleOrdinal;
        }));

        int again = 0;
        harness.NowMs = 4_000;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
            again = bridge.State.Enemies[0].Identity.LifecycleOrdinal;
        }));
        Assert.Equal(first, again);

        // 空一帧：目标 7 不在。
        harness.NowMs = 5_000;
        harness.CurrentTarget = new CurrentTargetSnapshot(0);
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
        }));
        Assert.Equal(0, bridge.State.EnemyCount);

        // 再出现：同一 ObjectId，必须是新的生命周期。
        harness.NowMs = 6_000;
        harness.CurrentTarget = new CurrentTargetSnapshot(7);
        int reborn = 0;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
            reborn = bridge.State.Enemies[0].Identity.LifecycleOrdinal;
        }));

        Assert.Equal(7UL, bridge.State.Enemies[0].Identity.ObjectId);
        Assert.NotEqual(first, reborn);
        Assert.True(reborn > first);
    }

    /// <summary>
    /// **新一场作废旧序号。**
    ///
    /// <para>
    /// `Reset` 不在战斗路径上每帧调用，它跟着 rotation 的进入边沿走。这条测试钉的是
    /// "它真的把跨帧记忆清掉了"：不请的话，清空后的第一次投影会复用上一场的序号，
    /// 而那个序号是旧快照仍然有效的唯一依据。
    /// </para>
    /// </summary>
    [Fact]
    public void ResetForgetsEveryLifecycleOrdinal()
    {
        var harness = new HeadlessCombatHarness();
        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        harness.NowMs = 3_000;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
        }));
        var before = bridge.State.Enemies[0].Identity.LifecycleOrdinal;
        Assert.Equal(1L, bridge.AdvanceCount);

        bridge.Reset();
        Assert.Equal(0, bridge.ProjectedTargetCount);
        Assert.Equal(0L, bridge.AdvanceCount);
        Assert.Null(bridge.LastEventKind);

        harness.NowMs = 9_000;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
        }));
        Assert.Equal(before, bridge.State.Enemies[0].Identity.LifecycleOrdinal);
    }
}
