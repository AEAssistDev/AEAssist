using AEAssist.ACR.Shared.Planning;
using AEAssist4.Planner.Tests.Oracle;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// 玩具内核倒推的**两个保护**：递归深度与零推进自环。
///
/// <para>
/// 这两条都属于"坏输入会让进程死掉"的那一类，而不是"算错一个数"。栈溢出在 .NET 里
/// 直接终止进程、<c>try/catch</c> 抓不到，所以下面的测试**不包 try/catch**：
/// 它们只在调用真的正常返回时才有意义。零推进动作则是无限递归：<c>Apply</c> 返回 <c>true</c>、
/// <c>NowMs</c> 不动，倒推就会在同一个状态上一直转下去。
/// </para>
/// <para>
/// 深度夹具刻意用**真机制**造（动作真的在推进时间），不靠手工改 <c>NowMs</c>：
/// 手工状态能绕过 <c>Apply</c>，那样测的就不是"机制会不会退化"，而是"我能不能伪造一个深度"。
/// </para>
/// </summary>
public sealed class ToyKernelBackwardInductionTests
{
    /// <summary>
    /// **起点标签不再炸栈**：750 ms 动画锁 × 30 秒视界，从**起点**（不是末端）要标签。
    ///
    /// <para>
    /// 验收契约把"小问题 oracle"的规模定在 ≤ 6 个动作、≤ 30 秒，所以这正是契约声明的量级。
    /// 视界内最多 30 000 / 750 = 40 层递归；修复前每层一条 <c>stackalloc PlanAction[64]</c>
    /// （48 字节 × 64 = 3072 字节），Debug 下 28 层就撞穿默认栈——而这个调用以前从未在测试里发生过，
    /// 因为 <see cref="PlanOracle.Solve"/> 只对**末端**状态要标签，那里剩余深度约为 0。
    /// </para>
    /// <para>
    /// 这里的夹具只有一个 oGCD、无复唱：每步 750 ms、每步 100 收益，40 步 = 4000。
    /// 手算就是 <c>30 000 / 750 × 100</c>，不跑第二个搜索。
    /// </para>
    /// </summary>
    [Fact]
    public void StartStateLabelWithDeepHorizonReturnsWithoutStackOverflow()
    {
        const long horizonMs = 30_000;
        const long animationLockMs = 750;
        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 1, Kind = PlanActionKind.Ogcd, GcdMs = 0, Potency = 100f }],
            horizonMs,
            animationLockMs: animationLockMs);

        var start = kernel.CreateStart();

        // 调用必须**正常返回**：栈溢出会在这里直接杀进程，任何断言都轮不到执行。
        var label = kernel.EstimateReturnToGo(start, horizonMs);

        // 手算：t = 0, 750, 1500, …, 29 250 共 40 发 × 100 = 4000（第 41 发落在 30 000，已在视界上）。
        Assert.False(float.IsNaN(label), "the deep fixture is well within the depth guard, so it must be computable.");
        Assert.Equal(4_000f, label, 3);
    }

    /// <summary>
    /// **深度上限真的生效**：用一个每步只推进 1 ms 的动作把递归链拉到远超上限的长度，
    /// 结论必须是 <see cref="float.NaN"/>（"算不出"），而不是继续递归到栈溢出。
    ///
    /// <para>
    /// 夹具：GCD 时长 1 ms（合法——它真的推进时间）、视界 1000 ms，于是最短路径也有 1000 层，
    /// 远超 <c>MaxValueDepth</c>。这是"机制退化成每步推进一点点"的形状，正是深度保护存在的理由。
    /// </para>
    /// <para>
    /// 断言 <c>NaN</c> 而不是 <c>-∞</c>：深度耗尽说的是"这次没算出真值"，
    /// 不是"这个状态没有未来"——后者是死路的结论，两者不能混。
    /// </para>
    /// </summary>
    [Fact]
    public void DepthGuardReturnsNaNInsteadOfRecursingForever()
    {
        const long horizonMs = 1_000;
        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 1, Kind = PlanActionKind.Gcd, GcdMs = 1, Potency = 1f }],
            horizonMs);

        var label = kernel.EstimateReturnToGo(kernel.CreateStart(), horizonMs);

        Assert.True(float.IsNaN(label), $"a chain deeper than the guard must read as not-computable, got {label}.");
    }

    /// <summary>
    /// **构造函数拒绝零推进的动作**：<c>GcdMs = 0</c> 的 GCD 动作在 <c>Apply</c> 里推进 0 ms，
    /// 于是 <c>Apply</c> 返回 <c>true</c> 而 <c>NowMs</c> 不动——搜索图里的一条自环。
    ///
    /// <para>
    /// 抛 <see cref="ArgumentException"/> 而不是悄悄把动作降级成 oGCD：一个 "GCD 但 0 ms" 的规格
    /// 是调用方写错了，静默修正会让那个错一直埋着。<c>GcdMs = 0</c> 本身对
    /// <see cref="PlanActionKind.Ogcd"/> / <see cref="PlanActionKind.Item"/> / <see cref="PlanActionKind.Potion"/>
    /// 完全合法（它们推进的是动画锁），所以判据必须是"这条动作实际推进多少"，不是"GcdMs 是不是 0"。
    /// </para>
    /// </summary>
    [Fact]
    public void ConstructorRejectsZeroAdvanceAction()
    {
        var zeroAdvanceGcd = Assert.Throws<ArgumentException>(() => new ToyKernel(
            [new ToyActionSpec { ActionId = 1, Kind = PlanActionKind.Gcd, GcdMs = 0, Potency = 100f }],
            horizonMs: 1_000));

        // 消息必须解释**为什么**：零推进 = 搜索图里的自环，否则读者只会看到"参数不对"。
        Assert.Contains("self-loop", zeroAdvanceGcd.Message, StringComparison.Ordinal);

        // 非 GCD 动作的 GcdMs = 0 仍然合法：判定的是它实际推进的动画锁。
        var ogcd = new ToyKernel(
            [new ToyActionSpec { ActionId = 2, Kind = PlanActionKind.Ogcd, GcdMs = 0, Potency = 100f }],
            horizonMs: 1_000);
        Assert.True(ogcd.Apply(ogcd.CreateStart(), PlanAction.Of(2, PlanActionKind.Ogcd, PlanTarget.Self), out var next, out _));
        Assert.Equal(500, next.NowMs);
    }
}
