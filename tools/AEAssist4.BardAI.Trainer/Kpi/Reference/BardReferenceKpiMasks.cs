namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 参考侧的**掩码表**：v2 事件流里根本没有那类事实的指标，逐条声明"算不了"及原因。
/// 原因逐字固定（A6 的相对门槛按 id 读，措辞变了就是口径变了）；全部 ASCII。
///
/// 另有一条 `muse-gcds` 的补充说明：它本来两侧都未测（世界读不到 Army's Muse 状态），
/// 但日志里**有**这条状态——所以参考侧要给未测清单补一句，免得有人把单侧读数当门槛。
/// </summary>
internal static class BardReferenceKpiMasks
{
    /// <summary>`party-align-share`：世界的队友支援窗是合成相位，日志里是真实团辅。</summary>
    public const string PartyAlignShare =
        "the world's party-support window is one uniform synthetic window (player damage x1.15 over [5 s, 25 s) every 120 s, SimulatedPartySpec.Default); v2 logs carry real party buffs, so the two are not the same quantity (negative-results.md section 18)";

    /// <summary>`aoe-choice`：v2 事件流没有目标数。</summary>
    public const string AoeChoice =
        "HostileCount is not in the v2 event stream; target counting is C1/C2 work";

    /// <summary>`resource-waste`：量谱字段（data1..4）还没解出来，cast 时刻的灵魂之声 / 诗心读不到。</summary>
    public const string ResourceWaste =
        "the gauge fields (data1..4 of the gaugeupdate stream) are not decoded yet, so Soul Voice and Repertoire at cast time are unavailable (B2 owns the decode)";

    /// <summary>`abc-uptime`：日志不带宽度的有效 GCD 复唱，用玩家自己的间隔反推是自指。</summary>
    public const string AbcUptime =
        "the log does not carry the game's effective GCD recast; inferring it from the player's own GCD intervals makes abc self-referential (a steady 3.4 s cadence reads 1.0). Reconstructing it needs the skill-speed / haste model (C stage)";

    /// <summary>
    /// `burst-overlap-gcds`：参考侧的实测 buff 段是 13.5–18.6 s（不是固定 20 s），最长能装 8 发；
    /// 契约 expected=7 且 8 发变体未测。
    /// </summary>
    public const string BurstOverlapGcds =
        "the reference buff span measures 13.5-18.6 s in these parses (not a fixed 20 s) and holds up to 8 GCDs at 2.49 s, while the contract's expected=7 (the 8-GCD variant is untested) and the world's 17.5 s effective window make a cross-side comparison a definition gap, not a reading (B-stage window faithfulness owns this)";

    /// <summary>`wasted-burst-ms`：世界记的是合成免疫窗，v2 只有 targetability。</summary>
    public const string WastedBurstMs =
        "the world's ledger counts the scenario's synthetic immune windows; v2 exposes targetability, not immunity";

    /// <summary>`control-violations`：v2 没有外部控制面。</summary>
    public const string ControlViolations =
        "v2 events have no external-control surface";

    /// <summary>
    /// `refulgent-proc-waste`：v1 的 `overwrote` 把"延迟消费"算成浪费——鹰眼持续 30 秒，
    /// 期间打铁颚箭 / 填充箭并不消耗 proc；真日志上 top parse 因此被记 14–31 次，而世界侧恒为 2
    /// （策略总是立刻消费）。两侧不可比，参考侧掩码；口径修法见契约的「v1 已知缺陷」。
    /// </summary>
    public const string RefulgentProcWaste =
        "the v1 overwrote rule counts any non-consuming GCD cast while Hawk's Eye is up, which is not waste; this metric needs a definition fix before it can be thresholded";

    /// <summary>`muse-gcds` 的未测补充：日志里有 1932，世界侧读不到，单侧读数不能当门槛。</summary>
    public const string MuseNote =
        "muse-gcds is untested on both sides: the logs do carry Army's Muse (1932), but the world side cannot read it, so a one-sided reading is not a gate";

    /// <summary>一条参考侧近似（逐字固定；A6 的读法要能追到这些句子）。</summary>
    public const string GcdRecastApproximation =
        "reference gcd recast is the observed GCD interval that spans each frame (clamped to 1500-3500 ms), with the fight's median as fallback; the world integrates the effective recast per frame";

    /// <summary>充能是重放出来的近似。</summary>
    public const string ChargeReplayApproximation =
        "reference action charges are replayed from the cast sequence with the static recast table; the world reads live charges";

    /// <summary>DoT 剩余来自 debuff 事件区间。</summary>
    public const string DotRemainingApproximation =
        "reference DoT remaining comes from applydebuff/refreshdebuff/removedebuff spans; the world reads the live aura clock";

    /// <summary>被迫空转只看得见"不可选中"。</summary>
    public const string ForcedIdleApproximation =
        "reference forced idle is \"no boss targetable\" windows; the world also counts timeline action locks and deaths";

    /// <summary>四条近似说明（顺序固定）。</summary>
    public static IReadOnlyList<string> ApproximateNotes { get; } =
    [
        GcdRecastApproximation,
        ChargeReplayApproximation,
        DotRemainingApproximation,
        ForcedIdleApproximation,
    ];

    /// <summary>构造掩码表（id → 原因，ordinal 升序：落盘与日志顺序不依赖字典实现）。</summary>
    public static IReadOnlyDictionary<string, string> Unmeasured() =>
        new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["abc-uptime"] = AbcUptime,
            ["aoe-choice"] = AoeChoice,
            ["burst-overlap-gcds"] = BurstOverlapGcds,
            ["control-violations"] = ControlViolations,
            ["party-align-share"] = PartyAlignShare,
            ["refulgent-proc-waste"] = RefulgentProcWaste,
            ["resource-waste"] = ResourceWaste,
            ["wasted-burst-ms"] = WastedBurstMs,
        };
}
