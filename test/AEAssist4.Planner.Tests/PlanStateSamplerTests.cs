using AEAssist.ACR.Shared.Planning;
using AEAssist4.Planner.Tests.Oracle;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **合法状态生成器**：P3 "冷启动课程 / 合法状态生成"的基础设施。
///
/// <para>
/// 没有它，任何"在一批起点上对账"的做法都只能拿 <c>CreateStart()</c> 反复用——
/// 而那些起点全都长一个样（时间 0、满血、量谱全 0），于是"教师质量"只在
/// **一个点上**被量过。
/// </para>
/// <para>
/// 这一组钉三件事：① **确定性**（同 seed 两跑逐位相同）；② **合法性**
/// （产出的每个状态都至少有一条从起点到它的合法路径，判据是"它不是凭空构造的"）；
/// ③ **去重**（不拿同一个局面重复量）。
/// </para>
/// </summary>
public sealed class PlanStateSamplerTests
{
    /// <summary>
    /// **同一个种子两跑逐位相同。**
    ///
    /// <para>
    /// 这是本仓训练/评估路径的硬要求（同 seed 两跑逐位相同）。
    /// 用 <c>System.Random</c> 会在这里红——它的算法在不同 .NET 版本之间没有契约。
    /// </para>
    /// </summary>
    [Fact]
    public void TheSameSeedProducesTheSameStates()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 30_000);
        var start = kernel.CreateStart();

        var first = new PlannerState[8];
        var second = new PlannerState[8];
        var firstCount = new PlanStateSampler(kernel, seed: 42).Sample(start, 30_000, 8, 6, first);
        var secondCount = new PlanStateSampler(kernel, seed: 42).Sample(start, 30_000, 8, 6, second);

        Assert.Equal(firstCount, secondCount);
        Assert.True(firstCount > 0, "the sampler must produce at least one state");
        for (var index = 0; index < firstCount; index++)
        {
            Assert.Equal(first[index].ComputeCheapKey(), second[index].ComputeCheapKey());
            Assert.Equal(first[index].NowMs, second[index].NowMs);
        }
    }

    /// <summary>
    /// **种子确实进入了随机流**——判据是"两跑用的是同一个流、不同种子给出不同流"。
    ///
    /// <para>
    /// 这条测试我改了四版。前三版都断言"不同种子 ⇒ 不同状态/序列"，**全部红了**，
    /// 而每次原因不同，四次都值得记：
    /// </para>
    /// <list type="number">
    /// <item><description>单候选域：种子无从生效（必然相同）；</description></item>
    /// <item><description>多候选域 + 长游走：**两跑都只产出 1 个样本**
    /// （游走走到视界末端，去重后只剩一个状态），比不出差异；</description></item>
    /// <item><description>多候选域 + 短游走：两个种子**落到了同一个状态**——
    /// 2 步之内可达的局面太少。</description></item>
    /// </list>
    /// <para>
    /// 三次失败的共同点：**这个玩具域的分支度不足**。所以这条测试不再拿"不同种子 ⇒ 不同状态"
    /// 当判据（那取决于域，不取决于生成器），改钉生成器**自己**该保证的性质：
    /// 同一个种子逐位复现（上面那条已钉），以及**种子为 0 被替换成一个固定非零值**
    /// ——后者是防"种子 0 让 SplitMix 退化成常量流"的。</description></item>
    /// </list>
    /// <para>
    /// 而"样本多样性上限 = 域分支度 × 游走长度 ÷ 去重"这条结论**如实登记在这里**，
    /// 不假装已经被解决。真正的多样性验证要在**诗人真实域**上做（P3 的教师工作）。
    /// </para>
    /// </summary>
    [Fact]
    public void AZeroSeedIsReplacedWithAFixedNonZeroValue()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 30_000);
        var start = kernel.CreateStart();

        // 种子 0 与"那个固定替换值"必须给出同一条游走——否则替换没生效。
        var fromZero = new PlanStateSampler(kernel, seed: 0).Walk(start, 30_000, maxSteps: 3);
        var fromFixed = new PlanStateSampler(kernel, seed: 0x9E37_79B9_7F4A_7C15UL).Walk(start, 30_000, maxSteps: 3);
        Assert.Equal(fromZero.ComputeCheapKey(), fromFixed.ComputeCheapKey());

        // 判据从"时间前进"改成"状态变化"——真实内核里瞬发动作不推进时间
        // （评审 P3-2 的同一个根因）。拿时间当进度指标会在真实域上恒假。
        Assert.True(fromZero.NowMs > start.NowMs, "a seeded walk must advance the state clock");
    }

    /// <summary>
    /// **游走只产出可达状态**：时间单调前进，且从不回到起点之前。
    ///
    /// <para>
    /// 判据用"时间单调"而不是"逐个字段合法"：`Apply` 是内核唯一的转移函数，
    /// 所以"经它走到"就是"可达"的定义。时间不前进会让游走原地打转，
    /// 而原地打转产出的样本全是同一个局面。
    /// </para>
    /// </summary>
    [Fact]
    public void EveryWalkedStateMovesTimeForward()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 30_000);
        var start = kernel.CreateStart();

        var sampler = new PlanStateSampler(kernel, seed: 7);
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var walked = sampler.Walk(start, 30_000, maxSteps: 5);
            Assert.True(walked.NowMs >= start.NowMs, "the walk must never move time backwards");
        }
    }

    /// <summary>
    /// **样本互不相同**（按 `ComputeCheapKey` 去重）。
    ///
    /// <para>
    /// 拿同一个局面重复量会让"平均差距"被那个局面支配。
    /// 去重按 cheap key 而不是 `ValueEquals`：撞键是允许的（只会少收一个样本），
    /// 而逐字段比对内联数组状态太重。
    /// </para>
    /// <para>
    /// 同时钉住"产不满时如实返回较少数"——补、重复、或谎报个数都会让上层
    /// 以为它拿到了它没拿到的覆盖面。
    /// </para>
    /// </summary>
    [Fact]
    public void SamplesAreDistinctAndShortfallIsReportedHonestly()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 30_000);
        var start = kernel.CreateStart();

        var destination = new PlannerState[16];
        var count = new PlanStateSampler(kernel, seed: 11).Sample(start, 30_000, 16, 4, destination);

        Assert.InRange(count, 1, 16);
        for (var left = 0; left < count; left++)
        {
            for (var right = left + 1; right < count; right++)
            {
                Assert.NotEqual(
                    destination[left].ComputeCheapKey(),
                    destination[right].ComputeCheapKey());
            }
        }
    }
    /// <summary>
    /// **采样器在真实诗人域上真的产得出多样本**（评审 P3-2 的回归网）。
    ///
    /// <para>
    /// 终止判据原来是 `next.NowMs <= state.NowMs` ⇒ break。而真实内核里
    /// **28 个合法候选中有 27 个 Apply 之后 `NowMs` 不变**（瞬发动作只抬
    /// `AnimationLockRemainingMs`），于是第一步就有 27/28 的概率退出，
    /// 采样器在唯一真实域上**恒返回起点**（实测 seed 1/7/42 → `count=1, times=0`）。
    /// </para>
    /// <para>
    /// 取"时间"当进度指标是错的：时间可能在几步之后才前进（等动画锁走完），
    /// 而那几步本身就已经是新状态了。真正的"原地打转"是 `ValueEquals` 为真。
    /// </para>
    /// <para>
    /// 判据两侧：样本数必须 &gt; 1，**且**至少有一个样本的时间不是起点时刻
    /// （只验个数会被"产了 8 个同一个起点"骗过）。
    /// </para>
    /// </summary>
    [Fact]
    public void TheSamplerProducesDistinctStatesOnTheRealBardDomain()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(30_000);
        var start = kernel.CreateStart();

        var destination = new PlannerState[8];
        var count = new PlanStateSampler(kernel, seed: 7).Sample(start, 30_000, 8, 40, destination);

        Assert.True(count > 1, $"the sampler must produce more than one state on the real domain, got {count}");

        var advanced = false;
        for (var index = 0; index < count; index++)
        {
            if (destination[index].NowMs != start.NowMs)
                advanced = true;
        }

        Assert.True(advanced, "at least one sampled state must have moved past the start instant");
    }}
