namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>一条 DoT 在一个决策点上的两条时间线读数（Δ 的分解）。</summary>
internal sealed class DotLedgerDotDelta
{
    /// <summary>可读名（caustic / storm）。</summary>
    public required string Status { get; init; }

    /// <summary>状态 id。</summary>
    public required uint StatusId { get; init; }

    /// <summary>这一拍这条 DoT 在不在场（不在场的 Δ 是「从无到有」的价值，与生产口径不可直接比）。</summary>
    public required bool Present { get; init; }

    /// <summary>「现在刷」那条时间线在视界内记了几跳。</summary>
    public required int RefreshTicks { get; init; }

    /// <summary>「等到期再刷」那条时间线在视界内记了几跳。</summary>
    public required int WaitTicks { get; init; }

    /// <summary>「现在刷」的投影总值（威力 × 倍率）。</summary>
    public required double VRefresh { get; init; }

    /// <summary>「等到期再刷」的投影总值。</summary>
    public required double VWait { get; init; }

    /// <summary>Δ 原值 <c>VRefresh − VWait</c>。</summary>
    public required double DeltaRaw { get; init; }

    /// <summary>Δ 乘上快照期望系数后的值（与生产 `RefreshSlotGain` 同一把尺子）。</summary>
    public required double DeltaRated { get; init; }

    /// <summary>「现在刷」这一发锁下的倍率。</summary>
    public required double MultiplierRefresh { get; init; }

    /// <summary>「等到期再刷」那一发锁下的倍率。</summary>
    public required double MultiplierWait { get; init; }

    /// <summary>此刻重新刷会锁下的倍率（与 <see cref="MultiplierRefresh"/> 同一拍）。</summary>
    public required double MultiplierNow { get; init; }

    /// <summary>生产 `BardExpectedGain.RefreshSlotGain` 在这条 DoT 上的值（含 `elapsedFraction` 折现）。</summary>
    public required double ProductionGain { get; init; }
}

/// <summary>一个「伶牙俐齿可刷」决策点的整份对照：Δ（逐跳账）vs 生产 `RefreshSlotGain`（标量折现）。</summary>
internal sealed class DotLedgerBeat
{
    /// <summary>场景名。</summary>
    public required string Scenario { get; init; }

    /// <summary>决策时刻。</summary>
    public required long NowMs { get; init; }

    /// <summary>决策来源：policy / safety / scheduled。</summary>
    public required string Gate { get; init; }

    /// <summary>这一拍实际选了什么（策略口径）。</summary>
    public required string Pick { get; init; }

    /// <summary>伶牙俐齿在不在这一拍的候选域里。</summary>
    public required bool JawsInDomain { get; init; }

    /// <summary>这一拍在不在队伍支援窗里。</summary>
    public required bool InPartyWindow { get; init; }

    /// <summary>这一拍在不在爆发窗里。</summary>
    public required bool InBurst { get; init; }

    /// <summary>此刻刷会锁下的倍率。</summary>
    public required double MultiplierNow { get; init; }

    /// <summary>此刻快照的期望系数（暴击/直击）。</summary>
    public required double ExpectedFactor { get; init; }

    /// <summary>caustic 的 Δ 分解。</summary>
    public required DotLedgerDotDelta Caustic { get; init; }

    /// <summary>storm 的 Δ 分解。</summary>
    public required DotLedgerDotDelta Storm { get; init; }

    /// <summary>两条 DoT 的 Δ 原值合计。</summary>
    public required double DeltaRaw { get; init; }

    /// <summary>两条 DoT 的 Δ 定价合计（与生产口径同尺子）。</summary>
    public required double DeltaRated { get; init; }

    /// <summary>生产 `RefreshSlotGain` 两条合计（含折现）。</summary>
    public required double ProductionGain { get; init; }

    /// <summary>策略这一拍给伶牙俐齿的候选增益。</summary>
    public required double JawsCandidateGain { get; init; }

    /// <summary>这一拍最佳填充的候选增益。</summary>
    public required double FillerGain { get; init; }

    /// <summary>生产实际比较的边际（<c>JawsCandidateGain − FillerGain</c>）。</summary>
    public required double CodeMarginal { get; init; }

    /// <summary>
    /// 候选增益里「两条 DoT 的 RefreshSlotGain + 伶牙俐齿自身直伤」之外还剩多少。
    /// 它是 Δ 替换的误差项：≈ 0 说明 <c>Gains[IJ]</c> 确实就是这两条 DoT 的续期价值加一发直伤。
    /// </summary>
    public required double IjResidual { get; init; }

    /// <summary>用 Δ 替换 `RefreshSlotGain` 之后的边际（正 ⇒ 这一拍会选伶牙俐齿）。</summary>
    public required double MarginAfterSwap { get; init; }

    /// <summary>这一拍会不会因此翻正（生产边际 &lt; 0 且替换后 ≥ 0）。</summary>
    public required bool WouldFlip { get; init; }
}
