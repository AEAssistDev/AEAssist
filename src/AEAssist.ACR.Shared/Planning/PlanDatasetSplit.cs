namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 数据集三向拆分的**分组器**：train / validation / sealed test。
///
/// <para>
/// 验收契约（<c>planner-acceptance-v1.md</c> 二、数据拆分）的原话是
/// "按**整场、环境族、控制模式、seed** 分组拆分；**相邻帧随机拆开不算泛化**"。
/// 这句话点出的是一个具体且极易发生的错误：把同一场战斗的相邻帧一条分给 train、
/// 一条分给 sealed，于是 sealed 里的样本与 train 里的样本几乎逐位相同——
/// 泛化读数看起来很好，实际只是**记忆**。
/// </para>
/// <para>
/// 所以本类型的核心不是"按比例分"，而是"**同一个组绝不跨集合**"。分组键由调用方给
/// （整场 / 环境族 / 控制模式 / seed 的任一组合），而分配结果必须满足：
/// </para>
/// <list type="bullet">
/// <item><description>一个组的全部样本落在**同一个**集合里；</description></item>
/// <item><description>sealed 与 train/validation **零共享组**；</description></item>
/// <item><description>拆分**确定性**：同一批输入与同一个 seed 必得同一结果
/// （否则"sealed 跑过一次"这个事实无法复核）。</description></item>
/// </list>
/// <para>
/// <b>它不决定比例。</b> 比例是门槛（要冻结、要记录改动），而本类型只保证"分得对"。
/// 把比例写死在这里会让"改比例"变成改代码，而契约要求改比例留四栏记录。
/// </para>
/// </summary>
public static class PlanDatasetSplit
{
    /// <summary>一个样本落进哪个集合。</summary>
    public enum Bucket : byte
    {
        /// <summary>拟合与搜索自举。</summary>
        Train = 0,
        /// <summary>模型 / 超参 / 搜索配置选择。</summary>
        Validation = 1,
        /// <summary>冻结，只在门槛冻结后跑。</summary>
        SealedTest = 2
    }

    /// <summary>
    /// 按组拆分。
    ///
    /// <para>
    /// 每个**不同的组键**被确定性地分到一个集合，然后该组的所有样本跟着组走。
    /// 分组用组键的稳定哈希（FNV-1a）而不是"第几个组"：后者会让"多加一场战斗"
    /// 把后面所有组的归属整体错位，于是**上一次的 sealed 集变成了这一次的 train 集**——
    /// 那正是"sealed 只跑一次"最怕的事。
    /// </para>
    /// </summary>
    /// <param name="groupKeys">逐样本的组键（同组必须同键）。长度即样本数。</param>
    /// <param name="validationPercent">validation 的百分比（0–100）。</param>
    /// <param name="sealedPercent">sealed test 的百分比（0–100）。</param>
    /// <param name="destination">输出：逐样本的集合归属，与 <paramref name="groupKeys"/> 同长。</param>
    /// <exception cref="ArgumentException">
    /// 长度不一致、百分比越界、或两组百分比之和超过 90（留至少 10% 给 train，
    /// 否则"训练集为空"会被当成"拆分成功"）。
    /// </exception>
    public static void Assign(
        ReadOnlySpan<string> groupKeys,
        int validationPercent,
        int sealedPercent,
        Span<Bucket> destination)
    {
        if (destination.Length < groupKeys.Length)
        {
            throw new ArgumentException(
                $"destination holds {destination.Length} slots but {groupKeys.Length} samples were given.",
                nameof(destination));
        }

        if (validationPercent < 0 || validationPercent > 100)
            throw new ArgumentOutOfRangeException(nameof(validationPercent), validationPercent, "Percentages are 0-100.");
        if (sealedPercent < 0 || sealedPercent > 100)
            throw new ArgumentOutOfRangeException(nameof(sealedPercent), sealedPercent, "Percentages are 0-100.");

        // 留下的 train 必须非空：0% train 会让"训练集为空"看起来像拆分成功。
        if (validationPercent + sealedPercent > 90)
        {
            throw new ArgumentException(
                $"train must keep at least 10%, got validation={validationPercent}% + sealed={sealedPercent}%.");
        }

        for (var index = 0; index < groupKeys.Length; index++)
        {
            if (string.IsNullOrEmpty(groupKeys[index]))
                throw new ArgumentException($"sample {index} has an empty group key; grouping requires one.", nameof(groupKeys));
            destination[index] = BucketOf(groupKeys[index], validationPercent, sealedPercent);
        }
    }

    /// <summary>
    /// 单个组键 → 集合。纯函数、确定性，且**只看组键**（与样本顺序无关）。
    ///
    /// <para>
    /// 与样本顺序无关这一条是刻意的：若分配依赖"这是第几个组"，那么
    /// 追加一场新战斗就会改变已有组的归属。哈希分桶保证"组键相同 ⇒ 归属相同"，
    /// 与数据集里还有哪些别的组无关。
    /// </para>
    /// </summary>
    public static Bucket BucketOf(string groupKey, int validationPercent, int sealedPercent)
    {
        ArgumentNullException.ThrowIfNull(groupKey);

        var bucket = StableHash(groupKey) % 100u;
        if (bucket < (uint)sealedPercent)
            return Bucket.SealedTest;
        if (bucket < (uint)(sealedPercent + validationPercent))
            return Bucket.Validation;
        return Bucket.Train;
    }

    /// <summary>
    /// 稳定的 32 位哈希（FNV-1a）。**不用 <c>string.GetHashCode()</c>**：
    /// 它在 .NET 上默认按进程随机化，于是同一份数据在两次运行里会拆成两套集合，
    /// 而"sealed 跑过一次"这件事就再也无法复核。
    /// </summary>
    public static uint StableHash(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var hash = 2166136261u;
        foreach (var c in value)
        {
            hash ^= c;
            hash *= 16777619u;
        }

        return hash;
    }

    /// <summary>
    /// **拆分自检**：返回 <c>null</c> 表示这份拆分满足分组要求，否则返回一条可读的违反说明。
    ///
    /// <para>
    /// 检查三件事，每一件都对应一个真实的假泛化路径：
    /// </para>
    /// <list type="number">
    /// <item><description>**同组不跨集合**：一个组出现在两个集合里，等于相邻帧被随机拆开。</description></item>
    /// <item><description>**sealed 与 train 零共享组**：任何共享都让 sealed 读数是记忆而非泛化。</description></item>
    /// <item><description>**三个集合都非空**：空的集合等于那一环没测，而"没测"不许算过。</description></item>
    /// </list>
    /// </summary>
    public static string? Validate(ReadOnlySpan<string> groupKeys, ReadOnlySpan<Bucket> buckets)
    {
        if (buckets.Length < groupKeys.Length)
            return $"bucket count {buckets.Length} is smaller than the sample count {groupKeys.Length}.";

        var owner = new Dictionary<string, Bucket>(StringComparer.Ordinal);
        var bucketSizes = new int[3];
        for (var index = 0; index < groupKeys.Length; index++)
        {
            var key = groupKeys[index];
            var bucket = buckets[index];
            bucketSizes[(int)bucket]++;

            if (owner.TryGetValue(key, out var previous))
            {
                if (previous != bucket)
                {
                    return $"group '{key}' appears in both {previous} and {bucket}; "
                        + "a group must live in exactly one bucket, otherwise adjacent samples leak across the split.";
                }

                continue;
            }

            owner[key] = bucket;
        }

        if (bucketSizes[(int)Bucket.Train] == 0)
            return "the train bucket is empty, so nothing would be fitted.";
        if (bucketSizes[(int)Bucket.Validation] == 0)
            return "the validation bucket is empty, so model selection would have nothing to select on.";
        if (bucketSizes[(int)Bucket.SealedTest] == 0)
            return "the sealed bucket is empty, so generalisation would be untested (which does not count as passing).";

        return null;
    }
}
