namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一条 DoT（caustic / storm）在一个决策点上的账面分量。
/// <para>`First` = ①（被覆盖的剩余段换成新倍率），`SecondA` = ②a（按「到期那一刻的倍率」延长），
/// `SecondB` = ②b（按「下一次施加落在 T+45」延长）；带 `Code` 后缀的是代码口径（含快照暴击/直击期望，
/// 且 ① 带 <c>elapsedFraction</c> 折现）。</para>
/// </summary>
internal readonly record struct DotRefreshDotLine(
    // 状态名（caustic / storm）。
    string Status,
    // 槽在不在（不在 = 这条 DoT 没有可被覆盖的剩余段）。
    bool Present,
    // 快照倍率是否已知（未知时生产侧整项是 NaN）。
    bool Known,
    // 旧 DoT 的到期时刻。
    long ExpiresAtMs,
    // 旧 DoT 的快照锁定时刻（挂上的那一拍）。
    long LockedAtMs,
    // 剩余秒数（`N`，展示用）。
    double RemainingSeconds,
    // 剩余跳数（账面真正乘的那个数）。
    int RemainingTicks,
    // 延长段的跳数（`45 − N` 那一段）。
    int ExtensionTicks,
    // 现在挂着的快照倍率（m_旧）。
    double OldMultiplier,
    // 旧 DoT 到期那一刻的倍率（②a 用的 m_普通）。
    double ExpiryMultiplier,
    // T+45 秒那一刻的倍率（②b 用的 m_普通）。
    double FortyFiveMultiplier,
    // ①：N跳 × 每跳威力 × (m_新 − m_旧)。
    double FirstTerm,
    // ②a：(45−N)跳 × 每跳威力 × (m_新 − m_到期)。
    double SecondTermA,
    // ②b：(45−N)跳 × 每跳威力 × (m_新 − m_45s)。
    double SecondTermB,
    // ① 的代码口径：多乘快照期望与 `elapsedFraction` 折现。
    double FirstTermCode,
    // ②a 的代码口径：多乘快照期望。
    double SecondTermACode,
    // 生产 `BardExpectedGain.RefreshSlotGain` 对这条 DoT 的返回值（交叉核对用）。
    double CodeRefreshGain)
{
    /// <summary>这条 DoT 不在：所有分量都是 0。</summary>
    internal static DotRefreshDotLine Absent(string status) =>
        new(status, false, false, 0, 0, 0, 0, 0, 1, 1, 1, 0, 0, 0, 0, 0, 0);

    /// <summary>槽在、但快照倍率未知：账面无法定价（生产侧是 NaN）。</summary>
    internal static DotRefreshDotLine Unknown(string status, long expiresAtMs, long lockedAtMs, double remainingSeconds) =>
        new(status, true, false, expiresAtMs, lockedAtMs, remainingSeconds, 0, 0, 1, 1, 1, 0, 0, 0, 0, 0, double.NaN);
}

/// <summary>
/// 一个决策点的整张账：owner 公式的逐项（①, ②a, ②b, ③）、代码口径的对照（①c, ②a_c, ③c）、
/// 两种合计、实际选择与命中的门。一次施放一行。
/// </summary>
internal sealed class DotRefreshRow
{
    /// <summary>场景名。</summary>
    public required string Scenario { get; init; }

    /// <summary>决策时刻（毫秒）。</summary>
    public required long NowMs { get; init; }

    /// <summary>命中哪道门：policy / safety / scheduled。</summary>
    public required string Gate { get; init; }

    /// <summary>这一拍伶牙俐齿是否在候选域里（false = 这一拍根本没得选）。</summary>
    public required bool JawsInDomain { get; init; }

    /// <summary>实际选择（目录键；`none` = 未出手）。</summary>
    public required string Pick { get; init; }

    /// <summary>实际选择是不是伶牙俐齿。</summary>
    public required bool Refreshed { get; init; }

    /// <summary>这一拍在不在队伍支援窗内。</summary>
    public required bool InPartyWindow { get; init; }

    /// <summary>这一拍的投影说自己在不在爆发窗里。</summary>
    public required bool InBurst { get; init; }

    /// <summary>此刻起作用的倍率来源（`R` / `rf2` / `M` / `P`；`V*` 只进发动率、不进 m）。</summary>
    public required string Modifiers { get; init; }

    /// <summary>m_新：此刻刷会锁的倍率（= ③ 用的 m）。</summary>
    public required double MultiplierNow { get; init; }

    /// <summary>T+45 秒的倍率（两条 DoT 共用一个时刻）。</summary>
    public required double MultiplierFortyFive { get; init; }

    /// <summary>caustic 的分量。</summary>
    public required DotRefreshDotLine Caustic { get; init; }

    /// <summary>storm 的分量。</summary>
    public required DotRefreshDotLine Storm { get; init; }

    /// <summary>③ 用的填充动作（当前最佳非 DoT GCD）。</summary>
    public required string Filler { get; init; }

    /// <summary>填充动作的取法：domain（候选域里增益最大的非 DoT GCD）/ catalog（没抓到域时的兜底）。</summary>
    public required string FillerSource { get; init; }

    /// <summary>填充动作的威力（含跳数）。</summary>
    public required double FillerPotency { get; init; }

    /// <summary>填充动作的增益（代码口径，含快照期望与队伍系数）。</summary>
    public required double FillerGain { get; init; }

    /// <summary>③：那一格填充的威力 × m_新。</summary>
    public required double ThirdTerm { get; init; }

    /// <summary>Iron Jaws 自己的直伤（100 威力 × m_新）：owner 的 ③ 只减填充，没加回这一发。</summary>
    public required double JawsOwnPotency { get; init; }

    /// <summary>①+②a+②b 与 ③ 的合计，按 owner 公式。</summary>
    public required double TotalA { get; init; }

    /// <summary>①+②b−③。</summary>
    public required double TotalB { get; init; }

    /// <summary>①+②a−③，再加回 Iron Jaws 自身直伤（同一格 GCD 的净账）。</summary>
    public required double TotalANet { get; init; }

    /// <summary>①+②b−③，再加回 Iron Jaws 自身直伤。</summary>
    public required double TotalBNet { get; init; }

    /// <summary>代码口径的合计（①c+②a_c−③c）。</summary>
    public required double TotalCode { get; init; }

    /// <summary>策略当拍真正比较的边际（IronJaws 候选增益 − 最佳填充候选增益）；NaN = 没抓到域。</summary>
    public required double CodeMarginal { get; init; }

    /// <summary>IronJaws 候选在域里的增益；NaN = 没抓到域。</summary>
    public required double JawsCandidateGain { get; init; }
}
