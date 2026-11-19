using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 决策类别：把一条基线轨迹上的决策点分成「爆发窗 GCD / DoT 刷新 / 绝峰箭与爆裂箭 /
/// 诗心出口（PP）/ 歌曲切换 / oGCD 编织」，外加一个兜底的「填充 GCD」上下文类别。
///
/// <para>
/// 分类按**被选中的动作**判：决策点问的是「这一格为什么打这个」，被换掉的也是它。
/// 歌曲切换在默认排班下由 <c>BardScheduleArbiter</c> 直接交出、不经过策略，
/// 所以这一类的被测点数通常是 0——这本身就是读数（策略没有歌曲切换决策可偏离）。
/// </para>
/// </summary>
internal static class DeviationCategory
{
    /// <summary>爆发窗内的 GCD 槽。</summary>
    public const string BurstGcd = "burst-gcd";

    /// <summary>DoT 刷新（铁颚 / 毒咬 / 暴风咬）。</summary>
    public const string DotRefresh = "dot-refresh";

    /// <summary>绝峰箭与爆裂箭。</summary>
    public const string ApexBlast = "apex-blast";

    /// <summary>诗心出口（Pitch Perfect）。</summary>
    public const string PitchPerfect = "pitch-perfect";

    /// <summary>歌曲切换。</summary>
    public const string SongSwitch = "song-switch";

    /// <summary>oGCD 编织（碎心箭与 PP 出口的取舍）。</summary>
    public const string OgcdWeave = "ogcd-weave";

    /// <summary>填充 GCD（上下文类别，不属于 M4 的六类小问题）。</summary>
    public const string FillerGcd = "filler-gcd";

    /// <summary>报告里的固定行序：先六类小问题，再上下文类别。</summary>
    public static readonly string[] Order =
    [
        BurstGcd, DotRefresh, ApexBlast, PitchPerfect, SongSwitch, OgcdWeave, FillerGcd,
    ];

    /// <summary>人读标签。</summary>
    public static string Label(string category) => category switch
    {
        BurstGcd => "爆发窗内 GCD 槽",
        DotRefresh => "DoT 刷新",
        ApexBlast => "绝峰箭/爆裂箭",
        PitchPerfect => "诗心出口（PP）",
        SongSwitch => "歌曲切换",
        OgcdWeave => "oGCD 编织",
        FillerGcd => "填充 GCD（上下文）",
        _ => category,
    };

    /// <summary>这一格属于哪一类；不属于采样面时返回 null。</summary>
    public static string? Classify(DecisionRecord record)
    {
        if (!record.HasSelection)
            return null;

        var selected = record.Selected.Catalog;
        if (record.Lane == PlanActionKind.Gcd)
        {
            // GCD 采样门槛：候选数 ≥ 3——只有两三个候选的格子偏离空间太小，
            // 而且大量是「唯一合法动作 + 等待」，重放它们只会稀释预算。
            if (record.Candidates.Length < 3)
                return null;

            if (selected is BardAction.ApexArrow or BardAction.BlastArrow)
                return ApexBlast;
            if (selected is BardAction.IronJaws or BardAction.CausticBite or BardAction.Stormbite)
                return DotRefresh;
            return record.InBurstWindow ? BurstGcd : FillerGcd;
        }

        if (record.Lane != PlanActionKind.Ogcd || record.Candidates.Length < 2)
            return null;

        if (selected == BardAction.PitchPerfect)
            return PitchPerfect;
        if (selected is BardAction.WanderersMinuet or BardAction.MagesBallad or BardAction.ArmysPaeon)
            return SongSwitch;
        if (selected == BardAction.HeartbreakShot || Contains(record, BardAction.PitchPerfect)
            || Contains(record, BardAction.HeartbreakShot))
            return OgcdWeave;

        return null;
    }

    // 候选域里有没有这个动作（oGCD 采样面按 PP / 碎心箭 相关判定）。
    private static bool Contains(DecisionRecord record, BardAction action)
    {
        foreach (var candidate in record.Candidates)
        {
            if (candidate.Catalog == action)
                return true;
        }

        return false;
    }
}
