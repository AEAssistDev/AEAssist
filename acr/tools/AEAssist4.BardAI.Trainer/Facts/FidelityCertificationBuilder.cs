using System.Globalization;

using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 把一次 <see cref="FidelityFightMeasurement"/> 翻成认证项清单。这里只做换算，判据在
/// <see cref="FidelityCertification"/> 的 `Target` 常量上（四态由 `Judge` / `NotApplicable` 推），
/// 同一份换算要服务单条 parse、整场与汇总三处，判据只能有一份。
/// </summary>
public static class FidelityCertificationBuilder
{
    /// <summary>战斗之声的状态 id。认证把它单列成一项（141 的区间最长、日志覆盖最稳）。</summary>
    private const uint BattleVoiceStatusId = 141u;

    /// <summary>
    /// 一场的认证项。顺序固定（JSON 字段顺序与 `items` 顺序都是契约的一部分）。
    /// </summary>
    public static IReadOnlyList<FidelityCertification.Item> Build(FidelityFightMeasurement measurement)
    {
        ArgumentNullException.ThrowIfNull(measurement);
        var items = new List<FidelityCertification.Item>(10)
        {
            CastRecall(measurement),
            CastPrecision(measurement),
            DotWindows(measurement),
            DotAllTargets(measurement),
            BattleVoice(measurement),
            KeyBuffsBeyondBattleVoice(measurement),
            CriticalMapping(measurement),
            TimeOffsetPolicy(),
        };
        return items;
    }

    // 99 %：日志打过的 gcd/ogcd 有多少被世界按 (动作, 目标, ±100 ms) 一对一复现。
    private static FidelityCertification.Item CastRecall(FidelityFightMeasurement measurement) =>
        FidelityCertification.Judge(
            "cast-recall",
            measurement.Strict.Matched,
            measurement.Strict.LogTotal,
            FidelityCertification.CastTarget,
            "no mapped gcd/ogcd cast in the log window");

    // 同一套一对一匹配的另一侧：世界打出去的每一发是否都对得上日志。要求双向，
    // 只报召回会把"世界多打了一堆日志里没有的技能"读成满分。
    private static FidelityCertification.Item CastPrecision(FidelityFightMeasurement measurement) =>
        FidelityCertification.Judge(
            "cast-precision",
            measurement.Strict.Matched,
            measurement.Strict.WorldTotal,
            FidelityCertification.CastTarget,
            "the replay executed no mapped gcd/ogcd");

    // 95 %：主目标上的 DoT 窗口有多少通过（|世界跳 − 日志跳| ≤ 1 且至少 logTicks − 1 对有上）。
    private static FidelityCertification.Item DotWindows(FidelityFightMeasurement measurement) =>
        FidelityCertification.Judge(
            "dot-windows-main-target",
            measurement.Dot.Passed,
            measurement.Dot.Windows,
            FidelityCertification.DotTarget,
            measurement.Dot.EmptyWindows > 0
                ? $"no comparable DoT window: {measurement.Dot.EmptyWindows} window(s) had zero log ticks"
                : "no DoT window on the main target inside the log window");

    // DoT 要覆盖所有有效目标实例：主目标 + 第二 boss（默认开，`SECOND_TARGET=0` 关）+ 每份 parse 里 DoT 窗口最多的
    // 三个小怪 actor。分母取 `DotAll.Windows`（门自己那份 `Dot.Windows` 不算）：有窗口但分母 0 ⇒ `UNTESTED`，
    // 门外 0 且分母 0 ⇒ `NOT-APPLICABLE`；只打主目标的口径会把 second boss 整段算成通过。
    private static FidelityCertification.Item DotAllTargets(FidelityFightMeasurement measurement)
    {
        var all = measurement.DotAll;
        var offTarget = measurement.Dot.OffTargetWindows;

        if (all.Windows > 0)
        {
            return FidelityCertification.Judge(
                "dot-all-targets",
                all.Passed,
                all.Windows,
                FidelityCertification.DotTarget,
                "no DoT window the replay can express");
        }

        if (offTarget <= 0)
        {
            return FidelityCertification.NotApplicable(
                "dot-all-targets",
                FidelityCertification.DotTarget,
                "this parse set records no DoT window off the main target, so a main-target-only gate cannot hide a shortfall here");
        }

        return new FidelityCertification.Item(
            "dot-all-targets",
            FidelityCertification.DotTarget,
            null,
            0,
            offTarget,
            FidelityCertification.Status.Untested,
            $"{offTarget} DoT window(s) ({measurement.Dot.OffTargetBossWindows} on a second boss actor, "
            + $"{measurement.Dot.OffTargetOtherWindows} on adds) are still outside the all-target denominator. The replay "
            + "can express them: the add slots (TrainingWorld.AddTargetObjectIds = 9/10/11) and the second-boss slot "
            + "(TrainingWorld.SecondaryTargetObjectId = 8) are both on by default, so a window left out here means the "
            + "parse needs more slots than the replay has. See docs/ai-acr/negative-results.md sections 39 / 48 / 49 / 52 / 54 / 59");
    }

    // 95 %：141 Battle Voice 的锚定区间（起点按施加 cast 比、时长按 removebuff − applybuff 比）。
    private static FidelityCertification.Item BattleVoice(FidelityFightMeasurement measurement)
    {
        var row = StatusRow(measurement.BuffAnchored.Statuses, 141u);
        return FidelityCertification.Judge(
            "buff-battle-voice",
            row.Matched,
            row.Anchored,
            FidelityCertification.BuffTarget,
            "no anchored Battle Voice interval in the log");
    }

    // buff 不能只测 141：这里量其余全部"世界建模为自身施加"的状态，范围由
    // `FidelityLogData.CertifiedBuffStatuses` 从技能表推出（不在这里抄 id）。detail 一行一个状态地写出
    // `id matched/anchored`，让人看出是哪几个拖累的。它是四条判据里最容易 FAIL 的一条，但那是真读数。
    private static FidelityCertification.Item KeyBuffsBeyondBattleVoice(FidelityFightMeasurement measurement)
    {
        var matched = 0;
        var anchored = 0;
        var parts = new List<string>();
        for (var index = 0; index < FidelityLogData.CertifiedBuffStatuses.Count; index++)
        {
            var statusId = FidelityLogData.CertifiedBuffStatuses[index];
            if (statusId == BattleVoiceStatusId)
                continue;
            var row = StatusRow(measurement.BuffAnchored.Statuses, statusId);
            matched += row.Matched;
            anchored += row.Anchored;
            parts.Add($"{statusId} {row.Matched}/{row.Anchored}");
        }

        var excluded = DescribeExcluded();
        var detail = (parts.Count == 0 ? "the world models no further self-applied status" : string.Join(", ", parts))
            + (excluded.Length == 0 ? string.Empty : "; excluded: " + excluded);

        return FidelityCertification.Judge(
            "key-buffs-beyond-141",
            matched,
            anchored,
            FidelityCertification.BuffTarget,
            $"no anchored interval for any self-applied status other than 141 ({detail})") with
        {
            Detail = detail,
        };
    }

    // 明确写出来的排除项：世界建模了、但当前重放路径结构上产不出来的状态。读数一定是 0，不能把
    // "没读"印成"日志里没有"（会被读成真机上没吃药）。
    private static string DescribeExcluded()
    {
        var parts = new List<string>();
        for (var index = 0; index < FidelityLogData.ExcludedBuffStatuses.Count; index++)
        {
            var statusId = FidelityLogData.ExcludedBuffStatuses[index];
            parts.Add($"{statusId} (item status: the replay submits no item casts, so neither the world nor the "
                + "log-side reader covers it; it is listed here instead of being silently dropped)");
        }

        return string.Join("; ", parts);
    }

    // 100 % 映射的分母要含药、自动攻击、关键伤害、资源与状态事件。三条口径写死（各自都能让读数更好看）：
    // 分母只含世界动作表里有的伤害动作、其余逐条按动作点名而不是"未知即排除"；要求 `Missing == 0`；
    // DoT 伤害与 DoT 覆盖率分开报，同一个事件不进两个分母。
    private static FidelityCertification.Item CriticalMapping(FidelityFightMeasurement measurement)
    {
        var damage = measurement.Damage;
        var detail = new System.Text.StringBuilder();
        detail.Append(CultureInfo.InvariantCulture,
            $"direct hits {damage.Matched}/{damage.LogTotal}, missing {damage.Missing}, extra {damage.Extra}");

        // 粒度必须写出来：`LogTotal` 是发动数，日志按目标命中各记一条，有 AoE 的副本里差得多，
        // 不写会被读成"世界漏打"。
        if (damage.TargetHits > damage.LogTotal)
        {
            // 注意：这一整句必须写成一个插值串（用 `+` 拼普通字符串会退化成 `Append(char*, int)` 重载）。
            detail.Append(string.Create(CultureInfo.InvariantCulture,
                $"; counted per execution: {damage.LogTotal} executions out of {damage.TargetHits} log target hits (an AoE is one execution but one hit per target)"));
        }

        // 逐动作点名最容易漏的那几个（缺的比多的更值得看，报告里先列缺的）。
        var missingActions = new List<string>();
        for (var index = 0; index < damage.Actions.Count; index++)
        {
            var action = damage.Actions[index];
            if (action.Log != action.Matched)
                missingActions.Add(string.Create(CultureInfo.InvariantCulture,
                    $"{action.ActionId} {action.Matched}/{action.Log}"));
        }

        if (missingActions.Count > 0)
            detail.Append("; not mapped: ").Append(string.Join(", ", missingActions));

        // "明确排除名单"：世界不具备的动作必须点名，不能静默消失。
        var unmapped = new List<string>();
        for (var index = 0; index < damage.UnmappedByAction.Count; index++)
        {
            var entry = damage.UnmappedByAction[index];
            unmapped.Add(string.Create(CultureInfo.InvariantCulture,
                $"{entry.ActionId} x{entry.Count}{DescribeUnmapped(entry.ActionId)}"));
        }

        // 自动攻击不经过 `Unmapped`（读取器把它扫进单独那条通道），必须在这里补上，否则报告会写
        // "excluded: none"。
        if (damage.AutoAttacks > 0)
        {
            unmapped.Insert(0, string.Create(CultureInfo.InvariantCulture,
                $"{FidelityLogData.AutoAttackActionId} x{damage.AutoAttacks} (auto attack: the world does not model it)"));
        }

        detail.Append("; excluded: ");
        detail.Append(unmapped.Count == 0 ? "none" : string.Join(", ", unmapped));
        // DoT 伤害在日志侧走 DoT 那条分支，归 DoT 覆盖率，不是"没测"。
        detail.Append("; dot damage is reconciled by dot-windows, not here");

        return FidelityCertification.Judge(
            "critical-mapping",
            damage.Matched,
            damage.LogTotal,
            FidelityCertification.CriticalTarget,
            $"no direct damage in the log that the world could have mapped ({detail})") with
        {
            Detail = detail.ToString(),
        };
    }

    // 被排除的动作各是哪一类——只对已知那两类说，其余照实写"not in the action table"。
    private static string DescribeUnmapped(uint actionId)
    {
        if (actionId == FidelityLogData.AutoAttackActionId)
            return " (auto attack: the world does not model it)";
        if (actionId == BardActionTable.BardPotionStatusId)
            return " (item)";
        return " (not in the action table)";
    }

    // 偏移只能在 calibration 拟合后冻结。现在没有 calibration，所以只允许可观测的 t=0 对齐——
    // 这是契约允许的形态，因此是 NOT-APPLICABLE（有理由），不是没测。
    private static FidelityCertification.Item TimeOffsetPolicy() =>
        FidelityCertification.NotApplicable(
            "time-offset-policy",
            FidelityCertification.CastTarget,
            "no calibration-fitted offset is applied; only the observable t=0 alignment is in force, which §4.4 ⑥ permits for a report that carries no calibration");

    private static FidelityMeasurement.BuffAnchoredStatusMatch StatusRow(
        IReadOnlyList<FidelityMeasurement.BuffAnchoredStatusMatch> rows, uint statusId)
    {
        for (var index = 0; index < rows.Count; index++)
        {
            if (rows[index].StatusId == statusId)
                return rows[index];
        }

        return new FidelityMeasurement.BuffAnchoredStatusMatch(
            statusId, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    }
}
