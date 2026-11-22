namespace AEAssist.ACR.BardAI.Policy;

/// <summary>
/// 策略的**标量面**：只有五个数（三个执行面容差 + 两个措施面 gate），且五个都不是"策略选择"。
///
/// <para>
/// 这张表刻意小。职业事实（歌 45 秒、复唱 120 秒、各技能威力与判定点）归 <c>BardJobFacts</c>，
/// 排班项归 <see cref="SchedulePlan"/>，逐拍"打哪个"归收益算术。剩下能写进这里的只有
/// **排班机制本身的容差**：歌要提前多少织入、切歌被复唱按住时多久重试一次、爆发排班项过期多久作废。
/// </para>
/// <para>
/// 一条硬规则：**没有消费者的字段不许存在**。此前这里登记过 53 个「带出处与默认值的占位」，
/// 一个都没接线；占位不是文档，是一份没人读的第二权威源——改它不产生任何行为变化，
/// 读它的人却会以为它在生效。要加字段先加消费者。
/// </para>
/// <para>
/// 由五项原则推出来的判定条件（几层打九天、灵魂之声攒到多少、伶牙俐齿提前多久）
/// 不是标量：它们都带一个随时间变化的比较项，写死成常数就等于把一个式子的解抄成另一个数。
/// 这些条件在 `openspec/changes/autonomous-planning-acr/` 的推导里写成式子，由收益算术直接算。
/// </para>
/// </summary>
public sealed record BardPolicyParameters
{
    /// <summary>出厂参数。</summary>
    public static readonly BardPolicyParameters Default = new();

    /// <summary>
    /// 切歌的织入余量（毫秒）：歌是 oGCD，切出点要留出本 GCD 后半段的位置。
    ///
    /// <para>
    /// 实测平台 700–1000 毫秒；取 0 或 350 时切歌指令赶不上本 GCD 的后半段，
    /// 于是"唱着唱着就到了下一拍"，切出点被推到下一个 GCD 边界，段长随之改变。
    /// </para>
    /// </summary>
    public long SongCutWeaveLeadMs { get; init; } = 800;

    /// <summary>
    /// 排班项过期多久就跳过它（毫秒）。爆发窗头的开关若已到期却仍不合法
    /// （起手 plan 刚在同一拍交过、或复唱没转好），等这么久后跳过，让后面的项照常排出去。
    ///
    /// <para>
    /// 取值 = 两个 GCD 格：周期锚点取自歌轴起点，而开关的复唱是从上一圈**实际交出**的那一刻起转的，
    /// 两者最多差一个起手前置（实测 m1s 2.2 秒）。小于这个差就会把"复唱还差 2 秒"误判成"这一轮不交"，
    /// 于是每圈少两件开关。
    /// </para>
    /// </summary>
    public long BurstStepSkipGraceMs { get; init; } = 5_000;

    /// <summary>
    /// 切歌被**复唱**按住时多久再问一次（毫秒）。
    ///
    /// <para>
    /// 它和 <see cref="BurstStepSkipGraceMs"/> 是两个数，因为买的是两件东西：歌轴买的是
    /// "同一个切点等到复唱就绪"，爆发项买的是"这一圈先跳过这件"。歌轴不能照抄爆发项的语义，
    /// 因为切点在构造上压在复唱边界上——`43 + 43 + 34 = 120` 秒恰好等于每首歌的复唱，
    /// 于是任何一次"复唱还差几百毫秒"都会被判成非法；而歌轴被按住时挡掉的是**整条歌轴**
    /// （`BardScheduleArbiter.TryForce` 只对非法的那一刀 `NoteSkipped`，歌轴随即停到截止时刻），
    /// 所以这个等待会被放大成相位漂移，不是丢一件 oGCD 的事。
    /// </para>
    /// <para>
    /// 形状范围 0–5000；0 = 不设等待（每帧重问），5000 = 旧行为（等于 <see cref="BurstStepSkipGraceMs"/>）。
    /// 六档实测（`2026-11-22`，同一天同一棵树，只改这一个默认值再重建；读数见
    /// `acr/docs/ai-acr/policy-values.md` 的同名行）：250 / 500 / 1000 三档读数完全相同
    /// （selection 22686.29 且 `noteSkipped=1` PASS、phase 24826.27 且 `noteSkipped=2` PASS），
    /// 2500 掉到 selection 22532.87（并撞 `FAIL(noteSkipped:lindwurm)`）、5000 回到旧基线但仍留
    /// `FAIL(songLapse:lindwurm)`；0 的 free trace 与 selection 与 1000 逐位相同，但 phase 的
    /// 搁置段数涨到 5，越过 `NoteSkippedSongFloor = 2`，因此否证。取 1000：正数档里最高的一档，
    /// 仍然短于实测最短 GCD 间隔 2100 毫秒（所以每次重问都落在同一个 GCD 里，切点不会被推迟到下一格），
    /// 而 2500 已经越过一格。
    /// </para>
    /// </summary>
    public long SongCutRetryMs { get; init; } = 1_000;

    /// <summary>
    /// PP 持层的**目标层数**（0 = 关闭；只在 2..4 之间有意义）。
    ///
    /// <para>
    /// 判据读它只为回答"还差一层吗"：<c>stacks == PpMinStacksToHold - 1</c> 时才有扣留这回事，
    /// 到顶（<c>stacks &gt;= PpMinStacksToHold</c>）必交。0 = 关闭时 PP 仍由逐拍收益排序决定，
    /// 行为与本字段出现之前逐位相同。
    /// </para>
    /// <para>
    /// 形状范围 0–4；写 1 与写 0 等价（差 0 层没有可攒的东西）。实测档位见
    /// `acr/docs/ai-acr/policy-values.md` 的同名行。
    /// </para>
    /// </summary>
    public int PpMinStacksToHold { get; init; }

    /// <summary>
    /// PP 持层的**判定余量**（毫秒）：下一次诗心判定落在「GCD 剩余 + 这个余量」以内才值得等。
    ///
    /// <para>
    /// 两个数分开是因为它们回答两件事：<see cref="PpMinStacksToHold"/> 说"值不值得攒"，
    /// 这个数说"等得到吗"。余量把观测误差与判定点的抖动吸收掉——判定按歌的 3 秒网格走，
    /// 而 GCD 剩余是观测到的，两者在边界上会差几十毫秒。
    /// </para>
    /// <para>
    /// 形状范围 0–3000；0 = 只认"判定就落在这一发 GCD 里"，3000 = 覆盖整个判定周期（等于不判）。
    /// 取值依据见 `acr/docs/ai-acr/policy-values.md` 的同名行。
    /// </para>
    /// </summary>
    public long PpProcGuardMs { get; init; }
}
