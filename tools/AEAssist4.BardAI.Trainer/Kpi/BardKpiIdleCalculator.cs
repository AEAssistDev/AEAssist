using System.Globalization;
using System.Text;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 原则 2（空转）：<c>abc-uptime</c> 的 GCD 覆盖率（分母 = 世界有效 GCD 复唱积分）、自由 / 对齐技能的
/// "满层等待 ÷ 世界有效复唱"、九天连箭的偏移诊断，以及六件被跟踪技能的首发时刻。
/// 空转只在 <c>activeDt</c> 上积（被时间轴按住的时间不算空转），复唱与充能取世界读数，
/// 不用静态表反算；<c>idle-aligned</c> 的"到下一个爆发窗"兜底门槛 v1 不实现（参考侧 KPI 才有参考集）。
/// </summary>
internal static class BardKpiIdleCalculator
{
    private const long EmpyrealRecastMs = 15_000;
    private const long DriftThresholdMs = 2_000;

    private static readonly BardAction[] FreeActions =
    [
        BardAction.EmpyrealArrow,
        BardAction.Sidewinder,
        BardAction.HeartbreakShot,
        BardAction.RainOfDeath,
    ];

    private static readonly BardAction[] AlignedActions =
    [
        BardAction.RagingStrikes,
        BardAction.BattleVoice,
        BardAction.RadiantFinale,
        BardAction.Barrage,
        BardAction.WanderersMinuet,
        BardAction.MagesBallad,
        BardAction.ArmysPaeon,
    ];

    // cd-skill-coverage：有独立 CD 的技能（自由 4 项 + 对齐 7 项，即爆发 buff / 九天 / 纷乱箭 / 侧风 / 三首歌）
    // 的覆盖率 = Σ 实际施放 / (Σ 实际施放 + Σ 满层空转)。满层空转即 idle-free / idle-aligned 的同一积分，
    // 所以"没按出去的次数"与 idle 读数同源；被外部控制关掉的动作两边都不计。
    // 逐动作行：每个技能自己的覆盖率（分母为 0 时不出行）。越高越好。
    private static void ReportCdSkillCoverage(BardKpiInput input, BardKpiCalculator.Draft draft)
    {
        var used = new Dictionary<BardAction, int>();
        foreach (var entry in input.Trace)
        {
            if (!BardActions.TryFindByCanonicalId(entry.ActionId, out var action))
                continue;
            if (!IsCdSkill(action) || IsBlocked(input, action))
                continue;
            used[action] = used.TryGetValue(action, out var count) ? count + 1 : 1;
        }

        double totalUsed = 0;
        double totalIdle = 0;
        var tracked = 0;
        for (var index = 0; index < CdSkillActions.Length; index++)
        {
            var action = CdSkillActions[index];
            if (IsBlocked(input, action))
                continue;

            tracked++;
            var casts = used.TryGetValue(action, out var count) ? count : 0;
            var idle = IdleCasts(input, action);
            totalUsed += casts;
            totalIdle += idle;

            var denominator = casts + idle;
            if (denominator > 0d)
                draft.AddAction("cd-skill-coverage", BardActions.Of(action).Key.Value, casts / denominator, "ratio");
        }

        var total = totalUsed + totalIdle;
        if (total <= 0d)
        {
            draft.AddMetric(BardKpiMetric.NotApplicable(
                "cd-skill-coverage",
                BardKpiDirection.Higher,
                "ratio",
                "no independent-CD skill was tracked in this fight"));
            return;
        }

        draft.AddMetric(BardKpiMetric.Measured(
            "cd-skill-coverage",
            BardKpiDirection.Higher,
            totalUsed / total,
            "ratio",
            string.Create(
                CultureInfo.InvariantCulture,
                $"tracked={tracked} used={totalUsed:0.###} idle={totalIdle:0.###}")));
    }

    private static bool IsCdSkill(BardAction action)
    {
        for (var index = 0; index < CdSkillActions.Length; index++)
        {
            if (CdSkillActions[index] == action)
                return true;
        }

        return false;
    }

    // 有独立 CD 的技能全集（cd-skill-coverage 的分母来源）：自由 4 项 + 对齐 7 项。
    private static readonly BardAction[] CdSkillActions =
    [
        BardAction.EmpyrealArrow,
        BardAction.Sidewinder,
        BardAction.HeartbreakShot,
        BardAction.RainOfDeath,
        BardAction.RagingStrikes,
        BardAction.BattleVoice,
        BardAction.RadiantFinale,
        BardAction.Barrage,
        BardAction.WanderersMinuet,
        BardAction.MagesBallad,
        BardAction.ArmysPaeon,
    ];

    // 首发时刻上限（毫秒）：九天 4 000、战斗之声 / 光明神 7 500、猛者 2 500、纷乱箭 / 侧风 12 000。
    private static readonly (BardAction Action, long LimitMs)[] FirstUseLimits =
    [
        (BardAction.EmpyrealArrow, 4_000),
        (BardAction.BattleVoice, 7_500),
        (BardAction.RadiantFinale, 7_500),
        (BardAction.RagingStrikes, 2_500),
        (BardAction.Barrage, 12_000),
        (BardAction.Sidewinder, 12_000),
    ];

    internal static void Calculate(BardKpiInput input, BardKpiCalculator.Draft draft)
    {
        ReportAbcUptime(input, draft);
        ReportIdle("idle-free", FreeActions, input, draft);
        ReportIdle("idle-aligned", AlignedActions, input, draft);
        // 对齐类的读数是 measured；它的无参考兜底门槛（"≤ 到下一个爆发窗起点的等待"）v1 没实现。
        draft.AddUntestedReason(BardKpiCalculator.IdleAlignedFallbackReason);
        ReportCdSkillCoverage(input, draft);
        ReportEmpyrealDrift(input, draft);
        ReportFirstUseOffset(input, draft);
    }

    // abc-uptime：gcdSubmissions / Σ(activeDt / 世界有效 GCD 复唱)。分母积分世界每一帧真正在用的
    // GCD 复唱（`BurstShot` 的动作行，含动作速度与军神加速），所以分子里的 GCD 与分母同一口径，
    // 军神段不需要另扣。不夹上界：> 1 是"提交数超过这一场的复唱预算"的信号，夹掉就看不见了。
    //
    // 分母还要扣掉"场上没有任何可选中敌对目标"的时段：那段时间按不出 GCD，不是空转。
    // m2s 实测 `HostileCount == 0` 共 107.7 秒，其中 27.4 秒已由 `ForcedIdleMs` 扣过、
    // 另 80.3 秒没有；不扣等于把这 80.3 秒摊成 33 发"没打"的缺口。
    // 世界 ledger 的 `ForcedIdleMs` 只记时间轴 `segments` 的全局不可选中，逐目标的可选中区间
    // 不在里面，所以这里按帧的 `HostileCount == 0` 另算一份并整帧归零（`IdleCasts` 同口径，
    // 整帧跳过而不是再减一次 forced，避免两套口径重叠时重复扣）。
    private static void ReportAbcUptime(BardKpiInput input, BardKpiCalculator.Draft draft)
    {
        var frames = input.Samples.Frames;
        var samples = input.Samples;
        var budget = 0d;
        var noTargetMs = 0L;
        for (var index = 0; index < frames.Count; index++)
        {
            var dt = BardKpiCalculator.Dt(frames, index);
            if (frames[index].HostileCount == 0)
            {
                noTargetMs += dt;
                continue;
            }

            var recastMs = samples.ActionSample(index, BardAction.BurstShot).RecastMs;
            if (recastMs <= 0f)
                continue;
            budget += BardKpiCalculator.ActiveDt(frames, index) / (double)recastMs;
        }

        if (budget <= 0d)
        {
            draft.AddMetric(BardKpiMetric.NotApplicable(
                "abc-uptime",
                BardKpiDirection.Higher,
                "ratio",
                "no frame carries a positive effective GCD recast"));
            return;
        }

        var value = Math.Max(0d, input.GcdSubmissions / budget);
        draft.AddMetric(BardKpiMetric.Measured(
            "abc-uptime",
            BardKpiDirection.Higher,
            value,
            "ratio",
            string.Create(
                CultureInfo.InvariantCulture,
                $"gcds={input.GcdSubmissions} budget={budget:0.###} noTargetMs={noTargetMs}")));
        draft.AddApproximate(BardKpiCalculator.AbcUptimeApproximation);
    }

    // 逐动作 Σ activeDt / recastMs，只在"满层且世界给了有效复唱"的帧上积；不要求 Ready
    //（Ready 会被动画锁 / 资源 / 前提压低，空转问的是"本来可以按却一直满层")。
    // **按有效分钟归一**（`brd-kpi-v2`）：空转是"满层等待 ÷ 复唱"的积分，
    // 积分随战长增长，而门槛侧是 20 份不同时长 parse 的均值。m2s 的 `idle-aligned[mages-ballad]`
    // 曾以 0.673 比 0.553（+21 %）判红，其中约 2/3 只是"我们那场 573 秒、参考均值 531 秒"的
    // 分母差；按分钟归一后两边同一把尺（参考侧含一份 573.3 秒的 parse，归一后我们只差 13 %）。
    // `cd-skill-coverage` 仍用未归一的 `IdleCasts`（它的分母是"施放 + 空转"，量纲必须一致）。
    private static void ReportIdle(
        string metric, IReadOnlyList<BardAction> actions, BardKpiInput input, BardKpiCalculator.Draft draft)
    {
        if (input.ActiveMs <= 0)
        {
            draft.AddMetric(BardKpiMetric.NotApplicable(
                metric,
                BardKpiDirection.Lower,
                "casts/min",
                "active time is 0; per-minute idle is undefined"));
            return;
        }

        var minutes = input.ActiveMs / 60_000d;
        var total = 0d;
        var blocked = 0;
        for (var index = 0; index < actions.Count; index++)
        {
            var action = actions[index];
            if (IsBlocked(input, action))
                blocked++;
            var value = IdleCasts(input, action) / minutes;
            total += value;
            draft.AddAction(metric, BardActions.Of(action).Key.Value, value, "casts/min");
        }

        draft.AddMetric(BardKpiMetric.Measured(
            metric,
            BardKpiDirection.Lower,
            total,
            "casts/min",
            string.Create(
                CultureInfo.InvariantCulture,
                $"actions={actions.Count} blocked={blocked} idlePerMin={total:0.###}")));
    }

    private static double IdleCasts(BardKpiInput input, BardAction action)
    {
        // 本场被关掉 / 禁用的动作按住不算空转：那是外部控制，不是"本来可以按却没按"。
        if (IsBlocked(input, action))
            return 0d;

        // 需要敌对目标的动作，在没有可打目标的那几帧也不算空转：按不出去，不是选择。
        // 这条不是给数据擦地板：m2s 的两个焦点目标各有自己的可选中区间，并集里有 53 秒 +
        // 11 秒的空档，而时间轴只把其中 27.4 秒标成 `untargetable`（`Schedules/m2s.json` 的
        // `segments` 与 `targets[].targetable` 是两套事实）。不加这一条，那 64 秒会记成
        // "复唱转好了却没按"，`idle-free[empyreal]` 5.29 里大半来自这里。
        var requiresHostile = BardActions.Of(action).Target == ActionTargetCompatibility.Hostile;

        var frames = input.Samples.Frames;
        var samples = input.Samples;
        var total = 0d;
        for (var index = 0; index < frames.Count; index++)
        {
            if (requiresHostile && frames[index].HostileCount == 0)
                continue;

            var sample = samples.ActionSample(index, action);
            // Do NOT require Ready: 满层 + 世界有效复唱 > 0 就是"这一帧本来可以按"。
            if (sample.MaxCharges == 0 || sample.Charges != sample.MaxCharges || sample.RecastMs <= 0f)
                continue;
            total += BardKpiCalculator.ActiveDt(frames, index) / (double)sample.RecastMs;
        }

        return total;
    }

    // 九天连箭的偏移：gap − 15000，中间被迫空转 ≥ 15s 时允许 4000；只把 > 2000ms 的单次计进 count。
    private static void ReportEmpyrealDrift(BardKpiInput input, BardKpiCalculator.Draft draft)
    {
        var frames = input.Samples.Frames;
        var trace = input.Trace;
        var casts = 0;
        var count = 0;
        var totalDrift = 0L;
        var maxDrift = 0L;
        var previousAtMs = 0L;
        var hasPrevious = false;

        foreach (var entry in trace)
        {
            if (!BardActions.TryFindByCanonicalId(entry.ActionId, out var action)
                || action != BardAction.EmpyrealArrow)
                continue;

            casts++;
            if (hasPrevious)
            {
                var gap = entry.AtMs - previousAtMs;
                var forcedBetween = frames[BardKpiCalculator.FrameIndexAt(frames, entry.AtMs)].ForcedIdleMs
                                    - frames[BardKpiCalculator.FrameIndexAt(frames, previousAtMs)].ForcedIdleMs;

                // **场上没有可打目标的时段不算漂移**：这段时间九天连箭按不出去，把它算进 gap 会得到
                // "56 秒没打九天"这种读数（实测 m2s 330.5s→401.8s，中间两个 boss 各自不可选中）。
                // 世界ledger里的 `ForcedIdleMs` 只记时间轴 `segments` 那两段全局不可选中，
                // 逐目标的可选中区间不在里面，所以这里按"这一帧敌对数是不是 0"另算一份并扣掉。
                // 原先那条"空转 ≥15 秒给 4 秒宽容"是拿不到真实值时的粗估，有真值之后不再需要。
                var noTargetMs = NoTargetBetween(frames, previousAtMs, entry.AtMs);
                var drift = Math.Max(0L, gap - EmpyrealRecastMs - forcedBetween - noTargetMs);
                totalDrift += drift;
                if (drift > maxDrift)
                    maxDrift = drift;
                if (drift > DriftThresholdMs)
                    count++;
            }

            previousAtMs = entry.AtMs;
            hasPrevious = true;
        }

        if (casts < 2)
        {
            draft.AddMetric(BardKpiMetric.NotApplicable(
                "empyreal-drift",
                BardKpiDirection.Lower,
                "count",
                string.Create(CultureInfo.InvariantCulture, $"casts={casts}; need at least two casts to measure a gap")));
            return;
        }

        draft.AddMetric(BardKpiMetric.Measured(
            "empyreal-drift",
            BardKpiDirection.Lower,
            count,
            "count",
            string.Create(
                CultureInfo.InvariantCulture,
                $"casts={casts} count={count} maxDriftMs={maxDrift} totalDriftMs={totalDrift}")));
    }

    // 场景 / 手动控制关掉的动作在位图里；位序号就是 `BardAction`。
    private static bool IsBlocked(BardKpiInput input, BardAction action) =>
        (input.BlockedActions & (1UL << (int)action)) != 0;

    // `[fromMs, toMs)` 里"场上没有可打目标"的时长：按帧的敌对数是否为 0 逐段累加 dt。
    // 逐目标可选中区间不进世界的 `ForcedIdleMs`（它只认时间轴 `segments` 那几段全局不可选中），
    // 所以两段之间必须另算；敌对数读不到时按"有目标"处理，缺失不当成空场。
    private static long NoTargetBetween(IReadOnlyList<BardKpiFrame> frames, long fromMs, long toMs)
    {
        if (toMs <= fromMs || frames.Count == 0)
            return 0;

        var total = 0L;
        var start = BardKpiCalculator.FrameIndexAt(frames, fromMs);
        for (var index = start; index < frames.Count; index++)
        {
            var begin = Math.Max(frames[index].AtMs, fromMs);
            var end = index + 1 < frames.Count ? Math.Min(frames[index + 1].AtMs, toMs) : toMs;
            if (end <= begin)
                continue;
            if (frames[index].HostileCount == 0)
                total += end - begin;
            if (end >= toMs)
                break;
        }

        return total;
    }

    // 首发偏移：每个被跟踪技能的第一发时刻 vs 上限；没出手过的技能不出逐动作行、不算违规。
    private static void ReportFirstUseOffset(BardKpiInput input, BardKpiCalculator.Draft draft)
    {
        var limits = FirstUseLimits;
        var firstUse = new long[limits.Length];
        Array.Fill(firstUse, -1L);

        foreach (var entry in input.Trace)
        {
            if (!BardActions.TryFindByCanonicalId(entry.ActionId, out var action))
                continue;
            for (var index = 0; index < limits.Length; index++)
            {
                if (limits[index].Action == action && firstUse[index] < 0)
                    firstUse[index] = entry.AtMs;
            }
        }

        var castSkills = 0;
        var violations = 0;
        var detail = new StringBuilder();
        for (var index = 0; index < limits.Length; index++)
        {
            if (IsBlocked(input, limits[index].Action))
                continue;
            var action = limits[index].Action;
            if (firstUse[index] < 0)
                continue;
            castSkills++;
            var limit = limits[index].LimitMs;
            draft.AddAction("first-use-offset", BardActions.Of(action).Key.Value, firstUse[index], "ms");
            if (firstUse[index] <= limit)
                continue;
            violations++;
            detail.Append(' ')
                .Append(BardActions.Of(action).Key.Value)
                .Append('=')
                .Append(firstUse[index])
                .Append('/')
                .Append(limit);
        }

        if (castSkills == 0)
        {
            draft.AddMetric(BardKpiMetric.NotApplicable(
                "first-use-offset",
                BardKpiDirection.Lower,
                "count",
                "no tracked skill was cast in this fight"));
            return;
        }

        draft.AddMetric(BardKpiMetric.Measured(
            "first-use-offset",
            BardKpiDirection.Lower,
            violations,
            "count",
            string.Create(CultureInfo.InvariantCulture, $"casts={castSkills} violations={violations}{detail}")));
    }
}

