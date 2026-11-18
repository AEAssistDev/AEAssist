namespace AEAssist.ACR.BardAI.Policy;

/// <summary>
/// V1 策略的**排班面**：歌轴顺序与切点、爆发窗头的开关时点，全部是可替换的数据。
///
/// <para>
/// 这三首歌是一个每 120 秒转一圈的**有限三阶段周期**（45 × 3 = 135 秒 &gt; 120 秒），
/// 三件爆发开关与纷乱箭的威力又都是 0。它们该在什么时刻交出，是一个排班问题，
/// 不是逐拍估值能回答的问题——所以答案在这里，而不是在收益算术里加惩罚项。
/// </para>
/// <para>
/// 换掉整张表就是换一套策略：`BardPolicyOptions.Schedule` 收它，`BardScheduler` 只读它。
/// 表空 = 这两件事都退回收益排序（歌靠 `BardSongValue.Delta`，零威力动作不交）。
/// </para>
/// </summary>
public sealed record SchedulePlan
{
    /// <summary>
    /// 出厂排班：歌轴 WM→MB→AP（43/43/34），爆发窗头交猛者、战斗之声、光明神，纷乱箭落在窗头第三拍。
    ///
    /// <para>
    /// 窗头四件的 <see cref="BurstHeadStep.GcdOffset"/> 从窗头当拍起算（猛者 0、战斗之声与光明神 1、
    /// 纷乱箭 2）：锚点本身就是时间轴声明的窗头，"再往后挪一拍"等于让整组开关晚
    /// <see cref="BardJobFacts.GcdSlotMs"/> 落地。`first-use-offset` 给猛者的上限 2 500 ms 正好
    /// 是一个 GCD 槽位，晚一拍就越界（实测 lindwurm 3 800 / m1s 5 700）。四件一起挪，
    /// 相对间隔不变，所以上一轮的"光辉等猛者"保序仍然成立。
    /// </para>
    ///
    /// <para>
    /// 切点写的是**提前量**：43 秒 = 45 − 2，34 秒 = 45 − 11。三首唱满 120 秒，
    /// 下一个 120 秒周期开始时正好接回第一首。
    /// </para>
    /// </summary>
    public static readonly SchedulePlan Default = new()
    {
        SongAxis =
        [
            new SongAxisStep(3_559, 2_000),
            new SongAxisStep(114, 2_000),
            new SongAxisStep(116, 11_000)
        ],
        BurstHead =
        [
            new BurstHeadStep(101, 0, SecondHalf: true),
            new BurstHeadStep(118, 1, SecondHalf: false),
            new BurstHeadStep(25785, 1, SecondHalf: true),
            new BurstHeadStep(107, 2, SecondHalf: true)
        ],
        ApexHold = new ApexHoldStep(16_496, 8_000, 12_000)
    };

    /// <summary>空排班：歌与零威力动作都退回收益排序。</summary>
    public static readonly SchedulePlan Empty = new();

    /// <summary>歌轴：按顺序循环的三首歌，各自带"提前多久切出"。</summary>
    public IReadOnlyList<SongAxisStep> SongAxis { get; init; } = [];

    /// <summary>爆发窗头的开关时点，按 <see cref="BurstHeadStep.GcdOffset"/> 从小到大交出。</summary>
    public IReadOnlyList<BurstHeadStep> BurstHead { get; init; } = [];

    /// <summary>药水时点（相对爆发窗头）；null = 由 <see cref="Bard.BardPotionRule"/> 的既有判据决定。</summary>
    public PotionSlot? Potion { get; init; }

    /// <summary>
    /// 绝峰箭的兑现暂缓条件；null = 不暂缓（按逐拍收益排序兑现）。
    ///
    /// <para>
    /// 绝峰箭（16496）与爆裂箭是一对 GCD：绝峰箭给自己上"爆裂箭可用"，下一发 GCD 才把高威力打出去。
    /// 若绝峰箭落在猛者窗关掉之后，爆裂箭就整发打在窗外——这是"绝峰箭按约 50 秒自转、猛者按 120 秒转"
    /// 双节拍错位的直接后果。暂缓只写**便宜的那一档**：猛者还开着（剩余够长）或猛者马上就好
    /// （冷却够短）时先打别的 GCD，等窗口对齐再兑现；压得比这更久的取舍属于求解器，不在这里。
    /// </para>
    /// </summary>
    public ApexHoldStep? ApexHold { get; init; }
}

/// <summary>
/// 歌轴上的一首：动作 id 与**提前量**（距离这首自然到期还差多少毫秒就切出）。
///
/// <para>
/// 提前量把"唱满"与"为下一首留 weave"合成一个数：43 秒 = 45 − 2 是两首团辅歌，
/// 34 秒 = 45 − 11 是军神（它后面没有第三首要接，压缩量给的是周期余量）。
/// </para>
/// </summary>
public readonly record struct SongAxisStep(uint ActionId, long CutLeadMs);

/// <summary>
/// 爆发窗头的一件开关：动作 id、它落在窗头后第几个 GCD（0 = 窗头当拍），以及是否等本 GCD 后半段。
///
/// <para>
/// 后半段标志与起手 plan 的 <c>SecondHalf</c> 是同一个语义：爆发类 buff 等队友的团辅落地再放。
/// 它也是排班项与起手 plan 不打架的原因——两边写的是同一拍的同一个位置。
/// </para>
/// </summary>
public readonly record struct BurstHeadStep(uint ActionId, int GcdOffset, bool SecondHalf);

/// <summary>药水时点：相对爆发窗头多少毫秒。本轮未接入（药仍走 <see cref="Bard.BardPotionRule"/>）。</summary>
public readonly record struct PotionSlot(long OffsetFromBurstHeadMs);

/// <summary>
/// 绝峰箭的暂缓条件：猛者剩余至少多少毫秒、或猛者冷却短于多少毫秒时，先不兑现绝峰箭。
///
/// <para>
/// 两个门槛都写成**时间**而不是"第几拍"：它们要能跨 GCD 速度与歌曲相位不变，
/// 而"还有多久窗关"与"还有多久窗开"本来就是这一段唯一稳定的事实。
/// </para>
/// </summary>
public readonly record struct ApexHoldStep(uint ActionId, long RagingRemainingAtLeastMs, long RagingCooldownBelowMs);
