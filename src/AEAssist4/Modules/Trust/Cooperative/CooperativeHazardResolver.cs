using System.Numerics;

namespace AEAssist4.Trust;

/// <summary>
/// 队友引导动态危险（<see cref="HazardCertainty.AllyOwnedDynamic"/>）三态协同状态机状态。
/// </summary>
public enum CooperativeHazardState : byte
{
    /// <summary>信任站桩：豁免硬禁区，保持读条/身位零多余位移。</summary>
    TrustOwner = 0,

    /// <summary>预备滑步：不打断读条，向移动控制器与雷达输出解析最优滑步方向。</summary>
    AlertPrepare = 1,

    /// <summary>硬兜底撤离：升级为确定性硬禁区，允许打断读条并施加 0.4s 迟滞锁防抖。</summary>
    FallbackEvade = 2
}

/// <summary>
/// 单条队友引导危险的协同状态元信息（供 2D 雷达分层渲染与诊断日志消费）。
/// </summary>
public readonly struct CooperativeHazardVisual
{
    /// <summary>原语唯一标识。</summary>
    public uint HazardId { get; init; }

    /// <summary>引导者实体 ID。</summary>
    public ulong OwnerEntityId { get; init; }

    /// <summary>当前三态协同状态。</summary>
    public CooperativeHazardState State { get; init; }

    /// <summary>距 SRD 最后安全撤离截止时间的剩余秒数（负值表示已越过截止线）。</summary>
    public float TimeUntilSrdSec { get; init; }

    /// <summary>当前计算出的逃生所需秒数 T_escape（含反向逼近修正与快照缓冲）。</summary>
    public float EscapeTimeSec { get; init; }

    /// <summary>队友清理速率 ClearingRate（正=带离，负=朝我逼近）。</summary>
    public float ClearingRateYalmsPerSec { get; init; }

    /// <summary>外推至结算时是否预计自然安全。</summary>
    public bool PredictedClear { get; init; }

    /// <summary>是否物理上不可靠步行逃脱（用于抑制无效打断抽搐，转走个人减伤/疾跑）。</summary>
    public bool UnavoidableByWalking { get; init; }

    /// <summary>解析最短逃生单位方向（供滑步与雷达箭头使用）。</summary>
    public Vector2 SuggestedEscapeDir { get; init; }
}

/// <summary>
/// 协同前置评估器单帧汇总输出（纯值类型，零分配）。
/// </summary>
public readonly struct CooperativeResolveOutput
{
    /// <summary>写入输出缓冲的最终有效危险原语数量（喂给 <see cref="HybridAvoidanceSolver"/>）。</summary>
    public int ResolvedHazardCount { get; init; }

    /// <summary>写入视觉缓冲的协同三态条目数（喂给 2D 雷达）。</summary>
    public int VisualCount { get; init; }

    /// <summary>推荐滑步移动方向（当存在 <see cref="CooperativeHazardState.AlertPrepare"/> 时非零）。</summary>
    public Vector2 PreferredSlidecastDir { get; init; }

    /// <summary>是否存在处于预备滑步态的队友引导危险。</summary>
    public bool AnyAlertPrepare { get; init; }

    /// <summary>是否存在已升级硬兜底撤离的队友引导危险。</summary>
    public bool AnyFallbackEvade { get; init; }

    /// <summary>是否存在起手即不可步行逃脱的危险（调用方应抑制无效读条打断并申请减伤/疾跑）。</summary>
    public bool AnyUnavoidableByWalking { get; init; }

    /// <summary>所有覆盖自身的协同危险中最早的 SRD 剩余秒数。</summary>
    public float EarliestSrdRemainingSec { get; init; }
}

/// <summary>
/// 高难队友协同前置解析器（Intent + Ownership + SRD 三态状态机）。
/// 实现反向逼近有效速率修正 <c>v_eff = max(v_min, v_self + min(0, r_clear))</c>、不可步行逃脱抑制、
/// 以及 <c>0.4s</c> FallbackEvade 迟滞锁。全程单线程零 GC 堆分配。
/// </summary>
public sealed class CooperativeHazardResolver
{
    private const int MaxTrackedHazards = 32;
    private readonly HazardTrackSlot[] _trackSlots = new HazardTrackSlot[MaxTrackedHazards];

    /// <summary>重置全部跨帧迟滞追踪槽位。</summary>
    public void Reset() => Array.Clear(_trackSlots);

    /// <summary>
    /// 将原始危险原语列表经协同三态状态机转译为供给混合求解器的确定性原语集合，并同步输出雷达三态元信息。
    /// </summary>
    public CooperativeResolveOutput Resolve(
        ReadOnlySpan<HazardPrimitive> rawHazards,
        AllyKinematicsTracker kinematicsTracker,
        in PartyModeProfile profile,
        Vector2 selfPos,
        float selfSpeedYalmsPerSec,
        float nowSec,
        float safetyMarginYalms,
        Span<HazardPrimitive> outResolvedHazards,
        Span<CooperativeHazardVisual> outVisuals)
    {
        var selfSpeed = selfSpeedYalmsPerSec > 0.1f ? selfSpeedYalmsPerSec : 6.0f;
        var resolvedCount = 0;
        var visualCount = 0;
        var anyAlert = false;
        var anyFallback = false;
        var anyUnavoidable = false;
        var earliestSrd = float.PositiveInfinity;
        var bestAlertDir = Vector2.Zero;
        var bestAlertUrgency = float.PositiveInfinity;

        // 清理长时间未见的老槽位。
        for (var i = 0; i < MaxTrackedHazards; i++)
        {
            if (_trackSlots[i].Active && (nowSec - _trackSlots[i].LastSeenSec) > 5.0f)
                _trackSlots[i].Active = false;
        }

        for (var i = 0; i < rawHazards.Length; i++)
        {
            ref readonly var h = ref rawHazards[i];
            if (h.EndSec <= nowSec || h.DangerWeight <= 0f)
                continue;

            // 确定性静态原语与自身引导原语直接放行给求解器。
            if (h.Certainty != HazardCertainty.AllyOwnedDynamic || !profile.EnableCooperativeSrd)
            {
                if (resolvedCount < outResolvedHazards.Length)
                    outResolvedHazards[resolvedCount++] = h;
                continue;
            }

            // 队友引导动态原语：运行 SRD + 反向逼近修正 + 三态状态机。
            var slotKey = h.Id != 0 ? h.Id : (uint)(h.OwnerEntityId ^ (ulong)((int)h.Kind << 24));
            var slotIdx = FindOrCreateTrackSlot(slotKey, nowSec);
            ref var slot = ref _trackSlots[slotIdx];
            slot.LastSeenSec = nowSec;

            // 对尚未进入生效窗口的原语以 StartSec 为结算时刻；若调用方以 [nowSec, endSec] 形式传入进行中读条/引导窗，则取 EndSec 作为实际结算时刻。
            var activationSec = h.StartSec > nowSec ? h.StartSec : h.EndSec;
            var remainingSec = activationSec - nowSec;
            var sdfNow = h.SignedDistance(selfPos);
            var isCovered = sdfNow < safetyMarginYalms;

            var exitPt = isCovered ? h.ProjectOutside(selfPos, safetyMarginYalms) : selfPos;
            var exitDelta = exitPt - selfPos;
            var exitDist = isCovered ? exitDelta.Length() : 0f;
            var escapeDir = exitDist > 1e-4f ? exitDelta / exitDist : Vector2.Zero;

            var hasKin = kinematicsTracker.TryGetKinematics(h.OwnerEntityId, out var ownerKin);
            var ownerIncapacitated = hasKin && ownerKin.IsIncapacitated;
            var clearingRate = hasKin ? kinematicsTracker.ComputeClearingRate(in h, h.OwnerEntityId, selfPos) : 0f;
            var predictedClear = hasKin && kinematicsTracker.PredictWillClear(in h, h.OwnerEntityId, selfPos, MathF.Max(0f, remainingSec), safetyMarginYalms);

            // 反向逼近速率修正：v_eff = max(v_min, v_self + min(0, r_clear))。
            var vMin = profile.MinEffectiveEscapeSpeedYalmsPerSec > 0.1f ? profile.MinEffectiveEscapeSpeedYalmsPerSec : 1.5f;
            var vEff = MathF.Max(vMin, selfSpeed + MathF.Min(0f, clearingRate));
            var tEscape = isCovered ? ((exitDist / vEff) + profile.SrdSnapshotCushionSec) : profile.SrdSnapshotCushionSec;
            var tSrd = activationSec - tEscape;
            var timeUntilSrd = tSrd - nowSec;

            // 检测是否物理上起手即不可步行逃脱（仅当首次观测即超时，或非兜底期即使开疾跑且零快照缓冲仍不可能逃出）。
            var rawWalkEscape = isCovered ? ((exitDist / selfSpeed) + profile.SrdSnapshotCushionSec) : 0f;
            if (slot.IsNewlyObserved)
            {
                slot.IsNewlyObserved = false;
                if (isCovered && rawWalkEscape > remainingSec + 0.05f)
                    slot.UnavoidableFromStart = true;
            }

            var inHysteresisLock = nowSec < slot.FallbackLockUntilSec;
            var impossibleEvenWithSprint = isCovered
                                           && !inHysteresisLock
                                           && slot.LastState != CooperativeHazardState.FallbackEvade
                                           && (exitDist / MathF.Max(selfSpeed, 7.8f)) > remainingSec + 0.05f;
            var unavoidableByWalking = isCovered && (slot.UnavoidableFromStart || impossibleEvenWithSprint);
            var reverseApproaching = clearingRate < -0.5f;

            CooperativeHazardState nextState;
            var emitAsHardHazard = false;

            if (unavoidableByWalking)
            {
                // 不可步行逃脱：不升级为引发无效打断抽搐的硬禁区，交由上层走减伤/疾跑请求。
                nextState = CooperativeHazardState.AlertPrepare;
                anyUnavoidable = true;
                emitAsHardHazard = false;
            }
            else if (inHysteresisLock)
            {
                // 0.4s 迟滞锁期内保持 FallbackEvade，防撤出边缘瞬间反复横跳。
                nextState = CooperativeHazardState.FallbackEvade;
                emitAsHardHazard = true;
            }
            else if (!isCovered)
            {
                // 当前不在危险内；若队友正快速把危险朝我推来且即将吞没我，提前升级防撞。
                if (reverseApproaching && !predictedClear && remainingSec < (profile.SrdSnapshotCushionSec + profile.ReverseApproachExtraMarginSec + 0.35f))
                {
                    nextState = CooperativeHazardState.FallbackEvade;
                    slot.FallbackLockUntilSec = nowSec + profile.SrdHysteresisSec;
                    emitAsHardHazard = true;
                }
                else
                {
                    nextState = CooperativeHazardState.TrustOwner;
                    emitAsHardHazard = false;
                }
            }
            else
            {
                // 当前被 AllyOwnedDynamic 覆盖：按 SRD 与运动学执行三态判定。
                var reverseUrgent = reverseApproaching && remainingSec < (tEscape + profile.ReverseApproachExtraMarginSec);
                if (ownerIncapacitated || nowSec >= tSrd || reverseUrgent)
                {
                    nextState = CooperativeHazardState.FallbackEvade;
                    slot.FallbackLockUntilSec = nowSec + profile.SrdHysteresisSec;
                    emitAsHardHazard = true;
                }
                else if (nowSec >= (tSrd - profile.SrdAlertLeadSec) && !predictedClear)
                {
                    nextState = CooperativeHazardState.AlertPrepare;
                    emitAsHardHazard = false;
                }
                else
                {
                    nextState = CooperativeHazardState.TrustOwner;
                    emitAsHardHazard = false;
                }
            }

            slot.LastState = nextState;

            if (emitAsHardHazard && resolvedCount < outResolvedHazards.Length)
                outResolvedHazards[resolvedCount++] = h.WithCertainty(HazardCertainty.DeterministicStatic);

            if (nextState == CooperativeHazardState.FallbackEvade)
                anyFallback = true;
            else if (nextState == CooperativeHazardState.AlertPrepare && !unavoidableByWalking)
            {
                anyAlert = true;
                if (timeUntilSrd < bestAlertUrgency && escapeDir.LengthSquared() > 1e-4f)
                {
                    bestAlertUrgency = timeUntilSrd;
                    bestAlertDir = escapeDir;
                }
            }

            if (isCovered && timeUntilSrd < earliestSrd)
                earliestSrd = timeUntilSrd;

            if (visualCount < outVisuals.Length)
            {
                outVisuals[visualCount++] = new CooperativeHazardVisual
                {
                    HazardId = h.Id,
                    OwnerEntityId = h.OwnerEntityId,
                    State = nextState,
                    TimeUntilSrdSec = timeUntilSrd,
                    EscapeTimeSec = tEscape,
                    ClearingRateYalmsPerSec = clearingRate,
                    PredictedClear = predictedClear,
                    UnavoidableByWalking = unavoidableByWalking,
                    SuggestedEscapeDir = escapeDir
                };
            }
        }

        return new CooperativeResolveOutput
        {
            ResolvedHazardCount = resolvedCount,
            VisualCount = visualCount,
            PreferredSlidecastDir = bestAlertDir,
            AnyAlertPrepare = anyAlert,
            AnyFallbackEvade = anyFallback,
            AnyUnavoidableByWalking = anyUnavoidable,
            EarliestSrdRemainingSec = earliestSrd
        };
    }

    private int FindOrCreateTrackSlot(uint key, float nowSec)
    {
        var freeIdx = -1;
        var oldestIdx = 0;
        var oldestSeen = float.PositiveInfinity;

        for (var i = 0; i < MaxTrackedHazards; i++)
        {
            if (_trackSlots[i].Active)
            {
                if (_trackSlots[i].Key == key)
                    return i;
                if (_trackSlots[i].LastSeenSec < oldestSeen)
                {
                    oldestSeen = _trackSlots[i].LastSeenSec;
                    oldestIdx = i;
                }
            }
            else if (freeIdx < 0)
            {
                freeIdx = i;
            }
        }

        var chosen = freeIdx >= 0 ? freeIdx : oldestIdx;
        _trackSlots[chosen] = new HazardTrackSlot
        {
            Active = true,
            Key = key,
            LastSeenSec = nowSec,
            FallbackLockUntilSec = float.NegativeInfinity,
            IsNewlyObserved = true,
            UnavoidableFromStart = false,
            LastState = CooperativeHazardState.TrustOwner
        };
        return chosen;
    }

    private struct HazardTrackSlot
    {
        public bool Active;
        public uint Key;
        public float LastSeenSec;
        public float FallbackLockUntilSec;
        public bool IsNewlyObserved;
        public bool UnavoidableFromStart;
        public CooperativeHazardState LastState;
    }
}
