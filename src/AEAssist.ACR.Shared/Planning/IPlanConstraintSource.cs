namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 约束的**生产者**接口：把"玩家按了什么 / 时间轴说了什么 / 规划器自己推出了什么"
/// 变成一组带绝对时刻的 <see cref="PlanConstraint"/>。
///
/// <para>
/// P0/P1 冻结了约束的**形状**（九个种类、归属、硬度、窗口、来源、版本），但全仓
/// <c>new PlanConstraintSet()</c> 都在 <c>test/</c> 里——生产代码里一个构造点都没有。
/// 于是"约束"这条链在包内与宿主内都没有入口，<c>Ownership</c> 三分没有读者，
/// <c>ConstraintVersion</c> 永远不会因为玩家按了热键而变化（缓存因此不会失效）。
/// 本接口就是那个入口。
/// </para>
/// <para>
/// <b>为什么由生产者写进调用方给的集合，而不是返回一个新集合</b>：约束集是**增量**的
/// （玩家的抑制、时间轴窗口、规划器自己推的都在同一张表里共存，冲突由
/// <see cref="PlanConstraintSet.DetectConflicts"/> 显式暴露）。返回新集合会诱使每个生产者
/// 各自持有一份"完整世界"，于是"谁的那份才算数"变成第二个问题。
/// </para>
/// <para>
/// <b>时间一律用绝对时刻，不用剩余量。</b> 剩余量在暂停/重载/时间倒退时会被重新锚定，
/// 于是"按了一次 4 秒抑制"在倒退之后可能复活或提前消失。绝对解禁时刻不会。
/// 这一点是 P2 的一条硬要求（<c>p2-scope.md</c> WP1 的 <c>RewindingTimeDoesNotResurrectASuppression</c>）。
/// </para>
/// </summary>
public interface IPlanConstraintSource
{
    /// <summary>这个生产者的身份，写进每条约束的 <see cref="PlanConstraint.Source"/>。</summary>
    string SourceName { get; }

    /// <summary>
    /// 把当前时刻该有的约束写进 <paramref name="destination"/>。
    ///
    /// <para>
    /// 只写**此刻**仍然存在的那些：已经过期的由 <see cref="PlanConstraintSet.RemoveExpired"/> 清掉，
    /// 生产者不负责删除历史。返回写进去的条数。
    /// </para>
    /// <para>
    /// 加了没加进去（表满且无可淘汰）时**必须**通过 <paramref name="full"/> 报出来，
    /// 不许静默跳过——少一条约束的症状是"某个限制忽然不生效"，那是最难归因的一类。
    /// </para>
    /// </summary>
    int Contribute(long nowMs, PlanConstraintSet destination, out int full);
}
