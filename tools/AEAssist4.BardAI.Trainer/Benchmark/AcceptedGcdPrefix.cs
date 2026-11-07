namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 从"世界接受了哪些 GCD"推出 <see cref="ProcScriptDeriver"/> 需要的接受前缀（benchmark 的对齐输入）。
///
/// 口径与 <c>FidelityFightRunner.AlignProcScript</c> 完全相同：
/// <list type="bullet">
/// <item><c>Prefix[k]</c> = 第 k 个记录 GCD 之前，世界接受的 GCD 数（<c>Prefix[0] = 0</c>，长度 = 记录 GCD 数 + 1）。</item>
/// <item><c>AcceptedIndices</c> = 被接受的记录 GCD 的 1-based 序号。</item>
/// </list>
///
/// 对位假设：重放按记录顺序提交，所以世界接受的第 j 个 GCD 对应记录里第 j 个 GCD 行，
/// 只要求接受的动作 id 与记录行 id 一致（不一致说明对位错了，直接报错而不是悄悄错位）。
/// </summary>
public static class AcceptedGcdPrefix
{
    /// <summary>对齐结果。</summary>
    public sealed record Result(int[] Prefix, IReadOnlySet<int> AcceptedIndices);

    /// <summary>
    /// 由记录 GCD 行的 id 序列与世界接受的 GCD id 序列推出前缀。
    /// </summary>
    /// <param name="recordedGcdIds">记录里 <c>kind=gcd</c> 的动作 id，按时间顺序。</param>
    /// <param name="acceptedGcdIds">世界接受的 GCD 动作 id（<see cref="EpisodeTrace"/> 中 <c>IsGcd</c> 的条目），按时间顺序。</param>
    /// <exception cref="InvalidOperationException">接受序列与记录序列对不上（id 不一致或接受数超过记录数）。</exception>
    public static Result Build(IReadOnlyList<long> recordedGcdIds, IReadOnlyList<uint> acceptedGcdIds)
    {
        ArgumentNullException.ThrowIfNull(recordedGcdIds);
        ArgumentNullException.ThrowIfNull(acceptedGcdIds);

        var prefix = new int[recordedGcdIds.Count + 1];
        var accepted = new HashSet<int>();
        var next = 0;
        for (var k = 0; k < recordedGcdIds.Count; k++)
        {
            prefix[k + 1] = next;
            // 第 k+1 个记录 GCD：若下一个被接受的 GCD id 与它相同，就对上了（接受它）；否则视为被拒。
            if (next < acceptedGcdIds.Count && acceptedGcdIds[next] == recordedGcdIds[k])
            {
                accepted.Add(k + 1);
                next++;
            }
        }

        if (next != acceptedGcdIds.Count)
            throw new InvalidOperationException(
                $"accepted GCD sequence ({acceptedGcdIds.Count}) does not align with the recorded sequence "
                + $"(matched {next}); the replay must submit in recorded order.");

        return new Result(prefix, accepted);
    }
}
