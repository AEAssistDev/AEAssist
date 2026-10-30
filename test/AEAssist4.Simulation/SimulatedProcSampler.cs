namespace AEAssist4.Simulation;

/// <summary>
/// 世界侧**唯一**的随机裁决器：把 <c>(seed, 接缝, 绝对时刻, 同刻序号)</c> 变成一个固定的布尔结果。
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
/// <b>为什么世界这边另有一份实现而不是链接共享源码。</b>共享的
/// `AEAssist.ACR.Shared.Planning` 被 `<c>Compile Include</c>` 链进 ACR 包与 Planner.Tests；
/// 世界的程序集若也链同一批文件，引用世界的 Planner.Tests 就会撞出同名类型（CS0436），
/// 与 `BardJobFacts` 当初的处理完全一样。所以这里保留一份最小实现，
/// 并由 `test/AEAssist4.Planner.Tests/Jobs/Bard/BardProcSamplingTests.cs` 钉住
/// **两份实现对每一个键给出同一个结果**——对拍是契约，重复不是。
/// </para>
/// <para>
/// 哈希不用 <c>string.GetHashCode</c> 也不用 <c>Random</c>：前者每进程随机化，
/// 后者算法不承诺跨版本稳定。这里只有固定算术。
/// </para>
/// </summary>
internal static class SimulatedProcSampler
{
    /// <summary>
    /// 没有显式声明 seed 时的世界线。**不是"没有随机"**：同一个 seed 永远给同一条运气，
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
internal enum SimulatedProcSource : byte
{
    /// <summary>没有判定。</summary>
    None = 0,

    /// <summary>战歌的诗心判定（挂歌自己的 3 秒计时器）。</summary>
    SongRepertoire = 1,

    /// <summary>武器技能给鹰眼。</summary>
    HawksEye = 2
}
