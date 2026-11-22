using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 排班面基因的参数：改 `SchedulePlan` 里某一件的一个数（窗头条目的 `GcdOffset`、绝峰箭的两个门槛、
/// 某首歌的切点提前量）。三档共用一个值对象，因为注入点只有一处
/// （`BardPolicyOptions.Schedule`），差别只在改哪个字段。
///
/// <para>
/// 改的是**出厂排班的一份副本**（`SchedulePlan.Default` 的 `with`），生产那份静态实例一个字节不动。
/// 动作按规范 id 匹配，所以排班里换了动作也能定位。
/// </para>
/// </summary>
internal readonly record struct GeneScheduleEdit(
    uint ActionId,
    int GcdOffsetDelta,
    long RagingRemainingDeltaMs,
    long RagingCooldownDeltaMs,
    long CutLeadDeltaMs)
{
    /// <summary>绝峰箭暂缓门槛的下限：`RagingRemainingAtLeastMs = 0` 等于"窗内永远暂缓"，不是可用的参数。</summary>
    public const long MinApexRemainingMs = 2_500;

    /// <summary>窗头偏移 +1 拍。</summary>
    public static GeneScheduleEdit Offset(uint actionId, int delta) => new(actionId, delta, 0, 0, 0);

    /// <summary>绝峰箭暂缓门槛同幅改动（正 = 更愿意等，负 = 更早兑现）。</summary>
    public static GeneScheduleEdit Apex(uint actionId, long delta) => new(actionId, 0, delta, delta, 0);

    /// <summary>某首歌的切点提前量改动（正 = 更早切出）。</summary>
    public static GeneScheduleEdit CutLead(uint actionId, long delta) => new(actionId, 0, 0, 0, delta);

    /// <summary>被改的那一件在包内动作表里的键（报告用）。</summary>
    public string ActionKey =>
        BardActions.TryFindByCanonicalId(ActionId, out var action)
            ? BardActions.Of(action).Key.Value
            : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"action:{ActionId}");

    /// <summary>参数字符串（报告与候选去重用）。</summary>
    public string Describe()
    {
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        if (GcdOffsetDelta != 0)
            return string.Create(invariant, $"{ActionKey}: GcdOffset {GcdOffsetDelta:+0;-0}");
        if (RagingRemainingDeltaMs != 0 || RagingCooldownDeltaMs != 0)
            return string.Create(invariant,
                $"{ActionKey}: RagingRemainingAtLeastMs {RagingRemainingDeltaMs:+0;-0}ms, "
                + $"RagingCooldownBelowMs {RagingCooldownDeltaMs:+0;-0}ms");
        return string.Create(invariant, $"{ActionKey}: CutLeadMs {CutLeadDeltaMs:+0;-0}ms");
    }

    /// <summary>
    /// 把这一处改动落到给它的排班表上；动作不在对应表里时抛（静默不改会让配对跑成"有基因=无基因"）。
    /// </summary>
    public SchedulePlan Apply(SchedulePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (GcdOffsetDelta != 0)
            return OffsetBurstHead(plan);
        if (RagingRemainingDeltaMs != 0 || RagingCooldownDeltaMs != 0)
            return ShiftApexHold(plan);
        if (CutLeadDeltaMs != 0)
            return ShiftCutLead(plan);
        throw new InvalidOperationException("GeneScheduleEdit carries no delta.");
    }

    // 窗头偏移：改完按 (偏移, 原序号) 重新排一遍——`BardScheduler` 只按偏移升序交件。
    private SchedulePlan OffsetBurstHead(SchedulePlan plan)
    {
        var steps = new List<BurstHeadStep>(plan.BurstHead.Count);
        var found = false;
        for (var index = 0; index < plan.BurstHead.Count; index++)
        {
            var step = plan.BurstHead[index];
            if (step.ActionId == ActionId)
            {
                step = step with { GcdOffset = step.GcdOffset + GcdOffsetDelta };
                found = true;
            }

            steps.Add(step);
        }

        if (!found)
            throw new InvalidOperationException(
                string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"action {ActionId} is not a burst head step."));

        // 稳定排序：偏移相同时保持输入里的先后次序（同一份输入永远给同一份输出）。
        var ordered = steps
            .Select((step, index) => (Step: step, Index: index))
            .OrderBy(pair => pair.Step.GcdOffset)
            .ThenBy(pair => pair.Index)
            .Select(pair => pair.Step)
            .ToArray();
        return plan with { BurstHead = ordered };
    }

    private SchedulePlan ShiftApexHold(SchedulePlan plan)
    {
        if (plan.ApexHold is not { } rule || rule.ActionId != ActionId)
            throw new InvalidOperationException(
                string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"action {ActionId} is not the apex hold step."));

        var remaining = Math.Max(MinApexRemainingMs, rule.RagingRemainingAtLeastMs + RagingRemainingDeltaMs);
        var cooldown = Math.Max(0, rule.RagingCooldownBelowMs + RagingCooldownDeltaMs);
        return plan with
        {
            ApexHold = rule with
            {
                RagingRemainingAtLeastMs = remaining,
                RagingCooldownBelowMs = cooldown
            }
        };
    }

    private SchedulePlan ShiftCutLead(SchedulePlan plan)
    {
        var steps = new List<SongAxisStep>(plan.SongAxis.Count);
        var found = false;
        foreach (var step in plan.SongAxis)
        {
            if (step.ActionId == ActionId)
            {
                steps.Add(step with { CutLeadMs = Math.Max(0, step.CutLeadMs + CutLeadDeltaMs) });
                found = true;
            }
            else
            {
                steps.Add(step);
            }
        }

        if (!found)
            throw new InvalidOperationException(
                string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"action {ActionId} is not a song axis step."));
        return plan with { SongAxis = steps };
    }
}
