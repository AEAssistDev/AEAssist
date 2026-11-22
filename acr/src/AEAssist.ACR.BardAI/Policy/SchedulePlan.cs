using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Contracts;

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
    /// 出厂排班：歌轴 WM→MB→AP（43/43/36.5），四件团辅压在第 N-1、N 两拍上。
    ///
    /// <para>
    /// 窗头四件的 <see cref="BurstHeadStep.GcdOffset"/> **相对锚点那一拍**（锚点 = 猛者的落地拍）：
    /// 猛者压当拍（offset 0），战斗之声与光明神压下一拍（offset 1），纷乱箭压第 4 拍（offset 3）。
    /// 一个 GCD 只有两个织入槽（<c>BardResolver.MaxWeavesPerCycle</c> = 2），所以 offset 1 的两件
    /// 分别落在那一拍的两个格子上（同槽时按列表下标交：战斗之声先于光明神）；
    /// <see cref="BurstHeadStep.WeaveSlot"/> 默认 0 = 第一格，出厂排班不启用第二格。
    /// </para>
    /// <para>
    /// 时间轴声明了窗时锚点就是窗头；没有时间轴时锚点 = 开打第一拍 + `(N-1)` 个 GCD 槽
    /// （见 <c>BardScheduler.AnchorAtCombatFirstBeat</c>），于是这一组落点自动跟着"起手打几发 GCD"走：
    /// N=3 时猛者落在第 3 拍、光明神落在第 4 拍。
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
    /// 切点写的是**提前量**：43 秒 = 45 − 2，35.5 秒 = 45 − 9.5。三段合计 121.5 秒 =
    /// 复唱周期 120 秒 + <see cref="BardSongCycle.DefaultCycleSlackMs"/>：每首歌"复唱就绪 → 切进去"
    /// 都留 1.5 秒余量（推导见 <see cref="BardSongCycle.DefaultCycleSlackMs"/>）。余量 0 时就是旧的
    /// 43/43/34，切点提前量 2 000/2 000/11 000。
    /// </para>
    /// </summary>
    public static readonly SchedulePlan Default = new()
    {
        SongAxis = SongAxisFor(BardSongCycle.DefaultCycleSlackMs),
        // 2026-11-22 P5.2：离散搜索冠军（101@0 / 118@1 / 25785@1 / 107@3）经三集 20 副本配对采纳——
        // reference +0.22%（14/6）、reference-101 +0.02%（10/10）、reference-102 +0.61%（18/2），
        // 合计 median +0.002225、符号检验 p=0.0027、60/60 决策改变；无任何一集中位为负。
        // 旧值（0/0/1/1）的读数是 `search 25533.4713`；冠军是 `25609.1351`。同槽顺序仍是列表下标，
        // 织入格（`WeaveSlot`）全 0 = 本 GCD 第一格，四件仍铺在两拍上。
        BurstHead =
        [
            new BurstHeadStep(101, 0),
            new BurstHeadStep(118, 1),
            new BurstHeadStep(25785, 1),
            new BurstHeadStep(107, 3)
        ],
        // 绝峰箭暂缓保持 8 s / 12 s：条件化的备用门槛是可用能力，但"窗头可织入时加宽到 16 s / 20 s"
        // 在事件驱动尺子上三集合计为负（G2：lindwurm −0.474%），故默认不启用。
        ApexHold = new ApexHoldStep(16_496, 8_000, 12_000),
        // DoT 续期那一发押在窗头未交齐时，快照会早于团辅落地：扣到窗头四件都交出再续。
        BurstHeadHold = [new BurstHeadHoldStep(3_560)],
        // 窗尾 DoT 排班：默认关；档位由 2026-11-22 的六格实验与配对复核决定。
        WindowTailDot = null
    };

    /// <summary>空排班：歌与零威力动作都退回收益排序。</summary>
    public static readonly SchedulePlan Empty = new();

    /// <summary>
    /// 按歌轴余量推出整条歌轴（WM→MB→AP 的切点提前量）。
    ///
    /// <para>
    /// 三首的提前量全部由 <see cref="BardSongCycle.CutLeadMs"/> 推，不手写：余量只加在军神段，
    /// 所以放浪神/贤者恒 2 000，军神 = 45 000 − (120 000 + slack − 86 000) = 11 000 − slack。
    /// slack=1 500 时是 2 000 / 2 000 / 9 500；slack=0 时回到旧的 2 000 / 2 000 / 11 000。
    /// 这条链是单向的：改 <see cref="BardSongCycle.DefaultCycleSlackMs"/> 或调用
    /// <see cref="WithSongCycleSlack"/> 都会同时改掉三段长度与切点，不存在"只改一半"的状态。
    /// </para>
    /// </summary>
    /// <param name="slackMs">余量（毫秒；夹在 <see cref="BardSongCycle.MinCycleSlackMs"/>..<see cref="BardSongCycle.MaxCycleSlackMs"/>）。</param>
    public static IReadOnlyList<SongAxisStep> SongAxisFor(long slackMs) =>
    [
        new SongAxisStep(BardActions.Of(BardAction.WanderersMinuet).CanonicalId,
            BardSongCycle.CutLeadMs(BardSong.WanderersMinuet, 0, slackMs)),
        new SongAxisStep(BardActions.Of(BardAction.MagesBallad).CanonicalId,
            BardSongCycle.CutLeadMs(BardSong.MagesBallad, 0, slackMs)),
        new SongAxisStep(BardActions.Of(BardAction.ArmysPaeon).CanonicalId,
            BardSongCycle.CutLeadMs(BardSong.ArmysPaeon, 0, slackMs))
    ];

    /// <summary>
    /// 换一套歌轴余量：只动 <see cref="SongAxis"/>，爆发窗头/暂缓/扣留一律不动
    /// （爆发网格跟队伍支援窗的 120 秒走，与歌轴余量是两件事）。
    /// </summary>
    /// <param name="slackMs">余量（毫秒）。</param>
    public SchedulePlan WithSongCycleSlack(long slackMs) => this with { SongAxis = SongAxisFor(slackMs) };

    /// <summary>
    /// 这张表自己带的歌轴余量（毫秒）= 每首歌"旧的出厂提前量 − 表里的提前量"的最大值，夹到 ≥ 0。
    ///
    /// <para>
    /// 排班表只存提前量、不存 slack（slack 是排它的输入，存两份迟早对不上），所以余量从提前量**反推**：
    /// 出厂表 2 000 / 2 000 / 9 500 反推出 1 500，<see cref="WithSongCycleSlack"/> 给 2 500 时反推出 2 500，
    /// 余量 0 的那张表反推出 0。手写出比出厂提前量还大的表时反推为 0（没有余量可花）。
    /// </para>
    /// <para>
    /// 唯一的消费者是让位记账的预算上界（<c>BardScheduler.CanDeferSongCut</c>）：一圈最多花 slack 毫秒，
    /// 花完就不再让位。
    /// </para>
    /// </summary>
    public long SongCycleSlackMs
    {
        get
        {
            var slack = 0L;
            foreach (var step in SongAxis)
            {
                var song = SongOf(step.ActionId);
                if (song is null)
                    continue;
                slack = Math.Max(slack, BardSongCycle.CutLeadMs(song.Value, 0, 0) - step.CutLeadMs);
            }

            return slack;
        }
    }

    /// <summary>歌轴动作 id → 歌；不是三首之一时 null。</summary>
    private static BardSong? SongOf(uint actionId) =>
        actionId == BardActions.Of(BardAction.WanderersMinuet).CanonicalId ? BardSong.WanderersMinuet
        : actionId == BardActions.Of(BardAction.MagesBallad).CanonicalId ? BardSong.MagesBallad
        : actionId == BardActions.Of(BardAction.ArmysPaeon).CanonicalId ? BardSong.ArmysPaeon
        : null;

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

    /// <summary>
    /// 窗尾 DoT 刷新项；null = 不排（DoT 续期仍由收益算术与安全层决定）。
    ///
    /// <para>
    /// 伶牙俐齿（3 560）把双 DoT 续满 45 秒，并把**施放那一刻**的增伤倍率锁进之后每一跳
    /// （快照只在施放时锁定，见 `Bard/BardDamageModifiers.cs`）。收益算术把这一发定在"剩余 8–12 秒"，
    /// 那个时刻与团辅窗没有约定，于是四次续期常常整发落在窗外，锁进去的是无增益基准。
    /// 这一项把一发续期**排到本圈爆发窗的尾段**：倍率仍是猛者开着的那一档（1.15），
    /// 却能覆盖窗关之后的 45 秒。
    /// </para>
    /// <para>
    /// "窗尾"不写成"锚点 + 窗长"：窗长是职业事实（`Generated/Facts.g.cs` 里猛者 20 000 ms），
    /// 而排班面读的是**观察到的猛者剩余**——剩余掉到 <see cref="WindowTailDotStep.TailLeadMs"/>
    /// 以内就是窗尾。这样无时间轴场次（锚点只是歌轴周期起点）也不会凭空算出窗尾。
    /// </para>
    /// </summary>
    public WindowTailDotStep? WindowTailDot { get; init; }
}

/// <summary>
/// 歌轴上的一首：动作 id 与**提前量**（距离这首自然到期还差多少毫秒就切出）。
///
/// <para>
/// 提前量把"唱满"与"为下一首留 weave"合成一个数：43 秒 = 45 − 2 是两首团辅歌，
/// 36.5 秒 = 45 − 8.5 是军神（它后面没有第三首要接，压缩量给的是周期余量；余量 0 时是 45 − 11）。
/// 军神的提前量由 <see cref="BardSongCycle.CutLeadMs"/> 推，不手写——见 <see cref="SchedulePlan.SongAxisFor"/>。
/// </para>
/// </summary>
public readonly record struct SongAxisStep(uint ActionId, long CutLeadMs);

/// <summary>
/// 爆发窗头的一件开关：动作 id，以及它落在窗头后第几个 GCD（0 = 窗头当拍）、该 GCD 内的第几个织入槽。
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
/// <para>
/// <see cref="WeaveSlot"/> 是**同一 GCD 里的第几个织入格**：0 = 第一格（GCD 起点那一刻），
/// 1 = 第二格（再等一个动画锁预算 <c>BardScheduler.WeaveLockBudgetMs</c> = 600 ms）。
/// 一个 GCD 只有两格（<c>BardResolver.MaxWeavesPerCycle</c> = 2），默认 0 就是"这一格最早能交就交"
/// ——与这个字段出现之前逐位相同。它是**搜索维**：`acr/config/search-space-burst-head.json`
/// 的 <c>weave-slot-*</c> 键覆盖四个落点，不写死在这里。
/// </para>
/// <para>
/// **人工先验"猛者放本 GCD 第二格能让三 buff 重叠最长"已被读数否定**：搜索确实能自己找到
/// 这个格子（4096 全格点冠军 <c>(0,1)/(3,1)/(0,1)/(3,0)</c>，猛者第二格），但 20 副本配对
/// 中性（<c>+0.022 %</c>、<c>p=0.82</c>），故不采纳；现行默认四件全 0。而且实际采纳的
/// <c>0/1/1/3</c> 落点是靠"少抢窗头、多插一发落进倍率区"拿到的收益，不是靠加长重叠——
/// 三件 buff 的 <c>buffOverlap</c> 反而全面下降。
/// </para>
/// </summary>
public readonly record struct BurstHeadStep(
    uint ActionId,
    int GcdOffset,
    int? GcdOffsetWhenHeadUnweavable = null,
    int WeaveSlot = 0);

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

/// <summary>
/// 窗尾 DoT 刷新项：动作 id、窗尾宽度（距猛者窗关还有多少毫秒算窗尾）、机制门的剩余上限。
///
/// <para>
/// 两个门槛都是**时间**而不是"第几拍"：窗尾相对窗关的位置稳定，相对窗头的位置随 GCD 速度漂移。
/// </para>
/// <para>
/// <see cref="RefreshWithinMs"/> 是**机制门**：目标身上任一条 DoT 的剩余掉到它以内才准刷新。
/// 没有这道门，这一项会在刚续完不久就再续一次——DoT 每 3 秒一跳、存续期的跳数固定，
/// 提前续期不增加跳数，只是把 45 秒的存量整段作废。
/// </para>
/// </summary>
public readonly record struct WindowTailDotStep(uint ActionId, long TailLeadMs, long RefreshWithinMs);
