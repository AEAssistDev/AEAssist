namespace AEAssist4.JobPack;

// 职业中立，数据由职业包声明。

/// <summary>
/// 世界侧唯一的随机裁决器：把 <c>(seed, 接缝, 绝对时刻, 同刻序号)</c> 变成一个固定的布尔结果。
///
/// <para>
/// 它替换的是"每 5 次给 4 次"的固定节拍（`BardGaugeFacts.ProcCycleLength` /
/// `ProcSuccessesPerCycle`）。那条节拍均值对，但方差、连击长度与相邻相关都不对——
/// 而"这一首歌到底给了几层"的分布正是策略要应对的东西。
/// </para>
/// <para>
/// <b>按语义键采样，不按流消费。</b>每次只读 <c>(seed, 接缝, 绝对时刻, 序号)</c> 算一个哈希：
/// 与"这一场第几次掷骰"无关，于是候选多打或少打一发都不会平移后续运气，
/// 同一条世界线重放也不需要复位任何游标。
/// </para>
/// <para>
/// <b>为什么世界这边另有一份最小实现。</b>共享侧的裁决器是
/// `src/AEAssist4.CombatRoutine.Ai/Planning/PlanRandomSampler.cs` 的 `PlanRandomSampler`，
/// 它吃 `PlanRandomRequest` / `PlanRandomKey`（planner 的语义键 + 伯努利参数）；
/// 世界的 proc 只需 `(seed, 接缝, 绝对时刻, 同刻序号)` → 固定布尔这一层算术，
/// 键的口径不同就不共用同一个入口，于是这里保留一份最小实现——与 `BardJobFacts`
/// 同属"两边各有一份、改一边要同步另一边"的情形。
/// </para>
/// <para>
/// 哈希不用 <c>string.GetHashCode</c> 也不用 <c>Random</c>：前者每进程随机化，
/// 后者算法不承诺跨版本稳定。这里只有固定算术。
/// </para>
/// </summary>
public static class SimulatedProcSampler
{
    /// <summary>
    /// 没有显式声明 seed 时的世界线。不是"没有随机"：同一个 seed 永远给同一条运气，
    /// 换 seed 就是另一条。默认值固定，于是"不声明也能复现"成立。
    /// </summary>
    public const ulong DefaultSeed = 1UL;

    /// <summary>
    /// 概率的分母：所有概率都按千分比声明（80 % = 800）。与共享侧
    /// <c>PlanRandomRequest.BernoulliScale</c> 必须同一个数——两边对拍时这个不一致就全错。
    /// </summary>
    public const int Permille = 1_000;

    /// <summary>
    /// 一次伯努利判定的结果。<paramref name="numerator"/> / <paramref name="denominator"/> 是千分比
    /// （80% = 800/1000）；判据是"抽到的整数落在 <c>[0, numerator)</c>"。
    /// </summary>
    public static bool Judge(ulong seed, SimulatedProcSource source, long atMs, int ordinal, int numerator, int denominator)
    {
        if (denominator <= 0)
            throw new ArgumentOutOfRangeException(nameof(denominator), "The denominator must be positive.");

        var draw = (int)(Mix(seed, source, atMs, ordinal) % (ulong)denominator);
        return draw < numerator;
    }

    /// <summary>把同一个键映射到 <c>[0, 1)</c>：只给诊断与统计核对用，判定不走这里。</summary>
    public static double Fraction(ulong seed, SimulatedProcSource source, long atMs, int ordinal) =>
        Mix(seed, source, atMs, ordinal) / (double)ulong.MaxValue;

    /// <summary>按通用 <see cref="SimulatedProcKind"/> 映射到采样源标识（保持与既有数值逐位一致）。</summary>
    public static SimulatedProcSource SourceFor(SimulatedProcKind kind) =>
        kind == SimulatedProcKind.None ? SimulatedProcSource.StatusProc : (SimulatedProcSource)((byte)kind + 1);

    // splitmix64 的收尾混合：三个分量先折叠进同一个 64 位字，再走一次雪崩。
    private static ulong Mix(ulong seed, SimulatedProcSource source, long atMs, int ordinal)
    {
        var hash = seed;
        hash ^= (ulong)(byte)source + 0x9E3779B97F4A7C15UL + (hash << 6) + (hash >> 2);
        hash ^= (ulong)atMs + 0x9E3779B97F4A7C15UL + (hash << 6) + (hash >> 2);
        hash ^= (ulong)(uint)ordinal + 0x9E3779B97F4A7C15UL + (hash << 6) + (hash >> 2);

        hash += 0x9E3779B97F4A7C15UL;
        hash = (hash ^ (hash >> 30)) * 0xBF58476D1CE4E5B9UL;
        hash = (hash ^ (hash >> 27)) * 0x94D049BB133111EBUL;
        return hash ^ (hash >> 31);
    }
}

/// <summary>世界里真有一次掷骰的接缝。与共享侧 <c>PlanRandomSource</c> 的数值必须一致。</summary>
public enum SimulatedProcSource : byte
{
    /// <summary>没有判定。</summary>
    None = 0,

    /// <summary>战歌的诗心判定（挂歌自己的 3 秒计时器）。</summary>
    SongRepertoire = 1,

    /// <summary>通用状态 proc 采样通道（兼容既有数值 2）。</summary>
    StatusProc = 2,

    /// <summary>武器技能给鹰眼（与 <see cref="StatusProc"/> 同值）。</summary>
    HawksEye = 2
}
