using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Trust;

/// <summary>
/// 队友异常状态标记（用于判定引导者是否已丧失移动能力）。
/// </summary>
[Flags]
public enum AllyStatusFlags : byte
{
    /// <summary>正常可行动。</summary>
    None = 0,

    /// <summary>阵亡。</summary>
    Dead = 1 << 0,

    /// <summary>眩晕。</summary>
    Stunned = 1 << 1,

    /// <summary>冰冻/无法行动。</summary>
    Frozen = 1 << 2,

    /// <summary>倒地/击倒。</summary>
    Downed = 1 << 3,

    /// <summary>任意导致无法拉离机制的失能状态。</summary>
    Incapacitated = Dead | Stunned | Frozen | Downed
}

/// <summary>
/// 单帧输入的队友快照（纯值类型，零分配）。
/// </summary>
public readonly struct AllySnapshot
{
    /// <summary>实体唯一标识。</summary>
    public ulong EntityId { get; init; }

    /// <summary>当前世界坐标（X, Z）。</summary>
    public Vector2 Position { get; init; }

    /// <summary>当前朝向弧度（游戏约定）。</summary>
    public float FacingRadians { get; init; }

    /// <summary>职能类别。</summary>
    public JobRole Role { get; init; }

    /// <summary>是否为亲信/剧情辅助 NPC。</summary>
    public bool IsNpcBuddy { get; init; }

    /// <summary>是否正在读条（用于分散锚点优先级判定）。</summary>
    public bool IsCasting { get; init; }

    /// <summary>当前异常状态标记。</summary>
    public AllyStatusFlags StatusFlags { get; init; }
}

/// <summary>
/// 队友滑动窗口运动学观测结果（纯值类型）。
/// </summary>
public readonly struct AllyKinematics
{
    /// <summary>实体唯一标识。</summary>
    public ulong EntityId { get; init; }

    /// <summary>最新观测位置（X, Z）。</summary>
    public Vector2 Position { get; init; }

    /// <summary>平滑速度向量 v_o（yalms/s）。</summary>
    public Vector2 Velocity { get; init; }

    /// <summary>当前标量移动速率 |v_o|（yalms/s）。</summary>
    public float Speed { get; init; }

    /// <summary>相对 Boss 原点的绕行角速度 ω_o（rad/s，遵循游戏方位角递增方向）。</summary>
    public float AngularVelocityAroundBoss { get; init; }

    /// <summary>最新异常状态标记。</summary>
    public AllyStatusFlags StatusFlags { get; init; }

    /// <summary>职能类别。</summary>
    public JobRole Role { get; init; }

    /// <summary>是否正在读条。</summary>
    public bool IsCasting { get; init; }

    /// <summary>是否已失能（死亡/眩晕/冰冻/倒地）。</summary>
    public bool IsIncapacitated => (StatusFlags & AllyStatusFlags.Incapacitated) != 0;

    /// <summary>是否拥有足够窗口采样（至少 2 帧有效时间差）。</summary>
    public bool HasValidVelocity { get; init; }
}

/// <summary>
/// 零分配 8 人小队队友运动学滑动窗口追踪器（0.3s ~ 0.5s 窗口）。
/// 计算队友平滑速度 v_o、相对 Boss 绕行角速度 ω_o、异常状态、以及对任意动态原语的 <c>ClearingRate</c> 与外推安全判定。
/// </summary>
public sealed class AllyKinematicsTracker
{
    /// <summary>最大追踪队友槽位数（覆盖标准 8 人高难小队）。</summary>
    public const int MaxTrackedAllies = 8;

    /// <summary>每个槽位固定采样环缓冲容量。</summary>
    public const int SamplesPerAlly = 16;

    private readonly TrackedAllySlot[] _slots = new TrackedAllySlot[MaxTrackedAllies];
    private readonly SamplePoint[] _samples = new SamplePoint[MaxTrackedAllies * SamplesPerAlly];
    private readonly float _windowSec;

    /// <summary>初始化追踪器，滑动窗口钳位在 [0.3s, 0.5s]（默认 0.4s）。</summary>
    public AllyKinematicsTracker(float windowSec = 0.4f)
    {
        _windowSec = Math.Clamp(windowSec, 0.3f, 0.5f);
    }

    /// <summary>当前滑动窗口时长（秒）。</summary>
    public float WindowSec => _windowSec;

    /// <summary>清空全部槽位历史采样。</summary>
    public void Reset()
    {
        Array.Clear(_slots);
        Array.Clear(_samples);
    }

    /// <summary>使用当前帧小队快照更新滑动窗口运动学（零堆分配）。</summary>
    public void Update(ReadOnlySpan<AllySnapshot> allies, Vector2 bossOrigin, float nowSec)
    {
        // 清理超过 2.0s 未出现的过期槽位。
        for (var s = 0; s < MaxTrackedAllies; s++)
        {
            if (_slots[s].Active && (nowSec - _slots[s].LastUpdateSec) > 2.0f)
                _slots[s].Active = false;
        }

        for (var i = 0; i < allies.Length; i++)
        {
            ref readonly var ally = ref allies[i];
            if (ally.EntityId == 0)
                continue;

            var slotIdx = FindOrAllocateSlot(ally.EntityId, nowSec);
            if (slotIdx < 0)
                continue;

            ref var slot = ref _slots[slotIdx];
            var baseOffset = slotIdx * SamplesPerAlly;

            // 若时间回退（例如重启回放），重置该槽位采样。
            if (slot.SampleCount > 0 && nowSec < slot.LastUpdateSec - 1e-4f)
            {
                slot.SampleCount = 0;
                slot.Head = 0;
            }

            // 忽略同帧重复时间戳覆盖最后一个点。
            if (slot.SampleCount > 0 && MathF.Abs(nowSec - slot.LastUpdateSec) < 1e-5f)
            {
                var prevIdx = (slot.Head - 1 + SamplesPerAlly) % SamplesPerAlly;
                _samples[baseOffset + prevIdx] = new SamplePoint(nowSec, ally.Position);
            }
            else
            {
                _samples[baseOffset + slot.Head] = new SamplePoint(nowSec, ally.Position);
                slot.Head = (slot.Head + 1) % SamplesPerAlly;
                if (slot.SampleCount < SamplesPerAlly)
                    slot.SampleCount++;
            }

            slot.LastUpdateSec = nowSec;
            slot.LatestSnapshot = ally;
            RecomputeKinematics(ref slot, baseOffset, bossOrigin, nowSec);
        }
    }

    /// <summary>查询指定队友的实时运动学状态。</summary>
    public bool TryGetKinematics(ulong entityId, out AllyKinematics kinematics)
    {
        for (var s = 0; s < MaxTrackedAllies; s++)
        {
            if (_slots[s].Active && _slots[s].EntityId == entityId)
            {
                kinematics = _slots[s].Kinematics;
                return true;
            }
        }

        kinematics = default;
        return false;
    }

    /// <summary>按当前平滑速度外推队友在 <paramref name="dtSec"/> 秒后的位置（失能时视为原地不动）。</summary>
    public bool TryPredictPosition(ulong entityId, float dtSec, out Vector2 predictedPos)
    {
        if (!TryGetKinematics(entityId, out var kin))
        {
            predictedPos = Vector2.Zero;
            return false;
        }

        var clampedDt = MathF.Max(0f, dtSec);
        predictedPos = kin.IsIncapacitated ? kin.Position : kin.Position + (kin.Velocity * clampedDt);
        return true;
    }

    /// <summary>
    /// 按队友实时速度/角速度外推动态原语在 <paramref name="dtSec"/> 秒后的几何快照：
    /// - 扇形/矩形若原点位于 Boss 处（远离 Owner），按 Owner 绕 Boss 运动重算瞄准朝向；
    /// - 以 Owner 为圆心的点名分散/死刑溅射则随 Owner 平移。
    /// </summary>
    public HazardPrimitive PredictHazard(in HazardPrimitive hazard, in AllyKinematics owner, float dtSec)
    {
        if (owner.IsIncapacitated || !owner.HasValidVelocity || dtSec <= 1e-5f)
            return hazard;

        var futureOwnerPos = owner.Position + (owner.Velocity * dtSec);
        var isBossAnchoredBait = hazard.Kind is HazardKind.Cone or HazardKind.DonutSector or HazardKind.Rect
                                 && Vector2.DistanceSquared(hazard.Origin, owner.Position) > 0.25f;

        if (isBossAnchoredBait)
        {
            var toFuture = futureOwnerPos - hazard.Origin;
            if (toFuture.LengthSquared() > 1e-5f)
            {
                var nextFacing = MathF.Atan2(toFuture.X, toFuture.Y);
                return hazard with { FacingRadians = nextFacing };
            }

            return hazard with { FacingRadians = hazard.FacingRadians + (owner.AngularVelocityAroundBoss * dtSec) };
        }

        var delta = futureOwnerPos - owner.Position;
        var nextSecondary = hazard.Kind == HazardKind.Capsule ? hazard.SecondaryPoint + delta : hazard.SecondaryPoint;
        return hazard with
        {
            Origin = hazard.Origin + delta,
            SecondaryPoint = nextSecondary
        };
    }

    /// <summary>
    /// 计算队友运动对玩家处 SDF 的清理速率 <c>ClearingRate = d/dt SDF_h(p_self)</c>（正值 = 队友正在把危险带离我，负值 = 队友正把危险朝我逼近）。
    /// </summary>
    public float ComputeClearingRate(in HazardPrimitive hazard, ulong ownerEntityId, Vector2 selfPos)
    {
        if (!TryGetKinematics(ownerEntityId, out var owner) || owner.IsIncapacitated || !owner.HasValidVelocity)
            return 0f;

        const float DeltaT = 0.05f;
        var sdfNow = hazard.SignedDistance(selfPos);
        var futureHazard = PredictHazard(in hazard, in owner, DeltaT);
        var sdfFuture = futureHazard.SignedDistance(selfPos);
        if (!float.IsFinite(sdfNow) || !float.IsFinite(sdfFuture))
            return 0f;

        return (sdfFuture - sdfNow) / DeltaT;
    }

    /// <summary>判断按外推轨迹到结算时刻 <paramref name="remainingSec"/> 后，玩家所在位置是否将被队友自然清空。</summary>
    public bool PredictWillClear(
        in HazardPrimitive hazard,
        ulong ownerEntityId,
        Vector2 selfPos,
        float remainingSec,
        float safetyMargin)
    {
        if (!TryGetKinematics(ownerEntityId, out var owner) || owner.IsIncapacitated || !owner.HasValidVelocity)
            return false;

        if (remainingSec <= 0f)
            return hazard.SignedDistance(selfPos) >= safetyMargin;

        var futureHazard = PredictHazard(in hazard, in owner, remainingSec);
        return futureHazard.SignedDistance(selfPos) >= safetyMargin;
    }

    private int FindOrAllocateSlot(ulong entityId, float nowSec)
    {
        var freeIdx = -1;
        var oldestIdx = 0;
        var oldestTime = float.PositiveInfinity;

        for (var s = 0; s < MaxTrackedAllies; s++)
        {
            if (_slots[s].Active)
            {
                if (_slots[s].EntityId == entityId)
                    return s;
                if (_slots[s].LastUpdateSec < oldestTime)
                {
                    oldestTime = _slots[s].LastUpdateSec;
                    oldestIdx = s;
                }
            }
            else if (freeIdx < 0)
            {
                freeIdx = s;
            }
        }

        var chosen = freeIdx >= 0 ? freeIdx : oldestIdx;
        _slots[chosen] = new TrackedAllySlot
        {
            Active = true,
            EntityId = entityId,
            LastUpdateSec = nowSec,
            SampleCount = 0,
            Head = 0
        };
        return chosen;
    }

    private void RecomputeKinematics(ref TrackedAllySlot slot, int baseOffset, Vector2 bossOrigin, float nowSec)
    {
        var latestIdx = (slot.Head - 1 + SamplesPerAlly) % SamplesPerAlly;
        var latest = _samples[baseOffset + latestIdx];

        // 在滑动窗口 [now - _windowSec, now] 内找到最早的有效样本以计算平滑平均速度与绕 Boss 角速度。
        var oldestInWindow = latest;
        var foundEarlier = false;
        var minTime = nowSec - _windowSec;

        for (var i = 1; i < slot.SampleCount; i++)
        {
            var idx = (latestIdx - i + SamplesPerAlly) % SamplesPerAlly;
            var pt = _samples[baseOffset + idx];
            if (pt.TimeSec < minTime)
            {
                // 如果还没有任何窗口内更早样本，用刚好越过窗口边界的那一帧做兜底（防低帧率无速度）。
                if (!foundEarlier && (nowSec - pt.TimeSec) <= _windowSec * 2f)
                {
                    oldestInWindow = pt;
                    foundEarlier = true;
                }

                break;
            }

            oldestInWindow = pt;
            foundEarlier = true;
        }

        var dt = latest.TimeSec - oldestInWindow.TimeSec;
        var velocity = Vector2.Zero;
        var speed = 0f;
        var omega = 0f;
        var hasValidVelocity = foundEarlier && dt >= 0.02f;

        if (hasValidVelocity)
        {
            velocity = (latest.Position - oldestInWindow.Position) / dt;
            speed = velocity.Length();

            var prevRel = oldestInWindow.Position - bossOrigin;
            var curRel = latest.Position - bossOrigin;
            if (prevRel.LengthSquared() > 0.04f && curRel.LengthSquared() > 0.04f)
            {
                var a0 = MathF.Atan2(prevRel.X, prevRel.Y);
                var a1 = MathF.Atan2(curRel.X, curRel.Y);
                if (Geometry.TryShortestTurn(a0, a1, out var dAngle))
                    omega = dAngle / dt;
            }
        }

        slot.Kinematics = new AllyKinematics
        {
            EntityId = slot.EntityId,
            Position = latest.Position,
            Velocity = velocity,
            Speed = speed,
            AngularVelocityAroundBoss = omega,
            StatusFlags = slot.LatestSnapshot.StatusFlags,
            Role = slot.LatestSnapshot.Role,
            IsCasting = slot.LatestSnapshot.IsCasting,
            HasValidVelocity = hasValidVelocity
        };
    }

    private struct TrackedAllySlot
    {
        public bool Active;
        public ulong EntityId;
        public float LastUpdateSec;
        public int SampleCount;
        public int Head;
        public AllySnapshot LatestSnapshot;
        public AllyKinematics Kinematics;
    }

    private readonly record struct SamplePoint(float TimeSec, Vector2 Position);
}
