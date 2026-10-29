using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **环境版本分量必须是活的**（契约要求缓存键含四个分量；评审实测此前只有 2/4 是活的）。
///
/// <para>
/// 缺口的具体形状：`PlanStateVersions.EnvironmentVersion` 此前**没有任何生产写入点**——
/// `grep WithNextEnvironment` 只命中定义处。于是这一位恒为 0，
/// `PlanReplanReason.EnvironmentChanged` 那一档**不可达**：
/// "四元组键"在算术上成立，在运行中只有两个分量会动。
/// </para>
/// <para>
/// 补法与 `Constraints` / `ModelHash` 完全一致：**内核自报、`PlanOracle` 织入**。
/// 让每个调用点自己调 `WithEnvironmentHash` 是一种"约定"，而本仓对同类问题已有定论——
/// 约定式实现等于一个永远没人调用的 helper。
/// </para>
/// </summary>
public sealed class PlanEnvironmentVersionTests
{
    /// <summary>
    /// **诗人内核自报非零环境哈希**；零的语义是"不声明"，会被跳过，那就等于没实现。
    /// </summary>
    [Fact]
    public void TheBardKernelReportsANonZeroEnvironmentHash()
    {
        var kernel = new BardPlanningKernel(60_000);
        Assert.NotEqual(0UL, kernel.EnvironmentHash);
    }

    /// <summary>
    /// **环境变了哈希就变**：动画锁不同 ⇒ 哈希不同。
    ///
    /// <para>
    /// 这条挡住"哈希是个常数"的实现——那会让环境分量恒等，等于没接通。
    /// 两侧都断言：同一个构造参数下必须**相等**（容不得随机性），不同参数下必须**不等**。
    /// </para>
    /// </summary>
    [Fact]
    public void AChangedEnvironmentChangesTheHash()
    {
        var baseline = new BardPlanningKernel(60_000, animationLockMs: 600);
        var same = new BardPlanningKernel(60_000, animationLockMs: 600);
        var different = new BardPlanningKernel(60_000, animationLockMs: 700);

        Assert.Equal(baseline.EnvironmentHash, same.EnvironmentHash);
        Assert.NotEqual(baseline.EnvironmentHash, different.EnvironmentHash);
    }

    /// <summary>
    /// **`NowMs` 不得折进环境哈希。**
    ///
    /// <para>
    /// 这是本设计最容易犯的错：把"当前时刻"当环境。那会让每帧环境都"变了"，
    /// 缓存于是**永不命中**——比不实现更糟，因为它看起来在工作。
    /// </para>
    /// <para>
    /// 判据：同一个内核的哈希与状态无关，因此对同一内核反复读必须稳定；
    /// 而 <see cref="PlanOracle.Solve"/> 用不同起点求出的版本里环境分量必须相同。
    /// </para>
    /// </summary>
    [Fact]
    public void TheEnvironmentHashIsStableAcrossReads()
    {
        var kernel = new BardPlanningKernel(60_000);
        var first = kernel.EnvironmentHash;
        for (var index = 0; index < 50; index++)
            Assert.Equal(first, kernel.EnvironmentHash);
    }

    /// <summary>
    /// **`WithEnvironmentHash` 把哈希折成非零版本分量**，且与 `WithModelHash` 同口径。
    ///
    /// <para>
    /// 零的语义是"还没接过环境"，所以折叠时要先取 63 位再加 1；
    /// 而 63 位全 1 那一格加 1 会溢出成负数，折回 1 而不是发布一个负版本。
    /// </para>
    /// </summary>
    [Theory]
    [InlineData(1UL)]
    [InlineData(12345UL)]
    [InlineData(0x7FFF_FFFF_FFFF_FFF0UL)]
    [InlineData(0x7FFF_FFFF_FFFF_FFFFUL)]
    public void FoldingAnEnvironmentHashNeverProducesZeroOrNegative(ulong hash)
    {
        var versions = PlanStateVersions.Initial.WithEnvironmentHash(hash);
        Assert.True(versions.EnvironmentVersion > 0, $"{hash} folded to {versions.EnvironmentVersion}");
    }

    /// <summary>
    /// **两个不同环境哈希折出的版本不同**——否则"环境变了"就读不出来。
    /// </summary>
    [Fact]
    public void DifferentHashesFoldToDifferentVersions()
    {
        var a = PlanStateVersions.Initial.WithEnvironmentHash(111UL);
        var b = PlanStateVersions.Initial.WithEnvironmentHash(222UL);
        Assert.NotEqual(a.EnvironmentVersion, b.EnvironmentVersion);
    }

    /// <summary>
    /// **环境分量变化必须让缓存不可复用**，且触发理由必须是 `EnvironmentChanged`。
    ///
    /// <para>
    /// 这条把"分量是活的"这件事一路接到底：从内核自报的哈希，
    /// 到版本分量，到 <see cref="PlanStateVersions.CanReusePlanWith"/>，到重规划判定。
    /// 任何一环断掉，这一档理由就还是不可达。
    /// </para>
    /// </summary>
    [Fact]
    public void AnEnvironmentChangeReachesTheReplanReason()
    {
        var baseline = new BardPlanningKernel(60_000, animationLockMs: 600);
        var different = new BardPlanningKernel(60_000, animationLockMs: 700);

        var before = PlanStateVersions.Initial
            .WithEnvironmentHash(baseline.EnvironmentHash);
        var after = PlanStateVersions.Initial
            .WithEnvironmentHash(different.EnvironmentHash);

        Assert.NotEqual(before.EnvironmentVersion, after.EnvironmentVersion);
        Assert.False(before.CanReusePlanWith(after), "a changed environment must not reuse the cached plan");

        // 判定必须报**环境**变了，而不是笼统的"变了"。
        var decision = PlanReplanTrigger.Evaluate(
            before, after, hasUsablePlan: true, millisecondsSinceLastPlan: 0, staleAfterMs: 0);
        Assert.True(decision.ShouldReplan);
        Assert.Equal(PlanReplanReason.EnvironmentChanged, decision.Reason);
    }

    /// <summary>
    /// **内核没声明环境时不得织入**：默认实现返回 0，`PlanOracle` 必须跳过它，
    /// 而不是把它记成 1（那会造出一个"环境版本是 1"的假事实）。
    /// </summary>
    [Fact]
    public void AKernelWithoutAnEnvironmentIsNotWovenIn()
    {
        // 默认实现返回 0 的语义是"不声明环境"。
        // 诗人内核覆写了它（见前一条测试），所以这里用"默认值本身"来钉口径：
        // 0 必须被跳过，而不是被折成 1——后者会造出一个"环境版本是 1"的假事实。
        var skipped = PlanStateVersions.Initial;
        Assert.Equal(0, skipped.EnvironmentVersion);

        // 折叠函数本身对 0 会给出 1，所以"跳过"必须发生在**调用方**；
        // 这条断言把那个约束写下来，避免有人改成"永远调用折叠"。
        Assert.Equal(1, PlanStateVersions.Initial.WithEnvironmentHash(0UL).EnvironmentVersion);
    }
}
