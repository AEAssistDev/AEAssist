namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>一条 DoT 的账平结果：账本投影的跳 vs 世界真正结算的跳。</summary>
internal sealed class DotLedgerBalanceLine
{
    /// <summary>可读名（caustic / storm）。</summary>
    public required string Status { get; init; }

    /// <summary>状态 id。</summary>
    public required uint StatusId { get; init; }

    /// <summary>整场这条 DoT 一共有多少条实例（落地/刷新次数）。</summary>
    public required int Instances { get; init; }

    /// <summary>账本投影出来的跳数（几何 + 模型倍率）。</summary>
    public required int LedgerTicks { get; init; }

    /// <summary>世界真正结算的跳数（<c>DamageLog</c> 里 <c>IsDot</c> 的那些）。</summary>
    public required int WorldTicks { get; init; }

    /// <summary>两边时刻对得上的跳数。</summary>
    public required int MatchedTicks { get; init; }

    /// <summary>账本有、世界没有的跳数（窗口拦截、末尾截断之外的差异）。</summary>
    public required int LedgerOnlyTicks { get; init; }

    /// <summary>世界有、账本没有的跳数（应为 0：多了说明网格或实例几何推错了）。</summary>
    public required int WorldOnlyTicks { get; init; }

    /// <summary>账本有、但落在时间轴的不可选中/免疫/玩家死亡窗口里的跳数（可归因）。</summary>
    public required int WindowSkippedTicks { get; init; }

    /// <summary>这些被窗口拦下的跳的加权伤害（账本计了、世界没有结算；残差里可归因的那一块）。</summary>
    public required double WindowSkippedWeight { get; init; }

    /// <summary>账本有、但落在这一场末端之后的跳数（末窗截断，可归因）。</summary>
    public required int BeyondFightEndTicks { get; init; }

    /// <summary>超出「一条实例最多满级跳数」而被丢掉的跳数（应为 0）。</summary>
    public required int OverflowTicks { get; init; }

    /// <summary>账本加权伤害（威力 × 模型倍率）。</summary>
    public required double LedgerWeighted { get; init; }

    /// <summary>世界加权伤害（威力 × 世界采样到的快照倍率）。</summary>
    public required double WorldWeighted { get; init; }

    /// <summary>账平残差 <c>LedgerWeighted − WorldWeighted</c>。</summary>
    public required double Residual { get; init; }

    /// <summary>残差里「倍率口径差」那一部分：对得上的跳上 <c>Σ(模型倍率 − 世界倍率) × 威力</c>。</summary>
    public required double MultiplierGap { get; init; }

    /// <summary>被记了不止一次的跳时刻数（必须为 0）。</summary>
    public required int DuplicateTicks { get; init; }

    /// <summary>同一跳时刻最多被记了几次（必须为 1）。</summary>
    public required int MaxBookings { get; init; }

    /// <summary>反证用：假如刷新不接管旧实例（不设 <c>CutMs</c>），同一跳时刻会被记几次的重复数（>0 才说明这道检查有牙）。</summary>
    public required int NoCutDuplicateTicks { get; init; }

    /// <summary>模型倍率与世界锁下的倍率对不上的实例数。</summary>
    public required int MultiplierMismatchInstances { get; init; }

    /// <summary>世界侧没能采到快照倍率的实例数（正常应为 0）。</summary>
    public required int UnsampledInstances { get; init; }

    /// <summary>世界侧成功采到快照倍率的实例数。</summary>
    public required int SampledInstances { get; init; }

    /// <summary>世界侧原始威力合计（不含倍率）。</summary>
    public required double WorldPotency { get; init; }

    /// <summary>世界结算了、但既没有采样倍率也没有实例几何能给它定价的跳数（正常应为 0）。</summary>
    public required int UnweightedWorldTicks { get; init; }

    /// <summary>账本侧原始威力合计（不含倍率）。</summary>
    public required double LedgerPotency { get; init; }
}

/// <summary>一场的账平账：两条 DoT 各自一行，外加世界自带权威数（`WeightedDotPotency`）的对拍。</summary>
internal sealed class DotLedgerBalance
{
    /// <summary>两条 DoT 各自的账平结果。</summary>
    public required IReadOnlyList<DotLedgerBalanceLine> Lines { get; init; }

    /// <summary>世界自己算的加权 DoT 威力（<c>SimulatedCombatWorld.WeightedDotPotency</c>）。</summary>
    public required double WorldWeightedDotPotency { get; init; }

    /// <summary>账本按世界采样倍率重算的加权 DoT 威力（两条合计）。</summary>
    public required double LogWeightedDotPotency { get; init; }

    /// <summary>世界日志里的 DoT 跳数（两条合计）。</summary>
    public required int LogDotTicks { get; init; }

    /// <summary>整场重复计价的跳时刻数（两条合计，必须为 0）。</summary>
    public required int DuplicateTicks { get; init; }

    /// <summary>整场同一跳时刻的最多计价次数（必须为 1）。</summary>
    public required int MaxBookings { get; init; }

    /// <summary>账本截到哪一刻（世界实际时长）。</summary>
    public required long FightEndMs { get; init; }
}
