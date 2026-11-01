using System.Globalization;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 把一次 <see cref="FidelityFightMeasurement"/> 翻成 R1.4 的认证项清单。
///
/// 这里只做**换算**，不含判据：判据在 <see cref="FidelityCertification"/> 的 `Target` 常量上，
/// 四态由 `Judge` / `NotApplicable` 推。分开的理由是同一个换算要服务单条 parse、整场与汇总三处，
/// 而判据只能有一份。
/// </summary>
public static class FidelityCertificationBuilder
{
    /// <summary>战斗之声的状态 id。认证把它单列成一项（141 的区间最长、日志覆盖最稳）。</summary>
    private const uint BattleVoiceStatusId = 141u;

    /// <summary>
    /// 一场的认证项。**顺序固定**（JSON 字段顺序与 `items` 顺序都是契约的一部分）。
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

    // 同一套一对一匹配的另一侧：世界打出去的每一发是否都对得上日志。§4.4 ①要求双向，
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

    // §4.4 ③：DoT 要覆盖**所有有效目标实例**。这一项曾经一直报 `UNTESTED`，理由写的是"重放只打主目标"——
    // 那个理由在 `TrainingWorld.AddTargetObjectId` 落地之后就不成立了，而状态码没变所以没人喊（§50）。
    // 现在它读 `measurement.DotAll`（全目标口径，§52）：主目标 + 第二 boss（默认开，`SECOND_TARGET=0` 关）+ 每份
    // parse 里 DoT 窗口最多的三个小怪 actor。分母 = 能表达的全部窗口，**门外剩下的才是真的残差**。
    //
    // 三条口径写死在这里：
    //   * 分母取 `DotAll.Windows`，**不取** `Dot.Windows`——后者是门自己那一份，拿它当分母就是把上面这条
    //     重新变回"只数主目标"。
    //   * 有窗口但分母为 0 ⇒ `UNTESTED`，并如实写出门外还剩多少（第二 boss 那块要靠 `SECOND_TARGET=0` 才会留在门外）。
    //     那是**未测**，不是通过。
    //   * 门外窗口为 0 且分母为 0 ⇒ `NOT-APPLICABLE`（这个副本没有非主目标 DoT，结构上测不出差别）。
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

    // §4.4 ④：buff 不能只测 141。141 归上一项，这里量**其余全部**"世界建模为自身施加"的状态，
    // 范围由 `FidelityLogData.CertifiedBuffStatuses` 从技能表推出（不在这里抄 id）。
    //
    // 这一项从 `UNTESTED` 变成**实测**（R1.4）：日志侧的区间读取器原先只认 4 个状态，其余
    // 全被记成 `unmodelled` 只计数不进区间；读取器放开之后这些状态真的有区间可比了。
    // 于是它现在是四条判据里最容易 FAIL 的一条——那是**真读数**，不是口径错。
    //
    // 口径：一行一个状态，detail 逐条写出 `id matched/anchored`，让读的人立刻看出是哪几个
    // 拖累的（实测 m1s 主要是鹰眼 3861 与爆破箭就绪 2692）。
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

    // 明确写出来的排除项：世界建模了、但当前重放路径结构上产不出来的状态。
    //
    // **不许把"没读"写成"日志里没有"**：这些状态连日志侧的区间读取器都不收它们
    // （`CertifiedBuffStatuses` 从技能表推，药不在 `BardDefaults` 里），所以这里读到的
    // 计数一定是 0——把 0 印出来会被读成"真机上没吃药"。写清"没读"才是事实。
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

    // §4.4 ⑤：100 % 的分母要含药、自动攻击、关键伤害、资源与状态事件。
    //
    // 这一项从 `UNTESTED` 变成**实测**（R1.4）：世界侧原先**根本不记直伤**（`_damageLog` 只在 `isDot`
    // 分支里写），日志侧 `damage` 事件也只在是 DoT 时才收。两头都补上之后，这一项才有分母。
    //
    // 口径（三条，各自都能让读数看起来更好，所以写死）：
    //   * 分母只含**世界动作表里有的**伤害动作；日志里那些世界根本没有的（药、自动攻击、别的职业 id）
    //     逐条按动作点名进 detail，不退化成"未知即排除"。
    //   * 要求 `Missing == 0`（100 % 映射），不是"率够高就行"——§4.4 ⑤ 写的是 100 %。
    //   * DoT 伤害与 DoT 覆盖率分开报：同一个事件不进两个分母。
    private static FidelityCertification.Item CriticalMapping(FidelityFightMeasurement measurement)
    {
        var damage = measurement.Damage;
        var detail = new System.Text.StringBuilder();
        detail.Append(CultureInfo.InvariantCulture,
            $"direct hits {damage.Matched}/{damage.LogTotal}, missing {damage.Missing}, extra {damage.Extra}");

        // 分母的粒度必须写出来：`LogTotal` 是**发动数**，而日志按目标命中各记一条。
        // 两者在有 AoE 的副本里差得多（实测 lindwurm 2.9 % / m1s 7.7 % / m2s 17.6 %），
        // 不写清楚会让人把它读成"世界漏打"（§57）。
        if (damage.TargetHits > damage.LogTotal)
        {
            // 注意：这一整句必须写成**一个**插值串（用 `+` 拼普通字符串会退化成 `Append(char*, int)` 重载）。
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

        // §4.4 ⑤ 的"明确排除名单"：世界不具备的动作必须点名，不能静默消失。
        var unmapped = new List<string>();
        for (var index = 0; index < damage.UnmappedByAction.Count; index++)
        {
            var entry = damage.UnmappedByAction[index];
            unmapped.Add(string.Create(CultureInfo.InvariantCulture,
                $"{entry.ActionId} x{entry.Count}{DescribeUnmapped(entry.ActionId)}"));
        }

        // 自动攻击**不经过** `Unmapped`（日志读取器把它扫进单独那条通道），所以必须在这里补上：
        // 否则报告会写 "excluded: none"，而实测每一场都有上百发自动攻击——那是把排除项说没了。
        if (damage.AutoAttacks > 0)
        {
            unmapped.Insert(0, string.Create(CultureInfo.InvariantCulture,
                $"{FidelityLogData.AutoAttackActionId} x{damage.AutoAttacks} (auto attack: the world does not model it)"));
        }

        detail.Append("; excluded: ");
        detail.Append(unmapped.Count == 0 ? "none" : string.Join(", ", unmapped));
        // DoT 伤害在日志侧走 DoT 那条分支，进的是 DoT 覆盖率那本账。这里如实写出来，
        // 而不是让它看起来像"没测"——它测了，只是不归这一项。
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
        if (actionId == SimulatedActionSpecs.BardPotionStatusId)
            return " (item)";
        return " (not in the action table)";
    }
    // §4.4 ⑥：偏移只能在 calibration 拟合后冻结。本轮没有 calibration，所以只允许可观测的 t=0 对齐——
    // 这**是**契约允许的形态，因此是 NOT-APPLICABLE（有理由），不是没测。
    private static FidelityCertification.Item TimeOffsetPolicy() =>
        FidelityCertification.NotApplicable(
            "time-offset-policy",
            FidelityCertification.CastTarget,
            "no calibration-fitted offset is applied; only the observable t=0 alignment is in force, which §4.4 ⑥ permits for a report that carries no calibration");

    // 世界建模为自身施加的状态集合（从技能表推，不另写 id 表）。
    private static SortedSet<uint> SelfAppliedStatusIds()
    {
        var ids = new SortedSet<uint>();
        var specs = SimulatedActionSpecs.BardDefaults;
        for (var specIndex = 0; specIndex < specs.Count; specIndex++)
        {
            if (specs[specIndex].AppliedStatuses is not { } statuses)
                continue;
            for (var statusIndex = 0; statusIndex < statuses.Count; statusIndex++)
            {
                var status = statuses[statusIndex];
                if (status.Side == SimulatedStatusSide.Self)
                    ids.Add(status.StatusId);
            }
        }

        return ids;
    }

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
