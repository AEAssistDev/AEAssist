namespace AEAssist4.BardAI.Trainer.Learned;

/// <summary>
/// 学习策略一个决策点的只读快照值对象（计划 §2）：调用方从 SimulatedCombatWorld 读出后填入，
/// <see cref="LearnedFeatureVector"/> 只消费它，不回头读世界。
/// 字段不含 boss 身份、dataId、rank、player 或任何能识别副本的量。
/// 时间量统一为毫秒（double，允许 ±∞ 作哨兵：距窗 ±∞ = 不在附近；溢出 +∞ = 不会溢出；
/// 存活 +∞ = 无限存活；下一个 Forbidden 起点 +∞ = 之后无 Forbidden）。
/// </summary>
public sealed record LearnedDecisionSnapshot
{
    /// <summary>灵魂之声，0..100。</summary>
    public required int SoulVoice { get; init; }

    /// <summary>Repertoire 层数，0..5。</summary>
    public required int Repertoire { get; init; }

    /// <summary>尾声（Coda）个数，0..3。</summary>
    public required int CodaCount { get; init; }

    /// <summary>当前歌：0=无 1=贤者 2=军神 3=放浪神（与 BardSong 枚举顺序一致）。</summary>
    public required int ActiveSong { get; init; }

    /// <summary>当前歌剩余毫秒；无歌为 0。</summary>
    public required double SongRemainingMs { get; init; }

    /// <summary>放血（Bloodletter）充能读数。</summary>
    public required LearnedChargeReading BloodletterCharge { get; init; }

    /// <summary>烈毒咬箭（Caustic Bite）相关充能读数（计划 §2 所列；不可用则 MaxCharges=0）。</summary>
    public required LearnedChargeReading CausticBiteCharge { get; init; }

    /// <summary>心神风相关充能读数（计划 §2 所列；不可用则 MaxCharges=0）。</summary>
    public required LearnedChargeReading MindWindCharge { get; init; }

    /// <summary>距窗口起点的毫秒（窗口已开始则为负；±∞ 允许）。</summary>
    public required double DistToWindowStartMs { get; init; }

    /// <summary>距窗口止点的毫秒（窗口已结束则为负；±∞ 允许）。</summary>
    public required double DistToWindowEndMs { get; init; }

    /// <summary>窗内剩余 GCD 槽数。</summary>
    public required int GcdsRemainingInWindow { get; init; }

    /// <summary>灵魂之声溢出的毫秒（距溢出；不会溢出为 +∞）。</summary>
    public required double SoulVoiceOverflowMs { get; init; }

    /// <summary>Repertoire 溢出的毫秒（距溢出；不会溢出为 +∞）。</summary>
    public required double RepertoireOverflowMs { get; init; }

    /// <summary>距下一个 GCD 就绪的毫秒。</summary>
    public required double MsToNextGcd { get; init; }

    /// <summary>烈毒咬箭 DoT 读数（状态 1200）。</summary>
    public required LearnedDotReading CausticBiteDot { get; init; }

    /// <summary>狂风蚀箭 DoT 读数（状态 1201）。</summary>
    public required LearnedDotReading StormbiteDot { get; init; }

    /// <summary>若此刻刷新，DoT 将获得的当前快照倍率 M_now。</summary>
    public required double CurrentMultiplier { get; init; }

    /// <summary>目标在决策点是否可选中。</summary>
    public required bool TargetSelectable { get; init; }

    /// <summary>目标预计存活毫秒（无限存活为 +∞）；仅在可选中时计入有效跳数。</summary>
    public required double TargetAliveMs { get; init; }

    /// <summary>距战斗结束的毫秒（估计值，见 <see cref="FightEndKnown"/>）。</summary>
    public required double MsToFightEnd { get; init; }

    /// <summary>战斗结束时刻是否"已知"（时间轴给出）；未知时 MsToFightEnd 为加噪估计。</summary>
    public required bool FightEndKnown { get; init; }

    /// <summary>当前决策时刻（毫秒，与 PermitUntilMs / NextForbiddenStartMs 同一时基）。</summary>
    public required double NowMs { get; init; }

    /// <summary>permitUntil 的绝对时刻（<see cref="LearnedTimelineMask.PermitUntil"/> 的返回值）。</summary>
    public required double PermitUntilMs { get; init; }

    /// <summary>下一个 Forbidden 区段起点的绝对时刻；之后无 Forbidden 为 +∞。</summary>
    public required double NextForbiddenStartMs { get; init; }

    /// <summary>队友增益窗口是否在场（相位窗内）。</summary>
    public required bool PartyBuffActive { get; init; }

    /// <summary>队友增益循环内相位毫秒，0..120000。</summary>
    public required double PartyWindowPhaseMs { get; init; }

    /// <summary>读不出的量及原因（P2 数据集 unread 标记）；空 = 全部已读。取值为 NaN 的字段必在此登记。</summary>
    public IReadOnlyList<string> UnreadFields { get; init; } = [];
}
