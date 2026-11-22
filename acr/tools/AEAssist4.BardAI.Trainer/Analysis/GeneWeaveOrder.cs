using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `weave-order` 基因的参数：偏好族/动作压过被覆盖的族/动作。
///
/// <para>
/// 两个档位：**族级**（`相对族 → 被覆盖族`，例如 buff 先于 damage-ogcd）与**动作级**
/// （同一族内部的具体先后，例如九天先于侧风）。族级参数刻意做得比一条模式宽：
/// ledger 能看到的只有"这一格谁该先打"，看不到"换一格还该不该这样"，所以配对验证才是判据。
/// </para>
/// <para>
/// 包装器只在 oGCD 车道、且内层（生产贪心）已经成功选出一个属于被覆盖族的候选时才改口；
/// 偏好候选的即时收益必须为正（生产贪心在收益 ≤ 0 时不织，包装器不越过这条语义）。
/// </para>
/// </summary>
internal readonly record struct GeneWeaveOrder(
    GeneFamily PreferFamily,
    GeneFamily OverFamily,
    BardAction? PreferAction,
    BardAction? OverAction)
{
    /// <summary>族级参数（没有具体动作）。</summary>
    public static GeneWeaveOrder Family(GeneFamily prefer, GeneFamily over) =>
        new(prefer, over, null, null);

    /// <summary>动作级参数。</summary>
    public static GeneWeaveOrder Action(BardAction prefer, BardAction over) =>
        new(GeneFamilies.Of(prefer), GeneFamilies.Of(over), prefer, over);

    /// <summary>空参数：谁都不偏好。包装器等价性对照用它（装了包装器但一次都不改口）。</summary>
    public static GeneWeaveOrder None => default;

    /// <summary>是不是空参数（族与动作都没写）。</summary>
    public bool IsEmpty => PreferAction is null && OverAction is null
        && PreferFamily == GeneFamily.None && OverFamily == GeneFamily.None;

    /// <summary>族级还是动作级。</summary>
    public bool IsFamilyLevel => PreferAction is null;

    /// <summary>参数字符串（报告与候选去重用）。</summary>
    public string Describe() => IsFamilyLevel
        ? string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"family=prefer {GeneFamilies.Name(PreferFamily)};over={GeneFamilies.Name(OverFamily)}")
        : string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"action=prefer {BardActions.Of(PreferAction!.Value).Key.Value};over={BardActions.Of(OverAction!.Value).Key.Value}");

    /// <summary>这条偏好是否作用于给定候选（空参数永远不作用）。</summary>
    public bool MatchesOver(in AEAssist.ACR.BardAI.Decision.GreedyCandidate candidate) => !IsEmpty
        && (IsFamilyLevel
            ? GeneFamilies.Of(candidate.Catalog) == OverFamily
            : candidate.Catalog == OverAction!.Value);

    /// <summary>给定候选是否是偏好项（空参数永远不是）。</summary>
    public bool IsPreferred(in AEAssist.ACR.BardAI.Decision.GreedyCandidate candidate) => !IsEmpty
        && (IsFamilyLevel
            ? GeneFamilies.Of(candidate.Catalog) == PreferFamily
            : candidate.Catalog == PreferAction!.Value);
}
