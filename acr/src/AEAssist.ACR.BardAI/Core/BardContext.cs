using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Bard;

namespace AEAssist.ACR.BardAI.Core;

/// <summary>
/// 诗人单帧栈上求值上下文（<c>readonly ref struct</c>）：聚合帧快照、控制开关、
/// 时间轴视图、跨帧运行态与目标分析结果，供 GCD/oGCD 优先级表零分配读取。
/// </summary>
public readonly ref struct BardContext
{
    /// <summary>构造当前帧求值上下文。</summary>
    public BardContext(
        ICombatFrame frame,
        IResolverContext? resolverContext,
        BardControl control,
        AcrTimelineView timeline,
        BardRuntimeState runtime,
        in BardTargetInfo targets,
        bool dotSettingEnabled,
        long ironJawsSafetyMs,
        byte burstStartGcd,
        bool dungeonSaveBurst = true,
        bool autoInterruptEnabled = true)
    {
        Frame = frame;
        ResolverContext = resolverContext;
        Control = control;
        Timeline = timeline;
        Runtime = runtime;
        Targets = targets;
        SampledAtMs = frame.Header.SampledAtMs;
        TimelineNowMs = runtime.GetTimelineNowMs(frame);

        var gauge = frame.JobGauge?.Bard;
        ActiveSong = gauge?.ActiveSong ?? BardSong.None;
        SongRemainingMs = gauge?.SongRemainingMs ?? 0;
        Repertoire = gauge?.Repertoire ?? 0;
        SoulVoice = gauge?.SoulVoice ?? 0;
        CodaCount = gauge is { } g ? g.CodaCount() : 0;

        var playerId = frame.Player.ObjectId;
        RagingRemainingMs = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, playerId, BardJobStatusIds.RagingStrikes) ?? 0);
        BattleVoiceRemainingMs = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, playerId, BardJobStatusIds.BattleVoice) ?? 0);
        RadiantFinaleRemainingMs = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, playerId, BardJobStatusIds.RadiantFinale) ?? 0);
        TeammateRaidBuffRemainingMs = Math.Max(0, RaidBuffQuery.ActiveRemainingMs(
            frame,
            targets.HasPrimary ? targets.Primary.ObjectId : null,
            excludePlayerSource: true));
        AnyRaidBuffRemainingMs = Math.Max(Math.Max(BattleVoiceRemainingMs, RadiantFinaleRemainingMs), TeammateRaidBuffRemainingMs);
        HasPotionBuff = (FrameQuery.OwnedStatusRemaining(frame, playerId, BardJobStatusIds.Potion) ?? 0) > 0;
        BlastArrowRemainingMs = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, playerId, BardJobStatusIds.BlastArrowReady) ?? 0);
        ResonantArrowRemainingMs = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, playerId, BardJobStatusIds.ResonantArrowReady) ?? 0);
        RadiantEncoreRemainingMs = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, playerId, BardJobStatusIds.RadiantEncoreReady) ?? 0);
        RadiantEncoreStacks = FrameQuery.Status(frame, playerId, BardJobStatusIds.RadiantEncoreReady)?.Stacks ?? (byte)(RadiantEncoreRemainingMs > 0 ? 1 : 0);
        BarrageRemainingMs = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, playerId, BardJobStatusIds.Barrage) ?? 0);
        HasBarrage = BarrageRemainingMs > 0;
        HasHawksEye = (FrameQuery.OwnedStatusRemaining(frame, playerId, BardJobStatusIds.HawksEye) ?? 0) > 0;

        BurstBlocked = frame.BurstDisabled || control.BurstBlocked;
        DotBlocked = !dotSettingEnabled || control.DotBlocked;
        SecondaryDotBlocked = !dotSettingEnabled || control.SecondaryDotBlocked;
        AutoPotionEnabled = control.AutoPotionEnabled;
        AutoMitigationEnabled = control.AutoMitigationEnabled;
        HoldApex = control.HoldApex;
        AutoInterruptEnabled = SettingQuery.ReadBoolOrDefault(resolverContext, BardAiSettings.AutoInterrupt, autoInterruptEnabled);
        DungeonSaveBurst = SettingQuery.ReadBoolOrDefault(resolverContext, BardAiSettings.DungeonSaveBurst, dungeonSaveBurst);
        SaveBurstOnDyingTrash = targets.Pack.IsDungeonTrash && DungeonSaveBurst && targets.Pack.IsDyingPack();
        SkipDotOnLargeTrashPack = targets.Pack.IsDungeonTrash && DungeonSaveBurst && targets.Pack.AliveCombatEnemies >= 4;
        IronJawsSafetyMs = ironJawsSafetyMs;
        BurstStartGcd = burstStartGcd;
        TimelineBurstAllowed = timeline.BurstAllowanceAt(TimelineNowMs) is not false;

        FightRemainingMs = timeline.FightEndMs is { } fightEnd
            ? Math.Max(0L, fightEnd - TimelineNowMs)
            : long.MaxValue;
        NextDowntimeInMs = timeline.NextUntargetableStartMs(TimelineNowMs) is { } nextDowntime
            ? Math.Max(0L, nextDowntime - TimelineNowMs)
            : long.MaxValue;

        BattleVoiceSettled = BattleVoiceRemainingMs > 0
            || control.IsBlocked(BardAction.BattleVoice, SampledAtMs, frame.BurstDisabled)
            || (ReadCooldownMs(frame, BardAction.BattleVoice) > 5_000
                && !FrameQuery.RecentlyUsedAction(frame, BardActions.Of(BardAction.BattleVoice).Key, 1_500));

        var rfCooldownMs = ReadCooldownMs(frame, BardAction.RadiantFinale);
        RadiantFinaleSettled = RadiantFinaleRemainingMs > 0
            || CodaCount == 0
            || control.IsBlocked(BardAction.RadiantFinale, SampledAtMs, frame.BurstDisabled)
            || (rfCooldownMs > 5_000
                && !FrameQuery.RecentlyUsedAction(frame, BardActions.Of(BardAction.RadiantFinale).Key, 1_500));

        InFullBurst = RagingRemainingMs > 0 && BattleVoiceSettled && RadiantFinaleSettled;
        var ragingOpening = RagingRemainingMs >= 12_000
            || (!BurstBlocked && FrameQuery.RecentlyUsedAction(frame, BardActions.Of(BardAction.RagingStrikes).Key, 1_500));
        BurstHeadPending = !SaveBurstOnDyingTrash && ragingOpening && !(BattleVoiceSettled && RadiantFinaleSettled);

        TimeToNextBurstMs = ComputeTimeToNextBurstMs(
            frame,
            control,
            timeline,
            runtime,
            SampledAtMs,
            TimelineNowMs,
            RagingRemainingMs,
            BurstBlocked || SaveBurstOnDyingTrash,
            TimelineBurstAllowed,
            FightRemainingMs,
            Math.Max(0L, (burstStartGcd - 2) * Math.Max(BardJobFacts.GcdSlotMs, frame.ExecutionWindow.GcdDurationMs ?? BardJobFacts.GcdSlotMs)));
    }

    public ICombatFrame Frame { get; }
    public IResolverContext? ResolverContext { get; }
    public BardControl Control { get; }
    public AcrTimelineView Timeline { get; }
    public BardRuntimeState Runtime { get; }
    public BardTargetInfo Targets { get; }

    public long SampledAtMs { get; }
    public long TimelineNowMs { get; }

    public BardSong ActiveSong { get; }
    public long SongRemainingMs { get; }
    public byte Repertoire { get; }
    public byte SoulVoice { get; }
    public int CodaCount { get; }

    public long RagingRemainingMs { get; }
    public long BattleVoiceRemainingMs { get; }
    public long RadiantFinaleRemainingMs { get; }
    public long TeammateRaidBuffRemainingMs { get; }
    public long AnyRaidBuffRemainingMs { get; }
    public bool HasRaidBuffActive => AnyRaidBuffRemainingMs > 0;
    public bool HasPotionBuff { get; }

    public long BlastArrowRemainingMs { get; }
    public long ResonantArrowRemainingMs { get; }
    public long RadiantEncoreRemainingMs { get; }
    public byte RadiantEncoreStacks { get; }
    public long BarrageRemainingMs { get; }
    public bool HasBarrage { get; }
    public bool HasHawksEye { get; }

    public bool BurstBlocked { get; }
    public bool DotBlocked { get; }
    public bool SecondaryDotBlocked { get; }
    public bool AutoPotionEnabled { get; }
    public bool AutoMitigationEnabled { get; }
    public bool HoldApex { get; }
    public bool AutoInterruptEnabled { get; }
    public bool DungeonSaveBurst { get; }
    public bool SaveBurstOnDyingTrash { get; }
    public bool SkipDotOnLargeTrashPack { get; }
    public long IronJawsSafetyMs { get; }
    public byte BurstStartGcd { get; }
    public bool TimelineBurstAllowed { get; }
    public long FightRemainingMs { get; }
    public long NextDowntimeInMs { get; }
    public bool BattleVoiceSettled { get; }
    public bool RadiantFinaleSettled { get; }
    public bool InFullBurst { get; }
    public bool BurstHeadPending { get; }
    public long TimeToNextBurstMs { get; }

    public bool IsPrePull => Frame.ExecutionWindow.PrePullOpenMs is > 0;
    public long? PrePullOpenMs => Frame.ExecutionWindow.PrePullOpenMs;
    public bool CanSubmitGcd => Frame.ExecutionWindow.CanSubmitGcd;
    public bool CanSubmitOgcd => Frame.ExecutionWindow.CanSubmitOgcd;
    public long GcdDurationMs => Math.Max(BardJobFacts.GcdSlotMs, Frame.ExecutionWindow.GcdDurationMs ?? BardJobFacts.GcdSlotMs);
    public long OpenerRagingDelayMs => Math.Max(0L, (BurstStartGcd - 2) * GcdDurationMs);

    /// <summary>动作是否未被控制面屏蔽。</summary>
    public bool IsBlocked(BardAction action) =>
        Control.IsBlocked(action, SampledAtMs, Frame.BurstDisabled);

    /// <summary>动作在当前帧是否就绪、未受屏蔽且兼容原生目标回退。</summary>
    public bool IsReady(BardAction action, ulong? targetOverrideObjectId = null)
    {
        if (IsBlocked(action))
            return false;

        ref readonly var entry = ref BardActions.EntryOf(action);
        if (entry.TargetCompatibility == ActionTargetCompatibility.Hostile)
        {
            var reachTargetId = targetOverrideObjectId ?? (Targets.HasPrimary ? Targets.Primary.ObjectId : 0UL);
            if (reachTargetId != 0 && !TargetQuery.IsReachableOrUnknown(Frame, entry.Key, reachTargetId))
                return false;
        }

        var state = FrameQuery.Action(Frame, entry.Key);
        var nativeTarget = targetOverrideObjectId is null ? Targets.NativeTargetObjectId : null;
        return ActionReadyQuery.TryReadyResolved(state, in entry, Frame.AoeDisabled, out var resolvedId)
            && resolvedId == entry.CanonicalId
            && ActionReadyQuery.AcceptsNativeTarget(state, nativeTarget);
    }

    /// <summary>读取指定动作当前冷却剩余毫秒；未声明或未知时返回 <paramref name="fallback"/>。</summary>
    public long CooldownRemainingMs(BardAction action, long fallback = long.MaxValue) =>
        ReadCooldownMs(Frame, action, fallback);

    private static long ReadCooldownMs(ICombatFrame frame, BardAction action, long fallback = long.MaxValue)
    {
        ref readonly var entry = ref BardActions.EntryOf(action);
        var state = FrameQuery.Action(frame, entry.Key);
        return state is { Availability: Availability.Available, IsUnlocked: true, CooldownRemainingMs: { } cd }
            ? Math.Max(0, cd)
            : fallback;
    }

    private static long ComputeTimeToNextBurstMs(
        ICombatFrame frame,
        BardControl control,
        AcrTimelineView timeline,
        BardRuntimeState runtime,
        long sampledAtMs,
        long timelineNowMs,
        long ragingRemainingMs,
        bool burstBlocked,
        bool timelineBurstAllowed,
        long fightRemainingMs,
        long openerRagingDelayMs)
    {
        if (burstBlocked
            || runtime.IsBurstLockedForRecovery(sampledAtMs)
            || control.IsBlocked(BardAction.RagingStrikes, sampledAtMs, frame.BurstDisabled))
        {
            return long.MaxValue;
        }

        if (ragingRemainingMs > 0)
            return 0L;

        var rsCooldownMs = ReadCooldownMs(frame, BardAction.RagingStrikes);
        if (rsCooldownMs == long.MaxValue)
            return long.MaxValue;

        var waitMs = rsCooldownMs;
        if (!runtime.HasOpenedBurstOnce && !timeline.HasBurstWindows)
            waitMs = Math.Max(waitMs, Math.Max(0L, openerRagingDelayMs - timelineNowMs));

        if (timeline.HasBurstWindows)
        {
            var currentWindowValid = timelineBurstAllowed
                && (timeline.CurrentAllowedBurstEndMs(timelineNowMs) is not { } winEnd || winEnd - timelineNowMs >= 8_000);
            if (!currentWindowValid)
            {
                if (timeline.NextAllowedBurstStartMs(timelineNowMs) is { } nextWinStart)
                    waitMs = Math.Max(waitMs, nextWinStart - timelineNowMs);
                else
                    return long.MaxValue;
            }
        }

        if (fightRemainingMs != long.MaxValue && fightRemainingMs <= waitMs + 4_000)
            return long.MaxValue;

        return waitMs;
    }

    /// <summary>构造针对指定目标的 GCD 提交意图。</summary>
    public ResolverResult Gcd(BardAction action, ulong targetObjectId, bool prePull = false)
    {
        ref readonly var entry = ref BardActions.EntryOf(action);
        return IntentBuild.Gcd(entry.Key, ActionTarget.ForObjectId(targetObjectId), prePull);
    }

    /// <summary>构造针对自身或主目标的 oGCD 提交意图。</summary>
    public ResolverResult Ogcd(BardAction action, ActionTarget target)
    {
        ref readonly var entry = ref BardActions.EntryOf(action);
        return IntentBuild.Ogcd(entry.Key, target: target);
    }
}
