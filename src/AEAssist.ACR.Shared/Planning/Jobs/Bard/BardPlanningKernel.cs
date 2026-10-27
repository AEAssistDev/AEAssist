using AEAssist.ACR.Shared;

namespace AEAssist.ACR.Shared.Planning.Jobs.Bard;

/// <summary>
/// 诗人机制核 v1：把 <see cref="BardActionTable"/> 与 <see cref="BardMechanics"/> 组合成
/// <see cref="IPlanningKernel"/>。
///
/// <para>
/// 时间口径是这个类型最主要的内容，也是与 P0 玩具机制唯一实质不同的地方：
/// </para>
/// <list type="bullet">
/// <item><description><b>生效时刻不等于提交时刻。</b>瞬发动作的生效时刻是 <c>NowMs + 动画锁</c>，
/// 读条动作是 <c>NowMs + 读条时长</c>。机制约束全部落在生效时刻上。</description></item>
/// <item><description><b>GCD 从生效时刻起算</b>，不是从提交时刻。用一个固定 2 500 的 GCD 去算"下一次 GCD 什么时候好"
/// 会让技能速度完全失效。</description></item>
/// <item><description><b>连投两发 oGCD 的生效时刻必须不同</b>，相隔一个动画锁。若两发都"立刻生效"，
/// 搜索会认为它们可以无限连投。</description></item>
/// </list>
/// </summary>
public sealed class BardPlanningKernel : IPlanningKernel
{
    private readonly long _horizonMs;
    private readonly long _animationLockMs;
    private readonly PlanConstraintSet? _constraints;

    /// <summary>构造诗人内核。</summary>
    /// <param name="horizonMs">搜索视界。</param>
    /// <param name="animationLockMs">默认动画锁（事实表里每个动作自带，这个只是兜底）。</param>
    /// <param name="constraints">可选约束集；给了就真的生效。</param>
    public BardPlanningKernel(long horizonMs, long animationLockMs = 600, PlanConstraintSet? constraints = null)
    {
        if (horizonMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(horizonMs), horizonMs, "The horizon must be positive.");
        if (animationLockMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(animationLockMs), animationLockMs, "The animation lock must be positive, otherwise time would not advance.");
        _horizonMs = horizonMs;
        _animationLockMs = animationLockMs;
        _constraints = constraints;
    }

    /// <inheritdoc />
    public PlanConstraintSet? Constraints => _constraints;

    /// <summary>造一个起点状态：时间 0、GCD 就绪、没在唱歌、时间按事实表的歌时长。</summary>
    public PlannerState CreateStart()
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        state.GcdRemainingMs = 0;
        state.GcdDurationMs = GeneratedFacts.GcdSlotMs;
        state.Hp = 100_000;
        state.MaxHp = 100_000;
        state.Mp = 10_000;
        state.CombatEndMs = _horizonMs;
        state.Versions = PlanStateVersions.Initial;

        // 量谱初值全部写成"已知的 0"：没在唱歌、没诗心、没灵魂之声、没有加护。
        // 这不是"未知"——战斗开始时这些量确实是 0。把它们留成未知会让所有依赖量谱的动作
        // 一律判不合法，搜索域直接空掉。
        SetKnown(ref state, PlanGaugeField.ActiveSong, 0);
        SetKnown(ref state, PlanGaugeField.SongRemainingMs, 0);
        SetKnown(ref state, PlanGaugeField.Repertoire, 0);
        SetKnown(ref state, PlanGaugeField.SoulVoice, 0);
        SetKnown(ref state, PlanGaugeField.MuseStacks, 0);
        SetKnown(ref state, PlanGaugeField.MuseRemainingMs, 0);
        SetKnown(ref state, PlanGaugeField.EthosStacks, 0);
        SetKnown(ref state, PlanGaugeField.EthosRemainingMs, 0);
        SetKnown(ref state, PlanGaugeField.CodaMage, 0);
        SetKnown(ref state, PlanGaugeField.CodaArmy, 0);
        SetKnown(ref state, PlanGaugeField.CodaWanderer, 0);

        // 复唱组：每个组初始满层。
        var seen = new List<int>();
        foreach (var spec in BardActionTable.Actions)
        {
            var groupKey = BardActionTable.GroupKeyOf(spec);
            if (seen.Contains(groupKey))
                continue;
            seen.Add(groupKey);
            if (state.RecastGroupCount >= PlanCapacity.RecastGroups)
                break;
            var index = state.RecastGroupCount++;
            state.RecastGroups[index] = new PlanRecastSlot
            {
                GroupKey = groupKey,
                Charges = (byte)Math.Max(1, spec.Charges),
                MaxCharges = (byte)Math.Max(1, spec.Charges),
                PerChargeMs = spec.RecastMs,
                NextChargeAtMs = PlannerClock.UnknownMs,
                Stamp = PlanFactStamp.Applied
            };
        }

        return state;
    }

    private static void SetKnown(ref PlannerState state, PlanGaugeField field, int value) =>
        state.SetGauge(field, value, PlannerClock.UnknownMs, PlanFactStamp.Applied);

    /// <inheritdoc />
    public bool IsLegal(in PlannerState state, in PlanAction action, out string? reason)
    {
        // 约束集先判：硬禁令是外部意图，机制层没有资格放行。
        if (_constraints is { } constraints &&
            constraints.IsProhibited(state.NowMs, action.ActionId, action.Kind, action.Target.Enemy))
        {
            reason = "prohibited by a hard constraint";
            return false;
        }

        if (action.IsWait)
        {
            if (action.WaitUntilMs <= state.NowMs)
            {
                reason = "wait must move forward in time";
                return false;
            }

            if (action.WaitUntilMs > _horizonMs)
            {
                reason = "wait must not pass the horizon";
                return false;
            }

            // 等待占的是整段区间，不是一瞬间：点查询会漏掉"在锁开始前发起、整段跨过锁"的情形。
            if (_constraints is { } overConstraints &&
                overConstraints.IsProhibitedOver(state.NowMs, action.WaitUntilMs, action.ActionId, action.Kind, action.Target.Enemy))
            {
                reason = "wait spans a hard action lock";
                return false;
            }

            reason = null;
            return true;
        }

        var spec = BardActionTable.Find(action.ActionId);
        if (spec is null)
        {
            reason = "unknown action";
            return false;
        }

        if (spec.IsGcd && !state.IsGcdReady)
        {
            reason = "the GCD slot is still running";
            return false;
        }

        if (!spec.IsGcd && state.AnimationLockRemainingMs > 0)
        {
            reason = "the animation lock is still running";
            return false;
        }

        // 复唱组：至少一层可用。
        var groupKey = BardActionTable.GroupKeyOf(spec);
        var groupIndex = state.IndexOfRecastGroup(groupKey);
        if (groupIndex >= 0 && state.RecastGroups[groupIndex].Charges == 0)
        {
            reason = "no charge left in the recast group";
            return false;
        }

        // 量谱前提。读不到的量按不合法处理（未知不可当成满足）。
        foreach (var condition in spec.Preconditions)
        {
            if (!BardMechanics.Satisfies(state, condition))
            {
                reason = $"gauge precondition '{condition.Kind}' is not satisfied";
                return false;
            }
        }

        reason = null;
        return true;
    }

    /// <inheritdoc />
    public int CandidateActions(in PlannerState state, Span<PlanAction> destination, out bool truncated)
    {
        var written = 0;
        var total = 0;

        foreach (var spec in BardActionTable.Actions)
        {
            var action = PlanAction.Of(spec.ActionId, spec.Kind, PlanTarget.Self);
            if (!IsLegal(state, action, out _))
                continue;

            total++;
            if (written < destination.Length)
                destination[written++] = action;
        }

        // 等待也是一等动作：等到下一个 GCD 就绪。
        var wait = PlanAction.Wait(state.NextGcdAtMs > state.NowMs ? state.NextGcdAtMs : state.NowMs + _animationLockMs);
        if (wait.WaitUntilMs <= _horizonMs && IsLegal(state, wait, out _))
        {
            total++;
            if (written < destination.Length)
                destination[written++] = wait;
        }

        // **"写满了"与"域正好这么大"必须可分辨**：不报告截断就是让一次缩水的搜索自称穷举。
        truncated = total > destination.Length;
        return written;
    }

    /// <inheritdoc />
    public bool Apply(in PlannerState state, in PlanAction action, out PlannerState nextState, out long effectiveAtMs)
    {
        nextState = state;
        effectiveAtMs = state.NowMs;

        if (action.IsWait)
        {
            var waited = state.Clone();
            Advance(ref waited, action.WaitUntilMs);
            nextState = waited;
            effectiveAtMs = action.WaitUntilMs;
            return true;
        }

        var spec = BardActionTable.Find(action.ActionId);
        if (spec is null)
            return false;

        // 生效时刻：读条动作加读条时长；瞬发动作加动画锁。
        // **它不等于 `NowMs`**——这是本内核与 P0 玩具机制最重要的差别。
        var effective = EffectiveInstantOf(state.NowMs, spec);
        effectiveAtMs = effective;

        var next = state.Clone();

        // 先把时间推进到生效时刻：所有的到期、恢复、跳伤都在这段里结算。
        Advance(ref next, effective);

        // 复唱组：用掉一层。
        var groupKey = BardActionTable.GroupKeyOf(spec);
        var groupIndex = next.IndexOfRecastGroup(groupKey);
        if (groupIndex >= 0)
            next.RecastGroups[groupIndex].ConsumeCharge(effective);

        // GCD：从**生效时刻**起算，且时长按当前动作速度缩放。
        if (spec.IsGcd)
        {
            var speed = BardMechanics.ActionSpeedMultiplier(next);
            var gcd = (long)Math.Round(state.GcdDurationMs * speed);
            next.GcdDurationMs = gcd;
            next.GcdRemainingMs = gcd;
        }
        else
        {
            next.AnimationLockRemainingMs = Math.Max(next.AnimationLockRemainingMs, spec.AnimationLockMs);
        }

        // 量谱效果：换歌、加减诗心/灵魂之声、清尾声。
        ApplyGaugeEffects(ref next, spec, effective);

        nextState = next;
        return true;
    }

    /// <summary>
    /// 一个动作从某个提交时刻开始，**何时生效**。读条动作加读条时长，瞬发动作加动画锁。
    ///
    /// <para>
    /// 单独抽成一个静态方法，是为了让"生效时刻 ≠ 提交时刻"这条契约能被直接测到：
    /// 机制约束落在生效时刻上，如果它可以被简化成 `NowMs`，
    /// 那么读条、动画锁、宿主延迟就全部从模型里消失了。
    /// </para>
    /// </summary>
    public static long EffectiveInstantOf(long nowMs, in BardActionSpec spec) =>
        nowMs + (spec.CastMs > 0 ? spec.CastMs : spec.AnimationLockMs);
    private static void ApplyGaugeEffects(ref PlannerState state, in BardActionSpec spec, long effectiveAtMs)
    {
        foreach (var effect in spec.GaugeEffects)
        {
            switch (effect.Kind)
            {
                case "set" when effect.Field == "active-song":
                    BardMechanics.SingSong(ref state, effect.Value, effectiveAtMs);
                    break;
                case "add" when effect.Field == "soul-voice":
                    var soulVoice = BardMechanics.GaugeOf(state, PlanGaugeField.SoulVoice);
                    var nextSoulVoice = Math.Clamp(soulVoice + effect.Delta, 0, BardMechanics.MaxSoulVoice);
                    state.SetGauge(PlanGaugeField.SoulVoice, nextSoulVoice, PlannerClock.UnknownMs, PlanFactStamp.Applied);
                    break;
                case "add" when effect.Field == "repertoire":
                    if (effect.Delta > 0)
                        BardMechanics.GrantRepertoire(ref state, effect.Delta, effectiveAtMs);
                    else
                        BardMechanics.ConsumeRepertoire(ref state, effect.Delta, effectiveAtMs);
                    break;
                case "clear-codas":
                    state.SetGauge(PlanGaugeField.CodaMage, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
                    state.SetGauge(PlanGaugeField.CodaArmy, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
                    state.SetGauge(PlanGaugeField.CodaWanderer, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
                    break;
                default:
                    // 本职业没有这个字段：不改（与"效果不发生"同义）。
                    break;
            }
        }
    }

    /// <summary>把状态推进到某一刻：结算歌到期、Muse/Ethos 到期、复唱恢复。</summary>
    private static void Advance(ref PlannerState state, long toMs)
    {
        if (toMs <= state.NowMs)
            return;

        var fromMs = state.NowMs;
        state.AdvanceTo(toMs);

        // 歌到期：结束歌、归零诗心；军神自然到期时存 Ethos（**不发 Muse**，见 BardMechanics.ExpireSong）。
        var songRemaining = BardMechanics.GaugeOf(state, PlanGaugeField.SongRemainingMs);
        if (BardMechanics.SongOf(state) != 0 && songRemaining <= 0)
            BardMechanics.ExpireSong(ref state, toMs);

        // Muse / Ethos 到期：层数跟着归零。
        ExpireGaugeIfDue(ref state, PlanGaugeField.MuseRemainingMs, PlanGaugeField.MuseStacks, fromMs);
        ExpireGaugeIfDue(ref state, PlanGaugeField.EthosRemainingMs, PlanGaugeField.EthosStacks, fromMs);

        // 复唱：把这一段的恢复结算掉。
        for (var index = 0; index < state.RecastGroupCount; index++)
            RestoreCharges(ref state.RecastGroups[index], toMs);
    }

    private static void ExpireGaugeIfDue(ref PlannerState state, PlanGaugeField remainingField, PlanGaugeField stacksField, long fromMs)
    {
        var remaining = BardMechanics.GaugeOf(state, remainingField);
        if (remaining <= 0)
            return;

        var elapsed = state.NowMs - fromMs;
        var next = remaining - (int)elapsed;
        if (next <= 0)
        {
            state.SetGauge(remainingField, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
            state.SetGauge(stacksField, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        }
        else
        {
            state.SetGauge(remainingField, next, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        }
    }

    private static void RestoreCharges(ref PlanRecastSlot slot, long nowMs)
    {
        if (slot.Charges >= slot.MaxCharges || !PlannerClock.IsKnown(slot.NextChargeAtMs))
            return;
        if (nowMs < slot.NextChargeAtMs)
            return;

        slot.Charges++;
        slot.Stamp = PlanFactStamp.Applied;
        if (slot.Charges >= slot.MaxCharges)
            slot.NextChargeAtMs = PlannerClock.UnknownMs;
        else
            slot.NextChargeAtMs = slot.NextChargeAtMs + slot.PerChargeMs;
    }

    /// <inheritdoc />
    public float RewardOfTransition(in PlannerState before, in PlanAction action, in PlannerState after, long fromMs, long toMs)
    {
        if (action.IsWait)
            return 0f;

        var spec = BardActionTable.Find(action.ActionId);
        return spec?.Potency ?? 0f;
    }

    /// <inheritdoc />
    public float HorizonScore(in PlannerState state, long horizonMs) => 0f;

    /// <inheritdoc />
    public bool IsTerminal(in PlannerState state, long horizonMs) =>
        state.IsDead || state.IsCombatEnded || state.NowMs >= horizonMs || state.HasCombatEndedBy(state.NowMs);

    /// <summary>
    /// 下一个有意义事件：GCD 就绪、动画锁结束、复唱恢复一层、歌到期、Muse/Ethos 到期、视界。
    /// 取**最早**的那个，且严格晚于当前时刻（否则搜索会在原地打转）。
    /// </summary>
    public bool AdvanceToNextEvent(in PlannerState state, long horizonMs, out PlannerState nextState, out PlanEventKey atMs)
    {
        var next = PlannerClock.UnknownMs;

        Consider(ref next, state.GcdRemainingMs > 0 ? state.NowMs + state.GcdRemainingMs : PlannerClock.UnknownMs);
        Consider(ref next, state.AnimationLockRemainingMs > 0 ? state.NowMs + state.AnimationLockRemainingMs : PlannerClock.UnknownMs);

        for (var index = 0; index < state.RecastGroupCount; index++)
        {
            var slot = state.RecastGroups[index];
            if (slot.Charges < slot.MaxCharges && PlannerClock.IsKnown(slot.NextChargeAtMs))
                Consider(ref next, slot.NextChargeAtMs);
        }

        var songRemaining = BardMechanics.GaugeOf(state, PlanGaugeField.SongRemainingMs);
        if (BardMechanics.SongOf(state) != 0 && songRemaining > 0)
            Consider(ref next, state.NowMs + songRemaining);

        ConsiderForGauge(ref next, state, PlanGaugeField.MuseRemainingMs);
        ConsiderForGauge(ref next, state, PlanGaugeField.EthosRemainingMs);

        if (PlannerClock.IsKnown(state.CombatEndMs))
            Consider(ref next, state.CombatEndMs);

        Consider(ref next, horizonMs);

        if (!PlannerClock.IsKnown(next) || next <= state.NowMs)
        {
            nextState = state;
            atMs = default;
            return false;
        }

        var advanced = state.Clone();
        Advance(ref advanced, next);
        nextState = advanced;
        atMs = new PlanEventKey(next, PlanEventKind.GcdReady, 0);
        return true;
    }

    private static void ConsiderForGauge(ref long next, in PlannerState state, PlanGaugeField field)
    {
        var remaining = BardMechanics.GaugeOf(state, field);
        if (remaining > 0)
            Consider(ref next, state.NowMs + remaining);
    }

    private static void Consider(ref long next, long candidate)
    {
        if (!PlannerClock.IsKnown(candidate) || candidate <= 0)
            return;
        if (!PlannerClock.IsKnown(next) || candidate < next)
            next = candidate;
    }

    /// <inheritdoc />
    public float EstimateTerminalValue(in PlannerState state, long horizonMs) => 0f;

    /// <inheritdoc />
    public float EstimateReturnToGo(in PlannerState state, long horizonMs) => float.NaN;
}
