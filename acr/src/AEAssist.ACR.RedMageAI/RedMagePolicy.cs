using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.RedMage.RedMageActions;
using static AEAssist4.Jobs.RedMage.RedMageJobFacts;

namespace AEAssist.ACR.RedMageAI;

/// <summary>国服 7.58 赤魔法师跨帧运行态、共享魔元/目标辅助与 GCD/oGCD 入口调度。</summary>
internal sealed class RedMagePolicy(ICombatTimeline? timelineSource = null)
{
    private const long UrgentProcMs = 4_500;
    private const long EmboldenHoldWindowMs = 15_000;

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
    private bool _countdownPull;
    private bool _firstBlade;
    private bool _wasHardcasting;
    private long _dualcastPendingUntilMs = long.MinValue;
    private long _combatStartSampledAtMs = long.MinValue;
    private FrameSliceMemo<EntitySnapshot, DungeonPackMetrics> _packMemo;
    private FrameSliceMemo<StatusSnapshot, long> _raidMemo;

    /// <summary>是否启用了 100 级自定义倒计时起手。</summary>
    internal bool CustomOpener { get; set; } = true;
    internal bool CountdownPull => _countdownPull;
    internal bool FirstBlade => _firstBlade;
    internal bool AutoCorps => _autoCorps;
    internal bool AutoEngage => _autoEngage;
    internal bool AutoDisplace => _autoDisplace;
    internal bool ReserveCorps => _reserveCorps;
    internal bool ReserveDisplace => _reserveDisplace;
    internal bool HoldDisplacementWhileMoving => _holdDisplacementWhileMoving;

    /// <summary>同步位移与突进能力技开关配置。</summary>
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

    /// <summary>重置跨帧运行态与单帧缓存。</summary>
    public void Reset()
    {
        _timeline.Reset();
        _inCombat = false;
        _countdownPull = _firstBlade = _wasHardcasting = false;
        _dualcastPendingUntilMs = long.MinValue;
        _combatStartSampledAtMs = long.MinValue;
        _packMemo.Reset();
        _raidMemo.Reset();
    }

    /// <summary>在每帧更新时观测连续咏唱结算、近战首剑起手、进战时间与时间轴。</summary>
    public void Observe(ICombatFrame frame)
    {
        _timeline.Refresh(timelineSource);
        var inCombat = frame.Encounter.InCombat == true;
        if (!inCombat)
        {
            if (_inCombat)
                _countdownPull = false;
            if (frame.Encounter.CountdownRemainingMs > 0)
                _countdownPull = CustomOpener;
            _firstBlade = false;
        }
        else if (frame.Player.Combo is { RemainingMs: > 0, LastActionId: var last }
            && (NormalizeBlade(last) == EnchantedRiposte.CanonicalId || last == Riposte.CanonicalId))
        {
            _firstBlade = true;
        }

        if (inCombat && !_inCombat)
            _combatStartSampledAtMs = frame.Header.SampledAtMs;
        else if (!inCombat)
            _combatStartSampledAtMs = long.MinValue;
        _inCombat = inCombat;

        var dualcastActive = Remaining(frame, DualcastStatus) > 0;
        if (dualcastActive)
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
    }

    /// <summary>评估当前帧 GCD 动作。</summary>
    public ResolverResult Gcd(ICombatFrame frame, ICallbackContext? context = null) =>
        Gcd(frame, context, out _);

    /// <summary>评估当前帧 GCD 动作并输出命中的稳定规则标识。</summary>
    internal ResolverResult Gcd(ICombatFrame frame, ICallbackContext? context, out string? ruleId)
    {
        if (TryHeal(frame, out var heal))
        {
            ruleId = "rdm.gcd.vercure";
            return heal;
        }

        var result = TrySuggested(frame, ActionKind.Gcd, context, out var suggested, out ruleId)
            ? suggested
            : PickGcd(frame, aimedAt: null, circleHits: null, coneHits: null, forecast: false, context: context, out ruleId);
        if (result.Outcome == ResolverOutcome.NoDecision
            && frame.ExecutionWindow is { CanSubmitIdleOgcd: true, CanSubmitOgcd: false, OgcdQueueOpen: true }
            && PickOgcd(frame, aimedAt: null, circleHits: null, context: context, out var idleRuleId) is { Outcome: ResolverOutcome.Execute } idleOgcd
            && (idleOgcd.Intent.ActionKey != Acceleration.Key && idleOgcd.Intent.ActionKey != Swiftcast.Key
                || frame.Player.IsMoving == true))
        {
            result = ResolverResult.Execute(idleOgcd.Intent with { AllowIdleOgcd = true });
            ruleId = idleRuleId;
        }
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

    /// <summary>评估当前帧 oGCD 动作。</summary>
    public ResolverResult Ogcd(ICombatFrame frame, ICallbackContext? context = null) =>
        Ogcd(frame, context, out _);

    /// <summary>评估当前帧 oGCD 动作并输出命中的稳定规则标识。</summary>
    public ResolverResult Ogcd(ICombatFrame frame, ICallbackContext? context, out string? ruleId) =>
        TrySuggested(frame, ActionKind.Ogcd, context, out var suggested, out ruleId)
            ? suggested
            : PickOgcd(frame, aimedAt: null, circleHits: null, context: context, out ruleId);

    /// <summary>在不可正常织入但允许空闲能力技时评估移动空闲 oGCD 动作。</summary>
    public ResolverResult IdleOgcd(ICombatFrame frame, ICallbackContext? context = null) =>
        IdleOgcd(frame, context, out _);

    /// <summary>在不可正常织入但允许空闲能力技时评估移动空闲 oGCD 动作并输出规则标识。</summary>
    public ResolverResult IdleOgcd(ICombatFrame frame, ICallbackContext? context, out string? ruleId)
    {
        var result = PickOgcd(frame, aimedAt: null, circleHits: null, context: context, out ruleId);
        if (result.Outcome == ResolverOutcome.Execute && result.Intent.AllowIdleOgcd)
            return result;

        ruleId = null;
        return ResolverResult.NoDecision;
    }

    private bool TrySuggested(
        ICombatFrame frame,
        ActionKind kind,
        ICallbackContext? context,
        out ResolverResult result,
        out string? ruleId)
    {
        result = ResolverResult.NoDecision;
        ruleId = null;
        var advice = frame.AoeTargeting;
        if (frame.AoeDisabled || !advice.IsValid
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || FrameQuery.Action(frame, advice.ActionKey) is not { TargetCompatibility: ActionTargetCompatibility.Hostile }
            || !TargetSelection.TryFindEntity(frame, advice.ObjectId, out var candidate)
            || !RedMageTargeting.CanAim(frame, candidate, advice.ActionKey))
            return false;

        var decision = kind == ActionKind.Gcd
            ? PickGcd(frame, candidate, circleHits: null, coneHits: null, forecast: false, context: context, out ruleId)
            : PickOgcd(frame, candidate, circleHits: null, context: context, out ruleId);
        if (decision.Outcome != ResolverOutcome.Execute || decision.Intent.ActionKey != advice.ActionKey)
        {
            ruleId = null;
            return false;
        }

        result = ResolverResult.Execute(decision.Intent with { Target = ActionTarget.ForObjectId(advice.ObjectId) });
        return true;
    }

    /// <summary>路由 GCD 决策与目标前瞻评估至 <see cref="RedMageGcdRules.Evaluate"/>。</summary>
    internal ResolverResult PickGcd(
        ICombatFrame frame,
        EntitySnapshot? aimedAt = null,
        int? circleHits = null,
        int? coneHits = null,
        bool forecast = false,
        ICallbackContext? context = null) =>
        PickGcd(frame, aimedAt, circleHits, coneHits, forecast, context, out _);

    internal ResolverResult PickGcd(
        ICombatFrame frame,
        EntitySnapshot? aimedAt,
        int? circleHits,
        int? coneHits,
        bool forecast,
        ICallbackContext? context,
        out string? matchedRuleId)
    {
        if ((!forecast && !frame.ExecutionWindow.CanSubmitGcd)
            || !TryState(frame, out var level, out var gauge)
            || !TryAttackTarget(frame, aimedAt, out var target, out var native))
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        var ctx = new RedMageContext(
            frame,
            context,
            this,
            level,
            in gauge,
            in target,
            native,
            forecast,
            isOgcd: false,
            aimedAt,
            circleHits,
            coneHits);
        return RedMageGcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    /// <summary>路由 oGCD 决策与目标前瞻评估至 <see cref="RedMageOgcdRules.Evaluate"/>。</summary>
    internal ResolverResult PickOgcd(
        ICombatFrame frame,
        EntitySnapshot? aimedAt = null,
        int? circleHits = null,
        ICallbackContext? context = null) =>
        PickOgcd(frame, aimedAt, circleHits, context, out _);

    internal ResolverResult PickOgcd(
        ICombatFrame frame,
        EntitySnapshot? aimedAt,
        int? circleHits,
        ICallbackContext? context,
        out string? matchedRuleId)
    {
        if (!TryState(frame, out var level, out var gauge)
            || frame.Encounter.InCombat != true
            || !TryAttackTarget(frame, aimedAt, out var target, out var native))
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        var ctx = new RedMageContext(
            frame,
            context,
            this,
            level,
            in gauge,
            in target,
            native,
            forecast: false,
            isOgcd: true,
            aimedAt,
            circleHits,
            coneHits: null);
        return RedMageOgcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    internal AcrTimelineView RefreshTimeline()
    {
        _timeline.Refresh(timelineSource);
        return _timeline;
    }

    internal bool IsDualcastPending(ICombatFrame frame) =>
        frame.Header.SampledAtMs < _dualcastPendingUntilMs;

    internal long GetRaidBuffRemainingMs(ICombatFrame frame, ulong targetObjectId) =>
        FrameMemo.GetRaidBuffRemainingMs(ref _raidMemo, frame, targetObjectId, excludePlayerSource: true);

    internal DungeonPackMetrics MeasurePack(ICombatFrame frame, in EntitySnapshot target)
    {
        if (!DungeonTrashQuery.IsDungeonTrash(frame, in target))
            return new(false, 0, 100f, 100f);

        return FrameMemo.GetDungeonPack(ref _packMemo, frame, in target);
    }

    internal bool NoTargetBeforeProcExpires(long nowMs, long remainingMs, long gcdRemainingMs)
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

    internal bool IsSustained(ICombatFrame frame, long elapsed) =>
        elapsed >= 30_000 || (_combatStartSampledAtMs != long.MinValue
            && frame.Header.SampledAtMs - _combatStartSampledAtMs >= 30_000);

    internal bool IsRepeatBurst(ICombatFrame frame, byte level, long elapsed) => level >= ResolutionLevel
        && (elapsed >= 60_000 || (_combatStartSampledAtMs != long.MinValue
            && frame.Header.SampledAtMs - _combatStartSampledAtMs >= 60_000));

    internal long TimelineNowMs(ICombatFrame frame)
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

    internal bool IsTimelineBurstHeld(long nowMs, long fightRemainingMs)
    {
        if (!_timeline.HasBurstWindows || _timeline.IsBurstAllowed(nowMs))
            return false;
        var nextIn = _timeline.NextAllowedBurstInMs(nowMs);
        return nextIn <= 35_000 && (fightRemainingMs == long.MaxValue || fightRemainingMs > nextIn + 10_000);
    }

    internal static bool ShortCooldownSoon(ICombatFrame frame, long horizon) =>
        (FrameQuery.Action(frame, Fleche.Key) is { IsUnlocked: true, CooldownRemainingMs: > 0 and var f } && f <= horizon)
        || (!frame.AoeDisabled && FrameQuery.Action(frame, ContreSixte.Key) is { IsUnlocked: true, CooldownRemainingMs: > 0 and var c } && c <= horizon);

    internal static bool ShortCooldownSoonOrReady(ICombatFrame frame, long horizon) =>
        (FrameQuery.Action(frame, Fleche.Key) is { IsUnlocked: true, CooldownRemainingMs: >= 0 and var f } && f <= horizon)
        || (!frame.AoeDisabled && FrameQuery.Action(frame, ContreSixte.Key) is { IsUnlocked: true, CooldownRemainingMs: >= 0 and var c } && c <= horizon);

    internal static long ThirdBladeWeaveLeadMs(ICombatFrame frame)
    {
        var window = frame.ExecutionWindow;
        var lockMs = Math.Max(600L, window.WeaveLockBudgetMs ?? 600);
        var reserve = 2 * lockMs + (window.EstimatedLatencyMs ?? 0) + (window.SafetyMarginMs ?? 0);
        var latest = Math.Max(0L, EnchantedRedoublementRecastMs - reserve);
        return Math.Max(0L, window.GcdRemainingMs ?? 0) + 2L * EnchantedMeleeShortRecastMs + latest;
    }

    /// <summary>读取布尔设置项；未配置时返回默认值。</summary>
    internal static bool ReadBoolSetting(ICallbackContext? context, string key, bool fallback = true) =>
        SettingQuery.ReadBoolOrDefault(context, key, fallback);

    /// <summary>读取有限浮点设置项；未配置或非法时返回默认值。</summary>
    internal static double ReadFloatSetting(ICallbackContext? context, string key, double fallback) =>
        context is not null
        && context.TryGetSetting(key, out var value)
        && value.Kind == SettingValueKind.FiniteDouble
        && double.IsFinite(value.Number)
            ? value.Number
            : fallback;

    /// <summary>校验当前帧职业、等级与赤魔法师量谱是否可用。</summary>
    internal static bool TryState(ICombatFrame frame, out byte level, out RedMageGauge gauge)
    {
        gauge = frame.JobGauge?.RedMage ?? default;
        return RoutineGuard.TryActiveLevel(frame, JobId.RedMage, MinLevel, MaxLevel, out level)
            && frame.JobGauge?.RedMage is not null;
    }

    internal static uint NormalizedCombo(ICombatFrame frame) =>
        frame.Player.Combo is { RemainingMs: > 0, LastActionId: var comboId } ? NormalizeBlade(comboId) : 0u;

    internal static bool IsInCombo(in RedMageGauge gauge, uint combo) =>
        gauge.ManaStacks > 0
        || combo == Riposte.CanonicalId || combo == EnchantedRiposte.CanonicalId
        || combo == Zwerchhau.CanonicalId || combo == EnchantedZwerchhau.CanonicalId
        || combo == EnchantedMoulinet.CanonicalId || combo == EnchantedMoulinetDeux.CanonicalId
        || combo == Verflare.CanonicalId || combo == Verholy.CanonicalId || combo == Scorch.CanonicalId;

    /// <summary>统一检查技能就绪、AoE 禁用与原生目标准入（可选前瞻 GCD 窗）。</summary>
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

    /// <summary>检查目标是否处于指定技能射程内（或可判定为未知距离）。</summary>
    internal static bool CanReach(ICombatFrame frame, ActionCatalogEntry action, in EntitySnapshot target, float fallbackRange) =>
        TargetQuery.CanReach(frame, action.Key, target, fallbackRange);

    internal static bool TryAttackTarget(ICombatFrame frame, EntitySnapshot? aimedAt, out EntitySnapshot target, out ulong? native)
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

    internal static bool ShouldEnterMelee(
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
        var holdForEmbolden = doubleWindow
            ? swordplay == 0 && emboldenCd <= 40_000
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

    internal static int CircleHits(ICombatFrame frame, in EntitySnapshot target, int? circleHits) =>
        frame.AoeDisabled ? 1 : circleHits ?? TargetQuery.CountHostileInCircle(frame.Entities.Span, target.PositionYalms, SplashRadius);

    internal static int ConeHits(ICombatFrame frame, in EntitySnapshot target, int? coneHits)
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

    internal static byte MeleeEntryManaCost(byte level) => level switch
    {
        >= RedoublementLevel => (byte)(RiposteManaCost + ZwerchhauManaCost + RedoublementManaCost),
        >= ZwerchhauLevel => (byte)(RiposteManaCost + ZwerchhauManaCost),
        _ => RiposteManaCost
    };

    internal static ActionCatalogEntry? PickFinisher(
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

        const int finisherManaGain = 11;
        if (verstoneLeft == 0 && verfireLeft > 0 && white + finisherManaGain - black < ManaImbalanceThreshold)
            return Verholy;
        if (verfireLeft == 0 && verstoneLeft > 0 && black + finisherManaGain - white < ManaImbalanceThreshold)
            return Verflare;
        return white <= black ? Verholy : Verflare;
    }

    internal static ActionCatalogEntry? PickDualcastSpell(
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

    internal static ActionCatalogEntry? PickAoeStarter(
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

    internal static ActionCatalogEntry? PickSingleProc(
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

    internal static ActionCatalogEntry? PickJolt(ICombatFrame frame, byte level, ulong? native, bool forecast)
    {
        if (level >= JoltIIILevel && Ready(frame, JoltIII, native, forecast))
            return JoltIII;
        if (level >= JoltIILevel && Ready(frame, JoltII, native, forecast))
            return JoltII;
        if (level >= JoltLevel && Ready(frame, Jolt, native, forecast))
            return Jolt;
        return null;
    }

    /// <summary>检查充能技能是否满足“开启保留则需至少 2 层”条件。</summary>
    internal static bool CanSpendCharge(ICombatFrame frame, ActionCatalogEntry action, bool reserve) =>
        !reserve || FrameQuery.Action(frame, action.Key) is { CurrentCharges: >= 2 };

    internal static long Remaining(ICombatFrame frame, uint status) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, status) ?? 0;

    internal static int Stacks(ICombatFrame frame, uint status) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, status) is { SourceObjectId: var source, Stacks: { } stacks }
        && source == frame.Player.ObjectId
            ? stacks
            : 0;

    internal static bool HasStatus(ICombatFrame frame, uint status) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, status) is { SourceObjectId: var source }
        && source == frame.Player.ObjectId;

    internal static long EmboldenCooldown(ICombatFrame frame) =>
        FrameQuery.Action(frame, Embolden.Key) is { IsUnlocked: true, CooldownRemainingMs: { } ms }
            ? ms
            : EmboldenRecastMs;
}
