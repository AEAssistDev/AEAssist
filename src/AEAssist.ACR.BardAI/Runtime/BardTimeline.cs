using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 外部时间轴（玩家/插件提供的战斗数据）：若干限制窗口 + 一个可选的"这场大概多长"估计。
/// **它不改变策略能看到的事实，只改变策略知道的事实**：窗口里的动作仍然由世界决定能不能放。
/// 时间轴让规划看到不可选中窗与将来的事件，让 DoT 估值终点按战斗结束收紧。它**不参与任何 mask**：要不要现在交爆发由估值决定。
/// 没有时间轴（<see cref="Empty"/>）时这些特征全 0、开窗只看固定队友相位、估值终点不按战斗结束收紧，策略退化成反应式。
/// **时基**：窗口的 t=0 是战斗开始。查询时刻一律走 <see cref="NowMs"/>（优先
/// `BardState.TimelineElapsedMs`，没有这条事实才退回 `ElapsedMs`）；没有时间轴时 `NowMs` 故意退回
/// `ElapsedMs`，让无轴路径逐位不变。
/// 目标表与 DoT 黑名单是**声明**（`TimelineTarget` / data id），绑定 live actor、估计每个目标的剩余寿命
/// 由观测层完成（`BardObservation`）；本类型只回答"时间轴说有哪些目标、哪些 data id 不可上 DoT"。
/// 查询按战斗时刻线性扫描（窗口是个位数，每帧最多两条 lane 各扫一次，不值得为它建索引）；
/// 时间轴倒退（换了一场战斗）天然安全：所有查询都是无状态的。
/// </summary>
public sealed class BardTimeline
{
    private readonly BardTimelineWindow[] _windows;
    private readonly TimelineTarget[] _targets;
    private readonly uint[] _dotBlacklist;
    private readonly TimelineBurstWindow[] _burstWindows;

    /// <summary>没有时间轴。**这是默认值**，也是"时间轴缺席时退回什么"的答案：什么都不知道。</summary>
    public static BardTimeline Empty { get; } = new([], null);

    /// <summary>构造。<paramref name="fightEndMs"/> 是**估计**（不知道就传 null，不要编一个真值）。</summary>
    /// <param name="burstWindows">
    /// 音量轴声明的爆发时段（`schedule.burstWindows`）。**空 = 没有声明**，
    /// 于是开关层退回"按开关状态自己判断"（见 <see cref="BurstAllowanceAt"/>）。
    /// </param>
    public BardTimeline(
        IReadOnlyList<BardTimelineWindow> windows,
        long? fightEndMs = null,
        IReadOnlyList<TimelineTarget>? targets = null,
        IReadOnlyList<uint>? dotBlacklist = null,
        IReadOnlyList<TimelineBurstWindow>? burstWindows = null)
    {
        ArgumentNullException.ThrowIfNull(windows);
        _windows = new BardTimelineWindow[windows.Count];
        for (var index = 0; index < windows.Count; index++)
            _windows[index] = windows[index];

        if (targets is null)
        {
            _targets = [];
        }
        else
        {
            _targets = new TimelineTarget[targets.Count];
            for (var index = 0; index < _targets.Length; index++)
                _targets[index] = targets[index];
        }

        if (dotBlacklist is null)
        {
            _dotBlacklist = [];
        }
        else
        {
            _dotBlacklist = new uint[dotBlacklist.Count];
            for (var index = 0; index < _dotBlacklist.Length; index++)
                _dotBlacklist[index] = dotBlacklist[index];
        }

        if (burstWindows is null)
        {
            _burstWindows = [];
        }
        else
        {
            _burstWindows = new TimelineBurstWindow[burstWindows.Count];
            for (var index = 0; index < _burstWindows.Length; index++)
                _burstWindows[index] = burstWindows[index];
        }

        FightEndMs = fightEndMs;
    }

    /// <summary>窗口表（按构造顺序；查询不要求有序）。</summary>
    public IReadOnlyList<BardTimelineWindow> Windows => _windows;

    /// <summary>时间轴目标表（按声明顺序；空 = 没有目标表，策略只看当前目标）。</summary>
    public IReadOnlyList<TimelineTarget> Targets => _targets;

    /// <summary>无法被施加 DoT 的 data id（声明顺序）。</summary>
    public IReadOnlyList<uint> DotBlacklist => _dotBlacklist;

    /// <summary>这个 data id 是否在 DoT 黑名单上。**只认时间轴声明，不猜。**</summary>
    public bool IsDotBlacklisted(uint dataId)
    {
        for (var index = 0; index < _dotBlacklist.Length; index++)
        {
            if (_dotBlacklist[index] == dataId)
                return true;
        }

        return false;
    }

    /// <summary>这份时间轴上有没有窗口（空 = 只可能提供"还能打多久"或目标表）。</summary>
    public bool IsEmpty => _windows.Length == 0;

    /// <summary>这份时间轴有没有任何可用事实（窗口、总长、目标表或黑名单）。</summary>
    public bool HasFacts => _windows.Length > 0
                            || FightEndMs is not null
                            || _targets.Length > 0
                            || _dotBlacklist.Length > 0
                            || _burstWindows.Length > 0;

    /// <summary>时间轴声明的音量轴爆发时段（按声明顺序；空 = 没有声明）。</summary>
    public IReadOnlyList<TimelineBurstWindow> BurstWindows => _burstWindows;

    /// <summary>
    /// 这一时刻**时间轴有没有要求**开/关爆发：`true` = 要求开、`false` = 要求关、
    /// `null` = 时间轴没说话（见下方的判据说明）。
    ///
    /// <para>
    /// <b>这条声明的语义。</b> `schedule.burstWindows` 是轴文件的 schema v2 字段：
    /// 训练器的决策分层（`DecisionStrata`）拿它做统计，策略侧用它收放开关层。
    /// 不读它时，"0s/150s 进、30s/180s 退"这种场景在 ACR 里没有落点，
    /// 开关层只能靠"哪个开关转好了"猜——那是复唱表，不是场景事实。
    /// </para>
    /// <para>
    /// <b>判据。</b>
    /// ① 没有声明（<see cref="BurstWindows"/> 为空）⇒ `null`，调用方退回既有判据，逐位不变。
    /// ② 命中 `Forbidden` 时段 ⇒ `false`。它**压过** `Allowed`：两者重叠时，
    ///    "这段时间不许开"是更硬的一条，写轴的人用它表达"这里在演出/机制里"。
    /// ③ 命中 `Allowed` 时段 ⇒ `true`。
    /// ④ 声明了但没有一条命中 ⇒ **看这份声明是正列表还是负列表**：
    ///    只写了 `Allowed`（正列表："爆发就在这几段") ⇒ `false`，窗外不许开；
    ///    只写了 `Forbidden`（负列表："除了这几段哪都行"）⇒ `null`，退回既有判据。
    /// </para>
    /// <para>
    /// <b>为什么第 ④ 条要分正负。</b> 只看"命中没命中"有两种错法：
    /// 一律返回 `null` 时，轴**只能加上许可、不能收回许可**——`Allowed` 声明"127 秒开爆发"
    /// 并不能阻止策略在 60 秒自己开一轮，于是"0s/150s 进、30s/180s 退"里的"退"根本执行不了；
    /// 一律返回 `false` 时，只写了几段 `Forbidden` 的轴会把整场锁成不许开爆发，
    /// 而读数上看起来像"策略变笨了"——判据生效范围写错，症状出现在别处。
    /// 正负列表把两件事分开：写 `Allowed` 的人是在**点名**爆发时段，写 `Forbidden` 的人是在**排除**。
    /// </para>
    /// <para>
    /// 两个边界都按半开区间 `[StartMs, EndMs)` 判，与 <see cref="IsInside"/> 同口径。
    /// 声明了 `Allowed` 时它会**收紧**开关层，所以轴文件里写它之前先确认那几段确实是爆发时段。
    /// </para>
    /// </summary>
    /// <param name="nowMs">战斗毫秒。</param>
    public bool? BurstAllowanceAt(long nowMs)
    {
        if (_burstWindows.Length == 0)
            return null;

        var allowed = false;
        var hasAllowed = false;
        for (var index = 0; index < _burstWindows.Length; index++)
        {
            ref readonly var window = ref _burstWindows[index];
            if (window.Mode == TimelineBurstMode.Allowed)
                hasAllowed = true;
            if (nowMs < window.StartMs || nowMs >= window.EndMs)
                continue;
            if (window.Mode == TimelineBurstMode.Forbidden)
                return false;
            allowed = true;
        }

        if (allowed)
            return true;

        // 正列表（写了 Allowed）⇒ 窗外不许；负列表（只写了 Forbidden）⇒ 窗外未知。
        return hasAllowed ? false : null;
    }

    /// <summary>
    /// 时间轴查询用的当前时刻（战斗毫秒）。
    /// 有时间轴时优先 `TimelineElapsedMs`（战斗开始起算），没有这条事实才退回 `ElapsedMs`；
    /// **没有时间轴时故意退回 `ElapsedMs`**——这是"不接线时逐位不变"的入口，不要把这里改成无条件
    /// 读 `TimelineElapsedMs`。
    /// </summary>
    public long NowMs(in BardState state)
    {
        if (!HasFacts)
            return state.ElapsedMs;
        return state.TimelineElapsedMs ?? state.ElapsedMs;
    }

    /// <summary>预计的整场时长（战斗毫秒）；null = 不知道。**估计，不是真值**。</summary>
    public long? FightEndMs { get; }

    /// <summary>这一时刻是不是落在某一类窗口里。</summary>
    public bool IsInside(long nowMs, BardTimelineFlags mask)
    {
        for (var index = 0; index < _windows.Length; index++)
        {
            ref readonly var window = ref _windows[index];
            if ((window.Flags & mask) == 0)
                continue;
            if (nowMs >= window.StartMs && nowMs < window.EndMs)
                return true;
        }

        return false;
    }
}

