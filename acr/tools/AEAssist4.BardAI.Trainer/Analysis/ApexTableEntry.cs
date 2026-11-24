using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 表里的一格：候选的身份令牌 + 建表时的即时收益快照。
/// 存令牌是为了落盘重读；采纳时只按身份从当场候选域取回，收益用当场算的那份。
/// </summary>
internal sealed record ApexTableStep(
    BardAction Catalog,
    int ActionId,
    PlanActionKind Kind,
    // 目标令牌（`self` / `enemy:0x…:n`）。
    string Target,
    // 建表时的即时收益（只用于报告）。
    float Gain,
    int Coverage,
    // 这一格被选中的时刻。
    long AtMs)
{
    /// <summary>从当场候选造一格；<paramref name="atMs"/> 是它被选中的时刻。</summary>
    internal static ApexTableStep FromCandidate(in GreedyCandidate candidate, long atMs)
    {
        var action = candidate.Action;
        return new ApexTableStep(
            candidate.Catalog,
            action.ActionId,
            action.Kind,
            DeviationExperiment.TargetToken(in action),
            candidate.Gain,
            candidate.Coverage,
            atMs);
    }

    /// <summary>令牌还原成候选（重读表用；收益是建表时的那份，只用于报告）。</summary>
    internal GreedyCandidate ToCandidate() => new(Catalog, PlanAction.Of(ActionId, Kind, TargetFromToken(Target)), Gain, Coverage);

    /// <summary>这一格是否与当场候选同身份（目录动作 + 规划动作）。</summary>
    internal bool Matches(in GreedyCandidate candidate)
    {
        var action = candidate.Action;
        return candidate.Catalog == Catalog
            && action.ActionId == ActionId
            && action.Kind == Kind
            && string.Equals(DeviationExperiment.TargetToken(in action), Target, StringComparison.Ordinal);
    }

    // 目标令牌还原：诗人 GCD 上只有 self / enemy 两种（地面动作不参与三槽）。
    private static PlanTarget TargetFromToken(string token)
    {
        if (string.Equals(token, "self", StringComparison.Ordinal))
            return PlanTarget.Self;
        if (token.StartsWith("enemy:0x", StringComparison.Ordinal))
        {
            var parts = token.Split(':');
            if (parts.Length == 3
                && ulong.TryParse(parts[1].AsSpan(2), System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out var objectId)
                && int.TryParse(parts[2], System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var ordinal))
            {
                return PlanTarget.EnemyOf(objectId, ordinal);
            }
        }

        throw new FormatException($"table target token '{token}' is not a self/enemy target.");
    }
}

/// <summary>
/// 表的一条：某个可达状态（键）下这三格的最优动作序列，以及建表时量到的读数。
/// <see cref="BaselinePrefix"/> 与 <see cref="BestPrefix"/> 都是截断到 <c>prefixMs</c> 的整场重放量出来的，不是离线相加的估计。
/// </summary>
internal sealed record ApexTableEntry(
    string Set,
    int Cast,
    long AtMs,
    string Key,
    string CoarseKey,
    // 入口候选域大小。
    int Domain,
    // 基线 / 最优三连的前缀威力。
    double BaselinePrefix,
    double BestPrefix,
    // 合法叶子数。
    int LeafCount,
    // 三格的实际施放时刻。
    long[] SlotAtMs,
    ApexTableStep[] Steps)
{
    /// <summary>这条的实测差额（威力）。</summary>
    internal double Delta => BestPrefix - BaselinePrefix;

    /// <summary>三格的身份令牌（报告与哈希用）。</summary>
    internal string SequenceToken => string.Join(">", Steps.Select(static step => $"{DeviationExperiment.ActionToken(step.Catalog)}@{step.Target}"));

    /// <summary>三格还原成候选（采纳时只取身份，收益用当场那份）。</summary>
    internal GreedyCandidate[] ToCandidates() => Steps.Select(static step => step.ToCandidate()).ToArray();
}
