using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Trust;

/// <summary>
/// 多阶段运动会单阶段机制行为标记位（纯值位图，零堆分配）。
/// </summary>
[Flags]
public enum StageFlags : ushort
{
    /// <summary>无特殊标记。</summary>
    None = 0,

    /// <summary>剧本或时间轴硬声明本阶段必须使用疾跑。</summary>
    RequiresSprintHard = 1 << 0,

    /// <summary>本阶段放置 <c>Return</c> 回返锚点坐标。</summary>
    HasReturnPlacement = 1 << 1,

    /// <summary>本阶段触发 <c>Return</c> 强制回传至 <see cref="StageSpec.ReturnAnchorStageIndex"/> 对应阶段坐标。</summary>
    HasReturnTrigger = 1 << 2,

    /// <summary>本阶段含强制移动复合位移。</summary>
    HasForcedMarch = 1 << 3,

    /// <summary>本阶段含击退复合位移。</summary>
    HasKnockback = 1 << 4,

    /// <summary>本阶段含静止 / 热病 / 冻结禁动时间窗。</summary>
    HasStillnessWindow = 1 << 5,

    /// <summary>本阶段含凝视禁止朝向弧。</summary>
    HasForbiddenArc = 1 << 6,

    /// <summary>本阶段含友方水晶禁区保护约束。</summary>
    HasAllyCrystalZone = 1 << 7,

    /// <summary>本阶段含尚未揭晓的条件分支，需在候选点中生成 Minimax 折中点。</summary>
    HasConditionalBranch = 1 << 8,

    /// <summary>到达本阶段锚点后急停驻留（应用急停冲刷退出裕度 ≤ 200ms；未置位按连续跑动切边 ≤ 267ms）。</summary>
    StopAtStageAnchor = 1 << 9,

    /// <summary>本阶段所有穿尾重入波次均已由主线程实测 <c>ActionEffect</c> 确认（穿尾解封 0ms）。</summary>
    TrailingConfirmedByActionEffect = 1 << 10
}

/// <summary>
/// 强制移动（Forced March）方向相对于角色朝向的编码。
/// </summary>
public enum ForcedMarchDirectionKind : byte
{
    /// <summary>沿角色正前向 <c>(sin f, cos f)</c> 强制前进。</summary>
    Forward = 0,

    /// <summary>沿角色正后向 <c>(-sin f, -cos f)</c> 强制后退。</summary>
    Backward = 1,

    /// <summary>沿角色正左向 <c>(-cos f, sin f)</c> 强制左移。</summary>
    Left = 2,

    /// <summary>沿角色正右向 <c>(cos f, -sin f)</c> 强制右移。</summary>
    Right = 3,

    /// <summary>沿固定世界方向强制移动（不依赖角色朝向）。</summary>
    FixedWorldDirection = 4
}

/// <summary>
/// 强制移动（Forced March）运动学参数规约（纯值类型）。
/// </summary>
public readonly struct ForcedMarchSpec
{
    /// <summary>是否激活强制移动。</summary>
    public bool IsActive { get; init; }

    /// <summary>强制移动方向模式。</summary>
    public ForcedMarchDirectionKind DirectionKind { get; init; }

    /// <summary>强制移动总位移距离（yalms）。</summary>
    public float DistanceYalms { get; init; }

    /// <summary>强制移动开始时刻（秒）。</summary>
    public float TriggerSec { get; init; }

    /// <summary>强制移动持续时长（秒）。</summary>
    public float DurationSec { get; init; }

    /// <summary>仅在 <see cref="ForcedMarchDirectionKind.FixedWorldDirection"/> 下使用的固定世界朝向弧度。</summary>
    public float FixedWorldFacingRad { get; init; }

    /// <summary>根据给定角色朝向弧度计算强制移动位移向量。</summary>
    public Vector2 ComputeDisplacement(float facingRad)
    {
        if (!IsActive || DistanceYalms <= 0f)
            return Vector2.Zero;

        var moveAngle = DirectionKind switch
        {
            ForcedMarchDirectionKind.Forward => facingRad,
            ForcedMarchDirectionKind.Backward => facingRad + MathF.PI,
            ForcedMarchDirectionKind.Right => facingRad + (MathF.PI * 0.5f),
            ForcedMarchDirectionKind.Left => facingRad - (MathF.PI * 0.5f),
            ForcedMarchDirectionKind.FixedWorldDirection => FixedWorldFacingRad,
            _ => facingRad
        };

        return HazardPrimitive.DirectionFromFacing(moveAngle) * DistanceYalms;
    }

    /// <summary>对起跳位置施加给定朝向的强制移动变换 <c>T_FM(p, θ)</c>。</summary>
    public Vector2 Apply(Vector2 startXZ, float facingRad) => startXZ + ComputeDisplacement(facingRad);

    /// <summary>
    /// 给定起点与期望落点方向，闭式反求满足强制移动方向指向目标的角色朝向弧度 <c>θ</c>。
    /// 若为固定世界方向则直接返回 <see cref="FixedWorldFacingRad"/>。
    /// </summary>
    public float SolveOptimalFacingToward(Vector2 startXZ, Vector2 targetXZ, float fallbackFacingRad)
    {
        if (!IsActive || DirectionKind == ForcedMarchDirectionKind.FixedWorldDirection)
            return FixedWorldFacingRad;

        var delta = targetXZ - startXZ;
        if (delta.LengthSquared() < 1e-8f)
            return SyncRealtimeGuard.WrapAngleRad(fallbackFacingRad);

        var desiredMoveAngle = MathF.Atan2(delta.X, delta.Y);
        var requiredFacing = DirectionKind switch
        {
            ForcedMarchDirectionKind.Forward => desiredMoveAngle,
            ForcedMarchDirectionKind.Backward => desiredMoveAngle - MathF.PI,
            ForcedMarchDirectionKind.Right => desiredMoveAngle - (MathF.PI * 0.5f),
            ForcedMarchDirectionKind.Left => desiredMoveAngle + (MathF.PI * 0.5f),
            _ => desiredMoveAngle
        };

        return SyncRealtimeGuard.WrapAngleRad(requiredFacing);
    }
}

/// <summary>
/// 友方水晶保护禁区规约（如 FRU P4 北侧水晶：玩家携带 AOE 时不得令 AOE 覆盖水晶）。
/// </summary>
public readonly struct CrystalProtectionZone
{
    /// <summary>是否启用友方水晶禁区保护。</summary>
    public bool IsActive { get; init; }

    /// <summary>友方水晶世界坐标（X, Z）。</summary>
    public Vector2 CenterXZ { get; init; }

    /// <summary>友方水晶自身受击半径（yalms）。</summary>
    public float CrystalRadiusYalms { get; init; }

    /// <summary>玩家自身携带扩散 AOE 的半径（yalms）。</summary>
    public float PlayerAoeRadiusYalms { get; init; }

    /// <summary>等效禁区半径（yalms）。</summary>
    public float EffectiveExclusionRadius => MathF.Max(0f, CrystalRadiusYalms) + MathF.Max(0f, PlayerAoeRadiusYalms);

    /// <summary>
    /// 计算玩家站位于 <paramref name="playerPosXZ"/> 时的 1-Lipschitz 精确有符号距离：
    /// 正值 = 安全（不波及水晶），负值 = 违规（玩家 AOE 将命中友方水晶）。
    /// </summary>
    public float SignedDistance(Vector2 playerPosXZ) =>
        !IsActive
            ? float.PositiveInfinity
            : Vector2.Distance(playerPosXZ, CenterXZ) - EffectiveExclusionRadius;
}

/// <summary>
/// 多阶段运动会的单阶段问题规约（纯值类型，最多支持 8 阶段）。
/// 供 Wave v2-3 编排图直接填装，无需共享可变引用。
/// </summary>
public readonly struct StageSpec
{
    /// <summary>阶段序号（0 基，范围 <c>0..7</c>）。</summary>
    public byte StageIndex { get; init; }

    /// <summary>规范排序与诊断 ID。</summary>
    public uint StageId { get; init; }

    /// <summary>本阶段机制服务端位置快照时刻（秒，与 <see cref="MultiStagePlanProblem.NowSec"/> 同基准）。</summary>
    public float SnapSec { get; init; }

    /// <summary>本阶段危险区结算清除并可启程前往下一阶段的时刻（秒）。</summary>
    public float ClearSec { get; init; }

    /// <summary>本阶段活跃的危险原语 64-bit 位图（为 0 时按原语时间窗与阶段快照区间自动关联）。</summary>
    public ulong ActiveHazardMask { get; init; }

    /// <summary>本阶段已观测到 <c>ActionEffect</c> 实测确认解封的危险原语位图（穿尾重入按 0ms，其余按 120ms）。</summary>
    public ulong ActionEffectConfirmedMask { get; init; }

    /// <summary>是否存在指定的槽位目标锚点（例如 Layer 2 8 人 CSP 分配锚点）。</summary>
    public bool HasSlotAnchor { get; init; }

    /// <summary>槽位目标锚点世界坐标（X, Z）。</summary>
    public Vector2 SlotAnchorXZ { get; init; }

    /// <summary>槽位锚点有效容差/踩塔半径（yalms）。</summary>
    public float SlotAnchorRadiusYalms { get; init; }

    /// <summary>槽位锚点吸引权重（越大越优先紧贴槽位）。</summary>
    public float SlotAnchorWeight { get; init; }

    /// <summary>本阶段附加目标规约（如近战身位、踩塔圆盘或远程射程）。</summary>
    public GoalSpec StageGoal { get; init; }

    /// <summary>
    /// 回返等式目标阶段索引（<c>-1</c> 表示无回返约束；<c>&gt;= 0</c> 表示进入本阶段瞬间强制满足
    /// <c>p(t_ret^+) = p(t_place)</c>，即坐标必须与该目标阶段选定锚点一致）。
    /// </summary>
    public sbyte ReturnAnchorStageIndex { get; init; }

    /// <summary>本阶段击退参数（需配合 <see cref="StageFlags.HasKnockback"/> 生效）。</summary>
    public KnockbackPreImage Knockback { get; init; }

    /// <summary>本阶段强制移动参数（需配合 <see cref="StageFlags.HasForcedMarch"/> 生效）。</summary>
    public ForcedMarchSpec ForcedMarch { get; init; }

    /// <summary>本阶段静止 / 热病 / 冻结禁动时间窗（需配合 <see cref="StageFlags.HasStillnessWindow"/> 生效）。</summary>
    public StillnessWindowSpec StillnessWindow { get; init; }

    /// <summary>本阶段凝视禁止朝向弧（需配合 <see cref="StageFlags.HasForbiddenArc"/> 生效）。</summary>
    public ForbiddenFacingArc ForbiddenArc { get; init; }

    /// <summary>本阶段友方水晶禁区保护（需配合 <see cref="StageFlags.HasAllyCrystalZone"/> 生效）。</summary>
    public CrystalProtectionZone AllyCrystalZone { get; init; }

    /// <summary>条件分支候选目标 A（仅 <see cref="StageFlags.HasConditionalBranch"/> 有效，用于生成 Minimax 折中点）。</summary>
    public Vector2 BranchAltAnchorA { get; init; }

    /// <summary>条件分支候选目标 B（仅 <see cref="StageFlags.HasConditionalBranch"/> 有效，用于生成 Minimax 折中点）。</summary>
    public Vector2 BranchAltAnchorB { get; init; }

    /// <summary>阶段行为标记位集合。</summary>
    public StageFlags Flags { get; init; }

    /// <summary>到达本阶段锚点后要求的最短安全驻留时长（秒）。</summary>
    public float MinDwellSec { get; init; }
}

/// <summary>
/// 动态耦合连线距离带约束规约（如 TOP Mid Glitch <c>[20y, 26y]</c>、Remote <c>[35y, ∞)</c>、光暴 <c>[8y, ∞)</c>）。
/// 内置 0.8y 搭档预测抖动裕度，提供 1-Lipschitz 精确解析 SDF，严禁全图预光栅化。
/// </summary>
public readonly struct CoupledTetherSpec
{
    /// <summary>默认搭档轨迹预测抖动裕度（yalms）。</summary>
    public const float DefaultJitterMarginYalms = 0.8f;

    /// <summary>连线规范排序 ID。</summary>
    public uint TetherId { get; init; }

    /// <summary>连线搭档实体 ID。</summary>
    public ulong PartnerEntityId { get; init; }

    /// <summary>搭档在 <see cref="RefTimeSec"/> 时刻的参考坐标（X, Z）。</summary>
    public Vector2 PartnerStartXZ { get; init; }

    /// <summary>搭档预测线速度向量（yalms/s）。</summary>
    public Vector2 PartnerVelocityXZ { get; init; }

    /// <summary>搭档轨迹参考基准时刻（秒）。</summary>
    public float RefTimeSec { get; init; }

    /// <summary>连线约束生效起始时刻（秒）。</summary>
    public float StartSec { get; init; }

    /// <summary>连线约束失效时刻（秒）。</summary>
    public float EndSec { get; init; }

    /// <summary>允许的最小距离下界 <c>d_min</c>（yalms）。</summary>
    public float MinDistanceYalms { get; init; }

    /// <summary>允许的最大距离上界 <c>d_max</c>（yalms；无上限时填 <see cref="float.PositiveInfinity"/>）。</summary>
    public float MaxDistanceYalms { get; init; }

    /// <summary>搭档轨迹抖动收缩裕度（默认 0.8y，负值或未设置时回落默认 0.8y；填 0 时可通过 <see cref="UseExactBounds"/> 显式关闭）。</summary>
    public float JitterMarginYalms { get; init; }

    /// <summary>是否按原始 <c>[d_min, d_max]</c> 零抖动收缩求值（默认 false，自动应用 0.8y 抖动裕度）。</summary>
    public bool UseExactBounds { get; init; }

    /// <summary>获取有效抖动裕度（yalms）。</summary>
    public float EffectiveJitterMargin =>
        UseExactBounds
            ? 0f
            : (JitterMarginYalms > 0f && float.IsFinite(JitterMarginYalms) ? JitterMarginYalms : DefaultJitterMarginYalms);

    /// <summary>获取收缩抖动裕度后的有效安全距离带 <c>[effMin, effMax]</c>。</summary>
    public void GetEffectiveBand(out float effMin, out float effMax)
    {
        var jitter = EffectiveJitterMargin;
        var rawMin = MathF.Max(0f, MinDistanceYalms);
        var rawMax = MaxDistanceYalms > 0f ? MaxDistanceYalms : float.PositiveInfinity;

        if (!float.IsFinite(rawMax))
        {
            effMin = rawMin + jitter;
            effMax = float.PositiveInfinity;
            return;
        }

        if (rawMax <= rawMin)
        {
            effMin = rawMin;
            effMax = rawMin;
            return;
        }

        var halfSpan = (rawMax - rawMin) * 0.5f;
        var clampedJitter = MathF.Min(jitter, MathF.Max(0f, halfSpan - 0.05f));
        effMin = rawMin + clampedJitter;
        effMax = rawMax - clampedJitter;
    }

    /// <summary>预测搭档在 <paramref name="timeSec"/> 时刻的世界坐标（X, Z）。</summary>
    public Vector2 PartnerPositionAt(float timeSec)
    {
        var dt = timeSec - RefTimeSec;
        return PartnerStartXZ + (PartnerVelocityXZ * dt);
    }

    /// <summary>获取搭档最大速率（yalms/s，用于 1-Lipschitz 区间二分精确 CCD）。</summary>
    public float PartnerSpeed => PartnerVelocityXZ.Length();

    /// <summary>
    /// 计算玩家在 <paramref name="timeSec"/> 时刻立于 <paramref name="selfPosXZ"/> 时到有效距离带边界的 1-Lipschitz 精确 SDF：
    /// 正值 = 满足距离带约束（离违规边界的距离），负值 = 违反距离带约束（过近或过远）。
    /// </summary>
    public float SignedDistanceAt(Vector2 selfPosXZ, float timeSec)
    {
        if (timeSec < StartSec || timeSec > EndSec)
            return float.PositiveInfinity;

        var partnerPos = PartnerPositionAt(timeSec);
        var dist = Vector2.Distance(selfPosXZ, partnerPos);
        GetEffectiveBand(out var effMin, out var effMax);

        var minClearance = dist - effMin;
        if (!float.IsFinite(effMax))
            return minClearance;

        var maxClearance = effMax - dist;
        return MathF.Min(minClearance, maxClearance);
    }

    /// <summary>按原始未收缩的 <c>[d_min, d_max]</c> 计算物理违规距离（正值 = 满足物理判定，负值 = 物理爆炸）。</summary>
    public float RawSignedDistanceAt(Vector2 selfPosXZ, float timeSec)
    {
        if (timeSec < StartSec || timeSec > EndSec)
            return float.PositiveInfinity;

        var partnerPos = PartnerPositionAt(timeSec);
        var dist = Vector2.Distance(selfPosXZ, partnerPos);
        var rawMin = MathF.Max(0f, MinDistanceYalms);
        var rawMax = MaxDistanceYalms > 0f ? MaxDistanceYalms : float.PositiveInfinity;

        var minClearance = dist - rawMin;
        return float.IsFinite(rawMax) ? MathF.Min(minClearance, rawMax - dist) : minClearance;
    }
}

/// <summary>
/// 职业位移技能类别编码（供 Layer 3/4 建模 Macro-Jump 边）。
/// </summary>
public enum MobilitySkillKind : byte
{
    /// <summary>无位移技能。</summary>
    None = 0,

    /// <summary>锁定敌方目标的突进技（如猛攻、突进）。</summary>
    GapCloserToTarget = 1,

    /// <summary>地面点选瞬移/位移技（如忍者缩地、绘灵移位）。</summary>
    GroundTargetedDash = 2,

    /// <summary>锁定队友的以太步 / 救人步瞬移技。</summary>
    AllyTeleport = 3,

    /// <summary>沿当前朝向前冲固定距离（如舞者前冲、镰刀传送门）。</summary>
    ForwardDash = 4,

    /// <summary>沿当前朝向后跳固定距离（如龙骑回避跳跃、诗人后跃射击）。</summary>
    Backstep = 5
}

/// <summary>
/// 职业位移技能只读运动学快照（纯值类型，零堆分配，不侵入任何职业 ACR 逻辑）。
/// </summary>
public readonly struct MobilitySkillSnapshot
{
    /// <summary>技能游戏 ActionId。</summary>
    public uint ActionId { get; init; }

    /// <summary>位移技能类别。</summary>
    public MobilitySkillKind Kind { get; init; }

    /// <summary>最小可用距离（yalms）。</summary>
    public float MinRangeYalms { get; init; }

    /// <summary>最大可用距离（yalms）。</summary>
    public float MaxRangeYalms { get; init; }

    /// <summary>技能剩余冷却时长（秒；0 表示当前就绪）。</summary>
    public float CooldownRemainingSec { get; init; }

    /// <summary>释放动画锁时长（秒，典型 0.60s）。</summary>
    public float AnimationLockSec { get; init; }

    /// <summary>位移从起跳到落地的物理耗时（秒，典型 0.15~0.35s）。</summary>
    public float TravelDurationSec { get; init; }

    /// <summary>
    /// 位移过程中是否无视路径中间地面 AOE（如以太步/缩地仅结算起终点；常规地面滑行突进为 false 须过 CCD）。
    /// </summary>
    public bool IgnoresIntermediateHazards { get; init; }

    /// <summary>是否必须绑定指定目标坐标（如锁敌突进或锁队友以太步）。</summary>
    public bool RequiresTargetPosition { get; init; }

    /// <summary>绑定目标的世界坐标（仅 <see cref="RequiresTargetPosition"/> 为 true 时有效）。</summary>
    public Vector2 TargetPositionXZ { get; init; }

    /// <summary>该位移技能当前是否可用就绪。</summary>
    public bool IsReady =>
        ActionId != 0
        && Kind != MobilitySkillKind.None
        && CooldownRemainingSec <= 0.01f
        && MaxRangeYalms > 0.5f;

    /// <summary>检验该位移技能能否完成从 <paramref name="fromXZ"/> 到 <paramref name="toXZ"/> 的 Macro-Jump 边。</summary>
    public bool CanBridge(Vector2 fromXZ, Vector2 toXZ, out Vector2 resolvedLandingXZ)
    {
        resolvedLandingXZ = toXZ;
        if (!IsReady)
            return false;

        var dist = Vector2.Distance(fromXZ, toXZ);
        if (dist < MathF.Max(0f, MinRangeYalms) || dist > MaxRangeYalms + 0.05f)
            return false;

        if (RequiresTargetPosition)
        {
            if (Vector2.Distance(TargetPositionXZ, toXZ) > 1.5f)
                return false;
            var targetDist = Vector2.Distance(fromXZ, TargetPositionXZ);
            if (targetDist < MathF.Max(0f, MinRangeYalms) || targetDist > MaxRangeYalms + 0.05f)
                return false;
            resolvedLandingXZ = TargetPositionXZ;
        }
        else if (Kind is MobilitySkillKind.ForwardDash or MobilitySkillKind.Backstep)
        {
            // 定距冲锋/后跳落点由固定射程决定，要求目标距离与固定射程偏差 <= 1.25y。
            var fixedRange = MaxRangeYalms;
            if (MathF.Abs(dist - fixedRange) > 1.25f)
                return false;
            var dir = dist > 1e-5f ? (toXZ - fromXZ) / dist : new Vector2(0f, 1f);
            resolvedLandingXZ = fromXZ + (dir * fixedRange);
        }

        return true;
    }
}

/// <summary>
/// Layer 3 多阶段耦合高精度求解器与 Layer 4 疾跑运动学规划的统一问题输入容器（预分配固定容量，稳态 0 B 堆分配）。
/// 供 Wave v2-3 直接从 <c>ChoreographyGraph</c> 填装，也支持由单阶段 <see cref="TacticalInputSlot"/> 无缝转换。
/// </summary>
public sealed class MultiStagePlanProblem
{
    /// <summary>最大支持耦合阶段数。</summary>
    public const int MaxStages = 8;

    /// <summary>最大活跃危险原语数（对齐 64-bit 掩码）。</summary>
    public const int MaxHazards = 64;

    /// <summary>最大并发动态耦合连线数。</summary>
    public const int MaxTethers = 8;

    /// <summary>最大可选职业位移技能快照数。</summary>
    public const int MaxMobilitySkills = 4;

    /// <summary>最大全局凝视禁止朝向弧数。</summary>
    public const int MaxForbiddenArcs = 8;

    /// <summary>默认确定性工作量早停节点预算（保障离线测试 100% 比特级复现）。</summary>
    public const int DefaultDeterministicWorkBudgetNodes = 2048;

    /// <summary>所属战斗/阶段纪元号。</summary>
    public ulong Epoch;

    /// <summary>提交代际号。</summary>
    public long Generation;

    /// <summary>主线程采样单调时间戳（毫秒）。</summary>
    public long InputSampledAtMs;

    /// <summary>当前逻辑时刻（秒）。</summary>
    public float NowSec;

    /// <summary>前向预测起算时刻 <c>t_commit</c>（秒）。</summary>
    public float SolveOriginTimeSec;

    /// <summary>起算位置（X, Z）。</summary>
    public Vector2 StartPositionXZ;

    /// <summary>起算速度向量（yalms/s）。</summary>
    public Vector2 StartVelocityXZ;

    /// <summary>起算朝向弧度。</summary>
    public float StartFacingRad;

    /// <summary>常规战斗移动速度（默认 6.0 yalms/s）。</summary>
    public float NormalMoveSpeedYalmsPerSec = 6.0f;

    /// <summary>疾跑移动速度（默认 7.8 yalms/s）。</summary>
    public float SprintMoveSpeedYalmsPerSec = 7.8f;

    /// <summary>当前是否正在读条。</summary>
    public bool IsCasting;

    /// <summary>剩余读条时长（秒）。</summary>
    public float RemainingCastSec;

    /// <summary>当前是否处于滑步窗口。</summary>
    public bool SlidecastWindowActive;

    /// <summary>当前 GCD 剩余时长（秒）。</summary>
    public float GcdRemainingSec;

    /// <summary>当前动画锁剩余时长（秒）。</summary>
    public float AnimationLockRemainingSec;

    /// <summary>疾跑剩余冷却时长（秒；0 表示就绪）。</summary>
    public float SprintCooldownRemainingSec;

    /// <summary>疾跑 Buff（StatusId=50）剩余持续时长（秒；0 表示未生效）。</summary>
    public float SprintBuffRemainingSec;

    /// <summary>单次疾跑持续时长（战内 10.0s，战外 20.0s）。</summary>
    public float SprintDurationSec = 10.0f;

    /// <summary>疾跑是否被未来 63.0s 内时间轴硬窗预留封锁。</summary>
    public bool SprintReservedByTimeline;

    /// <summary>距下一个时间轴硬性疾跑需求窗的剩余秒数（无则正无穷）。</summary>
    public float NextMandatorySprintInSec = float.PositiveInfinity;

    /// <summary>是否已激活破锁后降级替代方案（<c>SprintUnavailable_DegradePlan</c>）。</summary>
    public bool IsDegradePlanRequired;

    /// <summary>是否已真实观测到防击退免疫 Buff 上身。</summary>
    public bool HasObservedAntiKnockbackImmunity;

    /// <summary>防击退免疫 Buff 剩余时长（秒）。</summary>
    public float AntiKnockbackImmunityRemainingSec;

    /// <summary>是否为未知突发机制的冷启动首帧（仅首帧一次性计入冷启动反应时长）。</summary>
    public bool IsColdStartFrame;

    /// <summary>冷启动首帧的估算求解耗时（毫秒）。</summary>
    public float ColdStartSolveMs;

    /// <summary>场地边界不可变值描述。</summary>
    public ArenaBounds Arena = ArenaBounds.CreateUnbounded();

    /// <summary>150ms 紧致延迟预算模型。</summary>
    public LatencyBudgetModel LatencyBudget = LatencyBudgetModel.Default;

    /// <summary>求解器参数配置。</summary>
    public SolverConfig SolverConfig = SolverConfig.Default;

    /// <summary>默认目标规约（当阶段未单独指定目标时使用）。</summary>
    public GoalSpec DefaultGoal = GoalSpec.None();

    /// <summary>全局静止 / 热病 / 冻结时间窗规约。</summary>
    public StillnessWindowSpec GlobalStillnessWindow;

    /// <summary>全局已收到 <c>ActionEffect</c> 实测确认解封的原语位图（按 <see cref="Hazards"/> 下标 <c>1UL &lt;&lt; i</c>）。</summary>
    public ulong ActionEffectConfirmedHazardMask;

    /// <summary>确定性工作量早停节点预算（0 以下回落 <see cref="DefaultDeterministicWorkBudgetNodes"/>）。</summary>
    public int DeterministicWorkBudgetNodes = DefaultDeterministicWorkBudgetNodes;

    /// <summary>预分配阶段规约数组（最多 8 阶段，按 <see cref="StageSpec.SnapSec"/> 单调递增）。</summary>
    public readonly StageSpec[] Stages = new StageSpec[MaxStages];

    /// <summary>有效阶段数量（<c>0..MaxStages</c>）。</summary>
    public int StageCount;

    /// <summary>预分配活跃危险原语数组（最多 64 个）。</summary>
    public readonly HazardPrimitive[] Hazards = new HazardPrimitive[MaxHazards];

    /// <summary>有效危险原语数量（<c>0..MaxHazards</c>）。</summary>
    public int HazardCount;

    /// <summary>预分配动态耦合连线数组（最多 8 条）。</summary>
    public readonly CoupledTetherSpec[] Tethers = new CoupledTetherSpec[MaxTethers];

    /// <summary>有效动态连线数量（<c>0..MaxTethers</c>）。</summary>
    public int TetherCount;

    /// <summary>预分配可选职业位移技能快照数组（最多 4 个）。</summary>
    public readonly MobilitySkillSnapshot[] MobilitySkills = new MobilitySkillSnapshot[MaxMobilitySkills];

    /// <summary>有效位移技能数量（<c>0..MaxMobilitySkills</c>）。</summary>
    public int MobilitySkillCount;

    /// <summary>预分配全局凝视禁止弧数组（最多 8 条）。</summary>
    public readonly ForbiddenFacingArc[] ForbiddenArcs = new ForbiddenFacingArc[MaxForbiddenArcs];

    /// <summary>有效全局凝视禁止弧数量（<c>0..MaxForbiddenArcs</c>）。</summary>
    public int ForbiddenArcCount;

    /// <summary>清空全部标量字段与有效计数（复用预分配数组，0 B 堆分配）。</summary>
    public void Clear()
    {
        Epoch = 0;
        Generation = 0;
        InputSampledAtMs = 0;
        NowSec = 0f;
        SolveOriginTimeSec = 0f;
        StartPositionXZ = Vector2.Zero;
        StartVelocityXZ = Vector2.Zero;
        StartFacingRad = 0f;
        NormalMoveSpeedYalmsPerSec = 6.0f;
        SprintMoveSpeedYalmsPerSec = 7.8f;
        IsCasting = false;
        RemainingCastSec = 0f;
        SlidecastWindowActive = false;
        GcdRemainingSec = 0f;
        AnimationLockRemainingSec = 0f;
        SprintCooldownRemainingSec = 0f;
        SprintBuffRemainingSec = 0f;
        SprintDurationSec = 10.0f;
        SprintReservedByTimeline = false;
        NextMandatorySprintInSec = float.PositiveInfinity;
        IsDegradePlanRequired = false;
        HasObservedAntiKnockbackImmunity = false;
        AntiKnockbackImmunityRemainingSec = 0f;
        IsColdStartFrame = false;
        ColdStartSolveMs = 0f;
        Arena = ArenaBounds.CreateUnbounded();
        LatencyBudget = LatencyBudgetModel.Default;
        SolverConfig = SolverConfig.Default;
        DefaultGoal = GoalSpec.None();
        GlobalStillnessWindow = default;
        ActionEffectConfirmedHazardMask = 0UL;
        DeterministicWorkBudgetNodes = DefaultDeterministicWorkBudgetNodes;
        StageCount = 0;
        HazardCount = 0;
        TetherCount = 0;
        MobilitySkillCount = 0;
        ForbiddenArcCount = 0;
    }

    /// <summary>从另一多阶段问题容器原地深拷贝全部字段与数组（0 B 堆分配）。</summary>
    public void CopyFrom(MultiStagePlanProblem source)
    {
        ArgumentNullException.ThrowIfNull(source);

        Epoch = source.Epoch;
        Generation = source.Generation;
        InputSampledAtMs = source.InputSampledAtMs;
        NowSec = source.NowSec;
        SolveOriginTimeSec = source.SolveOriginTimeSec;
        StartPositionXZ = source.StartPositionXZ;
        StartVelocityXZ = source.StartVelocityXZ;
        StartFacingRad = source.StartFacingRad;
        NormalMoveSpeedYalmsPerSec = source.NormalMoveSpeedYalmsPerSec;
        SprintMoveSpeedYalmsPerSec = source.SprintMoveSpeedYalmsPerSec;
        IsCasting = source.IsCasting;
        RemainingCastSec = source.RemainingCastSec;
        SlidecastWindowActive = source.SlidecastWindowActive;
        GcdRemainingSec = source.GcdRemainingSec;
        AnimationLockRemainingSec = source.AnimationLockRemainingSec;
        SprintCooldownRemainingSec = source.SprintCooldownRemainingSec;
        SprintBuffRemainingSec = source.SprintBuffRemainingSec;
        SprintDurationSec = source.SprintDurationSec;
        SprintReservedByTimeline = source.SprintReservedByTimeline;
        NextMandatorySprintInSec = source.NextMandatorySprintInSec;
        IsDegradePlanRequired = source.IsDegradePlanRequired;
        HasObservedAntiKnockbackImmunity = source.HasObservedAntiKnockbackImmunity;
        AntiKnockbackImmunityRemainingSec = source.AntiKnockbackImmunityRemainingSec;
        IsColdStartFrame = source.IsColdStartFrame;
        ColdStartSolveMs = source.ColdStartSolveMs;
        Arena = source.Arena;
        LatencyBudget = source.LatencyBudget;
        SolverConfig = source.SolverConfig;
        DefaultGoal = source.DefaultGoal;
        GlobalStillnessWindow = source.GlobalStillnessWindow;
        ActionEffectConfirmedHazardMask = source.ActionEffectConfirmedHazardMask;
        DeterministicWorkBudgetNodes = source.DeterministicWorkBudgetNodes;

        StageCount = Math.Clamp(source.StageCount, 0, MaxStages);
        if (StageCount > 0)
            Array.Copy(source.Stages, Stages, StageCount);

        HazardCount = Math.Clamp(source.HazardCount, 0, MaxHazards);
        if (HazardCount > 0)
            Array.Copy(source.Hazards, Hazards, HazardCount);

        TetherCount = Math.Clamp(source.TetherCount, 0, MaxTethers);
        if (TetherCount > 0)
            Array.Copy(source.Tethers, Tethers, TetherCount);

        MobilitySkillCount = Math.Clamp(source.MobilitySkillCount, 0, MaxMobilitySkills);
        if (MobilitySkillCount > 0)
            Array.Copy(source.MobilitySkills, MobilitySkills, MobilitySkillCount);

        ForbiddenArcCount = Math.Clamp(source.ForbiddenArcCount, 0, MaxForbiddenArcs);
        if (ForbiddenArcCount > 0)
            Array.Copy(source.ForbiddenArcs, ForbiddenArcs, ForbiddenArcCount);
    }

    /// <summary>
    /// 由常规单阶段 <see cref="TacticalInputSlot"/> 原地构造等价单阶段问题规约（0 B 堆分配）。
    /// 当无多阶段运动会剧本时，保障后台求解管线无缝覆盖单阶段与多波穿尾场景。
    /// </summary>
    public void PopulateFromTacticalInput(TacticalInputSlot input)
    {
        ArgumentNullException.ThrowIfNull(input);
        Clear();

        Epoch = input.Epoch;
        Generation = input.Generation;
        InputSampledAtMs = input.InputSampledAtMs;
        NowSec = input.NowSec;
        SolveOriginTimeSec = input.HasExplicitSolveOrigin ? input.SolveOriginTimeSec : input.NowSec;
        StartPositionXZ = input.HasExplicitSolveOrigin ? input.ExtrapolatedSelfXZ : input.SelfPositionXZ;
        StartVelocityXZ = input.SelfVelocityXZ;
        StartFacingRad = input.SelfFacingRad;

        var rawSpeed = input.MoveSpeedYalmsPerSec > 0.1f ? input.MoveSpeedYalmsPerSec : 6.0f;
        var cfgNormal = input.SolverConfig.DefaultPlayerSpeedYalmsPerSec > 0.1f ? input.SolverConfig.DefaultPlayerSpeedYalmsPerSec : 6.0f;
        var cfgSprint = input.SolverConfig.SprintSpeedYalmsPerSec > cfgNormal ? input.SolverConfig.SprintSpeedYalmsPerSec : 7.8f;
        NormalMoveSpeedYalmsPerSec = input.SprintBuffRemainingSec > 0.05f ? cfgNormal : MathF.Min(rawSpeed, cfgNormal);
        SprintMoveSpeedYalmsPerSec = MathF.Max(cfgSprint, rawSpeed);

        IsCasting = input.IsCasting;
        RemainingCastSec = input.RemainingCastSec;
        SlidecastWindowActive = input.SlidecastWindowActive;
        GcdRemainingSec = input.GcdRemainingSec;
        AnimationLockRemainingSec = input.AnimationLockRemainingSec;
        SprintCooldownRemainingSec = input.SprintCooldownRemainingSec;
        SprintBuffRemainingSec = input.SprintBuffRemainingSec;
        SprintDurationSec = 10.0f;
        SprintReservedByTimeline = input.SprintReservedByTimeline;
        NextMandatorySprintInSec = input.SprintReservedByTimeline ? 30.0f : float.PositiveInfinity;
        HasObservedAntiKnockbackImmunity = input.HasObservedAntiKnockbackImmunity;
        AntiKnockbackImmunityRemainingSec = input.AntiKnockbackImmunityRemainingSec;

        Arena = input.ArenaSummary.Arena;
        LatencyBudget = input.LatencyBudget.MeasuredRttP95Ms > 0f || input.LatencyBudget.HasRttSample
            ? input.LatencyBudget
            : LatencyBudgetModel.Default;
        SolverConfig = input.SolverConfig.DefaultPlayerSpeedYalmsPerSec > 0.1f ? input.SolverConfig : SolverConfig.Default;
        DefaultGoal = input.Goal;
        GlobalStillnessWindow = input.StillnessWindow;

        HazardCount = Math.Clamp(input.HazardCount, 0, MaxHazards);
        if (HazardCount > 0)
            Array.Copy(input.Hazards, Hazards, HazardCount);

        ForbiddenArcCount = Math.Clamp(input.ForbiddenArcCount, 0, MaxForbiddenArcs);
        if (ForbiddenArcCount > 0)
            Array.Copy(input.ForbiddenArcs, ForbiddenArcs, ForbiddenArcCount);

        // 根据活跃原语的结束时刻构造单阶段规约，自动涵盖多波次最晚结算点。
        var earliestSnap = float.PositiveInfinity;
        var latestEnd = SolveOriginTimeSec;
        var activeMask = 0UL;
        for (var i = 0; i < HazardCount; i++)
        {
            ref readonly var h = ref Hazards[i];
            if (h.EndSec <= SolveOriginTimeSec || h.DangerWeight <= 0f)
                continue;

            activeMask |= 1UL << i;
            if (h.StartSec < earliestSnap)
                earliestSnap = h.StartSec;
            if (h.EndSec > latestEnd)
                latestEnd = h.EndSec;
        }

        var snapSec = float.IsFinite(earliestSnap)
            ? MathF.Max(SolveOriginTimeSec + 0.5f, earliestSnap)
            : SolveOriginTimeSec + 1.0f;
        var clearSec = MathF.Max(snapSec + 0.5f, latestEnd);

        var flags = StageFlags.StopAtStageAnchor;
        if (GlobalStillnessWindow.IsActive)
            flags |= StageFlags.HasStillnessWindow;

        StageCount = 1;
        Stages[0] = new StageSpec
        {
            StageIndex = 0,
            StageId = 1,
            SnapSec = snapSec,
            ClearSec = clearSec,
            ActiveHazardMask = activeMask,
            HasSlotAnchor = input.Goal.Kind is GoalKind.PointAnchor or GoalKind.SoakDisk,
            SlotAnchorXZ = input.Goal.TargetPosition,
            SlotAnchorRadiusYalms = MathF.Max(0.25f, input.Goal.MaxRangeYalms),
            SlotAnchorWeight = input.Goal.UptimeWeight > 0f ? input.Goal.UptimeWeight : 2.5f,
            StageGoal = input.Goal,
            ReturnAnchorStageIndex = -1,
            StillnessWindow = GlobalStillnessWindow,
            Flags = flags,
            MinDwellSec = MathF.Max(0.5f, SolverConfig.TerminalDwellSec)
        };
    }

    /// <summary>获取本次求解的确定性工作量早停上限（严格受 <see cref="AsyncSolverArena.MaxSippNodes"/> 封顶）。</summary>
    public int GetEffectiveWorkBudgetNodes()
    {
        var raw = DeterministicWorkBudgetNodes > 0
            ? DeterministicWorkBudgetNodes
            : DefaultDeterministicWorkBudgetNodes;
        return Math.Clamp(raw, 64, AsyncSolverArena.MaxSippNodes);
    }
}
