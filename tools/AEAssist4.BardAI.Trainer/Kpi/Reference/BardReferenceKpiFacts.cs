namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一份参考 parse 的**事件侧事实**：从 FFLogs v2 事件流读出来、还没折成帧的一切。
/// 这是参考侧与"世界侧"唯一不同的地方；再往下的 <see cref="BardReferenceKpiInputBuilder"/> 只做形状转换，
/// <see cref="BardKpiCalculator"/> 完全不知道这份输入是重放来的。
///
/// **不可变**：全部 init，列表由 <see cref="BardReferenceKpiFactReader"/> 建好之后只读；
/// 同一份数据集读两次逐字段相同（没有墙钟、没有字典遍历顺序依赖）。
/// <see cref="SkippedReason"/> 非 null = 这份 parse 不出报告（原因逐条写清，不补 0）。
/// </summary>
internal sealed class BardReferenceKpiFacts
{
    /// <summary>报告 code（与 <see cref="FflogsReferenceSequence.ReportId"/> 相同）。</summary>
    public required string ReportCode { get; init; }

    /// <summary>报告内的战斗 id。</summary>
    public required int FightId { get; init; }

    /// <summary>榜上名次（1 起；0 = 这份数据不从榜上取）。</summary>
    public required int Rank { get; init; }

    /// <summary>玩家名（原文，只给人看）。</summary>
    public required string Player { get; init; }

    /// <summary>战斗时长（毫秒，来自缓存自己的 `meta.durationMs`；帧网格的右端点）。</summary>
    public required long DurationMs { get; init; }

    /// <summary>战斗名（`meta.fightName`；空串 = 缓存没写）。</summary>
    public required string FightName { get; init; }

    /// <summary>诗人自己的 actor id（事件里的 `sourceID` / buff 的 `targetID`）。</summary>
    public required int BardActorId { get; init; }

    /// <summary>逐发轨迹：诗人自己的、能映射到 <see cref="BardAction"/> 的 `cast`（按时刻升序）。</summary>
    public required IReadOnlyList<EpisodeTrace> Trace { get; init; }

    /// <summary>GCD 施放数（abc-uptime 的分子；item / unknown / 映射不上的 cast 不进来）。</summary>
    public required int GcdCastCount { get; init; }

    /// <summary>GCD 施放时刻（升序；逐帧局部复唱由相邻两发算）。</summary>
    public required IReadOnlyList<long> GcdCastAtMs { get; init; }

    /// <summary>
    /// 本场"正常 GCD 间隔"的中位数（毫秒，已夹到 [1800, 2800]）。
    /// 它只当回落：逐帧复唱取的是跨越该帧的那一对相邻 GCD 的间隔，长间隔 / 首尾空白才用它。
    /// </summary>
    public required long GcdRecastMs { get; init; }

    /// <summary>猛者强击的覆盖段（合并后，按时间升序）。</summary>
    public required IReadOnlyList<BardReferenceKpiSpan> Raging { get; init; }

    /// <summary>战斗之声的覆盖段。</summary>
    public required IReadOnlyList<BardReferenceKpiSpan> BattleVoice { get; init; }

    /// <summary>光明神的最终乐章（增伤状态）的覆盖段。</summary>
    public required IReadOnlyList<BardReferenceKpiSpan> RadiantFinale { get; init; }

    /// <summary>鹰眼的覆盖段。</summary>
    public required IReadOnlyList<BardReferenceKpiSpan> HawksEye { get; init; }

    /// <summary>
    /// 烈毒咬箭的**逐次施加 / 刷新段**（同一 boss 上可重叠，不同 boss 之间也可能重叠），带各自的快照倍率。
    /// 刻意**不合并**：计算器的"刷新"判据是帧上剩余**抬升**，合并会把刷新点抹平、把裁剪恒算成 0；
    /// 覆盖率另在读取时按并集算（多目标取"任一 boss 身上有"）。
    /// </summary>
    public required IReadOnlyList<BardReferenceKpiDotSpan> Caustic { get; init; }

    /// <summary>狂风蚀箭的逐次施加 / 刷新段（口径同上）。</summary>
    public required IReadOnlyList<BardReferenceKpiDotSpan> Storm { get; init; }

    /// <summary>
    /// 计入分母的被迫空转段：**没有任何 boss 可选中 ∧ 这段时间诗人一个 GCD 都没打**。
    /// 只有前者时那是"boss 撤退、adds 可打"，玩家照常输出，不算停手（口径见契约文档）。
    /// </summary>
    public required IReadOnlyList<BardReferenceKpiSpan> ForcedIdle { get; init; }

    /// <summary>
    /// 诊断用：**只**按"没有任何 boss 可选中"算出的合并区间（adds 不算 boss）。
    /// 它不进 <see cref="ForcedIdle"/>，只进读数：两段之差就是 <c>untargetable-with-casts</c>。
    /// </summary>
    public required IReadOnlyList<BardReferenceKpiSpan> Untargetable { get; init; }

    /// <summary>两条 DoT 按 tick 威力加权的理论满跳覆盖率（0..1；不可折算时为 0 并记读数）。</summary>
    public required double DotUptime { get; init; }

    /// <summary>逐条证据等级（复用 v2 导入那套 <see cref="FflogsV2Reading"/>）；读完后允许追加审计条目。</summary>
    public required IReadOnlyList<FflogsV2Reading> Readings { get; init; }

    /// <summary>非 null = 这份 parse 不出报告；值是给报告与汇总 JSON 的原因（ASCII，逐字写）。</summary>
    public string? SkippedReason { get; init; }

    /// <summary>这份 parse 能不能出报告。</summary>
    public bool IsMeasured => SkippedReason is null;

    /// <summary>
    /// 追加一条读数。事实对象建成之后只有"合帧时才发现的事实"会用（例如重放里被丢掉的施法数），
    /// 其余读数都在读取阶段写完；对外仍只暴露 <see cref="Readings"/> 只读面。
    /// </summary>
    internal void AddReading(FflogsV2Reading reading)
    {
        ArgumentNullException.ThrowIfNull(reading);
        if (Readings is List<FflogsV2Reading> list)
            list.Add(reading);
    }

    /// <summary>累计计入分母的被迫空转（毫秒）。</summary>
    public long ForcedIdleMs
    {
        get
        {
            var total = 0L;
            for (var index = 0; index < ForcedIdle.Count; index++)
                total += ForcedIdle[index].LengthMs;
            return total;
        }
    }
}
