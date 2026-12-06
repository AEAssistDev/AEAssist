namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 数据集三向拆分器（train / validation / sealed test）。
/// 硬规则是按整场 / 环境族 / 控制模式 / seed 分组，同一个组绝不跨集合——相邻帧被分到两边会让 sealed 读数是记忆而不是泛化。
/// 分配只看组键哈希、与样本顺序无关；比例不在这里决定（比例是门槛，改比例不该等于改代码）。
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
    /// 单个组键 → 集合。纯函数、确定性，且只看组键：追加一场新战斗不会移动已有组的归属。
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
    /// 稳定的 32 位哈希（FNV-1a）。不用 <c>string.GetHashCode()</c>：它按进程随机化，同一份数据两次运行会拆成两套集合。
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
    /// 拆分自检：返回 <c>null</c> 表示满足分组要求，否则返回一条可读的违反说明。
    /// 检查同组不跨集合、sealed 与 train 零共享组、三个集合都非空——空集合等于那一环没测，而"没测"不许算过。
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
