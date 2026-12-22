using System.Numerics;

namespace AEAssist4.Trust;

/// <summary>
/// 求解目标规约类型（零闭包值类型，替代委托式 GoalZones）。
/// </summary>
public enum GoalKind : byte
{
    /// <summary>无额外目标偏好，仅最小化位移与安全贴边代价。</summary>
    None = 0,

    /// <summary>固定坐标锚点（职能点位、机制集合点等）。</summary>
    PointAnchor = 1,

    /// <summary>近战目标环（优先贴近目标攻击距离内以保持 GCD Uptime）。</summary>
    MeleeTargetRing = 2,

    /// <summary>远程射程圆（保持在施法/攻击最大射程内）。</summary>
    RangedCircle = 3,

    /// <summary>近战身位扇区（背面/侧面优先 + 维持近战射程）。</summary>
    PositionalSector = 4,

    /// <summary>分摊/踩塔圆盘（必须落于目标圆盘内）。</summary>
    SoakDisk = 5,

    /// <summary>亲信 NPC 软势场参考目标（仅 NpcTrustMode 启用，权重低于所有硬避险与点名）。</summary>
    NpcOracleGoal = 6
}

/// <summary>
/// 近战期望身位方向。
/// </summary>
public enum PositionalSide : byte
{
    /// <summary>无身位要求（真北或全向目标）。</summary>
    Any = 0,

    /// <summary>背面（与目标正前向夹角 &gt; 135°）。</summary>
    Rear = 1,

    /// <summary>侧面（与目标正前向夹角 ∈ [45°, 135°]）。</summary>
    Flank = 2
}

/// <summary>
/// 零闭包值类型目标规约及连续代价函数 <c>J(c)</c> 求值器。
/// </summary>
public readonly struct GoalSpec
{
    /// <summary>目标规约类型。</summary>
    public GoalKind Kind { get; init; }

    /// <summary>目标核心位置（锚点 / Boss 中心 / 踩塔圆心 / 亲信 NPC 参考点）。</summary>
    public Vector2 TargetPosition { get; init; }

    /// <summary>目标朝向（弧度，游戏约定 <c>(sin f, cos f)</c>，仅身位扇区使用）。</summary>
    public float TargetFacingRadians { get; init; }

    /// <summary>期望最小距离（如目标 Hitbox 半径内缩边界，默认 0）。</summary>
    public float MinRangeYalms { get; init; }

    /// <summary>期望最大距离（如近战最大攻击距、远程射程、分摊/踩塔半径）。</summary>
    public float MaxRangeYalms { get; init; }

    /// <summary>近战期望身位（仅 <see cref="GoalKind.PositionalSector"/> 使用）。</summary>
    public PositionalSide DesiredPositional { get; init; }

    /// <summary>位移代价权重 <c>w_dist</c>。</summary>
    public float DistanceWeight { get; init; }

    /// <summary>射程/Uptime 惩罚权重 <c>w_uptime</c>。</summary>
    public float UptimeWeight { get; init; }

    /// <summary>身位惩罚权重 <c>w_pos</c>。</summary>
    public float PositionalWeight { get; init; }

    /// <summary>贴边软安全裕度惩罚权重 <c>w_edge</c>。</summary>
    public float EdgeSoftWeight { get; init; }

    /// <summary>贴边软裕度阈值 <c>ε_soft</c>（默认 0.75y）。</summary>
    public float SoftMarginYalms { get; init; }

    /// <summary>目标到达死区半径（点已满足该容差时不触发多余位移）。</summary>
    public float DeadbandYalms { get; init; }

    /// <summary>默认无目标规约。</summary>
    public static GoalSpec None(float softMarginYalms = 0.75f) =>
        new()
        {
            Kind = GoalKind.None,
            DistanceWeight = 1.0f,
            EdgeSoftWeight = 2.0f,
            SoftMarginYalms = softMarginYalms,
            DeadbandYalms = 0.25f
        };

    /// <summary>创建固定点位锚点规约。</summary>
    public static GoalSpec CreatePointAnchor(
        Vector2 anchor,
        float deadbandYalms = 0.35f,
        float anchorWeight = 2.5f,
        float distanceWeight = 1.0f) =>
        new()
        {
            Kind = GoalKind.PointAnchor,
            TargetPosition = anchor,
            MaxRangeYalms = MathF.Max(0.1f, deadbandYalms),
            DistanceWeight = distanceWeight,
            UptimeWeight = anchorWeight,
            EdgeSoftWeight = 2.0f,
            SoftMarginYalms = 0.75f,
            DeadbandYalms = MathF.Max(0.1f, deadbandYalms)
        };

    /// <summary>创建近战目标攻击环规约。</summary>
    public static GoalSpec CreateMeleeTargetRing(
        Vector2 targetPos,
        float minRangeYalms,
        float maxRangeYalms,
        float uptimeWeight = 3.0f) =>
        new()
        {
            Kind = GoalKind.MeleeTargetRing,
            TargetPosition = targetPos,
            MinRangeYalms = MathF.Max(0f, minRangeYalms),
            MaxRangeYalms = MathF.Max(minRangeYalms, maxRangeYalms),
            DistanceWeight = 1.0f,
            UptimeWeight = uptimeWeight,
            EdgeSoftWeight = 1.5f,
            SoftMarginYalms = 0.75f,
            DeadbandYalms = 0.25f
        };

    /// <summary>创建远程射程圆规约。</summary>
    public static GoalSpec CreateRangedCircle(
        Vector2 targetPos,
        float maxRangeYalms = 25f,
        float uptimeWeight = 2.0f) =>
        new()
        {
            Kind = GoalKind.RangedCircle,
            TargetPosition = targetPos,
            MaxRangeYalms = MathF.Max(0f, maxRangeYalms),
            DistanceWeight = 1.0f,
            UptimeWeight = uptimeWeight,
            EdgeSoftWeight = 2.0f,
            SoftMarginYalms = 0.75f,
            DeadbandYalms = 0.25f
        };

    /// <summary>创建近战身位扇区规约。</summary>
    public static GoalSpec CreatePositionalSector(
        Vector2 targetPos,
        float targetFacingRadians,
        float minRangeYalms,
        float maxRangeYalms,
        PositionalSide desiredPositional,
        float uptimeWeight = 3.0f,
        float positionalWeight = 1.2f) =>
        new()
        {
            Kind = GoalKind.PositionalSector,
            TargetPosition = targetPos,
            TargetFacingRadians = targetFacingRadians,
            MinRangeYalms = MathF.Max(0f, minRangeYalms),
            MaxRangeYalms = MathF.Max(minRangeYalms, maxRangeYalms),
            DesiredPositional = desiredPositional,
            DistanceWeight = 1.0f,
            UptimeWeight = uptimeWeight,
            PositionalWeight = positionalWeight,
            EdgeSoftWeight = 1.5f,
            SoftMarginYalms = 0.75f,
            DeadbandYalms = 0.25f
        };

    /// <summary>创建分摊或踩塔圆盘规约（必须落于有效圆盘内，高权重）。</summary>
    public static GoalSpec CreateSoakDisk(
        Vector2 center,
        float effectiveRadiusYalms,
        float soakWeight = 12.0f) =>
        new()
        {
            Kind = GoalKind.SoakDisk,
            TargetPosition = center,
            MaxRangeYalms = MathF.Max(0.1f, effectiveRadiusYalms),
            DistanceWeight = 1.0f,
            UptimeWeight = soakWeight,
            EdgeSoftWeight = 1.5f,
            SoftMarginYalms = 0.6f,
            DeadbandYalms = MathF.Max(0.1f, effectiveRadiusYalms)
        };

    /// <summary>创建亲信 NPC 软势场参考目标（仅 NpcTrustMode，权重低且不压倒硬避险）。</summary>
    public static GoalSpec CreateNpcOracleGoal(
        Vector2 npcReferencePos,
        float oracleWeight = 0.35f,
        float deadbandYalms = 2.0f) =>
        new()
        {
            Kind = GoalKind.NpcOracleGoal,
            TargetPosition = npcReferencePos,
            MaxRangeYalms = MathF.Max(0.5f, deadbandYalms),
            DistanceWeight = 0.15f,
            UptimeWeight = MathF.Max(0f, oracleWeight),
            EdgeSoftWeight = 2.0f,
            SoftMarginYalms = 0.75f,
            DeadbandYalms = MathF.Max(0.5f, deadbandYalms)
        };

    /// <summary>判断候选位置是否已满足当前目标要求（用于 L0 原地驻留快通判定）。</summary>
    public bool IsSatisfiedAt(Vector2 pos)
    {
        switch (Kind)
        {
            case GoalKind.None:
                return true;
            case GoalKind.PointAnchor:
            case GoalKind.SoakDisk:
                return Vector2.Distance(pos, TargetPosition) <= MathF.Max(DeadbandYalms, MaxRangeYalms) + 0.02f;
            case GoalKind.NpcOracleGoal:
                return UptimeWeight <= 0f || Vector2.Distance(pos, TargetPosition) <= DeadbandYalms;
            case GoalKind.MeleeTargetRing:
            case GoalKind.RangedCircle:
            {
                var d = Vector2.Distance(pos, TargetPosition);
                return d <= MaxRangeYalms + 0.02f && d >= MathF.Max(0f, MinRangeYalms - 0.02f);
            }
            case GoalKind.PositionalSector:
            {
                var d = Vector2.Distance(pos, TargetPosition);
                return d <= MaxRangeYalms + 0.02f && ComputePositionalPenalty(pos) <= 0.01f;
            }
            default:
                return true;
        }
    }

    /// <summary>
    /// 计算连续目标代价函数：
    /// <c>J(c) = w_dist * ||c - p_self|| + w_uptime * RangePenalty(c) + w_pos * PositionalPenalty(c) + w_edge * max(0, ε_soft - d_min(c))^2</c>。
    /// </summary>
    public float EvaluateCost(Vector2 candidate, Vector2 selfPos, float minHazardSdf, float extraPenalty = 0f)
    {
        var distCost = DistanceWeight * Vector2.Distance(candidate, selfPos);
        var rangePenalty = UptimeWeight * ComputeRangePenalty(candidate);
        var posPenalty = PositionalWeight * ComputePositionalPenalty(candidate);

        var edgePenalty = 0f;
        if (EdgeSoftWeight > 0f && SoftMarginYalms > 0f && minHazardSdf < SoftMarginYalms)
        {
            var deficit = SoftMarginYalms - MathF.Max(0f, minHazardSdf);
            edgePenalty = EdgeSoftWeight * deficit * deficit;
        }

        return distCost + rangePenalty + posPenalty + edgePenalty + extraPenalty;
    }

    /// <summary>计算距离/锚点惩罚项。</summary>
    public float ComputeRangePenalty(Vector2 candidate)
    {
        if (Kind == GoalKind.None)
            return 0f;

        var d = Vector2.Distance(candidate, TargetPosition);
        switch (Kind)
        {
            case GoalKind.PointAnchor:
                return MathF.Max(0f, d - DeadbandYalms);
            case GoalKind.SoakDisk:
                // 落在圆盘外施加陡峭惩罚，圆盘内轻微偏向中心以便留裕度。
                return d > MaxRangeYalms ? 10f + ((d - MaxRangeYalms) * 3f) : 0f;
            case GoalKind.NpcOracleGoal:
                return MathF.Max(0f, d - DeadbandYalms);
            case GoalKind.MeleeTargetRing:
            case GoalKind.PositionalSector:
            {
                var over = MathF.Max(0f, d - MaxRangeYalms);
                var under = MathF.Max(0f, MinRangeYalms - d);
                return over + (under * 0.5f);
            }
            case GoalKind.RangedCircle:
                return MathF.Max(0f, d - MaxRangeYalms);
            default:
                return 0f;
        }
    }

    /// <summary>计算近战身位偏离惩罚项（满足身位为 0，偏离按弧度差线性增加）。</summary>
    public float ComputePositionalPenalty(Vector2 candidate)
    {
        if (Kind != GoalKind.PositionalSector || DesiredPositional == PositionalSide.Any)
            return 0f;

        var delta = candidate - TargetPosition;
        var len = delta.Length();
        if (len < 1e-4f)
            return 0.5f;

        var dirToPlayer = delta / len;
        var bossFwd = HazardPrimitive.DirectionFromFacing(TargetFacingRadians);
        var cosAngle = Math.Clamp(Vector2.Dot(bossFwd, dirToPlayer), -1f, 1f);
        var angle = MathF.Acos(cosAngle); // [0, π]: 0 = 正前, π/2 = 正侧, π = 正背

        const float QuarterPi = MathF.PI * 0.25f;
        const float ThreeQuarterPi = MathF.PI * 0.75f;

        return DesiredPositional switch
        {
            PositionalSide.Rear => MathF.Max(0f, ThreeQuarterPi - angle),
            PositionalSide.Flank => angle < QuarterPi
                ? QuarterPi - angle
                : (angle > ThreeQuarterPi ? angle - ThreeQuarterPi : 0f),
            _ => 0f
        };
    }

    /// <summary>向 L0/L2 候选缓冲发射目标理想点（最近射程环点、身位中心点、锚点等）。</summary>
    public int EmitGoalCandidates(Vector2 selfPos, Span<Vector2> dest)
    {
        var count = 0;
        switch (Kind)
        {
            case GoalKind.PointAnchor:
            case GoalKind.NpcOracleGoal:
                if (count < dest.Length) dest[count++] = TargetPosition;
                break;
            case GoalKind.SoakDisk:
            {
                if (count < dest.Length) dest[count++] = TargetPosition;
                var delta = selfPos - TargetPosition;
                var len = delta.Length();
                if (len > MaxRangeYalms && MaxRangeYalms > 0.1f && count < dest.Length)
                    dest[count++] = TargetPosition + ((delta / len) * (MaxRangeYalms * 0.9f));
                break;
            }
            case GoalKind.MeleeTargetRing:
            case GoalKind.RangedCircle:
            {
                var delta = selfPos - TargetPosition;
                var len = delta.Length();
                var idealR = Math.Clamp(len, MinRangeYalms, MaxRangeYalms);
                var dir = len > 1e-5f ? delta / len : new Vector2(0f, -1f);
                if (count < dest.Length) dest[count++] = TargetPosition + (dir * idealR);
                break;
            }
            case GoalKind.PositionalSector:
            {
                var idealR = MathF.Max(MinRangeYalms, MaxRangeYalms - 0.3f);
                var fwd = HazardPrimitive.DirectionFromFacing(TargetFacingRadians);
                var right = new Vector2(fwd.Y, -fwd.X);
                if (DesiredPositional == PositionalSide.Rear)
                {
                    if (count < dest.Length) dest[count++] = TargetPosition - (fwd * idealR);
                }
                else if (DesiredPositional == PositionalSide.Flank)
                {
                    if (count < dest.Length) dest[count++] = TargetPosition + (right * idealR);
                    if (count < dest.Length) dest[count++] = TargetPosition - (right * idealR);
                }
                else
                {
                    var delta = selfPos - TargetPosition;
                    var len = delta.Length();
                    var dir = len > 1e-5f ? delta / len : -fwd;
                    if (count < dest.Length) dest[count++] = TargetPosition + (dir * idealR);
                }

                break;
            }
        }

        return count;
    }

    /// <summary>计算目标代价对位置 <paramref name="p"/> 的解析次梯度（用于 L2 投影梯度精修）。</summary>
    public Vector2 ComputeGradient(Vector2 p, Vector2 selfPos)
    {
        var grad = Vector2.Zero;

        var diffSelf = p - selfPos;
        var distSelf = diffSelf.Length();
        if (distSelf > 1e-4f && DistanceWeight > 0f)
            grad += (diffSelf / distSelf) * DistanceWeight;

        if (Kind != GoalKind.None && UptimeWeight > 0f)
        {
            var diffTarget = p - TargetPosition;
            var distTarget = diffTarget.Length();
            if (distTarget > 1e-4f)
            {
                var unit = diffTarget / distTarget;
                if (Kind is GoalKind.PointAnchor or GoalKind.NpcOracleGoal)
                {
                    if (distTarget > DeadbandYalms)
                        grad += unit * UptimeWeight;
                }
                else if (Kind == GoalKind.SoakDisk)
                {
                    if (distTarget > MaxRangeYalms)
                        grad += unit * (UptimeWeight * 3f);
                }
                else if (distTarget > MaxRangeYalms)
                {
                    grad += unit * UptimeWeight;
                }
                else if (Kind is GoalKind.MeleeTargetRing or GoalKind.PositionalSector && distTarget < MinRangeYalms)
                {
                    grad -= unit * (UptimeWeight * 0.5f);
                }
            }
        }

        if (Kind == GoalKind.PositionalSector && PositionalWeight > 0f && DesiredPositional != PositionalSide.Any)
        {
            // 数值中心差分（仅 2 点，极轻量，无需分支奇异处理）。
            const float Eps = 0.02f;
            var gx = (ComputePositionalPenalty(p + new Vector2(Eps, 0f)) - ComputePositionalPenalty(p - new Vector2(Eps, 0f))) / (2f * Eps);
            var gz = (ComputePositionalPenalty(p + new Vector2(0f, Eps)) - ComputePositionalPenalty(p - new Vector2(0f, Eps))) / (2f * Eps);
            grad += new Vector2(gx, gz) * PositionalWeight;
        }

        return grad;
    }
}
