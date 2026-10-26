using AEAssist.ACR.Shared;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// D3 的**影子价格**（`brd-prices-v1` 的五个系数；单位与哈希规则见
/// `docs/contracts/brd-prices-v1.md`）。五项都是 `∂V/∂x` 的斜率，不是 `V` 的水平，所以叶子里只有
/// 线性项、没有截距。
///
/// **默认不存在**：<see cref="BardPolicyOptions.Prices"/> 为 null 时 <see cref="BardSequenceSearch"/> 的
/// 叶子与没有这一层时逐位相同（一层都不多走）。给了这一份才在节点分上追加：
/// <code>
/// Exact + Σ price·x − gcdOpportunity × 已用 GCD 槽
/// </code>
/// 其中 `x` 是**当前状态的可兑现量**：
/// <list type="bullet">
/// <item><see cref="SoulVoicePoint"/> × 灵魂之声点数</item>
/// <item><see cref="RepertoireStack"/> × 诗心层数</item>
/// <item><see cref="DotThreeSecondRemaining"/> × 每条 DoT 剩余 / 3 000 ms × 实际跳伤 / 20（标准 20 威力跳）</item>
/// <item><see cref="WindowSecond"/> × 当前爆发窗剩余秒（猛者 / 战斗之声 / 光明神里的最长剩余）</item>
/// </list>
/// **两处口径落差，读的人必须知道**：
/// <list type="number">
/// <item>拟合的扰动对象是**世界的队友支援窗**（`SimulatedPartySpec.SupportDurationMs ±3 s`，与
///       `brd-prices-v1` 的来源特征同义），叶子读的是**策略自己的爆发窗剩余**——这是策略唯一看得见的
///       "窗"。两个窗不是同一个对象，`windowSecond` 因此只是代理系数，不是严格可迁移的斜率。</item>
/// <item>`DotThreeSecondRemaining` 与叶子已有的 `TerminalStock`（视界内的 DoT 跳数）覆盖范围重叠：
///       接上价格后同一批 DoT 剩余会被记两次。这正是 D3 要测的"接进叶子会不会掉分"，不是实现错误。</item>
/// </list>
/// </summary>
/// <param name="SoulVoicePoint">威力 / 点（`∂V/∂灵魂之声`）。</param>
/// <param name="RepertoireStack">威力 / 层（`∂V/∂诗心`）。</param>
/// <param name="DotThreeSecondRemaining">威力 / 3 秒（标准 20 威力跳；求解器按实际跳伤 / 20 缩放）。</param>
/// <param name="WindowSecond">威力 / 秒（一个团辅窗每多一秒覆盖）。</param>
/// <param name="GcdOpportunity">威力 / GCD 槽（单独从叶子里减，不进 Σ）。</param>
public sealed record BardPrices(
    double SoulVoicePoint,
    double RepertoireStack,
    double DotThreeSecondRemaining,
    double WindowSecond,
    double GcdOpportunity)
{
    /// <summary>标准 DoT 跳伤（`brd-prices-v1` 把 `dotThreeSecondRemaining` 的单位钉在这一档上）。</summary>
    public const double StandardDotTickPotency = 20d;

    /// <summary>
    /// 当前编译进来的事实表的 `factsHash`（`Facts.g.cs` 的生成值）。`prices.json` 的 `factsHash` 必须与它
    /// 一致；换一张事实表，同一组系数就不再是同一份价格。
    /// </summary>
    public const string FactsHash = AEAssist.ACR.Shared.GeneratedFacts.FactsHash;

    /// <summary>五个系数都必须是有限非负数（NNLS 的约束）。装载时校验，不在热路径上判。</summary>
    public bool IsValid =>
        double.IsFinite(SoulVoicePoint) && SoulVoicePoint >= 0d
        && double.IsFinite(RepertoireStack) && RepertoireStack >= 0d
        && double.IsFinite(DotThreeSecondRemaining) && DotThreeSecondRemaining >= 0d
        && double.IsFinite(WindowSecond) && WindowSecond >= 0d
        && double.IsFinite(GcdOpportunity) && GcdOpportunity >= 0d;

    /// <summary>
    /// 这一份价格对节点的**增量**（`Σ price·x − gcdOpportunity × 已用槽`）。
    /// **不分配、不读时钟**；`Prices` 为 null 的路径完全不进这里。
    /// </summary>
    /// <param name="roll">要定价的节点。</param>
    /// <param name="usedGcdSlots">这条序列到该节点为止**已经决定**的 GCD 槽数（根 = 0）。</param>
    public double LeafAdjustment(in BardRollout roll, int usedGcdSlots)
    {
        var score = (SoulVoicePoint * roll.SoulVoice)
                    + (RepertoireStack * roll.Repertoire)
                    + (DotThreeSecondRemaining * DotUnits(in roll))
                    + (WindowSecond * WindowSeconds(in roll));
        return score - (GcdOpportunity * usedGcdSlots);
    }

    // DoT 剩余折成"标准 20 威力跳 / 3 秒"的块数：每条按 实际跳伤 / 20 缩放。
    private static double DotUnits(in BardRollout roll)
    {
        var caustic = Math.Max(0L, roll.CausticRemainingMs) / (double)BardJobFacts.DotTickMs;
        var storm = Math.Max(0L, roll.StormRemainingMs) / (double)BardJobFacts.DotTickMs;
        var offCaustic = Math.Max(0L, roll.OffCausticRemainingMs) / (double)BardJobFacts.DotTickMs;
        var offStorm = Math.Max(0L, roll.OffStormRemainingMs) / (double)BardJobFacts.DotTickMs;
        var causticScale = BardJobFacts.CausticTickPotency / StandardDotTickPotency;
        var stormScale = BardJobFacts.StormTickPotency / StandardDotTickPotency;
        return (caustic + offCaustic) * causticScale + (storm + offStorm) * stormScale;
    }

    // 当前爆发窗剩余秒：三件爆发 buff 里最长的那一条（没有窗时 0）。见类注释的口径落差。
    private static double WindowSeconds(in BardRollout roll)
    {
        var remaining = roll.RagingRemainingMs;
        if (roll.BattleVoiceRemainingMs > remaining)
            remaining = roll.BattleVoiceRemainingMs;
        if (roll.RadiantFinaleRemainingMs > remaining)
            remaining = roll.RadiantFinaleRemainingMs;
        return Math.Max(0L, remaining) / 1_000d;
    }
}
