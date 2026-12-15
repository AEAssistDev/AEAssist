using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.RedMage.RedMageActions;
using static AEAssist4.Jobs.RedMage.RedMageJobFacts;

namespace AEAssist.ACR.RedMageAI;

/// <summary>
/// 赤魔法师单帧栈上求值上下文（<c>readonly ref struct</c>）：聚合帧快照、等级、魔元量谱、目标与距离、
/// 连续咏唱与读条约束、近战/爆发窗口及副本省爆发状态，供 GCD/oGCD 纯优先级规则链零堆分配求值。
/// </summary>
internal readonly ref struct RedMageContext
{
    private const long FightEndDumpMs = 12_000;
    private const long DowntimeDumpMs = 5_000;
    private const long EmboldenHoldWindowMs = 15_000;

    /// <summary>构造当前帧赤魔法师求值上下文。</summary>
    public RedMageContext(
        ICombatFrame frame,
        IResolverContext? resolverContext,
        RedMagePolicy policy,
        byte level,
        in RedMageGauge gauge,
        in EntitySnapshot target,
        ulong? nativeTarget,
        bool forecast,
        bool isOgcd,
        EntitySnapshot? aimedAt,
        int? circleHits,
        int? coneHits)
    {
        Frame = frame;
        ResolverContext = resolverContext;
        Policy = policy;
        Level = level;
        Gauge = gauge;
        Target = target;
        NativeTarget = nativeTarget;
        Forecast = forecast;
        AimedAt = aimedAt;
        CircleHitsInput = circleHits;

        TargetDistanceYalms = frame.Player.PositionYalms is { } playerPos && target.PositionYalms is { } targetPos
            ? Vector3.Distance(playerPos, targetPos)
            : float.NaN;

        InCombat = frame.Encounter.InCombat == true;
        IsProactiveAttack = frame.IsProactiveAttack;
        IsPrecombatGcd = !isOgcd && !InCombat && !IsProactiveAttack;

        Mp = frame.Player.CurrentMp ?? 0u;
        Moving = frame.Player.IsMoving == true;
        CannotHardcast = FrameQuery.CannotHardcast(frame);

        WhiteMana = gauge.WhiteMana;
        BlackMana = gauge.BlackMana;
        ManaStacks = gauge.ManaStacks;
        Combo = RedMagePolicy.NormalizedCombo(frame);
        InCombo = RedMagePolicy.IsInCombo(in gauge, Combo);

        CircleHits = RedMagePolicy.CircleHits(frame, target, circleHits);
        ConeHits = RedMagePolicy.ConeHits(frame, target, coneHits);
        OgcdAoeMelee = RedMagePolicy.ConeHits(frame, target, null) >= 3 && level >= MoulinetLevel;
        AoeSpell = CircleHits >= 3;
        AoeCleave2 = CircleHits >= 2;
        AoeMelee = ConeHits >= 3 && level >= MoulinetLevel;

        if (IsPrecombatGcd)
        {
            DualcastRemainingMs = RedMagePolicy.Remaining(frame, DualcastStatus);
            SwiftcastRemainingMs = RedMagePolicy.Remaining(frame, SwiftcastStatus);
            AccelerationRemainingMs = RedMagePolicy.Remaining(frame, AccelerationStatus);
            GrandImpactLeftMs = RedMagePolicy.Remaining(frame, GrandImpactReadyStatus);
            VerfireLeftMs = RedMagePolicy.Remaining(frame, VerfireReadyStatus);
            VerstoneLeftMs = RedMagePolicy.Remaining(frame, VerstoneReadyStatus);
            SwordplayLeftMs = 0;
            Swordplay = 0;
            Dualcast = DualcastRemainingMs > 0;
            Swift = SwiftcastRemainingMs > 0;
            Accel = AccelerationRemainingMs > 0;
            ManaficationRange = false;
            EmboldenLeftMs = 0;
            EmboldenCdMs = EmboldenRecastMs;
            RaidBuffLeftMs = 0;
            InBurst = false;
            NowMs = 0;
            FightRemainingMs = long.MaxValue;
            NextDowntimeInMs = long.MaxValue;
            FightEnding = false;
            DowntimeImminent = false;
            TimelineBurstHold = false;
            DowntimeBurstHold = false;
            SaveBurst = true;
            HoldDungeonBurst = false;
            DyingDungeonTrash = false;
            HoldForDualcastPending = false;
            HoldFinisherForMp = false;
            IsRepeatBurstWindow = false;
            GcdDoubleWindow = false;
            ShouldEnterMelee = false;
            EmboldenReady = false;
            WaitForAllyEmbolden = false;
            Sustained = false;
            SecondBlade = false;
            ThirdBlade = false;
            SecondBladeEmboldenHold = false;
            CanAttemptManafication = false;
            PairedWindow = false;
            HoldForPairedManafication = false;
            HoldForImminentShortCd = false;
            return;
        }

        var timeline = policy.RefreshTimeline();
        NowMs = policy.TimelineNowMs(frame);
        FightRemainingMs = timeline.FightRemainingMs(NowMs);
        NextDowntimeInMs = timeline.NextDowntimeInMs(NowMs);
        FightEnding = FightRemainingMs <= FightEndDumpMs;
        DowntimeImminent = NextDowntimeInMs is > 0 and <= DowntimeDumpMs;
        TimelineBurstHold = policy.IsTimelineBurstHeld(NowMs, FightRemainingMs);
        DowntimeBurstHold = NextDowntimeInMs is > 0 and <= 10_000;

        SaveBurst = SettingQuery.ReadBoolOrDefault(resolverContext, RedMageSettings.DungeonSaveBurst, true);
        var pack = policy.MeasurePack(frame, in target);
        HoldDungeonBurst = pack.IsDungeonTrash && SaveBurst && !pack.HasHealthyPack();
        DyingDungeonTrash = pack.IsDungeonTrash && SaveBurst && pack.IsDyingPack();

        EmboldenLeftMs = RedMagePolicy.Remaining(frame, EmboldenSelfStatus);
        EmboldenCdMs = RedMagePolicy.EmboldenCooldown(frame);
        RaidBuffLeftMs = policy.GetRaidBuffRemainingMs(frame, target.ObjectId);
        InBurst = EmboldenLeftMs > 0 || RaidBuffLeftMs > 0 || (isOgcd && FightEnding);

        ManaficationRange = RedMagePolicy.HasStatus(frame, ManaficationStatus);

        var statusLeadMs = isOgcd
            ? Math.Max(0L, frame.ExecutionWindow.GcdRemainingMs ?? 0L)
            : (forecast ? 0L : (frame.ExecutionWindow.GcdRemainingMs is > 0 and var rem ? rem + 50L : 0L));

        DualcastRemainingMs = RedMagePolicy.Remaining(frame, DualcastStatus);
        SwiftcastRemainingMs = RedMagePolicy.Remaining(frame, SwiftcastStatus);
        AccelerationRemainingMs = RedMagePolicy.Remaining(frame, AccelerationStatus);
        GrandImpactLeftMs = Math.Max(0L, RedMagePolicy.Remaining(frame, GrandImpactReadyStatus) - statusLeadMs);
        VerfireLeftMs = Math.Max(0L, RedMagePolicy.Remaining(frame, VerfireReadyStatus) - statusLeadMs);
        VerstoneLeftMs = Math.Max(0L, RedMagePolicy.Remaining(frame, VerstoneReadyStatus) - statusLeadMs);

        if (isOgcd)
        {
            Dualcast = RedMagePolicy.HasStatus(frame, DualcastStatus);
            Swift = RedMagePolicy.HasStatus(frame, SwiftcastStatus);
            Accel = RedMagePolicy.HasStatus(frame, AccelerationStatus);
            Swordplay = RedMagePolicy.Stacks(frame, MagickedSwordplayStatus);
            SwordplayLeftMs = Math.Max(0L, RedMagePolicy.Remaining(frame, MagickedSwordplayStatus) - statusLeadMs);
        }
        else
        {
            Dualcast = DualcastRemainingMs > statusLeadMs;
            Swift = SwiftcastRemainingMs > statusLeadMs;
            Accel = AccelerationRemainingMs > statusLeadMs;
            SwordplayLeftMs = Math.Max(0L, RedMagePolicy.Remaining(frame, MagickedSwordplayStatus) - statusLeadMs);
            Swordplay = SwordplayLeftMs > 0 ? RedMagePolicy.Stacks(frame, MagickedSwordplayStatus) : 0;
        }

        HoldForDualcastPending = !isOgcd && !forecast && !Dualcast && !Swift && !Accel && GrandImpactLeftMs == 0
            && ManaStacks == 0 && Combo == 0 && Swordplay == 0
            && policy.IsDualcastPending(frame)
            && (frame.ExecutionWindow.GcdRemainingMs ?? 0) > 150;

        HoldFinisherForMp = !isOgcd && Mp < 400
            && ((Combo == Scorch.CanonicalId && level >= ResolutionLevel)
                || ((Combo == Verflare.CanonicalId || Combo == Verholy.CanonicalId) && level >= ScorchLevel)
                || (ManaStacks >= ManaStacksCap && level >= VerflareLevel));

        IsRepeatBurstWindow = policy.IsRepeatBurst(frame, level, NowMs) && !FightEnding && !DowntimeImminent;
        GcdDoubleWindow = IsRepeatBurstWindow && !frame.BurstDisabled && EmboldenLeftMs == 0;

        ShouldEnterMelee = RedMagePolicy.ShouldEnterMelee(
            frame, level, WhiteMana, BlackMana, Swordplay, SwordplayLeftMs,
            ManaficationRange, Dualcast, EmboldenLeftMs, EmboldenCdMs, RaidBuffLeftMs,
            isOgcd ? (IsRepeatBurstWindow && EmboldenLeftMs == 0 && !frame.BurstDisabled) : GcdDoubleWindow,
            FightEnding, DowntimeImminent, InBurst, HoldDungeonBurst);

        EmboldenReady = !frame.BurstDisabled && level >= EmboldenLevel && RedMagePolicy.Ready(frame, Embolden);
        WaitForAllyEmbolden = !frame.BurstDisabled
            && PartyBuffOverlapQuery.HasOtherPartyMemberBuff(frame, EmboldenPartyStatus, EmboldenReady ? 0 : EmboldenCdMs);
        Sustained = policy.IsSustained(frame, NowMs);
        ThirdBlade = ManaStacks >= ManaStacksCap;
        SecondBlade = ManaStacks == 2 && (Combo == Zwerchhau.CanonicalId || Combo == EnchantedZwerchhau.CanonicalId);

        SecondBladeEmboldenHold = isOgcd && IsRepeatBurstWindow && SecondBlade && EmboldenReady
            && !HoldDungeonBurst && !WaitForAllyEmbolden && !TimelineBurstHold && !DowntimeBurstHold
            && FightRemainingMs > 8_000;

        var justEmboldened = FrameQuery.Action(frame, Embolden.Key) is
            { IsUnlocked: true, CooldownRemainingMs: > EmboldenRecastMs - 2_200 and <= EmboldenRecastMs };
        PairedWindow = IsRepeatBurstWindow && ThirdBlade && (EmboldenLeftMs > 0 || justEmboldened);
        var recoverAfterFinisher = IsRepeatBurstWindow && !InCombo && EmboldenLeftMs > 0;
        var manaHigh = Math.Min(WhiteMana, BlackMana) >= 50 && Math.Max(WhiteMana, BlackMana) >= 82;
        CanAttemptManafication = isOgcd
            && !frame.BurstDisabled && level >= ManaficationLevel && Swordplay == 0
            && !RedMagePolicy.HasStatus(frame, MagickedSwordplayStatus)
            && !HoldDungeonBurst
            && ((!IsRepeatBurstWindow && !InCombo && !manaHigh) || PairedWindow || recoverAfterFinisher)
            && !TimelineBurstHold && !DowntimeBurstHold && FightRemainingMs > 8_000
            && (!WaitForAllyEmbolden || PairedWindow || recoverAfterFinisher);

        HoldForPairedManafication = CanAttemptManafication
            && !RedMagePolicy.Ready(frame, Manafication)
            && PairedWindow
            && FrameQuery.Action(frame, Manafication.Key) is { IsUnlocked: true, CooldownRemainingMs: >= 0 and <= 300 };

        var bladeWindow = frame.ExecutionWindow;
        var weaveMs = Math.Max(600L, bladeWindow.WeaveLockBudgetMs ?? 600)
            + (bladeWindow.EstimatedLatencyMs ?? 0)
            + (bladeWindow.SafetyMarginMs ?? 0);
        HoldForImminentShortCd = isOgcd && Sustained && bladeWindow.GcdRemainingMs is { } left && left > weaveMs
            && RedMagePolicy.ShortCooldownSoon(frame, Math.Min(weaveMs, left - weaveMs));
    }

    public ICombatFrame Frame { get; }
    public IResolverContext? ResolverContext { get; }
    public RedMagePolicy Policy { get; }
    public byte Level { get; }
    public RedMageGauge Gauge { get; }
    public EntitySnapshot Target { get; }
    public ulong? NativeTarget { get; }
    public float TargetDistanceYalms { get; }
    public bool Forecast { get; }
    public EntitySnapshot? AimedAt { get; }
    public int? CircleHitsInput { get; }

    public bool InCombat { get; }
    public bool IsProactiveAttack { get; }
    public bool IsPrecombatGcd { get; }

    public uint Mp { get; }
    public bool Moving { get; }
    public bool CannotHardcast { get; }

    public byte WhiteMana { get; }
    public byte BlackMana { get; }
    public byte ManaStacks { get; }
    public uint Combo { get; }
    public bool InCombo { get; }

    public int CircleHits { get; }
    public int ConeHits { get; }
    public bool OgcdAoeMelee { get; }
    public bool AoeSpell { get; }
    public bool AoeCleave2 { get; }
    public bool AoeMelee { get; }

    public long DualcastRemainingMs { get; }
    public long SwiftcastRemainingMs { get; }
    public long AccelerationRemainingMs { get; }
    public long GrandImpactLeftMs { get; }
    public long VerfireLeftMs { get; }
    public long VerstoneLeftMs { get; }
    public long SwordplayLeftMs { get; }
    public int Swordplay { get; }

    public bool Dualcast { get; }
    public bool Swift { get; }
    public bool Accel { get; }
    public bool ManaficationRange { get; }

    public long EmboldenLeftMs { get; }
    public long EmboldenCdMs { get; }
    public long RaidBuffLeftMs { get; }
    public bool InBurst { get; }

    public long NowMs { get; }
    public long FightRemainingMs { get; }
    public long NextDowntimeInMs { get; }
    public bool FightEnding { get; }
    public bool DowntimeImminent { get; }
    public bool TimelineBurstHold { get; }
    public bool DowntimeBurstHold { get; }

    public bool SaveBurst { get; }
    public bool HoldDungeonBurst { get; }
    public bool DyingDungeonTrash { get; }

    public bool HoldForDualcastPending { get; }
    public bool HoldFinisherForMp { get; }
    public bool IsRepeatBurstWindow { get; }
    public bool GcdDoubleWindow { get; }
    public bool ShouldEnterMelee { get; }

    public bool EmboldenReady { get; }
    public bool WaitForAllyEmbolden { get; }
    public bool Sustained { get; }
    public bool SecondBlade { get; }
    public bool ThirdBlade { get; }
    public bool SecondBladeEmboldenHold { get; }
    public bool CanAttemptManafication { get; }
    public bool PairedWindow { get; }
    public bool HoldForPairedManafication { get; }
    public bool HoldForImminentShortCd { get; }

    /// <summary>判断对敌技能在当前帧（或前瞻窗）与原生目标准入下是否就绪（含 AoE 禁用校验）。</summary>
    public bool CanUse(ActionCatalogEntry action) =>
        RedMagePolicy.Ready(Frame, action, NativeTarget, Forecast);

    /// <summary>判断技能在当前帧与原生目标准入下是否就绪（不考虑前瞻窗）。</summary>
    public bool ReadyOnTarget(ActionCatalogEntry action, bool forecast = false) =>
        RedMagePolicy.Ready(Frame, action, NativeTarget, forecast);

    /// <summary>判断自释放技能是否就绪。</summary>
    public bool ReadySelf(ActionCatalogEntry action) =>
        RedMagePolicy.Ready(Frame, action);

    /// <summary>判断目标是否在指定技能射程内。</summary>
    public bool CanReach(ActionCatalogEntry action, float fallbackRange)
    {
        var target = Target;
        return RedMagePolicy.CanReach(Frame, action, in target, fallbackRange);
    }
}
