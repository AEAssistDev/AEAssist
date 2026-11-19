using AEAssist4.CombatRoutine.Ai.Planning;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 玩家手动控制层：把"这一段时间别爆发 / 别挂 DoT / 这些技能别用"变成策略能看见的事实。
/// 三个输入源合流到同一个状态：
/// 1. **设置**（控制面板的开关与禁用清单）——每帧由 resolver 从 typed setting 同步进来；
/// 2. **定时抑制**（热键命令"停爆发 60 秒"）——按帧时间倒数，到期自动恢复；
/// 3. **训练场景**（见训练器的 `EpisodeScenario`）——训练时直接写这份状态，不经过设置。
/// **只由策略线程读写**（resolver / 命令回调都在框架线程）：不加锁、不做跨线程发布。
/// 定时器用**帧时间**而不是真实时钟——调度链上只有一个时间来源，混用两个时基会立刻出现负差值。
/// </summary>
public sealed class BardControl
{
    // 设置来源：true 表示玩家把这个类别整个关掉了。
    private bool _burstDisabled;
    private bool _dotDisabled;

    // 禁用名单的位图；位序号就是 <see cref="BardAction"/> 的枚举值。
    private ulong _banned;

    // 定时抑制的**绝对解禁时刻**（帧时间）。未知 = 没有抑制。
    //
    // **为什么用绝对时刻而不是"剩余毫秒"**：剩余量在时间轴倒退（换场、暂停、重载）时会被重新锚定，
    // 于是"按了一次 4 秒抑制"在倒退之后可能复活或提前消失；而绝对时刻不会。
    // 更要紧的是：规划器的约束需要一个**绝对窗口**（`PlanConstraint.Create` 要求两端都已知），
    // 剩余量根本表达不出"按下的那一刻"。
    private long _burstSuppressUntilMs = long.MinValue;
    private long _dotSuppressUntilMs = long.MinValue;

    // 定时抑制的**起点**（按下那一刻）。窗口从它起算，于是"按下 → 解禁"是一个可读的区间。
    private long _burstSuppressStartMs = long.MinValue;
    private long _dotSuppressStartMs = long.MinValue;

    // 上一次推进用的帧时刻：同一帧会被两条 lane 各问一次。
    private long _lastAdvanceMs = long.MinValue;

    // 时间轴请求的防御动作（外部意图）：动作 + 失效时刻（帧时间）。
    //
    // **为什么经控制层而不是让命令直接提交意图**：两层只有一个决策者，织入预算、动画锁、
    // 预拉窗口这些边界全压在 resolver 里；命令直接 `NamedCommandResult.Execute` 会绕开它们
    // （那是优先级请求的另一条路，两次提交还会抢同一个织入槽）。这里只记"有人要求下一格交这件"，
    // 由 resolver 在自己的候选域里认领——它认不出（复唱没转好、被玩家禁掉）就自然过期。
    private BardAction _requestedDefensive;
    private long _requestedDefensiveUntilMs = long.MinValue;

    /// <summary>爆发是否被关掉（设置开关或定时抑制任一成立）。</summary>
    public bool BurstBlocked => _burstDisabled || IsSuppressed(_burstSuppressUntilMs, _lastAdvanceMs);

    /// <summary>DoT 维持是否被关掉（设置开关或定时抑制任一成立）。</summary>
    public bool DotBlocked => _dotDisabled || IsSuppressed(_dotSuppressUntilMs, _lastAdvanceMs);

    /// <summary>爆发定时抑制的绝对解禁时刻；没有生效中的抑制时是 <see cref="PlannerClock.UnknownMs"/>。</summary>
    public long BurstSuppressUntilMs =>
        IsSuppressed(_burstSuppressUntilMs, _lastAdvanceMs) ? _burstSuppressUntilMs : PlannerClock.UnknownMs;

    /// <summary>DoT 定时抑制的绝对解禁时刻；没有生效中的抑制时是 <see cref="PlannerClock.UnknownMs"/>。</summary>
    public long DotSuppressUntilMs =>
        IsSuppressed(_dotSuppressUntilMs, _lastAdvanceMs) ? _dotSuppressUntilMs : PlannerClock.UnknownMs;

    /// <summary>爆发定时抑制的起点（按下那一刻）；没有生效中的抑制时是 <see cref="PlannerClock.UnknownMs"/>。</summary>
    public long BurstSuppressStartMs =>
        IsSuppressed(_burstSuppressUntilMs, _lastAdvanceMs) ? _burstSuppressStartMs : PlannerClock.UnknownMs;

    /// <summary>DoT 定时抑制的起点（按下那一刻）；没有生效中的抑制时是 <see cref="PlannerClock.UnknownMs"/>。</summary>
    public long DotSuppressStartMs =>
        IsSuppressed(_dotSuppressUntilMs, _lastAdvanceMs) ? _dotSuppressStartMs : PlannerClock.UnknownMs;

    // "此刻是否在抑制窗口内"：抑制存在且解禁时刻严格晚于 now。
    // 绝对时刻版本**不需要倒数**，于是时间倒退不会让已到期的抑制复活，也不会让它提前消失。
    private static bool IsSuppressed(long untilMs, long nowMs) =>
        PlannerClock.IsKnown(nowMs) && PlannerClock.IsKnown(untilMs) && untilMs > nowMs;

    public ulong BannedActions => _banned;

    /// <summary>
    /// 从设置同步一次：<paramref name="burstDisabled"/>/<paramref name="dotDisabled"/> 是"关闭"语义，
    /// 与开关控件上"启用"的默认值相反，换算只发生在这里。
    /// </summary>
    public void ApplySettings(bool burstDisabled, bool dotDisabled, ulong banned)
    {
        _burstDisabled = burstDisabled;
        _dotDisabled = dotDisabled;
        _banned = banned;
    }

    /// <summary>
    /// 记下当前帧时刻供抑制判定用。**不倒数**：抑制是否有效只由"解禁时刻是否还在未来"决定。
    /// 同一时刻重复调用是 no-op。
    ///
    /// <para>
    /// <b>时间倒退时清掉抑制。</b> 绝对时刻只在"时间单调前进"的世界里等于一个窗口；
    /// 一旦帧时刻倒退（换场、暂停、重载，模拟器/训练器每场从 0 开始），
    /// 那个"4 000 ms 解禁"会重新落回未来，于是一条早已走完的抑制**复活**——
    /// 玩家从没按过第二次。倒退是不可逆的分界：它意味着这一段时间轴结束了，
    /// 上面所有绝对时刻都失去意义，所以一并作废，而不是猜测"它是不是还该生效"。
    /// </para>
    /// </summary>
    public void Advance(long nowMs)
    {
        if (nowMs == _lastAdvanceMs)
            return;

        // 倒退 = 换了一条时间轴：绝对时刻全部作废。
        if (_lastAdvanceMs != long.MinValue && nowMs < _lastAdvanceMs)
            ClearTimedSuppression();

        _lastAdvanceMs = nowMs;
    }

    /// <summary>
    /// 临时关掉爆发 <paramref name="durationMs"/> 毫秒，从 <paramref name="nowMs"/> 起算；
    /// 已有更晚的解禁时刻时保留更晚的那个（玩家连按两次取更长的意愿）。
    /// </summary>
    public void SuppressBurst(long durationMs, long nowMs) =>
        Suppress(ref _burstSuppressUntilMs, ref _burstSuppressStartMs, durationMs, nowMs);

    /// <summary>临时关掉 DoT 维持 <paramref name="durationMs"/> 毫秒。</summary>
    public void SuppressDot(long durationMs, long nowMs) =>
        Suppress(ref _dotSuppressUntilMs, ref _dotSuppressStartMs, durationMs, nowMs);

    // 两个抑制的唯一写入路径：起点与解禁时刻**一起**写，否则窗口的一端会残留上一次的值。
    private static void Suppress(ref long untilField, ref long startField, long durationMs, long nowMs)
    {
        if (durationMs <= 0 || !PlannerClock.IsKnown(nowMs))
            return;

        var until = nowMs + durationMs;
        // 已有更晚的解禁时刻：保留更晚的那个（窗口只增不减），起点也保留更早的那个。
        if (PlannerClock.IsKnown(untilField) && untilField >= until && PlannerClock.IsKnown(startField))
            return;

        untilField = until;
        startField = PlannerClock.IsKnown(startField) && startField <= nowMs ? startField : nowMs;
    }

    /// <summary>清掉定时抑制（保留设置开关、禁用名单与时间轴请求的防御动作）。</summary>
    public void ClearTimedSuppression()
    {
        _burstSuppressUntilMs = long.MinValue;
        _dotSuppressUntilMs = long.MinValue;
        _burstSuppressStartMs = long.MinValue;
        _dotSuppressStartMs = long.MinValue;
    }

    /// <summary>时间轴请求一个防御动作（行吟 / 光阴神的礼赞凯歌等），在 <paramref name="durationMs"/> 内有效。</summary>
    /// <remarks>
    /// 走控制层而不是命令直接提交意图：两层只有一个决策者，织入预算与动画锁都压在 resolver 里，
    /// 旁路提交会跳过它们。这里只记"有人要求下一格交这件"，由 resolver 在自己的候选域里认领。
    /// 同一件动作连按两次取更晚的失效时刻；不同动作后写覆盖先写（时间轴按时刻排布，不会同时发两条）。
    /// </remarks>
    public void RequestDefensive(BardAction action, long durationMs, long nowMs)
    {
        if (durationMs <= 0 || !PlannerClock.IsKnown(nowMs))
            return;

        var until = nowMs + durationMs;
        if (_requestedDefensive == action && PlannerClock.IsKnown(_requestedDefensiveUntilMs)
            && _requestedDefensiveUntilMs >= until)
        {
            return;
        }

        _requestedDefensive = action;
        _requestedDefensiveUntilMs = until;
    }

    /// <summary>时间轴请求的防御动作是否仍在有效期内，是则返回它。</summary>
    /// <remarks>过了有效期不清字段：清理发生在 <see cref="Advance"/> 里，读侧只看"是否还在未来"。</remarks>
    public bool TryTakeRequestedDefensive(long nowMs, out BardAction action)
    {
        if (_requestedDefensiveUntilMs != long.MinValue
            && PlannerClock.IsKnown(nowMs)
            && _requestedDefensiveUntilMs > nowMs)
        {
            action = _requestedDefensive;
            return true;
        }

        action = default;
        return false;
    }

    /// <summary>这个动作是否被手动禁止（禁用名单 + 爆发/DoT 类别开关）。</summary>
    /// <summary>
    /// **规划器约束集的只读视图**：设了它，`IsBlocked` 就同时回答"控制层禁不禁"与"约束层禁不禁"。
    ///
    /// <para>
    /// 为什么约束要挂在这里、而不是让六个候选收集点各加一道检查：真实候选收集有 6 处
    /// （`GreedyCandidates` / `BardCandidateGate` / 两处 `BardRecoveryController` / 两处
    /// `BardAiPlans`），它们全部只问
    /// `control.IsBlocked`。往上加一个并行检查意味着 6 处都要记得加一次，而漏掉一处的症状是
    /// "某个路径绕过了约束"。把约束并进这个既有判据，
    /// 则"绕不过去"是结构性的：任何一条会选动作的路径都必须先问同一个方法。
    /// </para>
    /// <para>
    /// <paramref name="atMs"/> 用 <see cref="Advance"/> 记录的时刻，**与约束集里的窗口同一个时基**。
    /// 写窗口与读窗口必须落在同一个时基上：若写用 `CombatElapsedMs`、读用 `SampledAtMs`，
    /// 真机上两者相差"启动到开怪"的时长，于是按一次热键完全无效。
    /// </para>
    /// </summary>
    public PlanConstraintSet? Constraints { get; set; }

    /// <summary>最近一次 <see cref="Advance"/> 记录的帧时刻；约束判定的时间基准。</summary>
    public long NowMs => _lastAdvanceMs;

    /// <summary>这个动作是否被禁止（禁用名单 + 爆发/DoT 开关 + 规划器约束）。</summary>
    public bool IsBlocked(BardAction action)
    {
        if (IsBlockedBy(action, BurstBlocked, DotBlocked, _banned))
            return true;

        // **时基未知时不判约束层，但也不能静默放行。**
        //
        // `_lastAdvanceMs` 未知时若直接 `return false`，约束层就整段被跳过，
        // 而那在读数上与"没有约束"完全同形。
        //
        // 今天的后果为零（约束的唯一生产者就是控制层，而它的三项都不依赖时基）；
        // 一旦新增约束来源，这条就会变成"倒计时里关掉的技能照样被选中"。
        //
        // 所以修法是**保守方向**：没有 `constraints`（那个来源根本不存在）⇒ 放行；
        // 有 `constraints` 但**时基未知** ⇒ 按被禁处理——"我判不了"不该读成"没问题"。
        if (Constraints is not { } constraints)
            return false;
        if (!PlannerClock.IsKnown(_lastAdvanceMs))
            return true;

        ref readonly var def = ref BardActions.Of(action);
        var kind = (def.Tags & BardActionTag.Gcd) != 0 ? PlanActionKind.Gcd : PlanActionKind.Ogcd;
        return constraints.IsProhibited(_lastAdvanceMs, (int)def.CanonicalId, kind, PlanTargetId.None);
    }

    /// <summary>
    /// 纯判定：给定"爆发/DoT 是否关掉 + 禁用位图"，这个动作现在能不能用。
    /// **训练器与包共用这一条**，两边对"禁用"的理解不可能是两套。
    /// </summary>
    public static bool IsBlockedBy(BardAction action, bool burstBlocked, bool dotBlocked, ulong banned)
    {
        // 爆发射击是唯一的保底填充：禁掉它等于让 GCD lane 没有候选，整场不出手。
        // 所以名单**对它无效**——这是"别把循环关死"的下界，不是偏好。
        if (action != BardAction.BurstShot && (banned & (1UL << (int)action)) != 0)
            return true;

        ref readonly var def = ref BardActions.Of(action);
        if (burstBlocked && (def.Tags & (BardActionTag.BurstBuff | BardActionTag.BurstCooldown)) != 0)
            return true;
        if (dotBlocked && (def.Tags & (BardActionTag.Dot | BardActionTag.DotRefresh)) != 0)
            return true;
        return false;
    }

    /// <summary>把设置里的动作 key 列表翻成位图；不认识的 key 与保底填充按"没写"处理。</summary>
    public static ulong ParseBannedActions(IReadOnlyList<string> keys)
    {
        var mask = 0UL;
        for (var index = 0; index < keys.Count; index++)
        {
            if (!BardActions.TryParseKey(keys[index], out var action))
                continue;
            if (action == BardAction.BurstShot)
                continue;
            mask |= 1UL << (int)action;
        }

        return mask;
    }
}

