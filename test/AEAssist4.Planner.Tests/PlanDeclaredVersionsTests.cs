using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **"世界声明的版本"必须既会变、又不乱变**——两个方向各有一条实测过的失败方式。
///
/// <para>
/// 每帧都变 ⇒ 缓存零命中（投影是相对时间快照：`GcdRemainingMs` 每帧递减、
/// `CombatEndMs = now + 常数` 每帧递增，`ComputeCheapKey` 的前几个分量正是它们），
/// 而读数上只表现为"触发器工作正常"。从不改变 ⇒ 触发器里"状态变了"那一档是死的。
/// </para>
/// <para>
/// 所以这一组按**字段分类**断言：连续量（时刻、剩余毫秒、敌人 HP）不得改变版本；
/// 离散事实（自身 HP、量谱值、敌人集合形状、约束）必须改变版本。
/// </para>
/// </summary>
public sealed class PlanDeclaredVersionsTests
{
    private static PlannerState Start()
    {
        var kernel = new BardPlanningKernel(30_000);
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));
        return state;
    }

    /// <summary>同一份状态连续派生两次 ⇒ 版本逐位相等。这是缓存能命中的前提。</summary>
    [Fact]
    public void TheSameStateTwiceGivesTheSameVersions()
    {
        var kernel = new BardPlanningKernel(30_000);
        var state = Start();
        var tracker = new PlanDeclaredVersions();

        var first = tracker.Next(kernel, in state);
        var second = tracker.Next(kernel, in state);

        Assert.Equal(first, second);
        Assert.True(first.StateVersion > 0);
        Assert.True(first.EnvironmentVersion > 0);
        Assert.True(first.ModelVersion > 0);
    }

    /// <summary>
    /// **连续量不得改变版本**：时刻、GCD 剩余、战斗终点、歌剩余、敌人 HP。
    ///
    /// <para>
    /// 每一条都对应一个"如果折进去就会零命中"的量。把它们一起改掉再断言版本不变，
    /// 比逐条更容易挡住"顺手把整个 `ComputeCheapKey` 拿来用"的回归。
    /// </para>
    /// </summary>
    [Fact]
    public void ProgressAndRemainingQuantitiesDoNotChangeTheVersions()
    {
        var kernel = new BardPlanningKernel(30_000);
        var tracker = new PlanDeclaredVersions();

        var baseline = Start();
        var first = tracker.Next(kernel, in baseline);

        var later = baseline;
        later.NowMs = 9_000;
        later.GcdRemainingMs = 1_200;
        later.CombatEndMs = 19_000;
        later.Enemies[0].Hp = 123;
        later.SetGauge(PlanGaugeField.SongRemainingMs, 7_000, PlannerClock.UnknownMs, PlanFactStamp.Applied);

        var second = tracker.Next(kernel, in later);

        Assert.Equal(first, second);
    }

    /// <summary>自身 HP 变化 ⇒ 状态版本前进（这是"世界变了"的最基本一格）。</summary>
    [Fact]
    public void SelfHpChangesAdvanceTheStateVersion()
    {
        var kernel = new BardPlanningKernel(30_000);
        var tracker = new PlanDeclaredVersions();

        var healthy = Start();
        var before = tracker.Next(kernel, in healthy);

        var hurt = healthy;
        hurt.Hp = 42;
        var after = tracker.Next(kernel, in hurt);

        Assert.NotEqual(before.StateVersion, after.StateVersion);
    }

    /// <summary>量谱值变化 ⇒ 状态版本前进；而只有"歌剩余"变化不算（上一条已覆盖）。</summary>
    [Fact]
    public void GaugeValuesAdvanceTheStateVersion()
    {
        var kernel = new BardPlanningKernel(30_000);
        var tracker = new PlanDeclaredVersions();

        var quiet = Start();
        var before = tracker.Next(kernel, in quiet);

        var loud = quiet;
        loud.SetGauge(PlanGaugeField.SoulVoice, 88, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        var after = tracker.Next(kernel, in loud);

        Assert.NotEqual(before.StateVersion, after.StateVersion);
    }

    /// <summary>
    /// **敌人集合的形状同时进状态版本与环境版本**：加一个敌人、再把可打性翻掉。
    ///
    /// <para>
    /// 环境那一半是第 82 轮的 `EnvironmentHashAt`；这里断言它在包外的派生路径上
    /// 真的接到了版本里，而不是只在内核里算得出一个数。
    /// </para>
    /// </summary>
    [Fact]
    public void EnemyShapeChangesReachBothStateAndEnvironmentVersions()
    {
        var kernel = new BardPlanningKernel(30_000);
        var tracker = new PlanDeclaredVersions();

        var single = Start();
        var before = tracker.Next(kernel, in single);

        var second = single;
        BardPlanningKernel.AddTarget(ref second, PlanTargetId.For(8UL, 1));
        var added = tracker.Next(kernel, in second);

        Assert.NotEqual(before.StateVersion, added.StateVersion);
        Assert.NotEqual(before.EnvironmentVersion, added.EnvironmentVersion);

        var untargetable = single;
        untargetable.Enemies[0].IsTargetable = false;
        var flipped = tracker.Next(kernel, in untargetable);

        Assert.NotEqual(before.StateVersion, flipped.StateVersion);
        Assert.NotEqual(before.EnvironmentVersion, flipped.EnvironmentVersion);
    }

    /// <summary>
    /// **约束分量只来自约束集**：同一个状态、不同约束集 ⇒ 只有 `ConstraintVersion` 变。
    ///
    /// <para>
    /// 这条同时是"一个量不许进两个键位"的守护（第 82 轮把约束版本从环境哈希里拿掉的理由）。
    /// 两边都用新建的派生器，状态版本因此都是第一号——断言它相等正是为了钉住
    /// "约束变化不冒充状态变化"。
    /// </para>
    /// </summary>
    [Fact]
    public void ConstraintsChangeOnlyTheConstraintVersion()
    {
        var bare = new BardPlanningKernel(30_000);
        var constraints = new PlanConstraintSet();
        constraints.Add(PlanConstraint.Create(
            kind: PlanConstraintKind.ActionBan,
            hardness: PlanHardness.Hard,
            ownership: PlanConstraintOwnership.Automatic,
            subject: 100,
            startMs: 0,
            endMs: 30_000,
            source: "test"));
        var gated = new BardPlanningKernel(30_000, constraints: constraints);

        var state = Start();
        var before = new PlanDeclaredVersions().Next(bare, in state);
        var after = new PlanDeclaredVersions().Next(gated, in state);

        Assert.NotEqual(before.ConstraintVersion, after.ConstraintVersion);
        Assert.Equal(before.StateVersion, after.StateVersion);
    }

    /// <summary>
    /// **两个哈希分量的口径与 `WithModelHash`/`WithEnvironmentHash` 逐位一致。**
    ///
    /// <para>
    /// 不比等于 0 就说"已声明"：这里断言的是折叠结果本身，任何人换一种折法都会红。
    /// </para>
    /// </summary>
    [Fact]
    public void TheHashComponentsMatchTheVersionFolds()
    {
        var kernel = new BardPlanningKernel(30_000);
        var state = Start();
        var expectedModel = PlanStateVersions.Initial.WithModelHash(kernel.ModelHash).ModelVersion;
        var expectedEnvironment = PlanStateVersions.Initial
            .WithEnvironmentHash(kernel.EnvironmentHashAt(state)).EnvironmentVersion;

        var versions = new PlanDeclaredVersions().Next(kernel, in state);

        Assert.Equal(expectedModel, versions.ModelVersion);
        Assert.Equal(expectedEnvironment, versions.EnvironmentVersion);
    }

    /// <summary>
    /// **`Reset` 之后重新发号**：新一场的状态版本从第一号重来，而不是接着上一场累加。
    ///
    /// <para>
    /// 不重置的后果是跨场版本单调递增——缓存键永远不会与上一场的条目相同，命中率掉一档，
    /// 而且看不出来。重置之后同一份状态拿到的是相等的版本。
    /// </para>
    /// </summary>
    [Fact]
    public void ResetRestartsTheStateVersion()
    {
        var kernel = new BardPlanningKernel(30_000);
        var tracker = new PlanDeclaredVersions();
        var state = Start();

        var first = tracker.Next(kernel, in state);
        tracker.Reset();
        var afterReset = tracker.Next(kernel, in state);

        Assert.Equal(1, afterReset.StateVersion);
        Assert.Equal(first, afterReset);
    }
}
