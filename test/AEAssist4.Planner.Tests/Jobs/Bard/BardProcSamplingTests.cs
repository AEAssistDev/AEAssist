using AEAssist.ACR.Shared;
using AEAssist.ACR.Shared.Planning;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// 世界与规划器**两份采样实现对拍**：同一个键必须给出同一个布尔。
///
/// <para>
/// 为什么会有两份实现：`AEAssist.ACR.Shared.Planning` 被 `<c>Compile Include</c>` 链进 ACR 包与
/// 本工程，世界的程序集若也链同一批源码，引用世界的本工程就会撞出同名类型（CS0436）——
/// 与 `BardJobFacts` 当初的处理一样。所以世界留一份最小实现（`SimulatedProcSampler`），
/// 共享侧一份（`PlanRandomSampler`），**对拍就是契约**。
/// </para>
/// <para>
/// 这条测试是那个契约的执行者。它不检查"两个函数都返回 bool"——那种断言在两份实现各自写对时
/// 也成立、在两边都错成同一个样子时也成立。它钉三件事：
/// </para>
/// <list type="number">
///   <item>逐键同结果：跨 seed、跨接缝、跨时刻、跨序号，两个函数的返回值必须逐位相同；</item>
///   <item>接缝枚举的数值一致：两边的 `SongRepertoire = 1` / `HawksEye = 2` 若错开，
///     "按接缝折叠进哈希"就会在正确的地方给出错误的数；</item>
///   <item>千分比的分母一致：`BernoulliScale` 与 `Permille` 必须是同一个数，
///     否则 800/1000 与 800/1024 的平均命中率不同，而两个函数的形状看起来完全一样。</item>
/// </list>
/// </summary>
public sealed class BardProcSamplingTests
{
    /// <summary>两边都按千分比声明概率；这个数不一致时下面每一条都会红，但红得没有解释。</summary>
    [Fact]
    public void BothSidesShareTheSamePermilleScale()
    {
        Assert.Equal(PlanRandomRequest.BernoulliScale, SimulatedProcSampler.Permille);
    }

    /// <summary>接缝枚举的数值必须一致（哈希把 `(byte)source` 折进去了）。</summary>
    [Fact]
    public void BothSidesAgreeOnTheSeamValues()
    {
        Assert.Equal((byte)PlanRandomSource.None, (byte)SimulatedProcSource.None);
        Assert.Equal((byte)PlanRandomSource.SongRepertoire, (byte)SimulatedProcSource.SongRepertoire);
        Assert.Equal((byte)PlanRandomSource.HawksEye, (byte)SimulatedProcSource.HawksEye);
    }

    /// <summary>
    /// 逐键对拍。覆盖面是故意宽的：4 个 seed × 2 个接缝 × 若干时刻与序号 × 3 个概率。
    /// 只对拍一个键会漏掉"某一维根本没折进哈希"（例如忘了 `ordinal`，那在只测序号 0 时全绿）。
    /// </summary>
    [Fact]
    public void EveryKeyGivesTheSameDrawOnBothSides()
    {
        ulong[] seeds = [1UL, 2UL, 0xDEADBEEFUL, ulong.MaxValue];
        var sources = new (PlanRandomSource Planning, SimulatedProcSource World)[]
        {
            (PlanRandomSource.SongRepertoire, SimulatedProcSource.SongRepertoire),
            (PlanRandomSource.HawksEye, SimulatedProcSource.HawksEye),
        };
        long[] times = [0L, 1L, 3_000L, 45_000L, 120_000L, -1L];
        int[] ordinals = [1, 2, 3, 5, 14, 137];
        int[] perms = [200, 350, 800];

        foreach (var seed in seeds)
        {
            var planning = new PlanRandomSampler(seed);
            foreach (var (planningSource, worldSource) in sources)
            {
                foreach (var atMs in times)
                {
                    foreach (var ordinal in ordinals)
                    {
                        var key = new PlanRandomKey(planningSource, atMs, ordinal);
                        foreach (var permille in perms)
                        {
                            var request = PlanRandomRequest.Bernoulli(key, permille);
                            var expected = planning.Judge(key, request);
                            var actual = SimulatedProcSampler.Judge(
                                seed, worldSource, atMs, ordinal, permille, SimulatedProcSampler.Permille);

                            Assert.True(expected.IsDeclared);
                            Assert.Equal(actual, expected.Granted);
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// 每一维都真的参与了哈希。逐维改一个分量、其余不动，返回值必须出现分歧——
    /// 否则"键"就是退化的（例如只折了 seed 与接缝，那么同一场战斗里所有判定同生死）。
    /// </summary>
    [Fact]
    public void EveryComponentOfTheKeyChangesTheDraw()
    {
        const ulong seed = 1UL;
        const long baseMs = 3_000L;
        const int baseOrdinal = 1;
        const int permille = 500;   // 一半命中：最容易看出分歧的概率。

        var baseline = Draws(seed, PlanRandomSource.SongRepertoire, baseMs, baseOrdinal, permille, count: 16);

        Assert.NotEqual(baseline, Draws(seed + 1, PlanRandomSource.SongRepertoire, baseMs, baseOrdinal, permille, 16));
        Assert.NotEqual(baseline, Draws(seed, PlanRandomSource.HawksEye, baseMs, baseOrdinal, permille, 16));
        Assert.NotEqual(baseline, Draws(seed, PlanRandomSource.SongRepertoire, baseMs + 1, baseOrdinal, permille, 16));
        Assert.NotEqual(baseline, Draws(seed, PlanRandomSource.SongRepertoire, baseMs, baseOrdinal + 1, permille, 16));
    }

    /// <summary>
    /// 同一个键问两次必须同答（纯函数，没有游标）。这条是"候选多打一发不会平移后续运气"的最小证据：
    /// 若采样器内部有"第几次调用"的计数器，这条会在第二次调用时红。
    /// </summary>
    [Fact]
    public void TheSamplerKeepsNoCursorBetweenCalls()
    {
        var sampler = new PlanRandomSampler(7UL);
        var key = new PlanRandomKey(PlanRandomSource.SongRepertoire, 9_000L, 3);
        var request = PlanRandomRequest.Bernoulli(key, 800);

        var first = sampler.Judge(key, request);
        // 中间插一次无关判定：真带游标的话下一次问同一个键就会换答案。
        _ = sampler.Judge(new PlanRandomKey(PlanRandomSource.HawksEye, 1_000L, 1), PlanRandomRequest.Bernoulli(
            new PlanRandomKey(PlanRandomSource.HawksEye, 1_000L, 1), 350));
        var second = sampler.Judge(key, request);

        Assert.Equal(first.Granted, second.Granted);
    }

    /// <summary>
    /// 求积与采样是两件事：14 次 80% 的求积恰好给 ⌊14 × 0.8⌋ = 11 次，
    /// 而同一批键的采样给多少要看 seed——两者**不该**相等（相等说明求积在偷偷采样，
    /// 或者采样在偷偷按序号铺开，那样"世界到底给了几层"就没有分布可言了）。
    /// </summary>
    [Fact]
    public void QuadratureIsNotSamplingButKeepsTheSameMean()
    {
        const int boundaries = 14;
        const int permille = 800;

        var quadrature = 0;
        for (var ordinal = 1; ordinal <= boundaries; ordinal++)
        {
            var key = new PlanRandomKey(PlanRandomSource.SongRepertoire, ordinal * 3_000L, ordinal);
            if (PlanRandomSampler.Quadrature(PlanRandomRequest.Bernoulli(key, permille)))
                quadrature++;
        }

        Assert.Equal(11, quadrature);   // floor(14 × 0.8)

        // 求积的期望值与伯努利一致（这是"用均值代替随机"的合法性来源）。
        var request = PlanRandomRequest.Bernoulli(
            new PlanRandomKey(PlanRandomSource.SongRepertoire, 3_000L, 1), permille);
        Assert.Equal(0.8f, PlanRandomSampler.Expectation(request), 6);

        // 但采样本身按 seed 给出不同的形状：4 个 seed 里至少有一个不等于 11。
        var differing = 0;
        foreach (var seed in new[] { 1UL, 2UL, 3UL, 4UL })
        {
            var sampler = new PlanRandomSampler(seed);
            var granted = 0;
            for (var ordinal = 1; ordinal <= boundaries; ordinal++)
            {
                var key = new PlanRandomKey(PlanRandomSource.SongRepertoire, ordinal * 3_000L, ordinal);
                if (sampler.Judge(key, PlanRandomRequest.Bernoulli(key, permille)).Granted)
                    granted++;
            }

            if (granted != 11)
                differing++;
        }

        Assert.True(differing > 0, "four seeds all yielded 11 draws, so the sampler is not sampling (or the seed key is not mixed in)");
    }

    /// <summary>求积在 p = 1/3 时**先不给**：`floor(1/3) = 0`、`floor(2/3) = 0`、`floor(3/3) = 1`。</summary>
    [Fact]
    public void QuadratureWaitsBeforeItsFirstHit()
    {
        var probes = new bool[3];
        for (var ordinal = 1; ordinal <= 3; ordinal++)
        {
            var key = new PlanRandomKey(PlanRandomSource.HawksEye, 1_000L, ordinal);
            probes[ordinal - 1] = PlanRandomSampler.Quadrature(PlanRandomRequest.Bernoulli(key, 350));
        }

        Assert.Equal([false, false, true], probes);
    }

    /// <summary>节拍分布不许被读成单次概率（`CycleOfTrials` 是 R1.2 之前的形状，现在只留作产物读出）。</summary>
    [Fact]
    public void CycleOfTrialsRefusesBothSamplingAndExpectation()
    {
        var key = new PlanRandomKey(PlanRandomSource.SongRepertoire, 3_000L, 1);
        var request = new PlanRandomRequest(key, PlanRandomDistribution.CycleOfTrials, 4, 5);

        Assert.Throws<NotSupportedException>(() => new PlanRandomSampler(1UL).Judge(key, request));
        Assert.Throws<NotSupportedException>(() => PlanRandomSampler.Expectation(request));
        Assert.Throws<NotSupportedException>(() => PlanRandomSampler.Quadrature(request));
    }

    /// <summary>没声明的判定不请求裁决（否则 Explicit 档会以为"缺输入"而停下整条转移）。</summary>
    [Fact]
    public void AnUndeclaredRequestAnswersNothing()
    {
        var sampler = new PlanRandomSampler(1UL);
        Assert.False(sampler.Judge(PlanRandomKey.None, PlanRandomRequest.None).IsDeclared);
        Assert.Equal(0f, PlanRandomSampler.Expectation(PlanRandomRequest.None));
    }

    private static bool[] Draws(
        ulong seed,
        PlanRandomSource source,
        long atMs,
        int firstOrdinal,
        int permille,
        int count)
    {
        var sampler = new PlanRandomSampler(seed);
        var draws = new bool[count];
        for (var index = 0; index < count; index++)
        {
            var key = new PlanRandomKey(source, atMs, firstOrdinal + index);
            draws[index] = sampler.Judge(key, PlanRandomRequest.Bernoulli(key, permille)).Granted;
        }

        return draws;
    }
}
