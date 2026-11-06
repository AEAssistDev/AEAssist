namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一次转移收益的**三段拆账**：自身直伤 / DoT 跳伤 / 团队支援窗增量。
///
/// <para>
/// 三段互斥且穷尽：<c>Direct + Dot + Party</c> 恒等于
/// <see cref="Jobs.Bard.BardRewardModel.TransitionReward"/> 的返回值。
/// 这条恒等式是它敢当读数用的唯一依据——少一段、多一段、或某一段被重复折进另一段，
/// 都会当场破掉它，而不是悄悄给出一个看起来合理的总数。
/// </para>
/// <para>
/// <b>为什么值得拆。</b>不拆时团队支援的 +15% 折在 `BardDamageModifiers.ProductAt` 的返回值里，
/// 与猛者强击、光明神、歌叠成一个数。于是"队伍那份贡献多大"没有任何读数，
/// 既不能与外部参考线对账，也不能在改团队模板时被单独复核。
/// </para>
/// <para>
/// <b>已知的不可分项，如实登记。</b>DoT 跳伤读的是施加那一刻锁住的快照倍率，那个数是
/// "自身 buff × 队伍支援"的乘积，事后无法把队伍那一份还原出来。所以 <see cref="Party"/>
/// **只覆盖自身直伤**那一部分；快照里的队伍份留在 <see cref="Dot"/> 里。
/// 这个口径让 <see cref="Party"/> 系统性偏低，但它是可算的——比一个按比例摊派的假数诚实。
/// </para>
/// <para>
/// <b>`NaN` 是整体传播的。</b>任一段读不到（未知快照、未知到期）时三段一起是 `NaN`：
/// 拆账不能比总数更确定。给某一段填 0 会让"我不知道"与"确实没有"变成同一个读数。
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
    /// 读不出来的拆账：三段都是 <c>NaN</c>。
    ///
    /// <para>
    /// 它存在是为了让"算不出"有一个**具名**的形状。调用方写
    /// <c>new PlanRewardSplit(float.NaN, float.NaN, float.NaN)</c> 也能得到同一个值，
    /// 但那行字在任何地方看起来都像是随手填的缺省值；具名之后，"这里我知道自己算不出"
    /// 与"这里我忘了填"在代码里长得不一样。
    /// </para>
    /// </summary>
    public static PlanRewardSplit Unreadable { get; } =
        new(float.NaN, float.NaN, float.NaN);
}
