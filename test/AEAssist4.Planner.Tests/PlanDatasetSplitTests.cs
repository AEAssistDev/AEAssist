using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;
using Bucket = AEAssist.ACR.Shared.Planning.PlanDatasetSplit.Bucket;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **训练—validation—sealed test 隔离**（P4 第 3 条）。
///
/// <para>
/// 验收契约的原话是"按**整场、环境族、控制模式、seed** 分组拆分；
/// **相邻帧随机拆开不算泛化**"。要防的失败模式：同一场战斗的相邻帧一条进 train、
/// 一条进 sealed，于是 sealed 样本与训练样本几乎逐位相同——泛化读数很高，
/// 实际只是记忆。
/// </para>
/// <para>
/// 所以这组测试的判据不是"比例对不对"，而是三条**结构性**性质：
/// 同组不跨集合、sealed 与 train 零共享、三个集合都非空。
/// </para>
/// </summary>
public sealed class PlanDatasetSplitTests
{
    /// <summary>
    /// **同一个组绝不跨集合**——这条是"相邻帧不算泛化"的可执行形式。
    ///
    /// <para>
    /// 造 10 个组、每组 20 条"相邻帧"（同一组键），拆分后逐组检查归属唯一。
    /// 若实现按行号而非组键分桶，同组必然散落，这条会立刻变红。
    /// </para>
    /// </summary>
    [Fact]
    public void AGroupNeverSpansTwoBuckets()
    {
        var keys = new List<string>();
        for (var group = 0; group < 10; group++)
            for (var frame = 0; frame < 20; frame++)
                keys.Add($"fight-{group}");

        var buckets = new Bucket[keys.Count];
        PlanDatasetSplit.Assign(keys.ToArray(), validationPercent: 20, sealedPercent: 20, buckets);

        // 逐组检查：每组的集合必须唯一。
        var seen = new Dictionary<string, Bucket>(StringComparer.Ordinal);
        for (var index = 0; index < keys.Count; index++)
        {
            var key = keys[index];
            if (seen.TryGetValue(key, out var previous))
                Assert.Equal(previous, buckets[index]);
            else
                seen[key] = buckets[index];
        }

        Assert.Null(PlanDatasetSplit.Validate(keys.ToArray(), buckets));
    }

    /// <summary>
    /// **拆分是确定性的，且与样本顺序无关。**
    ///
    /// <para>
    /// 两条都要：
    /// </para>
    /// <list type="number">
    /// <item><description>同一批输入重跑必得同一结果——否则"sealed 跑过一次"无法复核；</description></item>
    /// <item><description>**追加/重排样本不改变已有组的归属**——否则多加一场战斗会让
    /// 上一次的 sealed 集变成这一次的 train 集，而 sealed 只能跑一次。</description></item>
    /// </list>
    /// </summary>
    [Fact]
    public void TheSplitIsDeterministicAndOrderIndependent()
    {
        var keys = Enumerable.Range(0, 12).Select(i => $"fight-{i}").ToArray();

        var first = new Bucket[keys.Length];
        var second = new Bucket[keys.Length];
        PlanDatasetSplit.Assign(keys, 20, 20, first);
        PlanDatasetSplit.Assign(keys, 20, 20, second);
        Assert.Equal(first, second);

        // 逐组：单独算出来的归属必须与整批算出来的一致（与"还有哪些别的组"无关）。
        foreach (var key in keys)
        {
            var index = Array.IndexOf(keys, key);
            Assert.Equal(
                PlanDatasetSplit.BucketOf(key, 20, 20),
                first[index]);
        }

        // 追加一组不影响既有组。
        var extended = keys.Append("fight-99").ToArray();
        var extendedBuckets = new Bucket[extended.Length];
        PlanDatasetSplit.Assign(extended, 20, 20, extendedBuckets);
        for (var index = 0; index < keys.Length; index++)
            Assert.Equal(first[index], extendedBuckets[index]);
    }

    /// <summary>
    /// **哈希必须是稳定的，不能用 `string.GetHashCode()`。**
    ///
    /// <para>
    /// .NET 的字符串哈希默认按进程随机化，用它拆分会得到"每次运行都不一样"的集合——
    /// 而 sealed 集一旦跑过就必须冻结。这条钉一个具体的常量值（FNV-1a 的已知结果）。
    /// </para>
    /// </summary>
    [Fact]
    public void TheGroupHashIsStableAcrossProcesses()
    {
        // FNV-1a 32 位对空串的基值。
        Assert.Equal(2166136261u, PlanDatasetSplit.StableHash(string.Empty));
        // 同一个输入必须给同一个数（这条在跨进程时才有意义，所以只钉值与稳定性）。
        Assert.Equal(PlanDatasetSplit.StableHash("fight-0"), PlanDatasetSplit.StableHash("fight-0"));
        // 不同输入几乎必然不同（不是要求的性质，但能抓住"恒返回常数"的实现）。
        Assert.NotEqual(PlanDatasetSplit.StableHash("fight-0"), PlanDatasetSplit.StableHash("fight-1"));
    }

    /// <summary>
    /// **空集合与越界百分比都必须被拒绝**——"没测"不许算过。
    ///
    /// <para>
    /// 契约第 3 条"未测、未覆盖、样本不足一律显式记为 `Untested`，不得算过"。
    /// 一个把 sealed 拆成空集的实现会打印 `sealed: 0 样本通过`，而那是最坏的读数。
    /// </para>
    /// </summary>
    [Fact]
    public void AnEmptyBucketOrBadPercentageIsRejected()
    {
        // train 保留不足 10%。
        var keys = new[] { "a", "b" };
        var buckets = new Bucket[2];
        Assert.Throws<ArgumentException>(() => PlanDatasetSplit.Assign(keys, 60, 40, buckets));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanDatasetSplit.Assign(keys, -1, 20, buckets));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanDatasetSplit.Assign(keys, 20, 200, buckets));

        // 空组键：没有组就无法保证"同组不跨集合"。
        Assert.Throws<ArgumentException>(() => PlanDatasetSplit.Assign(new[] { "a", string.Empty }, 20, 20, buckets));

        // 缓冲区太小。
        Assert.Throws<ArgumentException>(() => PlanDatasetSplit.Assign(new[] { "a", "b", "c" }, 20, 20, buckets));

        // 空集合会被 `Validate` 抓出来（而不是被算成通过）。
        var tooFew = new[] { "same" };
        var tiny = new Bucket[1];
        PlanDatasetSplit.Assign(tooFew, 20, 20, tiny);
        var problem = PlanDatasetSplit.Validate(tooFew, tiny);
        Assert.NotNull(problem);
        Assert.Contains("empty", problem!, StringComparison.Ordinal);
    }

    /// <summary>
    /// **`Validate` 真的会报"同组跨集合"**，而不是只做形式检查。
    ///
    /// <para>
    /// 手工构造一份被污染的拆分（同一组一个 train 一个 sealed），
    /// 断言它被指名报出来。没有这条，`Validate` 可能恒返回 `null` 而没人发现。
    /// </para>
    /// </summary>
    [Fact]
    public void ValidateCatchesAGroupThatSpansBuckets()
    {
        var keys = new[] { "fight-0", "fight-0", "fight-1", "fight-2" };
        var contaminated = new[] { Bucket.Train, Bucket.SealedTest, Bucket.Train, Bucket.Validation };

        var problem = PlanDatasetSplit.Validate(keys, contaminated);
        Assert.NotNull(problem);
        Assert.Contains("fight-0", problem!, StringComparison.Ordinal);
    }

    /// <summary>
    /// **真实域产出的样本能按整场分组拆开，且三集合都非空。**
    ///
    /// <para>
    /// 上面几条用的是人造组键；这条证明真实教师样本也能走这条流水线——
    /// 否则"拆分器正确"可能只是"没人用得上"。
    /// </para>
    /// </summary>
    [Fact]
    public void RealTeacherSamplesSplitIntoThreeNonEmptyBuckets()
    {
        var kernel = new BardPlanningKernel(60_000);
        var seed = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref seed, PlanTargetId.For(7UL, 1));

        // 用采样器造多个"整场"起点，按起点序号分组（同一场的帧共用组键）。
        //
        // **样本数要够 32。** 哈希分桶在 16 个组上恰好一个落进 sealed 都没有
        // （实测 train=9 / validation=7 / sealed=0，于是 `Validate` 报
        // "the sealed bucket is empty, so generalisation would be untested"）。
        // 那不是拆分器的错，是小样本的运气——但"这一环没测"不许算过，
        // 所以把夹具加到三桶都占：32 ⇒ 18/9/5。
        var samples = new PlannerState[32];
        var count = new PlanStateSampler(kernel, seed: 7).Sample(seed, 60_000, 32, 6, samples);
        Assert.True(count > 16, $"the sampler must produce enough states for three buckets, got {count}");

        // **组键必须来自真实身份，不是行号。**
        //
        // 评审指出上一版写 `fight-{index % 8}`——那是"把相邻行拆到不同集合"，
        // 正是契约禁止的那件事，而它出现在名为"真实教师样本"的测试里。
        // 这里用**状态自己的键**当组键：同一帧的所有动作属于同一个组。
        var keys = new string[count];
        for (var index = 0; index < count; index++)
            keys[index] = string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"fight-{samples[index].ComputeCheapKey()}");

        var buckets = new Bucket[count];
        // 组少、比例低：只要三个集合都非空就算过（比例是门槛，不在这里冻结）。
        PlanDatasetSplit.Assign(keys, validationPercent: 30, sealedPercent: 30, buckets);

        Assert.Null(PlanDatasetSplit.Validate(keys, buckets));
        Assert.Contains(buckets, b => b == Bucket.Train);
        Assert.Contains(buckets, b => b == Bucket.Validation);
        Assert.Contains(buckets, b => b == Bucket.SealedTest);
    }
}
