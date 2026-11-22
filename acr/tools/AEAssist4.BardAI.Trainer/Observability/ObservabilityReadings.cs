namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一场 episode 的九项观测读数（只读汇总，供 <see cref="EpisodeResult.Summary"/> 与 trace 报告读）。
///
/// <para>
/// 口径与 `acr/openspec/changes/bard-strategy-discovery/design.md` §2 一一对应：
/// `songLapse`（上一首到期到下一首落地的毫秒差）、`recastMargin`（切点 due 减该歌上次施放 + 120 秒）、
/// `dotSnapshot`（DoT 存活时间按快照倍率的直方图）、`ppStacks`（每次 PP 的诗心层数）、
/// `coda`（每次终章的尾声数与返场余音档位）、`buffOverlap`（爆发 buff 与团辅支援窗的交叠秒数）、
/// `lockPerAction`（逐动作动画锁）、`weaveDenied`（容量门拒绝）、`noteSkipped`（5 秒搁置的调用次数）。
/// </para>
/// <para>
/// 全部读数都从**已有的**世界只读面与策略只读面装配：世界状态一个都不新增，决策一行都不改。
/// 没有策略的场次（手写表 / FFLogs 重放）没有 `PlannerState`，依赖它的读数（`coda` 与返场余音档位）
/// 报 `n/a`，不报假数。
/// </para>
/// </summary>
internal readonly record struct ObservabilityReadings
{
    /// <summary>本场是否有策略状态可读（没有策略时 `coda` 与返场余音档位报 n/a）。</summary>
    public bool HasPolicyState { get; init; }

    /// <summary>
    /// 无歌总时长（毫秒）与断点次数。口径是**活着却没歌**：上一首到期到下一首落地之间，
    /// 落在死亡窗里的那段（唱不了歌）不计入；复活后真没续上的空档照实计入。
    /// </summary>
    public long SongLapseMs { get; init; }

    public int SongLapseCount { get; init; }

    /// <summary>断档按切点对分组的合计（`WM&gt;MB:0ms MB&gt;AP:0ms AP&gt;WM:1490ms`）。</summary>
    public string SongLapseByPair { get; init; }

    /// <summary>歌切点读数（每次切歌一条）。</summary>
    public IReadOnlyList<SongCutReading> Cuts { get; init; }

    /// <summary>DoT 存活总毫秒（两条 DoT 合计）。</summary>
    public long DotAliveMs { get; init; }

    /// <summary>
    /// DoT 停摆毫秒（死亡恢复矩阵的主读数）：**活着且当前目标可选中**、但两条 DoT 至少缺一条的
    /// 累计时长。口径与折帧逻辑在 <see cref="DeathRecoveryDotDowntime"/>；死亡窗与不可选中窗不计入。
    /// </summary>
    public long DotDowntimeMs { get; init; }

    /// <summary>DoT 存活毫秒的快照倍率直方图（按原始倍率分档，不按区间并桶）。</summary>
    public IReadOnlyList<DotSnapshotBucket> DotBuckets { get; init; }

    /// <summary>
    /// 每发伶牙俐齿**锁进去**的那份倍率（两条 DoT 各一个；低于 0 = 这一条没读到）。
    ///
    /// <para>
    /// 直方图只能证明"平均快照变了"，证不了"判据在什么倍率下放行"。这条读数把每一次续期的
    /// 落地时刻与实际锁到的倍率直接对着摆，是 P4 判据（快照差价）唯一可核对的证据。
    /// </para>
    /// </summary>
    public IReadOnlyList<IronJawsSnapshotReading> IronJawsSnapshots { get; init; }

    /// <summary>每次 PP 的诗心层数分布（1 / 2 / 3 层各几次）。</summary>
    public int PpStacks1 { get; init; }

    public int PpStacks2 { get; init; }

    public int PpStacks3 { get; init; }

    /// <summary>每次终章交出去时的尾声数分布（1 / 2 / 3 格）。</summary>
    public int RadiantFinaleCodas1 { get; init; }

    public int RadiantFinaleCodas2 { get; init; }

    public int RadiantFinaleCodas3 { get; init; }

    /// <summary>每次返场余音吃到的尾声档位分布（1 / 2 / 3 格）。</summary>
    public int EncoreTier1 { get; init; }

    public int EncoreTier2 { get; init; }

    public int EncoreTier3 { get; init; }

    /// <summary>猛者与团辅支援窗的交叠毫秒。</summary>
    public long RagingOverlapMs { get; init; }

    /// <summary>战斗之声与团辅支援窗的交叠毫秒。</summary>
    public long BattleVoiceOverlapMs { get; init; }

    /// <summary>光明神与团辅支援窗的交叠毫秒。</summary>
    public long RadiantFinaleOverlapMs { get; init; }

    /// <summary>爆发药与团辅支援窗的交叠毫秒。</summary>
    public long PotionOverlapMs { get; init; }

    /// <summary>逐动作动画锁读数（只记采样到的下发动作）。</summary>
    public IReadOnlyList<ActionLockReading> Locks { get; init; }

    /// <summary>容量门拒绝次数（`BardResolver.WeaveBudgetRejections` 的本场增量）。</summary>
    public int WeaveDenied { get; init; }

    /// <summary>歌轴被 5 秒搁置的触发次数（`NoteSkipped` 调用次数，含 grace 内的重试）。</summary>
    public int NoteSkippedSong { get; init; }

    /// <summary>爆发排班项被 5 秒搁置的触发次数（`NoteSkipped` 调用次数，含 grace 内的重试）。</summary>
    public int NoteSkippedBurst { get; init; }

    /// <summary>观测层被夹掉的时长（相邻求值间隔超过 1000ms 的部分之和）。</summary>
    public long GapMs { get; init; }

    /// <summary>状态快照取不到的帧数（`TryCopyStatuses` 返回 false；这些帧的 DoT/buff 读数不记）。</summary>
    public int SkippedFrames { get; init; }
}

/// <summary>一次歌切换的读数：`MarginMs &lt; 0` = 切点早于复唱就绪（会触发 5 秒搁置）。</summary>
internal readonly record struct SongCutReading(
    long AtMs,
    string Pair,
    long DueMs,
    long RecastReadyMs,
    long? MarginMs,
    long LapseMs);

/// <summary>一个动作的动画锁读数：`Count` 次、峰值 `PeakMs`、最长 `SpanMs`。</summary>
internal readonly record struct ActionLockReading(string Action, int Count, float PeakMs, long SpanMs);

/// <summary>DoT 快照倍率的一档：`Multiplier` 是两位小数的原始倍率，`Ms` 是落在这档的存活毫秒。</summary>
internal readonly record struct DotSnapshotBucket(double Multiplier, long Ms);

/// <summary>
/// 一发伶牙俐齿锁进去的倍率：`AtMs` 是提交时刻，两条 DoT 各一个（负数 = 这一条没读到快照，
/// 例如那一发只重铺了一条，或者目标在这一帧已经不可读）。
/// </summary>
internal readonly record struct IronJawsSnapshotReading(long AtMs, double CausticMultiplier, double StormMultiplier);
