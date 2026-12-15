using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.RedMage.RedMageActions;
using static AEAssist4.Jobs.RedMage.RedMageJobFacts;

namespace AEAssist.ACR.RedMageAI;

/// <summary>按连续咏唱、黑白魔元平衡、近战/收尾连击与时间轴窗口选择赤魔法师 GCD 与 oGCD 动作。</summary>
internal sealed class RedMagePolicy(ICombatTimeline? timelineSource = null)
{
    private const long FightEndDumpMs = 12_000;
    private const long DowntimeDumpMs = 5_000;
    private const long UrgentProcMs = 4_500;
    private const long EmboldenHoldWindowMs = 15_000;
    private const long ChargeOvercapBufferMs = 5_000;

    private readonly AcrTimelineView _timeline = new();
    private bool _inCombat;
    private bool _autoCorps = true;
    private bool _autoEngage = true;
    private bool _autoDisplace;
    private bool _reserveCorps;
    private bool _reserveDisplace;
    private bool _holdDisplacementWhileMoving = true;
    private bool _autoHeal;
    private int _healHpThreshold = (int)RedMageSettings.DefaultHealThreshold;

    public void SetActions(
        bool corps,
        bool engage,
        bool displace,
        bool reserveCorps,
        bool reserveDisplace,
        bool holdDisplacementWhileMoving = true) =>
        (_autoCorps, _autoEngage, _autoDisplace, _reserveCorps, _reserveDisplace, _holdDisplacementWhileMoving) =
            (corps, engage, displace, reserveCorps, reserveDisplace, holdDisplacementWhileMoving);

    /// <summary>更新自动治疗开关与血量阈值（百分比，已由滑块约束在 1–100）。</summary>
    public void SetHeal(bool heal, double thresholdPercent)
    {
        _autoHeal = heal;
        var valid = double.IsFinite(thresholdPercent) ? thresholdPercent : RedMageSettings.DefaultHealThreshold;
        _healHpThreshold = (int)Math.Clamp(Math.Round(valid), 1, 100);
    }
    private bool _countdownPull;
    internal bool CustomOpener { get; set; } = true;
    private bool _firstBlade;
    private bool _wasHardcasting;
    private long _dualcastPendingUntilMs = long.MinValue;
    private long _combatStartSampledAtMs = long.MinValue;
    private long _packMetricsSampledAtMs = long.MinValue;
    private ulong _packMetricsTargetId;
    private int _packMetricsEntityCount = -1;
    private DungeonPackMetrics _packMetrics;

    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public byte WhiteMana { get; private set; }
    public byte BlackMana { get; private set; }
    public byte ManaStacks { get; private set; }
    public bool DualcastActive { get; private set; }
    public long EmboldenRemainingMs { get; private set; }
    public long EmboldenCooldownMs { get; private set; }
    public byte MagickedSwordplayStacks { get; private set; }

    public void Reset()
    {
        _timeline.Reset();
        _inCombat = false;
        _countdownPull = _firstBlade = _wasHardcasting = false;
        _dualcastPendingUntilMs = long.MinValue;
        _combatStartSampledAtMs = long.MinValue;
        _packMetricsSampledAtMs = long.MinValue;
        _packMetricsTargetId = 0;
        _packMetricsEntityCount = -1;
        _packMetrics = default;
        WhiteMana = 0;
        BlackMana = 0;
        ManaStacks = 0;
        DualcastActive = false;
        EmboldenRemainingMs = 0;
        EmboldenCooldownMs = 0;
        MagickedSwordplayStacks = 0;
        Trace.Clear();
    }

    public void Observe(ICombatFrame frame)
    {
        _timeline.Refresh(timelineSource);
        var inCombat = frame.Encounter.InCombat == true;
        if (!inCombat)
        {
            if (_inCombat) _countdownPull = false;
            if (frame.Encounter.CountdownRemainingMs > 0) _countdownPull = CustomOpener;
            _firstBlade = false;
        }
        else if (frame.Player.Combo is { RemainingMs: > 0, LastActionId: var last }
            && (NormalizeBlade(last) == EnchantedRiposte.CanonicalId || last == Riposte.CanonicalId))
            _firstBlade = true;
        if (inCombat && !_inCombat)
            _combatStartSampledAtMs = frame.Header.SampledAtMs;
        else if (!inCombat)
            _combatStartSampledAtMs = long.MinValue;
        _inCombat = inCombat;

        var gauge = frame.JobGauge?.RedMage;
        WhiteMana = gauge?.WhiteMana ?? 0;
        BlackMana = gauge?.BlackMana ?? 0;
        ManaStacks = gauge?.ManaStacks ?? 0;
        DualcastActive = Remaining(frame, DualcastStatus) > 0;
        if (DualcastActive)
        {
            _wasHardcasting = false;
            _dualcastPendingUntilMs = long.MinValue;
        }
        else if (frame.Player.IsCasting == true && frame.Player.IsMoving != true && frame.Player.CastActionId is > 0)
        {
            _wasHardcasting = true;
        }
        else if (_wasHardcasting)
        {
            _wasHardcasting = false;
            if (frame.Player.IsMoving != true && frame.Player.IsDead != true)
                _dualcastPendingUntilMs = frame.Header.SampledAtMs + 350;
        }
        EmboldenRemainingMs = Math.Max(0, Remaining(frame, EmboldenSelfStatus));
        EmboldenCooldownMs = Math.Max(0, FrameQuery.Action(frame, Embolden.Key)?.CooldownRemainingMs ?? 0);
        MagickedSwordplayStacks = (byte)Stacks(frame, MagickedSwordplayStatus);
    }

    public ResolverResult Gcd(ICombatFrame frame, IResolverContext? context = null)
    {
        if (TryHeal(frame, out var heal))
        {
            RecordDecision(frame.Header.SampledAtMs, ResolverLane.Gcd, "rdm-heal", in heal);
            return heal;
        }

        var result = TrySuggested(frame, ActionKind.Gcd, context, out var suggested)
            ? suggested
            : PickGcd(frame, context: context);
        if (result.Outcome == ResolverOutcome.NoDecision
            && frame.ExecutionWindow is { CanSubmitIdleOgcd: true, CanSubmitOgcd: false, OgcdQueueOpen: true }
            && PickOgcd(frame, context: context) is { Outcome: ResolverOutcome.Execute } idleOgcd
            && (idleOgcd.Intent.ActionKey != Acceleration.Key && idleOgcd.Intent.ActionKey != Swiftcast.Key
                || frame.Player.IsMoving == true))
        {
            result = ResolverResult.Execute(idleOgcd.Intent with { AllowIdleOgcd = true });
        }
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Gcd, "rdm-gcd", in result);
        return result;
    }

    /// <summary>
    /// 战斗中自身或可达队友血量低于阈值时，在非魔元/收尾连击且可站桩或持有瞬发时，对血量最低者施放赤治疗。
    /// </summary>
    private bool TryHeal(ICombatFrame frame, out ResolverResult result)
    {
        result = ResolverResult.NoDecision;
        if (!_autoHeal || frame.Encounter.InCombat != true || !frame.ExecutionWindow.CanSubmitGcd
            || !TryState(frame, out var level, out var gauge)
            || level < VercureLevel || IsInCombo(in gauge, NormalizedCombo(frame)) || !Ready(frame, Vercure))
            return false;

        if (FrameQuery.CannotHardcast(frame)
            && FrameQuery.Action(frame, Vercure.Key) is not { CastTimeMs: 0 }
            && Remaining(frame, DualcastStatus) <= 0
            && Remaining(frame, SwiftcastStatus) <= 0)
            return false;

        ulong targetId = 0;
        var lowest = _healHpThreshold;
        if (frame.Player is { IsDead: false, ObjectId: not 0 } player
            && FrameQuery.HpPercent(player) is { } selfHp && selfHp < lowest)
        {
            lowest = selfHp;
            targetId = player.ObjectId;
        }

        foreach (ref readonly var member in frame.Party.Span)
        {
            if (!PartyQuery.IsAllyReachable(frame, member, HealRange)
                || FrameQuery.HpPercent(member) is not { } hp || hp >= lowest)
                continue;
            lowest = hp;
            targetId = member.ObjectId;
        }

        if (targetId == 0)
            return false;

        var target = targetId == frame.Player.ObjectId
            ? ActionTarget.Self
            : ActionTarget.ForObjectId(targetId);
        result = IntentBuild.Gcd(Vercure.Key, target);
        return true;
    }

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext? context = null)
    {
        var result = TrySuggested(frame, ActionKind.Ogcd, context, out var suggested)
            ? suggested
            : PickOgcd(frame, context: context);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Ogcd, "rdm-ogcd", in result);
        return result;
    }

    public ResolverResult IdleOgcd(ICombatFrame frame, IResolverContext? context = null)
    {
        var result = PickOgcd(frame, context: context);
        if (result.Outcome != ResolverOutcome.Execute || !result.Intent.AllowIdleOgcd)
            return ResolverResult.NoDecision;

        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Always, "rdm-idle-ogcd", in result);
        return result;
    }

    internal void RecordDecision(long sampledAtMs, ResolverLane lane, string ruleId, in ResolverResult result)
    {
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(sampledAtMs, lane, ruleId, result.Intent.ActionKey);
    }

    private bool TrySuggested(ICombatFrame frame, ActionKind kind, ICallbackContext? context, out ResolverResult result)
    {
        result = ResolverResult.NoDecision;
        var advice = frame.AoeTargeting;
        if (frame.AoeDisabled || !advice.IsValid
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || FrameQuery.Action(frame, advice.ActionKey) is not { TargetCompatibility: ActionTargetCompatibility.Hostile }
            || !TargetSelection.TryFindEntity(frame, advice.ObjectId, out var candidate)
            || !RedMageTargeting.CanAim(frame, candidate, advice.ActionKey))
            return false;

        var decision = kind == ActionKind.Gcd
            ? PickGcd(frame, candidate, context: context)
            : PickOgcd(frame, candidate, context: context);
        if (decision.Outcome != ResolverOutcome.Execute || decision.Intent.ActionKey != advice.ActionKey)
            return false;

        result = ResolverResult.Execute(decision.Intent with { Target = ActionTarget.ForObjectId(advice.ObjectId) });
        return true;
    }

    internal ResolverResult PickGcd(ICombatFrame frame, EntitySnapshot? aimedAt = null,
        int? circleHits = null, int? coneHits = null, bool forecast = false, ICallbackContext? context = null)
    {
        if ((!forecast && !frame.ExecutionWindow.CanSubmitGcd)
            || !TryState(frame, out var level, out var gauge)
            || !TryAttackTarget(frame, aimedAt, out var target, out var native))
            return ResolverResult.NoDecision;

        if (frame.Encounter.InCombat != true && !frame.IsProactiveAttack)
            return PickPrecombatGcd(frame, level, gauge, target, native);

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var nextDowntimeInMs = _timeline.NextDowntimeInMs(nowMs);
        var fightEnding = fightRemainingMs <= FightEndDumpMs;
        var downtimeImminent = nextDowntimeInMs is > 0 and <= DowntimeDumpMs;

        bool CanUse(ActionCatalogEntry action) => Ready(frame, action, native, forecast);

        var cannotHardcast = FrameQuery.CannotHardcast(frame);
        var statusLeadMs = forecast ? 0L : (frame.ExecutionWindow.GcdRemainingMs is > 0 and var rem ? rem + 50L : 0L);
        var dualcast = Remaining(frame, DualcastStatus) > statusLeadMs;
        var swift = Remaining(frame, SwiftcastStatus) > statusLeadMs;
        var accel = Remaining(frame, AccelerationStatus) > statusLeadMs;
        var grandImpactLeft = Math.Max(0L, Remaining(frame, GrandImpactReadyStatus) - statusLeadMs);
        var verfireLeft = Math.Max(0L, Remaining(frame, VerfireReadyStatus) - statusLeadMs);
        var verstoneLeft = Math.Max(0L, Remaining(frame, VerstoneReadyStatus) - statusLeadMs);
        var swordplayLeft = Math.Max(0L, Remaining(frame, MagickedSwordplayStatus) - statusLeadMs);
        var swordplay = swordplayLeft > 0 ? Stacks(frame, MagickedSwordplayStatus) : 0;
        var manaficationRange = HasStatus(frame, ManaficationStatus);
        var emboldenLeft = Remaining(frame, EmboldenSelfStatus);
        var emboldenCd = EmboldenCooldown(frame);
        var raidBuffLeft = RaidBuffQuery.ActiveRemainingMs(frame, target.ObjectId, excludePlayerSource: true);
        var inBurst = emboldenLeft > 0 || raidBuffLeft > 0;

        var combo = frame.Player.Combo is { RemainingMs: > 0, LastActionId: var comboId } ? NormalizeBlade(comboId) : 0u;
        var cHits = CircleHits(frame, target, circleHits);
        var mHits = ConeHits(frame, target, coneHits);
        var aoeSpell = cHits >= 3;
        var aoeCleve2 = cHits >= 2;
        var aoeMelee = mHits >= 3 && level >= MoulinetLevel;
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, RedMageSettings.DungeonSaveBurst, true);
        var pack = MeasurePack(frame, in target);
        var holdDungeonBurst = pack.IsDungeonTrash && saveBurst && !pack.HasHealthyPack();

        var white = gauge.WhiteMana;
        var black = gauge.BlackMana;
        var stacks = gauge.ManaStacks;

        // 硬读条刚结束而连续咏唱状态尚在 300ms 结算途中时，在预排队窗口内稍候状态落地，避免误排短读条吞掉连续咏唱。
        if (!forecast && !dualcast && !swift && !accel && grandImpactLeft == 0
            && stacks == 0 && combo == 0 && swordplay == 0
            && frame.Header.SampledAtMs < _dualcastPendingUntilMs
            && (frame.ExecutionWindow.GcdRemainingMs ?? 0) > 150)
            return ResolverResult.NoDecision;

        // 1. 决断 / 焦热 / 赤核爆 / 赤神圣收尾连击优先完成，防止魔元化或连击超时断裂（缺蓝等跳且显贵冲击濒临过期时先救 0 蓝瞬发触发）。
        if (combo == Scorch.CanonicalId && level >= ResolutionLevel)
        {
            if (CanUse(Resolution))
                return Hit(Resolution);
            if (grandImpactLeft is > 0 and <= 2_500 && level >= GrandImpactLevel && CanUse(GrandImpact))
                return Hit(GrandImpact);
            if (frame.Player.CurrentMp < 400)
                return ResolverResult.NoDecision;
        }
        if ((combo == Verflare.CanonicalId || combo == Verholy.CanonicalId) && level >= ScorchLevel)
        {
            if (CanUse(Scorch))
                return Hit(Scorch);
            if (grandImpactLeft is > 0 and <= 2_500 && level >= GrandImpactLevel && CanUse(GrandImpact))
                return Hit(GrandImpact);
            if (frame.Player.CurrentMp < 400)
                return ResolverResult.NoDecision;
        }
        if (stacks >= ManaStacksCap && level >= VerflareLevel)
        {
            if (PickFinisher(frame, level, white, black, verfireLeft, verstoneLeft, native, forecast) is { } finisher)
                return Hit(finisher);
            if (frame.Player.CurrentMp < 400)
                return ResolverResult.NoDecision;
        }

        // 2. 已开启的魔法剑技连击优先打完。
        var first = manaficationRange ? RangedRiposte : EnchantedRiposte;
        var second = manaficationRange ? RangedZwerchhau : EnchantedZwerchhau;
        var third = manaficationRange ? RangedRedoublement : EnchantedRedoublement;
        bool CanReachBlade(ActionCatalogEntry blade) => CanReach(frame, blade, target, manaficationRange ? SpellRange : MeleeRange);
        if (combo == EnchantedMoulinetDeux.CanonicalId
            && CanReach(frame, EnchantedMoulinetTrois, target, MoulinetRange)
            && CanUse(EnchantedMoulinetTrois))
            return Hit(EnchantedMoulinetTrois);
        if (combo == EnchantedMoulinet.CanonicalId
            && CanReach(frame, EnchantedMoulinetDeux, target, MoulinetRange)
            && CanUse(EnchantedMoulinetDeux))
            return Hit(EnchantedMoulinetDeux);
        if ((combo == EnchantedZwerchhau.CanonicalId || combo == Zwerchhau.CanonicalId)
            && level >= RedoublementLevel && CanReachBlade(third) && CanUse(third))
            return Hit(third);
        if ((combo == EnchantedRiposte.CanonicalId || combo == Riposte.CanonicalId)
            && level >= ZwerchhauLevel && CanReachBlade(second) && CanUse(second))
            return Hit(second);

        var grandImpactReady = grandImpactLeft > 0 && level >= GrandImpactLevel && CanUse(GrandImpact);
        if (_countdownPull && nowMs < 10_000 && !dualcast && grandImpactReady)
            return Hit(GrandImpact);

        // 3. 临期显贵冲击或短冷却能力技待织入时优先使用瞬发显贵冲击打开插槽，防止短冷却空转或触发过期。
        var shortCdWaiting = !dualcast && !swift && !accel && ShortCooldownSoonOrReady(frame, 2_200);
        if (grandImpactReady && (grandImpactLeft <= UrgentProcMs || shortCdWaiting))
            return Hit(GrandImpact);

        // 4. 消耗连续咏唱 / 促进 / 即刻咏唱打出瞬发高威长读条魔法（双决断爆发期内魔法剑连击优先于促进消费）。
        var spendAccelNow = accel && !(emboldenLeft > 0 && swordplay > 0);
        if (dualcast || swift || spendAccelNow)
        {
            if (aoeSpell || (aoeCleve2 && accel && !dualcast))
            {
                if (level >= ImpactLevel && CanUse(Impact))
                    return Hit(Impact);
                if (level >= ScatterLevel && CanUse(Scatter))
                    return Hit(Scatter);
            }

            if (PickDualcastSpell(frame, level, white, black, verfireLeft, verstoneLeft, native, forecast) is { } longSpell)
                return Hit(longSpell);
        }

        // 5. 进近战魔法剑连击（魔法剑术充能 / 爆发期 / 终战停手 / 防止魔元溢出）。
        var doubleWindow = IsRepeatBurst(frame, level, nowMs) && !frame.BurstDisabled
            && !fightEnding && !downtimeImminent && emboldenLeft == 0;
        var shouldEnterMelee = ShouldEnterMelee(frame, level, white, black, swordplay, swordplayLeft,
            manaficationRange, dualcast, emboldenLeft, emboldenCd, raidBuffLeft, doubleWindow,
            fightEnding, downtimeImminent, inBurst, holdDungeonBurst);

        if (shouldEnterMelee)
        {
            // 完整近战+收尾连击需约 12.7s；多目标临近窗口、非爆发期临期显贵冲击或目标即将全部离场时先兑现预备，避免连击途中过期。
            if (grandImpactReady && ((cHits >= 2 && grandImpactLeft <= 13_500)
                || (emboldenLeft == 0 && swordplay == 0 && grandImpactLeft <= 10_000)
                || NoTargetBeforeProcExpires(nowMs, grandImpactLeft, frame.ExecutionWindow.GcdRemainingMs ?? 0)))
                return Hit(GrandImpact);
            if (aoeMelee && CanReach(frame, EnchantedMoulinet, target, MoulinetRange) && CanUse(EnchantedMoulinet))
                return Hit(EnchantedMoulinet);
            if (CanReachBlade(first) && CanUse(first))
                return Hit(first);
        }

        // 6. 显贵冲击（600p 瞬发，不消耗连续咏唱且提供双插能力技窗口）。
        if (grandImpactReady)
            return Hit(GrandImpact);

        // 7. 移动、禁读条或终战最后时刻用魔续斩兜底，避免断 GCD。
        if (CanUse(EnchantedReprise) && white >= RepriseManaCost && black >= RepriseManaCost
            && (cannotHardcast || (fightEnding && fightRemainingMs <= 2_600)))
            return Hit(EnchantedReprise);

        if (cannotHardcast)
            return ResolverResult.NoDecision;

        // 8. 常规读条起步：群怪用赤震雷/赤烈风，单体优先平衡消耗赤火炎/赤飞石，再回退激荡/震荡/摇荡。
        if (aoeSpell)
        {
            if (PickAoeStarter(frame, level, white, black, native, forecast) is { } aoeStarter)
                return Hit(aoeStarter);
        }

        if (PickSingleProc(frame, level, white, black, verfireLeft, verstoneLeft, native, forecast) is { } procSpell)
            return Hit(procSpell);

        if (PickJolt(frame, level, native, forecast) is { } joltSpell)
            return Hit(joltSpell);

        return CanReach(frame, Riposte, target, MeleeRange) && CanUse(Riposte) ? Hit(Riposte) : ResolverResult.NoDecision;
    }

    private bool NoTargetBeforeProcExpires(long nowMs, long remainingMs, long gcdRemainingMs)
    {
        if (timelineSource?.Current?.Targets is not { Count: > 0 } targets)
            return false;

        var nextGcdInMs = gcdRemainingMs + EnchantedMeleeShortRecastMs;
        for (var i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            if (target.SpawnMs - nowMs >= remainingMs || target.DespawnMs - nowMs <= nextGcdInMs)
                continue;
            var intervals = target.Targetable;
            if (intervals.Count == 0)
                return false;
            for (var j = 0; j < intervals.Count; j++)
                if (intervals[j].StartMs - nowMs < remainingMs && intervals[j].EndMs - nowMs > nextGcdInMs)
                    return false;
        }
        return true;
    }

    private static ResolverResult PickPrecombatGcd(
        ICombatFrame frame, byte level, RedMageGauge gauge, in EntitySnapshot target, ulong? native)
    {
        if (TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown || target.InCombat != true)
            return ResolverResult.NoDecision;

        var cannotHardcast = FrameQuery.CannotHardcast(frame);
        var dualcast = Remaining(frame, DualcastStatus) > 0;
        var swift = Remaining(frame, SwiftcastStatus) > 0;
        var accel = Remaining(frame, AccelerationStatus) > 0;
        var grandImpactLeft = Remaining(frame, GrandImpactReadyStatus);
        var verfireLeft = Remaining(frame, VerfireReadyStatus);
        var verstoneLeft = Remaining(frame, VerstoneReadyStatus);
        var cHits = CircleHits(frame, target, null);
        var aoeSpell = cHits >= 3;
        var aoeCleve2 = cHits >= 2;

        if (grandImpactLeft > 0 && level >= GrandImpactLevel && Ready(frame, GrandImpact, native))
            return Hit(GrandImpact);

        if (dualcast || swift || accel)
        {
            if (aoeSpell || (aoeCleve2 && accel && !dualcast))
            {
                if (level >= ImpactLevel && Ready(frame, Impact, native))
                    return Hit(Impact);
                if (level >= ScatterLevel && Ready(frame, Scatter, native))
                    return Hit(Scatter);
            }

            if (PickDualcastSpell(frame, level, gauge.WhiteMana, gauge.BlackMana, verfireLeft, verstoneLeft, native, forecast: false) is { } instantSpell)
                return Hit(instantSpell);
        }

        if (cannotHardcast)
            return ResolverResult.NoDecision;

        if (aoeSpell && PickAoeStarter(frame, level, gauge.WhiteMana, gauge.BlackMana, native, forecast: false) is { } aoeStarter)
            return Hit(aoeStarter);

        if (PickSingleProc(frame, level, gauge.WhiteMana, gauge.BlackMana, verfireLeft, verstoneLeft, native, forecast: false) is { } procSpell)
            return Hit(procSpell);

        return PickJolt(frame, level, native, forecast: false) is { } jolt ? Hit(jolt) : ResolverResult.NoDecision;
    }

    internal ResolverResult PickOgcd(ICombatFrame frame, EntitySnapshot? aimedAt = null,
        int? circleHits = null, ICallbackContext? context = null)
    {
        if (!TryState(frame, out var level, out var gauge) || frame.Encounter.InCombat != true
            || !TryAttackTarget(frame, aimedAt, out var target, out var native))
            return ResolverResult.NoDecision;

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var nextDowntimeInMs = _timeline.NextDowntimeInMs(nowMs);
        var fightEnding = fightRemainingMs <= FightEndDumpMs;
        var downtimeImminent = nextDowntimeInMs is > 0 and <= DowntimeDumpMs;
        var timelineBurstHold = IsTimelineBurstHeld(nowMs, fightRemainingMs);
        var downtimeBurstHold = nextDowntimeInMs is > 0 and <= 10_000;
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, RedMageSettings.DungeonSaveBurst, true);
        var pack = MeasurePack(frame, in target);
        var holdDungeonBurst = pack.IsDungeonTrash && saveBurst && !pack.HasHealthyPack();
        var dyingDungeonTrash = pack.IsDungeonTrash && saveBurst && pack.IsDyingPack();

        var emboldenLeft = Remaining(frame, EmboldenSelfStatus);
        var emboldenCd = EmboldenCooldown(frame);
        var emboldenReady = !frame.BurstDisabled && level >= EmboldenLevel && Ready(frame, Embolden);
        var waitForAllyEmbolden = !frame.BurstDisabled
            && PartyBuffOverlapQuery.HasOtherPartyMemberBuff(frame, EmboldenPartyStatus, emboldenReady ? 0 : emboldenCd);
        var raidBuffLeft = RaidBuffQuery.ActiveRemainingMs(frame, target.ObjectId, excludePlayerSource: true);
        var inBurst = emboldenLeft > 0 || raidBuffLeft > 0 || fightEnding;
        var swordplay = Stacks(frame, MagickedSwordplayStatus);
        var combo = NormalizedCombo(frame);
        var inCombo = IsInCombo(in gauge, combo);

        // 1. 鼓励：避开队友同源鼓励与时间轴禁爆发/停手窗口，开窗即织入以覆盖整轮近战与能力技爆发。
        var waitForBlade = _countdownPull && level >= ManaficationLevel && !_firstBlade && nowMs < 12_000;
        var doubleWindow = IsRepeatBurst(frame, level, nowMs) && !fightEnding && !downtimeImminent;
        var thirdBlade = gauge.ManaStacks >= ManaStacksCap;
        var secondBlade = gauge.ManaStacks == 2 && (combo == Zwerchhau.CanonicalId || combo == EnchantedZwerchhau.CanonicalId);
        var bladeWindow = frame.ExecutionWindow;
        var secondWeaveClose = Math.Max(600L, bladeWindow.WeaveLockBudgetMs ?? 600)
            + (bladeWindow.EstimatedLatencyMs ?? 0) + (bladeWindow.SafetyMarginMs ?? 0);
        var lateSecond = secondBlade && emboldenCd == 0
            && !Ready(frame, Fleche, native) && !Ready(frame, ContreSixte, native)
            && ShortCooldownSoon(frame, EnchantedRedoublementRecastMs)
            && bladeWindow.GcdRemainingMs is { } bladeLeft && bladeLeft <= EnchantedMeleeShortRecastMs / 2
            && bladeLeft >= secondWeaveClose;
        // 够不到第一剑时，先开鼓励再用魔元化切到远程剑技，避免等不到第二剑。
        var rangedBurst = doubleWindow && emboldenReady && !inCombo && Ready(frame, Manafication)
            && !CanReach(frame, EnchantedRiposte, target, MeleeRange)
            && CanReach(frame, RangedRiposte, target, SpellRange);
        if ((!doubleWindow || thirdBlade || lateSecond || rangedBurst)
            && !waitForBlade && emboldenReady && !holdDungeonBurst && !waitForAllyEmbolden
            && !timelineBurstHold && !downtimeBurstHold && fightRemainingMs > 8_000)
            return SelfAbility(Embolden, allowIdle: true);

        // 第二剑只有一个插槽。短 CD 已转好时留到第三剑后双插鼓励、魔元化，避免拖到收尾。
        if (doubleWindow && secondBlade && emboldenReady && !holdDungeonBurst && !waitForAllyEmbolden
            && !timelineBurstHold && !downtimeBurstHold && fightRemainingMs > 8_000)
        {
            if (Ready(frame, Fleche, native)) return Strike(Fleche);
            if (Ready(frame, ContreSixte, native)) return Strike(ContreSixte);
            return default;
        }

        // 鼓励的冷却可能先于自身状态回报。缺失冷却数据时不能用 EmboldenCooldown 的默认值。
        var justEmboldened = FrameQuery.Action(frame, Embolden.Key) is
            { IsUnlocked: true, CooldownRemainingMs: > EmboldenRecastMs - 2_200 and <= EmboldenRecastMs };
        var pairedWindow = doubleWindow && thirdBlade && (emboldenLeft > 0 || justEmboldened);
        // 漏掉第二插时等收尾结束再补，不能打断赤核爆、赤神圣或焦热。
        var recoverAfterFinisher = doubleWindow && !inCombo && emboldenLeft > 0;
        var manaHigh = Math.Min(gauge.WhiteMana, gauge.BlackMana) >= 50 && Math.Max(gauge.WhiteMana, gauge.BlackMana) >= 82;
        if (!frame.BurstDisabled && level >= ManaficationLevel && swordplay == 0 && !HasStatus(frame, MagickedSwordplayStatus)
            && !holdDungeonBurst
            && ((!doubleWindow && !inCombo && !manaHigh) || pairedWindow || recoverAfterFinisher)
            && !timelineBurstHold && !downtimeBurstHold && fightRemainingMs > 8_000
            && (!waitForAllyEmbolden || pairedWindow || recoverAfterFinisher))
        {
            if (Ready(frame, Manafication))
                return SelfAbility(Manafication);
            if (pairedWindow && FrameQuery.Action(frame, Manafication.Key) is
                { IsUnlocked: true, CooldownRemainingMs: >= 0 and <= 300 })
                return ResolverResult.NoDecision;
        }

        // 起手后优先消化短 CD，但不抢第三剑双插或即将过期的触发。
        var sustained = nowMs >= 30_000 || (_combatStartSampledAtMs != long.MinValue
            && frame.Header.SampledAtMs - _combatStartSampledAtMs >= 30_000);
        if (sustained && !(doubleWindow && thirdBlade && emboldenLeft > 0 && swordplay == 0)
            && Remaining(frame, ThornedFlourishStatus) is not (> 0 and <= 2_000)
            && Remaining(frame, PrefulgenceReadyStatus) is not (> 0 and <= 2_000))
        {
            if (level >= FlecheLevel && Ready(frame, Fleche, native)) return Strike(Fleche);
            if (level >= ContreSixteLevel && Ready(frame, ContreSixte, native)) return Strike(ContreSixte);
        }

        // 3. 荆棘环绕（鼓励附带）与光芒四射（魔元化附带）：四人本残血收尾且余量充足时留给下一波怪群。
        var thornedLeft = Remaining(frame, ThornedFlourishStatus);
        if (thornedLeft > 0 && level >= ViceOfThornsLevel && Ready(frame, ViceOfThorns, native)
            && (!holdDungeonBurst || thornedLeft <= 6_000))
            return Strike(ViceOfThorns);

        var prefulgenceLeft = Remaining(frame, PrefulgenceReadyStatus);
        if (prefulgenceLeft > 0 && level >= PrefulgenceLevel && Ready(frame, Prefulgence, native)
            && (!dyingDungeonTrash || prefulgenceLeft <= 6_000)
            && (inBurst || downtimeImminent || prefulgenceLeft <= 6_000 || emboldenCd > 10_000 || fightRemainingMs <= 6_000))
            return Strike(Prefulgence);

        // 4. 飞刺与六分反击：高威力短冷却，卡 CD 释放。
        if (level >= FlecheLevel && Ready(frame, Fleche, native))
            return Strike(Fleche);
        if (level >= ContreSixteLevel && Ready(frame, ContreSixte, native))
            return Strike(ContreSixte);

        var reserveThirdBladeDoubleWeave = doubleWindow && thirdBlade && (emboldenLeft > 0 || emboldenCd == 0) && swordplay == 0;

        // 本窗口还能插入即将转好的短 CD 时，避免用低优先级能力技占掉最后一个插槽（对齐宿主安全余量）。
        var weaveMs = Math.Max(600L, bladeWindow.WeaveLockBudgetMs ?? 600)
            + (bladeWindow.EstimatedLatencyMs ?? 0)
            + (bladeWindow.SafetyMarginMs ?? 0);
        if (sustained && bladeWindow.GcdRemainingMs is { } left && left > weaveMs
            && ShortCooldownSoon(frame, Math.Min(weaveMs, left - weaveMs)))
            return ResolverResult.NoDecision;

        // 5. 促进：不覆盖已有促进/显贵冲击/连续咏唱，防满层溢出或服务爆发/移动。
        var moving = frame.Player.IsMoving == true;
        var holdDisplacementWhileMoving = SettingQuery.ReadBoolOrDefault(
            context, RedMageSettings.HoldDisplacementWhileMoving, _holdDisplacementWhileMoving);
        var blockMovementDisplacement = moving && holdDisplacementWhileMoving;
        var gcdLeadMs = Math.Max(0L, bladeWindow.GcdRemainingMs ?? 0L);
        var dualcast = HasStatus(frame, DualcastStatus);
        var swiftActive = HasStatus(frame, SwiftcastStatus);
        var accelActive = HasStatus(frame, AccelerationStatus);
        var grandImpactActive = HasStatus(frame, GrandImpactReadyStatus);
        var dualcastReadyForNextGcd = Remaining(frame, DualcastStatus) > gcdLeadMs;
        var swiftReadyForNextGcd = Remaining(frame, SwiftcastStatus) > gcdLeadMs;
        var accelReadyForNextGcd = Remaining(frame, AccelerationStatus) > gcdLeadMs;
        var grandImpactReadyForNextGcd = Remaining(frame, GrandImpactReadyStatus) > gcdLeadMs
            && level >= GrandImpactLevel
            && Ready(frame, GrandImpact, native, forecast: true);
        var manaficationRange = HasStatus(frame, ManaficationStatus);
        var swordplayLeft = Math.Max(0L, Remaining(frame, MagickedSwordplayStatus) - gcdLeadMs);
        var firstBlade = manaficationRange ? RangedRiposte : EnchantedRiposte;
        var secondBladeAction = manaficationRange ? RangedZwerchhau : EnchantedZwerchhau;
        var thirdBladeAction = manaficationRange ? RangedRedoublement : EnchantedRedoublement;
        var aoeMelee = ConeHits(frame, target, null) >= 3 && level >= MoulinetLevel;
        var meleeWindowActive = doubleWindow && emboldenLeft == 0 && !frame.BurstDisabled;
        var canEnterMeleeNow = ShouldEnterMelee(frame, level, gauge.WhiteMana, gauge.BlackMana, swordplay,
                swordplayLeft, manaficationRange, dualcast, emboldenLeft, emboldenCd, raidBuffLeft,
                meleeWindowActive, fightEnding, downtimeImminent, inBurst, holdDungeonBurst)
            && ((aoeMelee && CanReach(frame, EnchantedMoulinet, target, MoulinetRange)
                    && Ready(frame, EnchantedMoulinet, native, forecast: true))
                || (CanReach(frame, firstBlade, target, manaficationRange ? SpellRange : MeleeRange)
                    && Ready(frame, firstBlade, native, forecast: true)));
        var hasReadyInstantForMovement =
            dualcastReadyForNextGcd
            || swiftReadyForNextGcd
            || accelReadyForNextGcd
            || grandImpactReadyForNextGcd
            || (combo == Scorch.CanonicalId && level >= ResolutionLevel && Ready(frame, Resolution, native, forecast: true))
            || ((combo == Verflare.CanonicalId || combo == Verholy.CanonicalId)
                && level >= ScorchLevel && Ready(frame, Scorch, native, forecast: true))
            || (gauge.ManaStacks >= ManaStacksCap && level >= VerflareLevel
                && (Ready(frame, Verflare, native, forecast: true) || (level >= VerholyLevel && Ready(frame, Verholy, native, forecast: true))))
            || (combo == EnchantedMoulinetDeux.CanonicalId
                && CanReach(frame, EnchantedMoulinetTrois, target, MoulinetRange)
                && Ready(frame, EnchantedMoulinetTrois, native, forecast: true))
            || (combo == EnchantedMoulinet.CanonicalId
                && CanReach(frame, EnchantedMoulinetDeux, target, MoulinetRange)
                && Ready(frame, EnchantedMoulinetDeux, native, forecast: true))
            || ((combo == EnchantedZwerchhau.CanonicalId || combo == Zwerchhau.CanonicalId)
                && level >= RedoublementLevel
                && CanReach(frame, thirdBladeAction, target, manaficationRange ? SpellRange : MeleeRange)
                && Ready(frame, thirdBladeAction, native, forecast: true))
            || ((combo == EnchantedRiposte.CanonicalId || combo == Riposte.CanonicalId)
                && level >= ZwerchhauLevel
                && CanReach(frame, secondBladeAction, target, manaficationRange ? SpellRange : MeleeRange)
                && Ready(frame, secondBladeAction, native, forecast: true))
            || canEnterMeleeNow;
        var entryMana = MeleeEntryManaCost(level);
        var holdMeleeForEmbolden = doubleWindow
            ? !frame.BurstDisabled && emboldenCd <= 40_000 && emboldenCd > ThirdBladeWeaveLeadMs(frame) && Math.Min(gauge.WhiteMana, gauge.BlackMana) < 100
            : !HasStatus(frame, ManaficationStatus) && !frame.BurstDisabled && !fightEnding && !downtimeImminent
                && emboldenLeft == 0 && raidBuffLeft == 0 && emboldenCd <= EmboldenHoldWindowMs
                && Math.Min(gauge.WhiteMana, gauge.BlackMana) < 82 && Math.Max(gauge.WhiteMana, gauge.BlackMana) < 92;
        var nextGcdEntersMelee = Math.Min(gauge.WhiteMana, gauge.BlackMana) >= entryMana && !holdMeleeForEmbolden;
        var canShift = sustained && !inCombo && swordplay == 0 && !dualcast && !accelActive
            && !grandImpactActive && !swiftActive && !downtimeImminent
            && !reserveThirdBladeDoubleWeave && !nextGcdEntersMelee;
        if (canShift && !holdDungeonBurst && NeedsInstantWindow(frame, level))
        {
            if (level >= GrandImpactLevel && Ready(frame, Acceleration)) return SelfAbility(Acceleration);
            if (level >= SwiftcastLevel && Ready(frame, Swiftcast)) return SelfAbility(Swiftcast);
            if (level >= AccelerationLevel && Ready(frame, Acceleration)) return SelfAbility(Acceleration);
        }
        if (!reserveThirdBladeDoubleWeave && !(doubleWindow && emboldenLeft == 0 && emboldenCd <= 8_000)
            && !holdDungeonBurst
            && level >= AccelerationLevel && !accelActive && !grandImpactActive && !dualcast
            && Ready(frame, Acceleration))
        {
            var needProc = !HasStatus(frame, VerfireReadyStatus) && !HasStatus(frame, VerstoneReadyStatus);
            var safeBeforeDowntime = nextDowntimeInMs <= 0 || nextDowntimeInMs > 16_000;
            var aoe2 = CircleHits(frame, target, circleHits) >= 2 && !inCombo && swordplay == 0 && !nextGcdEntersMelee;
            var capSoon = WillCap(frame, Acceleration, 2_500);
            var spareCharge = FrameQuery.Action(frame, Acceleration.Key) is { CurrentCharges: >= 2 };
            var preDowntime = nextDowntimeInMs is > 5_500 and <= 10_000 && !inCombo && !nextGcdEntersMelee;
            if (!(moving && hasReadyInstantForMovement)
                && ((moving && !hasReadyInstantForMovement) || (safeBeforeDowntime && (inBurst || aoe2
                    || (!_countdownPull && !sustained && (capSoon || (spareCharge && needProc)))
                    || (capSoon && !ShortCooldownSoon(frame, 12_000)))) || preDowntime))
                return SelfAbility(Acceleration, allowIdle: moving && !hasReadyInstantForMovement);
        }

        // 6. 交剑、移转与短兵相接：爆发期/终战倾泻，平时保留一层防溢出；移动中默认锁住带强制位移的短兵相接与移转，原地交剑照常释放。
        var canEngage = _autoEngage && level >= EngagementLevel && Ready(frame, Engagement, native)
            && CanSpendCharge(frame, Engagement, _reserveDisplace)
            && CanReach(frame, Engagement, target, MeleeRange);
        if (canEngage && (inBurst || downtimeImminent || WillCap(frame, Engagement, ChargeOvercapBufferMs)))
            return Strike(Engagement);

        var safeDash = frame.WorldHints.IsDashSafe != false
            && frame.WorldHints.ImminentSpecialMode != WorldSpecialMode.NoMovement;
        var safeBackdash = frame.WorldHints.IsBackdashSafe != false
            && frame.WorldHints.ImminentSpecialMode != WorldSpecialMode.NoMovement;

        if (_autoDisplace && !blockMovementDisplacement && safeBackdash && Ready(frame, Displacement, native)
            && CanSpendCharge(frame, Displacement, _reserveDisplace)
            && CanReach(frame, Displacement, target, DisplacementRange)
            && (inBurst || downtimeImminent || WillCap(frame, Displacement, ChargeOvercapBufferMs)))
            return Strike(Displacement);

        var canCorps = _autoCorps && !blockMovementDisplacement && safeDash && level >= CorpsACorpsLevel && Ready(frame, CorpsACorps, native)
            && CanSpendCharge(frame, CorpsACorps, _reserveCorps)
            && CanReach(frame, CorpsACorps, target, SpellRange);
        if (canCorps && (inBurst || downtimeImminent || WillCap(frame, CorpsACorps, ChargeOvercapBufferMs)))
            return Strike(CorpsACorps);

        // 7. 即刻咏唱：移动救场或将 360p 激荡转化为 440p 赤暴雷/赤暴风（站定前瞻下一发确需读条才释放）。
        if (!(doubleWindow && (emboldenLeft > 0 || emboldenCd <= 8_000))
            && !dyingDungeonTrash
            && level >= SwiftcastLevel && !dualcast && !accelActive && !grandImpactActive
            && gauge.ManaStacks < ManaStacksCap && combo == 0
            && !swiftActive && Ready(frame, Swiftcast))
        {
            var nextGcdNeedsCast = true;
            if (!moving)
            {
                var nextGcd = PickGcd(frame, aimedAt, circleHits, forecast: true, context: context);
                nextGcdNeedsCast = !IsForecastGcdInstant(frame, nextGcd);
            }
            if (!(moving && hasReadyInstantForMovement)
                && ((moving && !hasReadyInstantForMovement)
                    || (nextGcdNeedsCast && (inBurst || (!_countdownPull && !sustained && level < FlecheLevel && emboldenCd > 40_000)))))
                return SelfAbility(Swiftcast, allowIdle: moving && !hasReadyInstantForMovement);
        }

        return ResolverResult.NoDecision;
    }

    private static bool ShortCooldownSoon(ICombatFrame frame, long horizon) =>
        (FrameQuery.Action(frame, Fleche.Key) is { IsUnlocked: true, CooldownRemainingMs: > 0 and var f } && f <= horizon)
        || (!frame.AoeDisabled && FrameQuery.Action(frame, ContreSixte.Key) is { IsUnlocked: true, CooldownRemainingMs: > 0 and var c } && c <= horizon);

    private static bool ShortCooldownSoonOrReady(ICombatFrame frame, long horizon) =>
        (FrameQuery.Action(frame, Fleche.Key) is { IsUnlocked: true, CooldownRemainingMs: >= 0 and var f } && f <= horizon)
        || (!frame.AoeDisabled && FrameQuery.Action(frame, ContreSixte.Key) is { IsUnlocked: true, CooldownRemainingMs: >= 0 and var c } && c <= horizon);

    private static bool NeedsInstantWindow(ICombatFrame frame, byte level)
    {
        var window = frame.ExecutionWindow;
        var left = window.GcdRemainingMs ?? 0;
        var lockMs = Math.Max(600L, window.WeaveLockBudgetMs ?? 600);
        var weaveClose = lockMs + (window.EstimatedLatencyMs ?? 0) + (window.SafetyMarginMs ?? 0);
        if (left < weaveClose || frame.Player.IsCasting == true) return false;
        var gcd = Math.Clamp(window.GcdDurationMs ?? 2500, 1500L, 2500L);
        // 普通短读条接连续咏唱，下个稳定插入点在后一发瞬发动作后摇结束时刻打开。
        var nextWeave = left + gcd + lockMs;
        bool WouldDrift(ActionCatalogEntry action) =>
            FrameQuery.Action(frame, action.Key) is { IsUnlocked: true, CooldownRemainingMs: > 0 and var cd }
            && cd > left - weaveClose && nextWeave - cd > 1_700;
        return (level >= FlecheLevel && WouldDrift(Fleche))
            || (!frame.AoeDisabled && level >= ContreSixteLevel && WouldDrift(ContreSixte));
    }

    // 以第三剑双插的最晚安全起点倒推第一剑，包含当前技能队列剩余时间。
    private static long ThirdBladeWeaveLeadMs(ICombatFrame frame)
    {
        var window = frame.ExecutionWindow;
        var lockMs = Math.Max(600L, window.WeaveLockBudgetMs ?? 600);
        var reserve = 2 * lockMs + (window.EstimatedLatencyMs ?? 0) + (window.SafetyMarginMs ?? 0);
        var latest = Math.Max(0L, EnchantedRedoublementRecastMs - reserve);
        return Math.Max(0L, window.GcdRemainingMs ?? 0) + 2L * EnchantedMeleeShortRecastMs + latest;
    }

    private bool IsRepeatBurst(ICombatFrame frame, byte level, long elapsed) => level >= ResolutionLevel
        && (elapsed >= 60_000 || (_combatStartSampledAtMs != long.MinValue
            && frame.Header.SampledAtMs - _combatStartSampledAtMs >= 60_000));

    private long TimelineNowMs(ICombatFrame frame)
    {
        if (frame.Encounter.InCombat != true)
            return 0;
        var localElapsed = _combatStartSampledAtMs != long.MinValue
            ? Math.Max(0, frame.Header.SampledAtMs - _combatStartSampledAtMs)
            : 0;
        if (frame.Encounter.CombatElapsedMs is { } elapsed)
            return !_timeline.HasFacts && elapsed == 0 ? localElapsed : Math.Max(0, elapsed);
        return localElapsed;
    }

    private bool IsTimelineBurstHeld(long nowMs, long fightRemainingMs)
    {
        if (!_timeline.HasBurstWindows || _timeline.IsBurstAllowed(nowMs))
            return false;
        var nextIn = _timeline.NextAllowedBurstInMs(nowMs);
        return nextIn <= 35_000 && (fightRemainingMs == long.MaxValue || fightRemainingMs > nextIn + 10_000);
    }

    private static bool IsForecastGcdInstant(ICombatFrame frame, in ResolverResult nextGcd)
    {
        if (nextGcd.Outcome != ResolverOutcome.Execute)
            return true;

        var key = nextGcd.Intent.ActionKey;
        if (FrameQuery.Action(frame, key)?.CastTimeMs is { } castMs)
            return castMs <= 0;

        return key == GrandImpact.Key
            || key == EnchantedRiposte.Key || key == RangedRiposte.Key || key == Riposte.Key
            || key == EnchantedZwerchhau.Key || key == RangedZwerchhau.Key || key == Zwerchhau.Key
            || key == EnchantedRedoublement.Key || key == RangedRedoublement.Key || key == Redoublement.Key
            || key == EnchantedMoulinet.Key || key == EnchantedMoulinetDeux.Key || key == EnchantedMoulinetTrois.Key || key == Moulinet.Key
            || key == Verflare.Key || key == Verholy.Key || key == Scorch.Key || key == Resolution.Key
            || key == EnchantedReprise.Key || key == Reprise.Key;
    }

    internal static bool ReadBoolSetting(ICallbackContext? context, string key, bool fallback = true) =>
        SettingQuery.ReadBoolOrDefault(context, key, fallback);

    internal static double ReadFloatSetting(ICallbackContext? context, string key, double fallback) =>
        context is not null
        && context.TryGetSetting(key, out var value)
        && value.Kind == SettingValueKind.FiniteDouble
        && double.IsFinite(value.Number)
            ? value.Number
            : fallback;

    internal static bool TryState(ICombatFrame frame, out byte level, out RedMageGauge gauge)
    {
        gauge = frame.JobGauge?.RedMage ?? default;
        return RoutineGuard.TryActiveLevel(frame, JobId.RedMage, MinLevel, MaxLevel, out level)
            && frame.JobGauge?.RedMage is not null;
    }

    private static uint NormalizedCombo(ICombatFrame frame) =>
        frame.Player.Combo is { RemainingMs: > 0, LastActionId: var comboId } ? NormalizeBlade(comboId) : 0u;

    private static bool IsInCombo(in RedMageGauge gauge, uint combo) =>
        gauge.ManaStacks > 0
        || combo == Riposte.CanonicalId || combo == EnchantedRiposte.CanonicalId
        || combo == Zwerchhau.CanonicalId || combo == EnchantedZwerchhau.CanonicalId
        || combo == EnchantedMoulinet.CanonicalId || combo == EnchantedMoulinetDeux.CanonicalId
        || combo == Verflare.CanonicalId || combo == Verholy.CanonicalId || combo == Scorch.CanonicalId;

    internal static bool Ready(ICombatFrame frame, ActionCatalogEntry action, ulong? native = null, bool forecast = false)
    {
        var state = FrameQuery.Action(frame, action.Key);
        if (ActionReadyQuery.TryReadyResolved(state, action, frame.AoeDisabled, out var current)
            && current == action.CanonicalId && ActionReadyQuery.AcceptsNativeTarget(state, native))
            return true;
        return forecast && ActionReadyQuery.TryReadyByResolved(state, action,
            Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0), frame.AoeDisabled, out var future, native)
            && future == action.CanonicalId;
    }

    internal static bool CanReach(ICombatFrame frame, ActionCatalogEntry action, in EntitySnapshot target, float fallbackRange) =>
        TargetQuery.CanReach(frame, action.Key, target, fallbackRange);

    private static bool TryAttackTarget(ICombatFrame frame, EntitySnapshot? aimedAt, out EntitySnapshot target, out ulong? native)
    {
        if (aimedAt is not { } candidate)
        {
            if (!TargetQuery.TryAttackTarget(frame, out target, out native, SpellRange)
                || !TargetQuery.IsReachableOrUnknown(frame, Jolt.Key, target.ObjectId))
            {
                target = default;
                native = null;
                return false;
            }

            return true;
        }

        target = candidate;
        native = candidate.IsHostile == true ? null : candidate.ObjectId;
        return TargetQuery.IsReachableOrUnknown(frame, Jolt.Key, target.ObjectId);
    }

    private bool ShouldEnterMelee(
        ICombatFrame frame,
        byte level,
        byte white,
        byte black,
        int swordplay,
        long swordplayLeft,
        bool manaficationRange,
        bool dualcast,
        long emboldenLeft,
        long emboldenCd,
        long raidBuffLeft,
        bool doubleWindow,
        bool fightEnding,
        bool downtimeImminent,
        bool inBurst,
        bool holdDungeonBurst)
    {
        var entryManaReq = MeleeEntryManaCost(level);
        var canAffordMelee = swordplay > 0 || swordplayLeft > 0 || (white >= entryManaReq && black >= entryManaReq);
        // 两段短复唱后进入第三剑，在其窗口依次织入鼓励和魔元化。
        var holdForEmbolden = doubleWindow ? swordplay == 0 && emboldenCd <= 40_000
            && emboldenCd > ThirdBladeWeaveLeadMs(frame)
            && Math.Min(white, black) < 100
            : !manaficationRange && !frame.BurstDisabled && !fightEnding && !downtimeImminent
            && swordplay == 0 && emboldenLeft == 0 && raidBuffLeft == 0
            && emboldenCd <= EmboldenHoldWindowMs
            && Math.Min(white, black) < 82
            && Math.Max(white, black) < 92;
        var urgentSwordplay = swordplay > 0 && swordplayLeft <= 8_000;
        return canAffordMelee
            && !(holdDungeonBurst && swordplay == 0)
            && (!dualcast || urgentSwordplay || fightEnding)
            && (!holdForEmbolden || (!doubleWindow && inBurst) || swordplay > 0 || fightEnding || downtimeImminent);
    }

    private static int CircleHits(ICombatFrame frame, in EntitySnapshot target, int? circleHits) =>
        frame.AoeDisabled ? 1 : circleHits ?? TargetQuery.CountHostileInCircle(frame.Entities.Span, target.PositionYalms, SplashRadius);

    private static int ConeHits(ICombatFrame frame, in EntitySnapshot target, int? coneHits)
    {
        if (frame.AoeDisabled)
            return 1;
        if (coneHits is { } precomputed)
            return precomputed;
        if (frame.Player.PositionYalms is not { } origin || target.PositionYalms is not { } targetPos)
            return 1;

        var dir = targetPos - origin;
        var facing = dir.X != 0 || dir.Z != 0
            ? MathF.Atan2(dir.X, dir.Z)
            : frame.Player.FacingRadians ?? 0f;
        var cone = new AoeCone(origin, facing, MoulinetRange, MoulinetConeHalfAngleRadians);
        var count = 0;
        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (entity.IsHostile == true && entity.IsDead != true && entity.IsTargetable != false
                && cone.Contains(entity))
                count++;
        }

        return Math.Max(1, count);
    }

    private static byte MeleeEntryManaCost(byte level) => level switch
    {
        >= RedoublementLevel => (byte)(RiposteManaCost + ZwerchhauManaCost + RedoublementManaCost),
        >= ZwerchhauLevel => (byte)(RiposteManaCost + ZwerchhauManaCost),
        _ => RiposteManaCost
    };

    private static ActionCatalogEntry? PickFinisher(
        ICombatFrame frame, byte level, byte white, byte black, long verfireLeft, long verstoneLeft,
        ulong? native, bool forecast)
    {
        var canFlare = level >= VerflareLevel && Ready(frame, Verflare, native, forecast);
        var canHoly = level >= VerholyLevel && Ready(frame, Verholy, native, forecast);
        if (!canFlare && !canHoly)
            return null;
        if (canHoly && !canFlare)
            return Verholy;
        if (canFlare && !canHoly)
            return Verflare;

        // 只有一种触发时优先补另一种，终结技增加 11 点魔元后仍须避免失衡。
        const int finisherManaGain = 11;
        if (verstoneLeft == 0 && verfireLeft > 0 && white + finisherManaGain - black < ManaImbalanceThreshold)
            return Verholy;
        if (verfireLeft == 0 && verstoneLeft > 0 && black + finisherManaGain - white < ManaImbalanceThreshold)
            return Verflare;
        return white <= black ? Verholy : Verflare;
    }

    private static ActionCatalogEntry? PickDualcastSpell(
        ICombatFrame frame, byte level, byte white, byte black, long verfireLeft, long verstoneLeft,
        ulong? native, bool forecast)
    {
        var thunder = level >= VerthunderIIILevel ? VerthunderIII : Verthunder;
        var aero = level >= VeraeroIIILevel ? VeraeroIII : Veraero;
        var canThunder = level >= VerthunderLevel && Ready(frame, thunder, native, forecast);
        var canAero = level >= VeraeroLevel && Ready(frame, aero, native, forecast);

        if (canThunder && !canAero)
            return thunder;
        if (canAero && !canThunder)
            return aero;
        if (canThunder && canAero)
        {
            // 仅有一种预备时优先补另一种，除非会失衡或比补低侧多溢出魔元。
            const int manaGain = 6;
            if (verfireLeft > 0 && verstoneLeft == 0 && white + manaGain - black < ManaImbalanceThreshold
                && (white + manaGain <= ManaCap || white == black))
                return aero;
            if (verstoneLeft > 0 && verfireLeft == 0 && black + manaGain - white < ManaImbalanceThreshold
                && (black + manaGain <= ManaCap || white == black))
                return thunder;
            return black < white ? thunder : aero;
        }

        return PickJolt(frame, level, native, forecast);
    }

    private static ActionCatalogEntry? PickAoeStarter(
        ICombatFrame frame, byte level, byte white, byte black, ulong? native, bool forecast)
    {
        var canThunderII = level >= VerthunderIILevel && Ready(frame, VerthunderII, native, forecast);
        var canAeroII = level >= VeraeroIILevel && Ready(frame, VeraeroII, native, forecast);
        if (canThunderII && canAeroII)
            return black <= white ? VerthunderII : VeraeroII;
        if (canAeroII)
            return VeraeroII;
        if (canThunderII)
            return VerthunderII;
        if (level >= ImpactLevel && Ready(frame, Impact, native, forecast))
            return Impact;
        if (level >= ScatterLevel && Ready(frame, Scatter, native, forecast))
            return Scatter;
        return PickJolt(frame, level, native, forecast);
    }

    private static ActionCatalogEntry? PickSingleProc(
        ICombatFrame frame, byte level, byte white, byte black, long verfireLeft, long verstoneLeft,
        ulong? native, bool forecast)
    {
        var canFire = level >= VerfireLevel && verfireLeft > 0 && Ready(frame, Verfire, native, forecast);
        var canStone = level >= VerstoneLevel && verstoneLeft > 0 && Ready(frame, Verstone, native, forecast);
        if (!canFire && !canStone)
            return null;
        if (canFire && canStone)
        {
            if (verfireLeft <= UrgentProcMs && verstoneLeft > UrgentProcMs)
                return Verfire;
            if (verstoneLeft <= UrgentProcMs && verfireLeft > UrgentProcMs)
                return Verstone;
            return black <= white ? Verfire : Verstone;
        }

        if (canFire && (black - white < ManaImbalanceThreshold || verfireLeft <= UrgentProcMs))
            return Verfire;
        if (canStone && (white - black < ManaImbalanceThreshold || verstoneLeft <= UrgentProcMs))
            return Verstone;
        return null;
    }

    private static ActionCatalogEntry? PickJolt(ICombatFrame frame, byte level, ulong? native, bool forecast)
    {
        if (level >= JoltIIILevel && Ready(frame, JoltIII, native, forecast))
            return JoltIII;
        if (level >= JoltIILevel && Ready(frame, JoltII, native, forecast))
            return JoltII;
        if (level >= JoltLevel && Ready(frame, Jolt, native, forecast))
            return Jolt;
        return null;
    }

    // 开启保留后必须确认有两层，不能把即将恢复的充能算作可用。
    internal static bool CanSpendCharge(ICombatFrame frame, ActionCatalogEntry action, bool reserve) =>
        !reserve || FrameQuery.Action(frame, action.Key) is { CurrentCharges: >= 2 };

    private static bool WillCap(ICombatFrame frame, ActionCatalogEntry action, long withinMs) =>
        FrameQuery.Action(frame, action.Key) is
        {
            CurrentCharges: { } current,
            MaximumCharges: { } maximum,
            NextChargeRemainingMs: var nextMs
        }
        && (current >= maximum || (current == maximum - 1 && nextMs <= withinMs));

    private static long Remaining(ICombatFrame frame, uint status) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, status) ?? 0;

    private static int Stacks(ICombatFrame frame, uint status) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, status) is { SourceObjectId: var source, Stacks: { } stacks }
        && source == frame.Player.ObjectId
            ? stacks
            : 0;

    private static bool HasStatus(ICombatFrame frame, uint status) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, status) is { SourceObjectId: var source }
        && source == frame.Player.ObjectId;

    private static long EmboldenCooldown(ICombatFrame frame) =>
        FrameQuery.Action(frame, Embolden.Key) is { IsUnlocked: true, CooldownRemainingMs: { } ms }
            ? ms
            : EmboldenRecastMs;

    private DungeonPackMetrics MeasurePack(ICombatFrame frame, in EntitySnapshot target)
    {
        if (!DungeonTrashQuery.IsDungeonTrash(frame, in target))
            return new(false, 0, 100f, 100f);

        var sampledAtMs = frame.Header.SampledAtMs;
        var entityCount = frame.Entities.Length;
        if (sampledAtMs == _packMetricsSampledAtMs
            && target.ObjectId == _packMetricsTargetId
            && entityCount == _packMetricsEntityCount)
            return _packMetrics;

        _packMetrics = DungeonTrashQuery.Measure(frame, in target);
        _packMetricsSampledAtMs = sampledAtMs;
        _packMetricsTargetId = target.ObjectId;
        _packMetricsEntityCount = entityCount;
        return _packMetrics;
    }

    private static ResolverResult Hit(ActionCatalogEntry action) => IntentBuild.Gcd(action.Key);

    private static ResolverResult SelfAbility(ActionCatalogEntry action, bool allowIdle = false) =>
        ResolverResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = allowIdle });

    private static ResolverResult Strike(ActionCatalogEntry action) => IntentBuild.Ogcd(action.Key);
}
