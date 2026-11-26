using AEAssist.ACR.BardAI.Runtime;

namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>
/// 策略侧看到的爆发窗沿：时间轴声明的 <c>burstWindows</c> 把状态里的 <c>InBurstWindow</c> 翻到
/// <paramref name="Open"/> 那一侧的时刻（战斗毫秒）。
/// </summary>
public sealed record ScenarioBurstEdge(long AtMs, bool Open);

/// <summary>场景闭环单副本读数：R、提交次数、控制违规与 L1 自有的观测（目标回退）。</summary>
public sealed record ScenarioReplicaReading(
    string Set,
    int Rank,
    long DurationMs,
    double ReferencePotency,
    double PolicyPotency,
    double Ratio,
    int GcdSubmissions,
    int OgcdSubmissions,
    int ControlViolations,
    int NoneChoices,
    int TargetFallbacks,
    bool Completed,
    string? Error,
    IReadOnlyList<ActionTally> PolicyActions,
    IReadOnlyList<ActionTally> ReferenceActions,
    // 三件自身爆发同时在身的窗内，基础威力 ≥ 600 的 GCD 伤害次数。
    int BurstWindowGcds = 0,
    // 同一窗内基础威力 ≥ 200 的 oGCD 伤害次数。
    int BurstWindowOgcds = 0,
    // 两条 DoT 的覆盖率（DoT 威力 / (15 × 可计时长)，上限 1）。
    double DotUptime = 0d,
    // 独立 CD 技能的空转次数（整场能放次数 − 实际提交，>0 部分求和）；越小越好。
    double CdIdleCasts = 0d,
    // KPI 精确口径的 idle-free：自由组（九天/侧风/碎心/箭雨）按 dt ÷ 世界复唱积出的"丢掉几次施放"。
    double FreeIdleCasts = 0d,
    // KPI 精确口径的 idle-aligned：对齐组（猛者/战斗之声/光明神/纷乱/三首歌）的同一积分。
    double AlignedIdleCasts = 0d,
    // own-buff-align-share：基础威力 ≥ 600 的 GCD 伤害里落在猛者窗内的威力占比。
    double OwnBuffAlignShare = 0d,
    // 与 KPI burst-window-actions 同口径的窗内动作短缺总数（越接近 0 越好）。
    int BurstWindowShortfall = 0,
    // 整场爆发窗个数：窗越少期望动作也越少，这一项抵消「靠减少窗来降短缺」的捷径。
    int BurstWindowCount = 0,
    // 这条副本重放时世界用的 DoT 全局相位（毫秒）；free 尺子恒 0，实战尺子按第一次 DoT 跳对齐。
    long DotPhaseMs = 0,
    // 参考侧落在第二 boss 落点上的动作数与伤害（多目标真接上的证据；单目标世界恒 0）。
    int ReferenceBoss2Actions = 0,
    double ReferenceBoss2Potency = 0d,
    // 参考侧落在小怪格上的 DoT 动作数与跳伤事件数（后者为 0 而前者不为 0 ⇒「adds 上的 DoT 复现不了」仍成立）。
    int ReferenceAddDotActions = 0,
    int ReferenceAddDotDamage = 0,
    // 参考侧落在时间轴窗内、按该窗语义被压制的动作数：不可选中 / 锁行动计「被拒」，免疫计「收下但零伤害」。
    int SuppressedUntargetable = 0,
    int SuppressedInvulnerable = 0,
    int SuppressedActionLocked = 0,
    // 归一威力的分母：本场扣除被迫空转（不可选中 / 锁行动 / 死亡）后的毫秒数。
    long ActiveMs = 0,
    // 这条轴按 DataId 声明的目标有没有绑到跑道铺的格子上；null = 没声明目标（free），false = 声明了但绑不上。
    bool? TimelineTargetsBound = null,
    // 策略侧落在小怪格上的单目标 DoT 提交数与跳伤事件数（与参考侧同口径）。
    int PolicyAddDotActions = 0,
    int PolicyAddDotDamage = 0,
    // 规划形状为 Self 的敌对动作提交次数（落点就是当前目标，不是丢目标），与 TargetFallbacks 分开计。
    int SelfShapedHostileCasts = 0,
    // 本副本决策序列的哈希（FNV-1a over 每发的「时刻 + 游戏动作 id」）：R 与威力相同不够，还要证明序列逐位相同。
    ulong DecisionHash = 0,
    // 请求的前缀长度（毫秒）；null = 整场就是尺子。只影响统计侧，重放永远跑完整副本长度。
    long? WindowMs = null,
    // 两侧在 [0, WindowMs) 上的威力（WindowMs 为 null 时这两项也是 null，不是 0）。
    double? ReferenceWindowPotency = null,
    double? PolicyWindowPotency = null,
    // 前缀比值 = 策略前缀威力 / 参考前缀威力，与整场 Ratio 互不覆盖；窗口 ≥ 时长时与 Ratio 逐位相等。
    double? WindowRatio = null,
    // 投影进状态的事件条数峰值。0 = 策略一格都没读到轴；峰值才是判据（末尾条数会回落）。
    int TimelineEventCount = 0,
    // 末帧条数：与峰值并列，用来区分「接好的轴走到末尾」与「从头到尾都没有轴」。
    int TimelineEventsAtEnd = 0,
    // 轴声明的战斗终点（状态里的 CombatEnd 事件，Estimated 戳）；null = 表里没有。
    long? CombatEndEventMs = null,
    // PlannerState.CombatEndMs 这个标量；无轴 / 轴没写总长 / 已越过声明终点时为 null。
    long? CombatEndMs = null,
    // 轴驱动时爆发的开/关窗沿（战斗毫秒，最多 8 条），与轴文件的 burstWindows 起点直接对照。
    IReadOnlyList<ScenarioBurstEdge>? BurstEdges = null,
    // 重放把参考序列的每一行变成一次尝试：submitted 世界收下、dropped 到点被拒、skipped 压根不进世界。
    // 四项满足 `submitted + dropped + skipped == total`；总提交率 < 90 % 时 aiRatio 不能直接读。
    int ReplaySubmitted = 0,
    int ReplayDropped = 0,
    int ReplaySkipped = 0,
    int ReplayTotal = 0)
{
    /// <summary>
    /// 世界真正扣出去的伤害：G2「吃爆发」唯一的观测面（威力账看不见队伍窗乘区）。与 <see cref="PolicyPotency"/>
    /// 是两个口径，只加观测，不参与 <c>ObjectiveValue</c>。
    /// </summary>
    public long PolicyDamageDealt { get; init; }

    /// <summary>
    /// 策略侧整场的期望伤害（世界 <c>TotalExpectedDamage</c>）：评分口径，不是实际伤害。
    /// 相位不敏感：世界按（暴击率 × 暴击倍率 + 直击率 × 直击倍率）在每一发上直接算期望，谁先谁后都不改总和；
    /// 实际伤害会因动作顺序让判定整体错位而凭空多出 6~8 %，那是运气搬家，不是变强。只加观测，不参与 <c>ObjectiveValue</c>。
    /// </summary>
    public double PolicyExpectedDamage { get; init; }

    /// <summary>
    /// 策略侧整场的加权威力（世界 <c>TotalWeightedPotency</c>）：每次结算的威力乘上本次增伤倍率，直伤按当帧、
    /// DoT 按施加时锁进快照的那份。这是 v3 的旧口径，现在只作诊断与保真门的对照；
    /// 研究侧判据改读 <see cref="PolicyRatedPotency"/>（v4）。
    /// </summary>
    public double PolicyWeightedPotency { get; init; }

    /// <summary>
    /// 策略侧整场的计权威力（世界 <c>TotalRatedPotency</c>）：旧口径再乘每次结算的期望发动率系数
    /// `(1 + 暴击率 × (暴击倍率 − 1)) × (1 + 直击率 × (直击倍率 − 1))`——直伤取结算当帧的率，
    /// DoT 每跳取施加那一刻的快照。这是唯一与生产判据
    /// <see cref="AEAssist4.BardAI.Trainer.EpisodeResult.ObjectiveValue"/> 同货币的读数；研究侧的接受判据一律读这里。
    /// </summary>
    public double PolicyRatedPotency { get; init; }

    /// <summary>
    /// 每 120 秒归一后的计权威力，与 <see cref="AEAssist4.BardAI.Trainer.EpisodeResult.ObjectiveValue"/>
    /// 同一个式子（<c>RatedPotency / max(1, ActiveMs) × 120000</c>），分母取本副本的 <see cref="ActiveMs"/>。
    /// </summary>
    public double PolicyObjectiveValue => PolicyRatedPotency / Math.Max(1, ActiveMs) * 120_000d;

    /// <summary>
    /// 这一场的六条原则读数（G3）：与 KPI 同名同向，但量的是同一次重放的账。
    /// 缺省全 0 = 没接这条账的调用方；门把「全 0 对全 0」当平手。
    /// </summary>
    public PrincipleReading Principle { get; init; }

    /// <summary>
    /// C（尺子归因）的只读账：把整场 <c>PolicyPotency</c> 按动作与客观时间片两种互斥穷尽的划分各切一刀。
    /// <c>judge=none</c>：只写进报告让「损失落在哪一格」可见，不参与 <c>ObjectiveValue</c>、不进配对判决。
    /// 缺省 <see cref="PolicyAttribution.Unreadable"/> = 错误副本 / 老构造点没接这条账。
    /// </summary>
    public PolicyAttribution Attribution { get; init; } = PolicyAttribution.Unreadable;
}

/// <summary>场景闭环单集汇总：R 的中位与 bootstrap 上下界、违规与完成数、目标回退计数，以及本集用的尺子。</summary>
public sealed record ScenarioSetSummary(
    string Set,
    int Copies,
    double Median,
    double LowerOneSided95,
    double UpperOneSided95,
    int ControlViolations,
    int Completed,
    int NoneChoices,
    int TargetFallbacks,
    IReadOnlyList<ScenarioReplicaReading> Replicas,
    // 本集用的尺子：轴名（free 或 boss id）、轴文件、轴文件内容哈希（SHA-256）；free 时后两者为 null。
    string Landscape = "free",
    string? ScheduleFile = null,
    string? ScheduleHash = null,
    // 轴声明的总长（毫秒，0 = 没有轴）；与各副本的 DurationMs 一比就知道轴外长尾占多少。
    long ScheduleLengthMs = 0,
    // 参考相位逐副本不同（对齐点来自每条 parse 自己的第一次 DoT 跳），所以给区间与不同值个数。
    long DotPhaseMsMin = 0,
    long DotPhaseMsMax = 0,
    int DotPhaseMsDistinct = 0,
    // 本集目标级绑定成功的副本数（0 且轴里有目标表 = 一条都没绑上）。
    int TargetsBound = 0,
    // 两侧总威力与每 120 秒归一威力：分母（参考侧）变了多少，直接看这两对数。
    double ReferencePotency = 0d,
    double PolicyPotency = 0d,
    double ReferencePer120s = 0d,
    double PolicyPer120s = 0d,
    // 规划形状为 Self 的敌对动作提交次数（单目标直伤/群攻）：落点恒为当前目标，与 TargetFallbacks 分开计。
    int SelfShapedHostileCasts = 0,
    // 逐目录动作的决策面审计：进候选几次、进域几次、被选中几次（策略/强制分开），以及被谁挡住。
    IReadOnlyList<ScenarioCandidateRow>? CandidateTable = null,
    // 本集用的约束档位文本（"hard+order+prune"）：读数必须带上它是哪一档跑出来的。
    string ConstraintProfile = "hard+order+prune",
    // 整场聚合 R = 本集策略总威力 / 参考总威力（与 median 的逐副本中位是两个口径，各报各的）。
    double Ratio = double.NaN,
    // 请求的前缀长度（毫秒）；null = 整场口径。一集只允许一个窗口（逐副本同一个窗口）。
    long? WindowMs = null,
    // 逐副本前缀比值的中位与 bootstrap 单侧 95% 区间；没有可用的前缀比值时为 null。
    double? WindowMedian = null,
    double? WindowLowerOneSided95 = null,
    double? WindowUpperOneSided95 = null,
    // 两侧在 [0, WindowMs) 上的总威力（本集各副本求和），以及聚合前缀 R = 策略 / 参考。
    double? ReferenceWindowPotency = null,
    double? PolicyWindowPotency = null,
    double? WindowRatio = null,
    // 参考序列提交账（本集各副本求和）：`submitted + dropped + skipped == total`。
    // `ReferenceSubmissionRate` 是 `submitted / total`（total 为 0 时 0），低于 0.90 时这一集的 aiRatio 不能直接读。
    int ReplaySubmitted = 0,
    int ReplayDropped = 0,
    int ReplaySkipped = 0,
    int ReplayTotal = 0,
    double ReferenceSubmissionRate = 0d,
    bool ReplayReconciled = true);

/// <summary>按动作（或 DoT）汇总的施放次数与威力：策略 vs 参考。</summary>
public sealed record ScenarioActionRow(
    string Action,
    bool IsDot,
    int PolicyCasts,
    int ReferenceCasts,
    double PolicyPotency,
    double ReferencePotency,
    double PotencyDelta);

/// <summary>按目录动作的决策面审计行：进候选、进域、选中（策略/强制）、以及挡住它的那一族。</summary>
public sealed record ScenarioCandidateRow(
    string Action,
    int ActionId,
    string Lane,
    int Offered,
    int Admitted,
    int Selected,
    int Forced,
    // 挡住它的原因与来源族，紧凑文本（"Mechanics=120, HardFilter[PlayerBannedAction]=3"）；空 = 没被挡过。
    string Blocked,
    // 进域时见过的最大覆盖数：群攻动作零次选中时，这一列是"覆盖数不够"或"排序输了"的分界线。
    int MaxCoverage = 1,
    // 收益读不出来（`NaN`）但因为是安全层点名那一发仍进域的次数：非零说明安全层真的踩到过未知读数。
    int UnknownGain = 0);

/// <summary>场景报告（artifacts/reports/scenario/scenario-report.json）。</summary>
public sealed record ScenarioReport(
    string Schema,
    string Policy,
    string L1,
    string AoeMode,
    string AoeNote,
    int BootstrapResamples,
    ulong BootstrapSeed,
    IReadOnlyList<ScenarioSetSummary> Sets,
    IReadOnlyList<ScenarioActionRow> HeldOutActionTable,
    IReadOnlyList<string> Deviations,
    // 本报告用的约束档位（"hard+order+prune" 之类）：读数必须带上它是哪一档跑出来的。
    string ConstraintProfile = "hard+order+prune",
    // 本报告请求的前缀窗口（毫秒）；null = 整场口径。JSON 里显式写出 null 与数值的差别。
    long? WindowMs = null,
    // 本报告用的排班表与两个容差压成的 SHA-256（小写十六进制）：定位"这次读数用的是哪版排班"。
    string ScheduleHash = "",
    // 指纹覆盖的两个容差取值，与哈希并列写出：哈希对不上时先看是哪一项动了。
    long SongCutWeaveLeadMs = 0,
    long BurstStepSkipGraceMs = 0,
    // 本报告用的 `SimulatedPartySpec` 九字段压成的 SHA-256：与排班指纹并列，回答"队友/支援这把尺子是哪一版"。
    string ProfileHash = "");
