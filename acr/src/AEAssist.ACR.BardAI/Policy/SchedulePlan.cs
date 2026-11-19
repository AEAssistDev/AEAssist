namespace AEAssist.ACR.BardAI.Policy;

/// <summary>
/// V1 策略的**排班面**：歌轴顺序与切点、爆发窗头的开关时点、窗头未交齐前扣住哪些动作，全部是可替换的数据。
///
/// <para>
/// 这三首歌是一个每 120 秒转一圈的**有限三阶段周期**（45 × 3 = 135 秒 &gt; 120 秒），
/// 三件爆发开关与纷乱箭的威力又都是 0。它们该在什么时刻交出，是一个排班问题，
/// 不是逐拍估值能回答的问题——所以答案在这里，而不是在收益算术里加惩罚项。
/// </para>
/// <para>
/// 换掉整张表就是换一套策略：`BardPolicyOptions.Schedule` 收它，`BardScheduler` 只读它。
/// 表空 = 这三件事都退回收益排序（歌靠 `BardSongValue.Delta`，零威力动作不交，窗头扣留不扣）。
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
    /// <para>
    /// 槽位可以按窗头是否织得进去分叉（<see cref="BurstHeadStep.GcdOffsetWhenHeadUnweavable"/> 与
    /// <see cref="ApexHoldStep.RagingRemainingAtLeastMsWhenHeadUnweavable"/>）：这是排班能力，
    /// 出厂排班不启用。把双团辅压到第 3 拍（3 槽 + 不可织入时 1 槽）在事件驱动尺子上三集整场为
    /// +0.124%，但同一候选完全不带条件时是 +0.785% 且每集都更好；条件本身也被 m4s2 单目标窗口
    /// 否证（未条件化 +0.015%，无损）。绝峰箭暂缓加宽到 16 s / 20 s 的三集整场为负（lindwurm −0.474%）。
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
        // 窗头四件按"窗头当拍就地落地"给出（0/1/1/2）。备用槽位不启用：条件化在事件驱动尺子上
        // 不如不条件化（见 summary），默认保持与退让前同一条落点。
        BurstHead =
        [
            new BurstHeadStep(101, 0),
            new BurstHeadStep(118, 1),
            new BurstHeadStep(25785, 1),
            new BurstHeadStep(107, 2)
        ],
        // 绝峰箭暂缓保持 8 s / 12 s：条件化的备用门槛是可用能力，但"窗头可织入时加宽到 16 s / 20 s"
        // 在事件驱动尺子上三集合计为负（G2：lindwurm −0.474%），故默认不启用。
        ApexHold = new ApexHoldStep(16_496, 8_000, 12_000),
        // DoT 续期那一发押在窗头未交齐时，快照会早于团辅落地：扣到窗头四件都交出再续。
        BurstHeadHold = [new BurstHeadHoldStep(3_560)]
    };

    /// <summary>空排班：歌与零威力动作都退回收益排序。</summary>
    public static readonly SchedulePlan Empty = new();

    /// <summary>歌轴：按顺序循环的三首歌，各自带"提前多久切出"。</summary>
    public IReadOnlyList<SongAxisStep> SongAxis { get; init; } = [];

    /// <summary>爆发窗头的开关时点，按 <see cref="BurstHeadStep.GcdOffset"/> 从小到大交出。</summary>
    public IReadOnlyList<BurstHeadStep> BurstHead { get; init; } = [];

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

    /// <summary>
    /// 窗头没交齐之前先扣住的动作（默认只有伶牙俐齿）：它们的收益要等窗头那几件落地才兑现。
    ///
    /// <para>
    /// 伶牙俐齿给双 DoT 续期，并把这一发的伤害记成快照的"每跳基准"。窗头四件（猛者、战斗之声、
    /// 光明神、纷乱箭）是分拍落地的：在它们交齐之前续期，快照记的是没有团辅的基准，
    /// 之后每一跳都按低基准结算。扣到窗头交齐再续，DoT 段才落在增益之后。
    /// </para>
    /// <para>
    /// 判据是"窗头这一次列了几件、已经交出几件"，与 <see cref="BurstHeadHoldStep"/> 的 id 一起构成
    /// 唯一条件：没有窗（锚点为空）或窗头已交齐就立刻放行。空表 = 不扣。
    /// </para>
    /// </summary>
    public IReadOnlyList<BurstHeadHoldStep> BurstHeadHold { get; init; } = [];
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
/// 爆发窗头的一件开关：动作 id，以及它落在窗头后第几个 GCD（0 = 窗头当拍）。
///
/// <para>
/// 偏移写成 GCD 序号而不是毫秒：窗头由时间轴（或歌轴周期起点）给出，序号让同一份排班
/// 在任何 GCD 速度下都落在同一拍。
/// </para>
/// <para>
/// <see cref="GcdOffsetWhenHeadUnweavable"/> 是**窗头当拍织不进去**时的备用槽位（null = 不区分，
/// 与只有 <see cref="GcdOffset"/> 时完全一致）。条件由已经存在的窗头退让判定给出
/// （`BardScheduler.HeadAnchoredBurstIsUnweavable`），这里只回答"条件为真时用哪个槽位"。
/// 备用槽位与窗头退让叠加，所以它写的是**退让前**的槽位：`(备用槽位 + 1)` 才是最终落点。
/// </para>
/// </summary>
public readonly record struct BurstHeadStep(uint ActionId, int GcdOffset, int? GcdOffsetWhenHeadUnweavable = null);

/// <summary>
/// 绝峰箭的暂缓条件：猛者剩余至少多少毫秒、或猛者冷却短于多少毫秒时，先不兑现绝峰箭。
///
/// <para>
/// 两个门槛都写成**时间**而不是"第几拍"：它们要能跨 GCD 速度与歌曲相位不变，
/// 而"还有多久窗关"与"还有多久窗开"本来就是这一段唯一稳定的事实。
/// </para>
/// <para>
/// 两个 <c>WhenHeadUnweavable</c> 是**窗头当拍织不进去**时的备用门槛（null = 该门槛不区分）：
/// 备用门槛与窗头退让叠加，条件同样来自窗头退让判定，不新增投影事实。出厂排班不启用这一档
/// （三集整场为负，见 <see cref="SchedulePlan.Default"/>）。
/// </para>
/// </summary>
public readonly record struct ApexHoldStep(
    uint ActionId,
    long RagingRemainingAtLeastMs,
    long RagingCooldownBelowMs,
    long? RagingRemainingAtLeastMsWhenHeadUnweavable = null,
    long? RagingCooldownBelowMsWhenHeadUnweavable = null);

/// <summary>
/// 窗头扣留的一件：动作 id。条件只有"窗头有没有交齐"，所以这里不带门槛数值。
/// </summary>
public readonly record struct BurstHeadHoldStep(uint ActionId);
