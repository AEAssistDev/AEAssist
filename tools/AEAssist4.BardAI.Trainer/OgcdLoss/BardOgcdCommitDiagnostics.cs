using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

// 本文件整体从发布包迁入训练器（T3，2026-10-25）：包内只留接缝 `IBardOgcdCommitObserver`
// 与一个恒 null 的挂点，生产不再分配 4 张逐动作表；`ogcd-loss` 在这里挂自己的实现读报告。
// 记账口径、周期边界、pending 计划与四个计数的语义一个字未改。

/// <summary>
/// `SecondOgcd` 的落点桶（报告口径）：前四个是用户点名的动作，`Other` 兜住其余 oGCD。
/// **`refulgent-arrow` 是 GCD**：两发 oGCD 只从 `BardActionTag.Ogcd` 里选，所以这个桶正常恒为 0
/// （保留它是为了报告形状稳定，也为了万一有人把 GCD 误写进第二发时能当场看见）。
/// </summary>
internal enum BardOgcdCommitBucket : byte
{
    HeartbreakShot = 0,
    RainOfDeath = 1,
    Sidewinder = 2,
    /// <summary>辉煌箭（**GCD**；结构上不会成为 `SecondOgcd`，桶恒 0）。</summary>
    RefulgentArrow = 3,
    Other = 4,
}

/// <summary>
/// 一组 `SecondOgcd` 结果计数（`Planned = Recovered + Replaced + Lost`）。比率在没有计划时记 0，
/// 不写 NaN——报告里的 0 表示"这一桶没有计划"，不是"全都丢了"。
/// </summary>
internal readonly record struct BardOgcdCommitStats(
    int Planned,
    int Recovered,
    int Replaced,
    int Lost)
{
    public double RecoveredRate => Planned == 0 ? 0d : (double)Recovered / Planned;

    public double ReplacedRate => Planned == 0 ? 0d : (double)Replaced / Planned;

    public double LostRate => Planned == 0 ? 0d : (double)Lost / Planned;
}

/// <summary>
/// 一个 GCD 周期第一发 oGCD 之后**还剩几个物理插槽**的读数。它只回答"这个周期到底容不容得下第二发"：
/// `WithoutSecondSlot` 占多数时，`SecondOgcd` 的丢失是执行容量与 `OgcdPerSlot = 2` 不匹配，不是缺消费者。
/// </summary>
internal readonly record struct BardOgcdSlotAvailability(
    int CyclesWithFirstSubmission,
    int WithSecondSlot,
    int WithoutSecondSlot,
    int PlannedWithoutSecondSlot,
    int DamagePlannedWithoutSecondSlot)
{
    public double SecondSlotRate =>
        CyclesWithFirstSubmission == 0 ? 0d : (double)WithSecondSlot / CyclesWithFirstSubmission;

    public double PlannedWithoutSecondSlotRate =>
        CyclesWithFirstSubmission == 0 ? 0d : (double)PlannedWithoutSecondSlot / CyclesWithFirstSubmission;
}

/// <summary>一个桶的读数（桶的键是稳定的报告文本，例如 `rain-of-death`）。</summary>
internal readonly record struct BardOgcdCommitBucketReport(
    BardOgcdCommitBucket Bucket,
    string Key,
    BardOgcdCommitStats Stats);

/// <summary>一个动作作为"计划第二发"时的读数（`Other` 桶的细分靠它）。</summary>
internal readonly record struct BardOgcdCommitActionReport(
    BardAction Action,
    string Key,
    BardOgcdCommitStats Stats);

/// <summary>
/// **只读**的 `SecondOgcd` 提交报告。每次读都按当时的计数器生成一份新快照；不参与决策、不写回策略。
/// `Planned` / `Recovered` / `Replaced` / `Lost` 的计数点见 <see cref="BardOgcdCommitDiagnostics"/>。
/// </summary>
internal sealed class BardOgcdCommitReport
{
    public required BardOgcdCommitStats Total { get; init; }

    /// <summary>
    /// **headline 口径**：计划第二发是伤害 oGCD（碎心箭 / 死亡箭雨 / 侧风诱导箭 / 九天连箭 / 完美音调）
    /// 的那部分。`utility` 是其余（歌、爆发开关、防御与治疗）。
    /// </summary>
    public required BardOgcdCommitStats Damage { get; init; }

    public required BardOgcdCommitStats Utility { get; init; }

    public required BardOgcdSlotAvailability Slots { get; init; }

    public required int Cycles { get; init; }

    /// <summary>
    /// 读报告时仍在进行中的周期里是否有一份有效计划。它已经计入 <see cref="Total"/>：一场推演在周期
    /// 中间结束时，最后一份计划不该凭空消失。
    /// </summary>
    public required bool InFlight { get; init; }

    public required IReadOnlyList<BardOgcdCommitBucketReport> Buckets { get; init; }

    public required IReadOnlyList<BardOgcdCommitActionReport> Actions { get; init; }

    public bool IsEmpty => Total.Planned == 0;
}

/// <summary>
/// **只读测量**：`BardSequenceSearch` 计划出的 `SecondOgcd`，在同一 GCD 周期里到底有没有被提交。
/// 它回答计划 §2.2 的问题——不是"宿主插不了第二发"，而是"第二发没有消费者，下一帧要重新决策"。
/// 本类只记账，**不改任何决策/分数/随机性/分配布局**：缓冲在构造时一次性开好，每帧只做几次整数比较与写。
/// 周期口径：`BardState.GcdRemainingMs` 的**上升沿**算新周期（起手 plan 的 GCD 走宿主，但上升沿照样出现）。
/// 计划归属：GCD 就绪那一帧的决策属于**接下来**的周期，先挂成 pending；周期中段只在"还没有计划"时记录
/// 第一条，后续重规划不覆盖——`Planned` 数的是周期，不是决策次数。提交口径：`ResolveOgcd` 返回动作时记
/// 一次（宿主每帧至多一次提交；重复同一动作对状态机幂等）；计划里的第一发不算"别的 oGCD"。
/// </summary>
internal sealed class BardOgcdCommitDiagnostics : IBardOgcdCommitObserver
{
    // 新周期的判据：GCD 剩余从 ≤0 跳回复唱满格，跨度远大于这个阈值。取 500ms 是为了滤掉
    // 同一帧两次求值、浮点取整与"排队窗口里还剩几百毫秒"的抖动；真实 GCD 至少 2000ms。
    private const long RiseThresholdMs = 500;

    private readonly int[] _planned = new int[BardActions.Count];
    private readonly int[] _recovered = new int[BardActions.Count];
    private readonly int[] _replaced = new int[BardActions.Count];
    private readonly int[] _lost = new int[BardActions.Count];

    // 周期边界。`_hasCycle` 为 false 时第一帧只记水位（起手前可能已经在中段）。
    private bool _hasCycle;
    private long _lastGcdRemainingMs;
    private int _cycles;

    private bool _hasPlan;
    private BardAction _planFirst;
    private BardAction _planSecond;
    private bool _sawSecond;
    private bool _sawUnexpected;

    private bool _hasPendingPlan;
    private BardAction _pendingFirst;
    private BardAction _pendingSecond;

    // `ResolveOgcd` 一帧可能被问两次（训练器每步求值两次），按帧时刻去重。
    private long _lastSubmitAtMs = long.MinValue;

    // 执行容量读数：每个周期**第一发 oGCD 之后**的剩余插槽（`RemainingWeaveCapacity`）。
    // `_cycleCapacityAfterFirst`：-1 = 还没采样；0 = 本周期只剩一发；>0 = 还能再插。
    private bool _cycleFirstSubmitRecorded;
    private long _cycleFirstSubmitAtMs;
    private bool _awaitingCapacityAfterFirst;
    private int _cycleCapacityAfterFirst = -1;
    private int _slotCycles;
    private int _slotWithSecond;
    private int _slotWithoutSecond;
    private int _plannedWithoutSecondSlot;
    private int _damagePlannedWithoutSecondSlot;

    /// <summary>清空全部读数（`BardPolicy.Reset()` 调用；换一场/重开从 0 开始）。</summary>
    public void Reset()
    {
        Array.Clear(_planned);
        Array.Clear(_recovered);
        Array.Clear(_replaced);
        Array.Clear(_lost);
        _hasCycle = false;
        _lastGcdRemainingMs = 0;
        _cycles = 0;
        _hasPlan = false;
        _planFirst = default;
        _planSecond = default;
        _sawSecond = false;
        _sawUnexpected = false;
        _hasPendingPlan = false;
        _pendingFirst = default;
        _pendingSecond = default;
        _lastSubmitAtMs = long.MinValue;
        _cycleFirstSubmitRecorded = false;
        _cycleFirstSubmitAtMs = 0;
        _awaitingCapacityAfterFirst = false;
        _cycleCapacityAfterFirst = -1;
        _slotCycles = 0;
        _slotWithSecond = 0;
        _slotWithoutSecond = 0;
        _plannedWithoutSecondSlot = 0;
        _damagePlannedWithoutSecondSlot = 0;
    }

    /// <summary>每帧一次周期观察（在 `EnsureSequenceDecision` 的缓存命中检查之后调用）。上升沿 = 新周期。</summary>
    public void ObserveCycle(in BardState state)
    {
        var remaining = state.GcdRemainingMs;
        if (!_hasCycle)
        {
            _hasCycle = true;
            _lastGcdRemainingMs = remaining;
            return;
        }

        var raised = false;
        if (remaining > _lastGcdRemainingMs + RiseThresholdMs)
        {
            CloseCycle();
            AdoptPendingPlan();
            _cycles++;
            raised = true;
        }

        // 第一发之后的**下一帧**采样剩余插槽。这一帧的窗口还没被本帧动作改写，正好是"第一发已经
        // 占掉一个槽之后"的事实。上升沿那帧是新周期，不拿来给上一周期采样。
        if (!raised
            && _awaitingCapacityAfterFirst
            && state.NowMs > _cycleFirstSubmitAtMs)
        {
            var capacity = state.RemainingWeaveCapacity;
            _cycleCapacityAfterFirst = capacity;
            _slotCycles++;
            if (capacity > 0)
                _slotWithSecond++;
            else
                _slotWithoutSecond++;
            _awaitingCapacityAfterFirst = false;
        }

        _lastGcdRemainingMs = remaining;
    }

    /// <summary>
    /// 记录这一帧的搜索决策：`SecondOgcd != null` 才有计划；`Gcd != null` 的决策属于即将开始的周期（pending）。
    /// </summary>
    public void NotePlan(in BardSequenceDecision decision, in BardState state)
    {
        // 只有**两发都在**的计划才是"第二发有计划"：缺第一发的决策没有承诺可言，
        // 也不能拿第二发顶成第一发（那会把之后真正交出的第二发误判成第一发而放过）。
        if (decision.FirstOgcd is not { } first || decision.SecondOgcd is not { } second)
        {
            // 新槽的决策明确没有完整计划：取消 pending，免得上一帧的计划被带进下一周期。
            if (decision.Gcd is not null)
                _hasPendingPlan = false;
            return;
        }

        if (decision.Gcd is not null)
        {
            _hasPendingPlan = true;
            _pendingFirst = first;
            _pendingSecond = second;
            return;
        }

        // 周期中段：第一份计划说了算。后续重规划是"第一发打掉之后重新排"，不改变被测的那一槽。
        if (_hasPlan)
            return;
        BeginPlan(first, second);
    }

    /// <summary>
    /// 记一次提交。按帧时刻去重（同帧两次求值拿到同一个 `SampledAtMs`）；重复返回同一动作是幂等的。
    /// </summary>
    public void NoteSubmit(BardAction action, in BardState state)
    {
        if (state.NowMs == _lastSubmitAtMs)
            return;
        _lastSubmitAtMs = state.NowMs;

        // 执行容量读数：不管这一周期有没有计划，第一发之后的剩余插槽都要数（这是判断
        // "第二发是丢在承诺上还是丢在物理容量上"的分母）。
        if (!_cycleFirstSubmitRecorded)
        {
            _cycleFirstSubmitRecorded = true;
            _cycleFirstSubmitAtMs = state.NowMs;
            _awaitingCapacityAfterFirst = true;
        }

        if (!_hasPlan)
            return;

        if (action == _planSecond)
        {
            _sawSecond = true;
            return;
        }

        // 计划里的第一发是"被计划过的"，不算别的 oGCD。
        if (action == _planFirst)
            return;
        _sawUnexpected = true;
    }

    /// <summary>按当前计数生成只读快照（含仍在进行中的那一周期，不修改内部状态）。</summary>
    public BardOgcdCommitReport BuildReport()
    {
        // 在途周期只在报告里结算，不回写：读者可能随时来读，读一次不能改变下一次读数。
        var total = new int[4];
        for (var index = 0; index < BardActions.Count; index++)
        {
            total[0] += _planned[index];
            total[1] += _recovered[index];
            total[2] += _replaced[index];
            total[3] += _lost[index];
        }

        var inFlight = _hasPlan;
        if (inFlight)
        {
            total[0]++;
            total[1 + OutcomeKind()]++;
        }

        // 桶按固定顺序汇总；动作列表只列有计划的动作。
        var buckets = new BardOgcdCommitBucketReport[5];
        for (var bucket = 0; bucket < buckets.Length; bucket++)
        {
            var stats = SumBucket((BardOgcdCommitBucket)bucket);
            buckets[bucket] = new BardOgcdCommitBucketReport(
                (BardOgcdCommitBucket)bucket, BucketKey((BardOgcdCommitBucket)bucket), stats);
        }

        var actions = new List<BardOgcdCommitActionReport>(8);
        for (var index = 0; index < BardActions.Count; index++)
        {
            if (_planned[index] == 0)
                continue;
            actions.Add(new BardOgcdCommitActionReport(
                (BardAction)index, BardActions.Of((BardAction)index).Key.Value,
                new BardOgcdCommitStats(_planned[index], _recovered[index], _replaced[index], _lost[index])));
        }

        var totalStats = new BardOgcdCommitStats(total[0], total[1], total[2], total[3]);
        // headline 只看伤害 oGCD；utility = Total − Damage（歌/爆发开关/防御/治疗）。
        var damage = SumClass(damage: true);
        var utility = new BardOgcdCommitStats(
            totalStats.Planned - damage.Planned,
            totalStats.Recovered - damage.Recovered,
            totalStats.Replaced - damage.Replaced,
            totalStats.Lost - damage.Lost);

        return new BardOgcdCommitReport
        {
            Total = totalStats,
            Damage = damage,
            Utility = utility,
            Slots = new BardOgcdSlotAvailability(
                _slotCycles, _slotWithSecond, _slotWithoutSecond,
                _plannedWithoutSecondSlot, _damagePlannedWithoutSecondSlot),
            Cycles = _cycles,
            InFlight = inFlight,
            Buckets = buckets,
            Actions = actions,
        };
    }

    private void BeginPlan(BardAction first, BardAction second)
    {
        _hasPlan = true;
        _planFirst = first;
        _planSecond = second;
        _sawSecond = false;
        _sawUnexpected = false;
    }

    // 上升沿：把 pending 计划落到新周期；没有 pending 就等周期中段的第一份计划。
    private void AdoptPendingPlan()
    {
        if (_hasPendingPlan)
            BeginPlan(_pendingFirst, _pendingSecond);
        _hasPendingPlan = false;
    }

    // 周期结束：结算成 Recovered / Replaced / Lost 之一，写进计划第二发的桶；
    // 同时结算"有计划但第一发之后没有插槽"的容量读数。
    private void CloseCycle()
    {
        if (_hasPlan)
        {
            var index = (int)_planSecond;
            _planned[index]++;
            switch (OutcomeKind())
            {
                case 0:
                    _recovered[index]++;
                    break;
                case 1:
                    _replaced[index]++;
                    break;
                default:
                    _lost[index]++;
                    break;
            }

            if (_cycleCapacityAfterFirst == 0)
            {
                _plannedWithoutSecondSlot++;
                if (IsDamageOgcd(_planSecond))
                    _damagePlannedWithoutSecondSlot++;
            }
        }

        _hasPlan = false;
        _sawSecond = false;
        _sawUnexpected = false;
        _cycleFirstSubmitRecorded = false;
        _cycleFirstSubmitAtMs = 0;
        _awaitingCapacityAfterFirst = false;
        _cycleCapacityAfterFirst = -1;
    }

    // 0 = Recovered，1 = Replaced，2 = Lost。第二发到了但之前插过别的 oGCD 时算 Replaced：
    // "先提交了别的"已经是掉承诺，后面补上不改变这一点。
    private int OutcomeKind() =>
        _sawSecond && !_sawUnexpected ? 0 : _sawSecond || _sawUnexpected ? 1 : 2;

    // 在途周期的结果（把 0/1/2 翻成四项计数；不写回数组）。
    private BardOgcdCommitStats ActiveStats()
    {
        var kind = OutcomeKind();
        return new BardOgcdCommitStats(
            Planned: 1,
            Recovered: kind == 0 ? 1 : 0,
            Replaced: kind == 1 ? 1 : 0,
            Lost: kind == 2 ? 1 : 0);
    }

    // 某桶的四项计数。桶由"计划第二发"决定，所以 `other` 桶里是其余 oGCD。
    private BardOgcdCommitStats SumBucket(BardOgcdCommitBucket bucket)
    {
        var planned = 0;
        var recovered = 0;
        var replaced = 0;
        var lost = 0;
        for (var index = 0; index < BardActions.Count; index++)
        {
            if (BucketOf((BardAction)index) != bucket)
                continue;
            planned += _planned[index];
            recovered += _recovered[index];
            replaced += _replaced[index];
            lost += _lost[index];
        }

        // 在途周期也算进它自己的桶——报告读到的数必须和"计划过几个周期"对得上。
        if (_hasPlan && BucketOf(_planSecond) == bucket)
        {
            var active = ActiveStats();
            planned += active.Planned;
            recovered += active.Recovered;
            replaced += active.Replaced;
            lost += active.Lost;
        }

        return new BardOgcdCommitStats(planned, recovered, replaced, lost);
    }

    // 伤害 / utility 两栏的合计（含在途计划）。utility 由 Total 相减得到，避免两边各算一遍走样。
    private BardOgcdCommitStats SumClass(bool damage)
    {
        var planned = 0;
        var recovered = 0;
        var replaced = 0;
        var lost = 0;
        for (var index = 0; index < BardActions.Count; index++)
        {
            if (IsDamageOgcd((BardAction)index) != damage)
                continue;
            planned += _planned[index];
            recovered += _recovered[index];
            replaced += _replaced[index];
            lost += _lost[index];
        }

        if (_hasPlan && IsDamageOgcd(_planSecond) == damage)
        {
            var active = ActiveStats();
            planned += active.Planned;
            recovered += active.Recovered;
            replaced += active.Replaced;
            lost += active.Lost;
        }

        return new BardOgcdCommitStats(planned, recovered, replaced, lost);
    }

    /// <summary>
    /// 伤害 oGCD（headline 口径）：碎心箭 / 死亡箭雨 / 侧风诱导箭 / 九天连箭 / 完美音调；其余算 utility。
    /// </summary>
    public static bool IsDamageOgcd(BardAction action) => action
        is BardAction.HeartbreakShot
        or BardAction.RainOfDeath
        or BardAction.Sidewinder
        or BardAction.EmpyrealArrow
        or BardAction.PitchPerfect;

    public static BardOgcdCommitBucket BucketOf(BardAction action) => action switch
    {
        BardAction.HeartbreakShot => BardOgcdCommitBucket.HeartbreakShot,
        BardAction.RainOfDeath => BardOgcdCommitBucket.RainOfDeath,
        BardAction.Sidewinder => BardOgcdCommitBucket.Sidewinder,
        BardAction.RefulgentArrow => BardOgcdCommitBucket.RefulgentArrow,
        _ => BardOgcdCommitBucket.Other,
    };

    public static string BucketKey(BardOgcdCommitBucket bucket) => bucket switch
    {
        BardOgcdCommitBucket.HeartbreakShot => "heartbreak-shot",
        BardOgcdCommitBucket.RainOfDeath => "rain-of-death",
        BardOgcdCommitBucket.Sidewinder => "sidewinder",
        BardOgcdCommitBucket.RefulgentArrow => "refulgent-arrow",
        _ => "other",
    };
}
