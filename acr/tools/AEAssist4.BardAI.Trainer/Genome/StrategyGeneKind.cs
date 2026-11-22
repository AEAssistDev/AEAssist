namespace AEAssist4.BardAI.Trainer.Genome;

/// <summary>
/// 结构基因的六项（design §4 的表头）：歌轴、爆发轴、DoT 策略、诗心策略、织入策略、起手策略。
///
/// <para>
/// 一个基因是**一组可序列化的策略数据**，不是一段代码：它最终只落到「排班项取值的组合」
/// 或「gate 的条件」上，不落到新的 <c>if</c> 分支（design §4 末段）。
/// </para>
/// <para>
/// 枚举顺序即报告顺序（歌轴最先，因为它的切点是今天唯一既有经验值又有可写点的轴）。
/// </para>
/// </summary>
internal enum StrategyGeneKind
{
    /// <summary>歌轴：三首的顺序、每首的切点提前量、织入槽偏好、复唱没好时等还是让。</summary>
    SongAxis = 0,

    /// <summary>爆发轴：窗头四件的槽位与顺序、绝峰箭的两个暂缓门槛。</summary>
    BurstAxis = 1,

    /// <summary>DoT 策略：续期押在窗头 / 窗尾 / 任意时刻，提前量与最短剩余时间。</summary>
    DotPolicy = 2,

    /// <summary>诗心策略：攒到几层再出、诗心来源、溢出余量。</summary>
    PpPolicy = 3,

    /// <summary>织入策略：每个 GCD 最多织几发、槽位偏好、切歌让位。</summary>
    WeavePolicy = 4,

    /// <summary>起手策略：前 8–10 个 GCD 的序列。</summary>
    OpenerPolicy = 5,
}
