namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一次转移收益的三段拆账：自身直伤 / DoT 跳伤 / 团队支援窗增量。
///
/// <para>
/// 三段互斥且穷尽：<c>Direct + Dot + Party</c> 恒等于 <c>BardRewardModel.TransitionReward</c> 的返回值——
/// 这是它敢当读数用的唯一依据，少一段、多一段或被重复折进另一段都会当场破掉它。
/// 不拆时团队支援的份额与猛者强击、光明神、歌叠成一个数，"队伍那份贡献多大"就没有任何读数。
/// </para>
/// <para>
/// 已知的不可分项：DoT 跳伤读的是施加那一刻锁住的快照倍率（自身 buff × 队伍支援的乘积），事后无法还原队伍那一份，
/// 所以 <see cref="Party"/> 只覆盖自身直伤；这个口径让 Party 系统性偏低，但它可算，比按比例摊派的假数诚实。
/// 任一段读不到时三段一起是 <c>NaN</c>：拆账不能比总数更确定，给某一段填 0 会让"不知道"与"确实没有"变成同一个读数。
/// </para>
/// </summary>
/// <param name="Direct">动作自身这一发的期望伤害，已扣掉团队支援窗那一份。</param>
/// <param name="Dot">区间内已挂上的 DoT 逐跳结算的期望伤害（快照锁定值，含队伍份）。</param>
/// <param name="Party">团队支援窗为这一发带来的增量（绝对量，不是倍率）。</param>
public readonly record struct PlanRewardSplit(float Direct, float Dot, float Party)
{
    /// <summary>三段之和；任一段为 <c>NaN</c> 时整体是 <c>NaN</c>。</summary>
    public float Total => float.IsNaN(Direct) || float.IsNaN(Dot) || float.IsNaN(Party)
        ? float.NaN
        : Direct + Dot + Party;

    /// <summary>三段是否都读得出。<c>false</c> 表示这组拆账不能当读数用。</summary>
    public bool IsKnown => float.IsFinite(Direct) && float.IsFinite(Dot) && float.IsFinite(Party);

    /// <summary>
    /// 读不出来的拆账：三段都是 <c>NaN</c>。写成具名值是为了让"算不出"有一个具名的形状——
    /// 手填三个 <c>NaN</c> 在任何地方都像是随手填的缺省值，"这里我知道自己算不出"与"这里我忘了填"应当长得不一样。
    /// </summary>
    public static PlanRewardSplit Unreadable { get; } =
        new(float.NaN, float.NaN, float.NaN);
}
