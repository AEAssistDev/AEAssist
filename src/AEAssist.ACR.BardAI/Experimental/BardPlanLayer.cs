namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// P4 的 plan 层：四个**谓词机**（爆发 / 刷 DoT / 为队友支援窗口留爆发 / 窗末 DoT clip）加一次仲裁加成。
/// <para>
/// **A8a-3b 起它不再被 <see cref="BardPolicy"/> 实例化**（意图层已删，`PlanMode` 只剩兼容壳）；
/// 本文件与整台谓词机保留到训练器开关清理完，方便对照历史读数。
/// </para>
/// <para>
/// 它只说"我想让哪一类动作现在上"：每个活跃 plan 给自己的意图加
/// <see cref="RequestBias"/> 一点分。**plan 是结构，不是权重段**：强度是常量，不新增参数、
/// 不加状态特征、不读任何权重数组；plan 也**不打 mask**，只改分数。
/// </para>
/// <para>
/// 为什么不用"意图驻留"：设计文档 §23.5 已证伪（十分钟场次 −0.6 %）。这里唯一的计时是契约定下的
/// **退出迟滞**（进入后至少一个 GCD 才允许退出）与 `HoldForPartyBuff` 的 2 秒重进冷却——
/// 前者挂在 plan 上，不是挂在意图上，plan 退出之后第一层立刻可以换相位。
/// </para>
/// <para>
/// 状态只由策略线程读写（与 <see cref="BardControl"/> 同一条纪律）；战斗时刻倒退（观测层重锚、
/// 新一场）时整层作废，否则迟滞会把上一场的进入时刻当成本场的。
/// </para>
/// </summary>
public sealed class BardPlanLayer
{
    /// <summary>
    /// 一个 plan 请求的加成强度（logit 单位）。**常量，不是参数**：权重数组里没有它的槽位，
    /// 训练也不会搜它；取值 1 = "比任何意图偏置（±0.5）都重"，但压得过单条状态权重（±2）。
    /// </summary>
    public const float RequestBias = 1f;

    /// <summary>
    /// 窗末 clip 这一台的加成强度。**比 <see cref="RequestBias"/> 大**：实测窗末 `Burst` 的 logit 领先
    /// `Maintain` 超过 2，1.0 的摆幅（让掉 `Burst` 的 +1、再给 `Maintain` +1）翻不过来。这里给 4 留余量；
    /// 它只在"窗末 + 两条 DoT 不是刚刷的 + GCD 就绪"这一帧生效，不改变其它三台的强度。
    /// </summary>
    public const float WindowDotClipBias = 4f;

    /// <summary>"至少 3 件爆发开关就绪"的门槛（与第一层特征 1 的分子同一口径）。</summary>
    public const int BurstReadyThreshold = 3;

    /// <summary>`HoldForPartyBuff` 的窗口前瞻（毫秒）：还有这么久进队友支援窗口时才值得留爆发。</summary>
    public const long PartyBuffLookaheadMs = 8_000;

    /// <summary>`HoldForPartyBuff` 离开后的重进冷却（毫秒）。</summary>
    public const long HoldReenterDelayMs = 2_000;

    /// <summary>
    /// 迟滞的度量：**一个 GCD**。GCD 复唱是 2 500 ms（世界与真机同一口径），所以"进入后至少一个
    /// GCD 才能退出"就是"进入后 2 500 ms 内不许退出"。按战斗时刻算，不数提交——
    /// 被锁行动跳过的 GCD 槽不该让迟滞永远不满足。
    /// </summary>
    public const long OneGcdMs = 2_500;

    /// <summary>
    /// `WindowDotClip` 的 DoT 余量上限（毫秒）。45 000 是两条 DoT 的满跳时长，减去 <see cref="OneGcdMs"/>
    /// 就是"刚刷过"与"不是刚刷的"的分界：刷完的那一发剩余是 45 000，超过 42 500 说明本窗已经剪过，
    /// 再剪只会白丢剩余跳数。
    /// </summary>
    public const long WindowDotClipCeilingMs = 42_500;

    // 意图数跟着枚举走；plan 的 bias 数组与 `BardIntent` 一一对应。
    private static readonly int IntentCount = Enum.GetValues<BardIntent>().Length;

    // 四台谓词机的状态。**不放进 `BardObservation`**：那是按帧缓存的值对象，这是 rotation 生命期的状态。
    private Machine _burst;
    private Machine _dotRefresh;
    private Machine _holdForPartyBuff;
    private Machine _windowDotClip;

    // 上一次求值用的战斗时刻：倒退 = 重锚/新一场，整层作废。
    private long _lastElapsedMs = long.MinValue;

    private readonly BardValuation _valuation;

    /// <summary>构造。`valuation` 只取 <see cref="BardValuation.DotRefreshWindowMs"/>（不新增口径）。</summary>
    /// <param name="valuation">观测层与第一层共用的那一份估值。</param>
    /// <param name="allowsEntries">
    /// false = 仲裁器在位但**任何 plan 都不许进入**（`BardPlanMode.Idle` 的零回退探针）。
    /// </param>
    public BardPlanLayer(BardValuation valuation, bool allowsEntries = true)
    {
        _valuation = valuation;
        AllowsEntries = allowsEntries;
    }

    /// <summary>这一层允不允许 plan 进入。false 时 <see cref="Update"/> 恒返回 0。</summary>
    public bool AllowsEntries { get; }

    /// <summary>最近一次求值里活跃的 plan 个数（诊断用）。</summary>
    public int ActiveCount { get; private set; }

    /// <summary>某个 plan 此刻是否活跃。</summary>
    public bool IsActive(BardPlanId id) => id switch
    {
        BardPlanId.Burst => _burst.Active,
        BardPlanId.DotRefresh => _dotRefresh.Active,
        _ => _holdForPartyBuff.Active,
    };

    /// <summary>累计"clip 活跃"的帧数（诊断用，`Reset()` 归零）。</summary>
    public long WindowDotClipFrames { get; private set; }

    /// <summary>
    /// 累计"因为 clip 活跃而没给 `Burst` 加这一次加成"的帧数（诊断用，`Reset()` 归零）。
    /// 互斥的读数就是它：猛者窗内 `Burst` 必活跃，两台各加 1.0 等于都没加（相对顺序不变，第一层不会翻）。
    /// </summary>
    public long SuppressedBurstFrames { get; private set; }

    /// <summary>清空四台谓词机（`BardPolicy.Reset()` 与战斗时刻倒退都走这里）。累计读数一起归零。</summary>
    public void Reset()
    {
        _burst = default;
        _dotRefresh = default;
        _holdForPartyBuff = default;
        _windowDotClip = default;
        _lastElapsedMs = long.MinValue;
        ActiveCount = 0;
        WindowDotClipFrames = 0;
        SuppressedBurstFrames = 0;
    }

    /// <summary>
    /// 推进一帧：把 <paramref name="bias"/> 写成四个意图的加成（长度必须覆盖全部意图），
    /// 返回活跃 plan 个数。
    /// </summary>
    /// <param name="input">这一帧的已有事实。</param>
    /// <param name="bias">输出：逐意图加成，先清零再累加。</param>
    /// <param name="enabled">
    /// 这一帧参与求值的谓词（默认 <see cref="BardPlanPredicate.All"/>，既有调用方逐位不变）。
    /// 被禁用的那一台不推进、不加 bias、不计入 <see cref="ActiveCount"/>；`WindowDotClip` 对 `Burst`
    /// 的那次抑制只在**两者都启用**时才有意义（只开 clip 时它不扣 `Burst` 的分，也不增长
    /// <see cref="SuppressedBurstFrames"/>）。
    /// </param>
    public int Update(
        in BardPlanInput input,
        Span<float> bias,
        BardPlanPredicate enabled = BardPlanPredicate.All)
    {
        if (bias.Length < IntentCount)
            throw new ArgumentException($"Plan bias needs {IntentCount} slots.", nameof(bias));
        bias[..IntentCount].Clear();

        // 战斗时刻倒退 = 观测层重锚（倒计时/进战斗/新一场）：迟滞的"进入时刻"属于上一场，必须作废。
        if (input.ElapsedMs < _lastElapsedMs)
            Reset();
        _lastElapsedMs = input.ElapsedMs;

        if (!AllowsEntries)
        {
            ActiveCount = 0;
            return 0;
        }

        var burstEnabled = (enabled & BardPlanPredicate.Burst) != 0;
        var dotRefreshEnabled = (enabled & BardPlanPredicate.DotRefresh) != 0;
        var holdEnabled = (enabled & BardPlanPredicate.HoldForPartyBuff) != 0;
        var windowDotClipEnabled = (enabled & BardPlanPredicate.WindowDotClip) != 0;

        // 禁用的那一台整台作废：不推进，也不保留上一帧的活跃状态（诊断读的是本帧掩码，不是历史）。
        if (!burstEnabled)
            _burst = default;
        if (!dotRefreshEnabled)
            _dotRefresh = default;
        if (!holdEnabled)
            _holdForPartyBuff = default;
        if (!windowDotClipEnabled)
            _windowDotClip = default;

        var active = 0;

        // 窗末 DoT clip 先求值：它对 `Burst` 的那一次**显式抑制**必须在这条加成写下去之前就知道。
        // 互斥不是新机制——`Burst` 在猛者窗内恒活跃（`BurstEnter` 含 `|| BurstWindowOpen`），两台各加 1.0
        // 等于两台都没加：两个意图的相对顺序不变，第一层永远不会因为 clip 改判。所以 clip 活跃的帧上
        // `Burst` 这一次加成让给 `Maintain`；**不扣分、不打 mask**，与"plan 只加分"的契约一致。
        // 只开 clip（`Burst` 关闭）时那一次让分没有对象，照旧不算抑制。
        var windowDotClip = windowDotClipEnabled
            && Advance(
                ref _windowDotClip,
                WindowDotClipEnter(in input),
                WindowDotClipExit(in input),
                input.ElapsedMs,
                reenterDelayMs: 0);

        if (burstEnabled
            && Advance(ref _burst, BurstEnter(in input), BurstExit(in input), input.ElapsedMs, reenterDelayMs: 0))
        {
            active++;
            if (windowDotClip)
                SuppressedBurstFrames++;
            else
                AddBias(BardIntent.Burst, bias);
        }

        if (dotRefreshEnabled
            && Advance(ref _dotRefresh, DotRefreshEnter(in input), DotRefreshExit(in input), input.ElapsedMs, reenterDelayMs: 0))
        {
            active++;
            AddBias(BardIntent.Maintain, bias);
        }

        if (holdEnabled
            && Advance(
                ref _holdForPartyBuff,
                HoldEnter(in input),
                HoldExit(in input),
                input.ElapsedMs,
                HoldReenterDelayMs))
        {
            active++;
            AddBias(BardIntent.Filler, bias);
        }

        if (windowDotClip)
        {
            active++;
            WindowDotClipFrames++;
            // 强度用这台专属的 `WindowDotClipBias`（4）：窗末 `Burst` 的 logit 领先超过 2，1.0 翻不过来。
            AddBias(BardIntent.Maintain, bias, WindowDotClipBias);
        }

        ActiveCount = active;
        return active;
    }

    // ── 进入 / 退出谓词（契约表逐行照抄，见 `src/AEAssist.ACR.BardAI/AGENTS.md` §2） ─────────

    // 爆发：至少三件开关就绪 **或** 爆发窗已开。
    private static bool BurstEnter(in BardPlanInput input) =>
        input.BurstSwitchesReady >= BurstReadyThreshold || input.BurstWindowOpen;

    // 爆发：窗结束 **且** 没有就绪开关。窗外还留着就绪开关时不退——那正是"下一套已经攒好"的样子。
    private static bool BurstExit(in BardPlanInput input) =>
        !input.BurstWindowOpen && input.BurstSwitchesReady == 0;

    // 刷 DoT：任一条进了刷新窗口（缺失记 0，也满足）且目标可攻击。
    private bool DotRefreshEnter(in BardPlanInput input) =>
        input.TargetAttackable && input.MinDotRemainingMs <= _valuation.DotRefreshWindowMs;

    // 刷 DoT：两条都还在窗口之外。
    private bool DotRefreshExit(in BardPlanInput input) =>
        input.MinDotRemainingMs > _valuation.DotRefreshWindowMs;

    // 留爆发：窗口临近、还没进窗口、且手上真的有一件爆发送得出去。
    private static bool HoldEnter(in BardPlanInput input) =>
        !input.PartyBuffActive
        && input.NextPartyBuffMs <= PartyBuffLookaheadMs
        && input.BurstSwitchesReady >= 1;

    // 留爆发：进了窗口（目的达到）**或** 窗口错过（`NextPartyBuffMs` 跳回窗口之外而 `PartyBuffActive`
    // 从未为真——比如被机制锁住、或采样跨过了整个窗口）。两种都不该继续压着爆发。
    private static bool HoldExit(in BardPlanInput input) =>
        input.PartyBuffActive || input.NextPartyBuffMs > PartyBuffLookaheadMs;

    // 窗末 clip：窗内只剩最后一发 GCD（`RagingRemainingMs <= OneGcdMs`）、两条 DoT 都在且**不是刚刷的**
    //（剩余 <= 42 500），并且这一发 GCD 真的能打。语义一句话：**窗末那一发如果 DoT 不是刚刷的，
    // 就把它换成 `iron-jaws`，用猛者快照覆盖接下来 45 s。** 提前刷会白丢现有跳数，所以只在窗末做。
    private static bool WindowDotClipEnter(in BardPlanInput input) =>
        input.RagingRemainingMs > 0
        && input.RagingRemainingMs <= OneGcdMs
        && input.CausticRemainingMs > 0
        && input.StormRemainingMs > 0
        && ShortestDotRemainingMs(in input) <= WindowDotClipCeilingMs
        && input.GcdRemainingMs <= 0;

    // 窗末 clip 的退出：窗关了、某条 DoT 掉了、或者已经刷过（剩余又回到 45 000 那边）。
    private static bool WindowDotClipExit(in BardPlanInput input) =>
        input.RagingRemainingMs <= 0
        || input.CausticRemainingMs <= 0
        || input.StormRemainingMs <= 0
        || ShortestDotRemainingMs(in input) > WindowDotClipCeilingMs;

    private static long ShortestDotRemainingMs(in BardPlanInput input) =>
        Math.Min(input.CausticRemainingMs, input.StormRemainingMs);

    // ── 状态机 ────────────────────────────────────────────────────

    // 一个谓词机的全部状态。**迟滞只做"退出要等"**，从不推迟进入：谓词一旦满足就立刻在，
    // 与"驻留/承诺"试图做的事正好相反（§23.5）。
    private struct Machine
    {
        public bool Active;

        // 进入时刻（战斗时刻）：退出迟滞的起点。
        public long EnteredAtMs;

        // 最早可以再进入的时刻（只有 `HoldForPartyBuff` 会把它推到未来）。
        public long BlockedUntilMs;
    }

    // 返回这一帧结束后的活跃状态。
    private static bool Advance(
        ref Machine machine,
        bool enter,
        bool exit,
        long nowMs,
        long reenterDelayMs)
    {
        if (!machine.Active)
        {
            if (nowMs < machine.BlockedUntilMs)
                return false;
            if (!enter)
                return false;
            machine.Active = true;
            machine.EnteredAtMs = nowMs;
            return true;
        }

        if (!exit)
            return true;
        // 迟滞：刚进来的那一个 GCD 里不许退出（谓词抖动不该让 plan 每帧进出）。
        if (nowMs - machine.EnteredAtMs < OneGcdMs)
            return true;
        machine.Active = false;
        machine.BlockedUntilMs = nowMs + reenterDelayMs;
        return false;
    }

    // plan 的加成是常量：没有权重数组可读，也就不存在"负号让 plan 扣分"。
    // **不能反过来扣分**：扣分就是"把 plan 变回 mask"，而契约只允许 plan 加分。
    private static void AddBias(BardIntent intent, Span<float> bias) =>
        AddBias(intent, bias, RequestBias);

    // 带强度的版本：只有窗末 clip 用（它需要压过第一层里 `Burst` 的领先），其它三台仍走 1.0。
    private static void AddBias(BardIntent intent, Span<float> bias, float magnitude) =>
        bias[(int)intent] += magnitude;
}










