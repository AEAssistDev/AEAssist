namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 提交动作的 lane：**这是资源归属，不是扫描顺序**。
///
/// <para>
/// 与宿主的 <c>ResolverLane</c> 一一对应，但不复用它：本命名空间住在
/// <c>AEAssist.ACR.Shared</c>，那一层不认识宿主，只认识"抢不抢 GCD 槽"这一条机制事实。
/// <c>Always</c> 不在这里——它只做守卫与请求 plan，从不因为首动作是谁而让路。
/// </para>
/// </summary>
public enum PlanIntentLane : byte
{
    /// <summary>吃 GCD 槽的那条。</summary>
    Gcd = 0,

    /// <summary>插在 GCD 之间、不占 GCD 槽的那条。</summary>
    Ogcd = 1
}

/// <summary>lane 路由的结果：这一帧本 lane 该做什么（计划 §5.2 ②）。</summary>
public enum PlanLaneRouting : byte
{
    /// <summary>没有活的首动作：本 lane 按自己的判据正常决策。</summary>
    Free = 0,

    /// <summary>首动作归本 lane：本 lane 负责把它提交出去。</summary>
    Own = 1,

    /// <summary>**本 lane 必须返回不决策**：首动作要的是另一条 lane，本 lane 现在抢一发会把它的槽用掉。</summary>
    Yield = 2,

    /// <summary>首动作归另一条 lane，但本 lane 的动作不占它的槽，可以照常插。</summary>
    Weave = 3
}

/// <summary>
/// **唯一链的首动作 token**：一个不可变的纯值，描述"这一帧该由哪条 lane 交出哪一个动作"。
///
/// <para>
/// 存在的理由（计划 §5.2 ①②）：宿主 resolver 的扫描顺序固定是 <c>Always → Gcd → Ogcd</c>，
/// GCD lane 永远先被问。于是"规划器想让这一发 oGCD 先出去"**没有表达方式**——
/// GCD lane 会照自己的判据交一发 GCD，那一发占掉 GCD 槽与动画锁，oGCD 只能等下一格。
/// 两条 lane 各算各的，"一次只出一个动作"只是宿主提交门带来的巧合，不是一个协议。
/// </para>
/// <para>
/// 本类型就是那个协议的**值**：把"这一帧唯一的首动作意图"变成两条 lane 都能读的同一份事实。
/// 它不可变（<c>readonly record struct</c>），所以不存在"谁改了它"的问题；
/// 生命周期由持有者每帧重新签发，过期即失效——**没有"缓存了几毫秒所以还算数"这种判据**（§5.2 ⑨）。
/// </para>
/// <para>
/// **动作用机制侧 id 而不是 catalog key**：本命名空间与职业包无关，字符串键只存在于包那一侧。
/// 两条 lane 都只关心"这一发是不是我该交的"与"它吃不吃 GCD 槽"，而这两件事分别由
/// <see cref="ActionId"/> 是否为零与 <see cref="Lane"/> 回答——路由判据里没有一处要比字符串。
/// </para>
/// <para>
/// **不变量**（每条对应计划里的一句）：
/// </para>
/// <list type="bullet">
/// <item><description><see cref="Lane"/> 是这条意图**唯一**的归属 lane；另一条 lane 不许改装别的动作。</description></item>
/// <item><description><see cref="NotBeforeMs"/> 是"什么时候可以提交"，不是"现在就该提交"——等待是规划边，不是伪动作（§5.2 ⑤）。</description></item>
/// <item><description><see cref="ExpiresAtMs"/> 到了就作废，不靠 <see cref="FrameMs"/> 之外的任何时钟（§5.2 ⑨）。</description></item>
/// <item><description><see cref="PlanVersion"/> 让"计划已经换了"立刻可见：版本不等就不许沿用（§5.2 ⑨）。</description></item>
/// <item><description>目标带生命周期序号，同一个 ObjectId 重生之后是另一个目标（§5.2 ⑦）。</description></item>
/// </list>
/// </summary>
public readonly record struct PlanFirstIntentToken(
    // 机制侧动作 id；0 表示没有动作（含等待——等待不是动作，见 PlanFirstIntentProjection）。
    int ActionId,
    // 归属 lane。
    PlanIntentLane Lane,
    // **可以向宿主提交的最早时刻**（不是生效时刻，见 `EffectiveAtMs`）；`UnknownMs` = 没有下界。
    long NotBeforeMs,
    // 失效时刻（不含）；`UnknownMs` = 永不过期（**只在显式声明"这条意图本该立刻提交"时使用**）。
    long ExpiresAtMs,
    // 目标实例（含生命周期序号）；非敌对动作是 `PlanTargetId.None`。
    PlanTargetId Target,
    // 签发它的计划版本。
    long PlanVersion,
    // 签发它的帧时刻。
    long FrameMs)
{
    /// <summary>
    /// **游戏里实际生效的时刻**——与 <see cref="NotBeforeMs"/> 是两件事，计划 §5.1 明确要求分开。
    ///
    /// <para>
    /// 真实宿主的 GCD 队列窗口是 500 ms（`CombatScheduler.ActionQueueWindowMs`）：
    /// 一个 GCD 在 `GcdRemainingMs <= 500` 时就能提交，但它落在下一个 GCD 边界上。
    /// 若把"现在能交"记成"现在就生效"，读数里就出现一个 500 ms 的谎——`notBefore`
    /// 与 `effective` 混成同一个字段时，那个谎**不可能**被任何断言抓到。
    /// </para>
    /// <para>
    /// 它是**声明**，不是保证：宿主仍可能拒绝。执行侧只拿它对账"这一发本该在哪一刻落地"，
    /// 不许据此把动作当成已经发生过（计划 §5.1 最后一句）。
    /// </para>
    /// </summary>
    public long EffectiveAtMs { get; init; }

    /// <summary>
    /// 这一发是**预拉动作**：倒计时还没走完、战斗还没开始，但它允许提前落地。
    ///
    /// <para>
    /// 它与 <see cref="NotBeforeMs"/> 的关系是"结论与依据"：预拉窗口开着时 owner 才把
    /// `NotBeforeMs` 提前到此刻，并把这一位置为真；宿主侧只认这一位
    /// （<c>CombatScheduler.IsPrePullAllowed</c>），所以"提前交"不会变成"随便在开打前出手"。
    /// </para>
    /// <para>
    /// 默认假：不显式声明的意图在战斗开始前一律不许落地——那会把 Boss 提前拉起来。
    /// </para>
    /// </summary>
    public bool IsPrePull { get; init; }

    /// <summary>没有 token。空值与"显式作废"是同一件事，不需要第二个空值。</summary>
    public static PlanFirstIntentToken None => default;

    /// <summary>这条意图是否**结构上**存在（动作 id 非零）。</summary>
    public bool IsUsed => ActionId != 0;

    /// <summary>
    /// **这条意图还算这一格的事吗**：结构存在、且没到失效时刻。**不看** <see cref="NotBeforeMs"/>。
    ///
    /// <para>
    /// 为什么要与"到期了没有"分开：这两件事在协议里的后果不同。
    /// 没到期 ⇒ 这一格**什么都不该发生**（谁先出手都会把首动作的槽用掉，见 <see cref="PlanFirstIntentGate"/>）；
    /// 过期了 ⇒ 这条意图整个不作数，两条 lane 回到各自的判据。
    /// 合成一个布尔就会把"还该等"误读成"没有意图"，而那正是老问题：等着的格被顺手交了一发。
    /// </para>
    /// </summary>
    public bool IsScheduledAt(long nowMs) =>
        IsUsed
        && PlannerClock.IsKnown(ExpiresAtMs)
        && nowMs < ExpiresAtMs;

    /// <summary>
    /// 现在到点了吗：<see cref="IsScheduledAt"/> 且已过 <see cref="NotBeforeMs"/>。
    /// </summary>
    public bool IsDueAt(long nowMs) =>
        IsScheduledAt(nowMs)
        && (!PlannerClock.IsKnown(NotBeforeMs) || nowMs >= NotBeforeMs);

    /// <summary>
    /// 这张 token 现在算不算数：还在计划有效期里、且计划版本仍是签发它的那个。
    ///
    /// <para>
    /// 版本**必须**参与：计划换了之后首动作可能从 oGCD 变成 GCD，而 token 还挂着旧的那条。
    /// 只按时间判活会继续按旧意图路由，症状是"改过计划之后第一发还是老样子"。
    /// </para>
    /// <para>
    /// 它**不**包含"到点了没有"：到点与否由 <see cref="IsDueAt"/> 回答，两者的后果不同。
    /// </para>
    /// </summary>
    public bool IsValidAt(long nowMs, long planVersion) =>
        IsScheduledAt(nowMs) && PlanVersion == planVersion;
}

/// <summary>
/// **lane 路由判据**：给定首动作 token 与当前 lane，这一帧该做什么（计划 §5.2 ②）。
///
/// <para>
/// 为什么不是对称的两条 <see cref="PlanLaneRouting.Yield"/>：两条 lane 抢的是**不同的资源**。
/// GCD lane 交一发会占掉 GCD 槽与动画锁，于是"这一格里本来能插的那一发 oGCD"没了——
/// 所以 GCD lane 必须给 oGCD 的首动作让路。**反过来不成立**：oGCD 的首动作不占 GCD 槽，
/// 让 oGCD lane 空着等 GCD 只会白丢插槽。不对称是机制事实，不是实现偷懒。
/// </para>
/// <para>
/// <b>让路必须以"对方现在真的接得住"为前提。</b> 只看 token 的 lane 就硬让，会让两种情形
/// 白丢整整一格 GCD（2 500 ms）：
/// </para>
/// <list type="bullet">
/// <item><description>oGCD lane 这一帧**根本没有插槽**（`ExecutionWindow.CanSubmitOgcd` 为假：
/// 动画锁未清零、本周期插槽已用尽、或 GCD 还没起转）。让了路，GCD 不发、oGCD 也发不出，
/// 这一格就整格空掉。</description></item>
/// <item><description>冷启动：第一次 GCD 之前 `weavesThatFit` 为 0，oGCD lane 天然关着。
/// 若方案首动作恰好是 oGCD，两条 lane 会互相等到永远（实测 200 帧 0 发，见
/// `docs/ai-acr/negative-results.md`）。</description></item>
/// </list>
/// <para>
/// 所以让路门额外要求 <c>otherLaneCanSubmit</c>：拿不到这个读数的调用方必须传
/// <c>false</c>（"我不知道它接不接得住" ⇒ 不让路），而不是默认放行让路。
/// 让错的方向是不出手，那比少插一发 oGCD 严重得多。
/// </para>
/// </summary>
public static class PlanFirstIntentGate
{
    /// <summary>本 lane 这一帧的路由。</summary>
    /// <param name="token">本帧的首动作 token（没有就传 <see cref="PlanFirstIntentToken.None"/>）。</param>
    /// <param name="lane">提问的 lane。</param>
    /// <param name="nowMs">当前帧时刻。</param>
    /// <param name="planVersion">当前计划版本；与 token 里那个不等即视为没有 token。</param>
    /// <param name="otherLaneCanSubmit">
    /// 首动作所属的那条 lane **这一帧是否接得住**（能不能真的把它提交出去）。
    /// 只对"GCD 给 oGCD 让路"这一档有意义；传 <c>false</c> 时不让路。
    /// </param>
    public static PlanLaneRouting Route(
        in PlanFirstIntentToken token, PlanIntentLane lane, long nowMs, long planVersion,
        bool otherLaneCanSubmit = false)
    {
        if (!token.IsValidAt(nowMs, planVersion))
            return PlanLaneRouting.Free;
        if (token.Lane == lane)
            return PlanLaneRouting.Own;
        // 只有"给 oGCD 让路"这一档是硬让路：GCD 一发会把 oGCD 的槽用掉。
        // 到期与否不影响让路——**没到期的首动作更该让**，那一格本来就不该有别的动作。
        // 但"接不住就别让"：见类型 doc，让了也只是白空一格。
        return token.Lane == PlanIntentLane.Ogcd && lane == PlanIntentLane.Gcd && otherLaneCanSubmit
            ? PlanLaneRouting.Yield
            : PlanLaneRouting.Weave;
    }

    /// <summary>本 lane 是否必须**返回不决策**（§5.2 ② 的判据落点）。</summary>
    public static bool MustYield(
        in PlanFirstIntentToken token, PlanIntentLane lane, long nowMs, long planVersion,
        bool otherLaneCanSubmit = false) =>
        Route(in token, lane, nowMs, planVersion, otherLaneCanSubmit) == PlanLaneRouting.Yield;

    /// <summary>
    /// 归属 lane **现在该不该出手**：路由是 <see cref="PlanLaneRouting.Own"/> 且已到 <see cref="PlanFirstIntentToken.NotBeforeMs"/>。
    ///
    /// <para>
    /// 单列出来是因为"归我"与"现在就能交"不是一回事：归我但还没到点时，本 lane 也必须等——
    /// 提前交出去等于把 <see cref="PlanFirstIntentToken.NotBeforeMs"/> 这条规划边改成了"马上"，
    /// 而那正是 §5.2 ⑤ 禁止的"等待被伪动作顶掉"。
    /// </para>
    /// </summary>
    public static bool IsDueFor(in PlanFirstIntentToken token, PlanIntentLane lane, long nowMs, long planVersion) =>
        Route(in token, lane, nowMs, planVersion) == PlanLaneRouting.Own && token.IsDueAt(nowMs);
}
