using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze headroom` 能测的类别：DoT 刷新与爆发窗内 GCD 槽。
///
/// <para>
/// 点怎么选、替代怎么归类，都用**与 <see cref="DeviationCategory"/> 同一份判据**：
/// 否则「偏离测量说这一类达标 6.50%」与「可兑现实验说这一类没有余量」就不再是同一个类别，
/// 两份读数相加也不会给出判决。
/// </para>
/// <para>
/// 绝峰箭/爆裂箭不在本命令里：它已经由 `analyze apex-shadow` 判过（见 `apex-shadow.md`），
/// 这里只承接没判过的两类。
/// </para>
/// </summary>
internal static class HeadroomCategory
{
    /// <summary>DoT 刷新（铁颚 / 烈毒咬箭 / 狂风蚀箭）。</summary>
    public const string DotRefresh = "dot-refresh";

    /// <summary>爆发窗内的 GCD 槽。</summary>
    public const string BurstGcd = "burst-gcd";

    /// <summary>全部类别（命令行帮助与报错用）。</summary>
    public static readonly string[] All = [DotRefresh, BurstGcd];

    /// <summary>这个字符串是不是本命令认识的类别。</summary>
    public static bool IsKnown(string value) =>
        string.Equals(value, DotRefresh, StringComparison.Ordinal)
        || string.Equals(value, BurstGcd, StringComparison.Ordinal);

    /// <summary>人读标签。</summary>
    public static string Label(string category) => category switch
    {
        DotRefresh => "DoT 刷新",
        BurstGcd => "爆发窗内 GCD 槽",
        _ => category,
    };

    /// <summary>
    /// 这一施放段是不是该类别的一个命中点。判据与 <see cref="DeviationCategory.Classify"/> 逐条相同：
    /// GCD 车道、候选数 ≥ 3、选中动作落在该类的集合里；`burst-gcd` 还要求投影说在爆发窗内
    /// （此时段尾记录才是真正的决策时刻）。
    /// </summary>
    public static bool Matches(string category, in ApexCastSegment segment)
    {
        if (segment.SelectedIndex < 0 || segment.Candidates.Length < 3)
            return false;
        var catalog = segment.Candidates[segment.SelectedIndex].Catalog;
        if (string.Equals(category, DotRefresh, StringComparison.Ordinal))
            return IsDotRefresh(catalog);

        if (IsDotRefresh(catalog) || catalog is BardAction.ApexArrow or BardAction.BlastArrow)
            return false;
        return segment.InBurstWindow;
    }

    /// <summary>这个动作是不是「刷新 DoT」这一族（与 <see cref="DeviationCategory"/> 同一集合）。</summary>
    public static bool IsDotRefresh(BardAction catalog) =>
        catalog is BardAction.IronJaws or BardAction.CausticBite or BardAction.Stormbite;

    /// <summary>
    /// 最优替代相对基线选择的**结构**：换目标 / 换 DoT 动作 / 本格改打填充 / 搬 DoT 进窗 /
    /// 换窗内 GCD / 改用爆发资源。
    ///
    /// <para>
    /// 归类只看两个目录动作的族：这是报告要回答的「更好替代长什么样」——是换顺序、
    /// 换到窗外的动作、还是换目标。族相同且动作相同 → 只有目标变了（换目标）；
    /// 族相同动作不同 → 换的是这一族里的哪一发；跨族 → 换的是"这一格干什么"。
    /// </para>
    /// </summary>
    public static string Structure(string category, in GreedyCandidate selected, in GreedyCandidate best)
    {
        if (best.Catalog == selected.Catalog)
            return "retarget";

        var bestIsDot = IsDotRefresh(best.Catalog);
        var bestIsApex = best.Catalog is BardAction.ApexArrow or BardAction.BlastArrow;
        if (string.Equals(category, DotRefresh, StringComparison.Ordinal))
        {
            if (bestIsDot)
                return "swap-dot";
            return bestIsApex ? "burn-apex" : "delay-with-filler";
        }

        if (bestIsDot)
            return "pull-dot-into-window";
        return bestIsApex ? "burn-apex" : "swap-in-window-gcd";
    }

    /// <summary>结构的标签（报告与 JSON 共用，避免两处各说各话）。</summary>
    public static string StructureLabel(string structure) => structure switch
    {
        "retarget" => "换目标（同一动作）",
        "swap-dot" => "换 DoT 动作",
        "delay-with-filler" => "本格改打填充（延后刷新）",
        "pull-dot-into-window" => "把 DoT 刷新搬进窗",
        "swap-in-window-gcd" => "换窗内 GCD（改顺序/取舍）",
        "burn-apex" => "改用爆发资源",
        _ => structure,
    };
}
