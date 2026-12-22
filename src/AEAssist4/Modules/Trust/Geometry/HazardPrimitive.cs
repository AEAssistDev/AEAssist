using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Trust;

/// <summary>
/// 危险原语几何形状类型。
/// </summary>
public enum HazardKind : byte
{
    /// <summary>圆形危险区。</summary>
    Circle = 0,

    /// <summary>月环危险区（外圈内且内圈外危险，内圈洞安全）。</summary>
    Donut = 1,

    /// <summary>定向扇形危险区。</summary>
    Cone = 2,

    /// <summary>定向环形扇区危险区。</summary>
    DonutSector = 3,

    /// <summary>定向矩形（含单向直线与双向矩形）。</summary>
    Rect = 4,

    /// <summary>十字形危险区。</summary>
    Cross = 5,

    /// <summary>线段胶囊危险区。</summary>
    Capsule = 6,

    /// <summary>击退解析逆像危险区（起跳后将落出安全场地的所有点）。</summary>
    KnockbackPreImage = 7
}

/// <summary>
/// 危险原语归属确定性层级（供高难队友协同引擎分级处理）。
/// </summary>
public enum HazardCertainty : byte
{
    /// <summary>确定性静态/既定轨道危险，直接作为硬禁区。</summary>
    DeterministicStatic = 0,

    /// <summary>由玩家自身引导的动态危险。</summary>
    SelfOwnedDynamic = 1,

    /// <summary>由队友引导的动态危险，默认进入协同状态机（TrustOwner / AlertPrepare / FallbackEvade）。</summary>
    AllyOwnedDynamic = 2
}

/// <summary>
/// 击退解析逆像子模式编码（用于 <see cref="HazardKind.KnockbackPreImage"/> 的零分配值存储）。
/// </summary>
public enum KnockbackPreImageMode : byte
{
    /// <summary>圆形场地内的径向击退（自 <c>Origin</c> 沿径向推开）。</summary>
    RadialInCircle = 0,

    /// <summary>圆形场地内的定向击退（沿固定方向平移）。</summary>
    DirectionalInCircle = 1,

    /// <summary>旋转矩形场地内的定向击退（沿固定方向平移）。</summary>
    DirectionalInRect = 2,

    /// <summary>旋转矩形场地内的径向击退（自 <c>Origin</c> 沿径向推开）。</summary>
    RadialInRect = 3
}

/// <summary>
/// 零分配值类型危险原语。
/// 精确有符号距离直接复用 <see cref="AEAssist4.CombatRoutine.Contracts"/> 的 1-Lipschitz SDF 内核
/// （负值 = 危险区内，正值 = 安全区外），杜绝两套几何公式漂移。
/// </summary>
public readonly struct HazardPrimitive
{
    /// <summary>原语稳定标识（用于跨帧迟滞追踪与协同状态关联）。</summary>
    public uint Id { get; init; }

    /// <summary>几何形状类别。</summary>
    public HazardKind Kind { get; init; }

    /// <summary>危险归属确定性层级。</summary>
    public HazardCertainty Certainty { get; init; }

    /// <summary>形状原点（X, Z）。</summary>
    public Vector2 Origin { get; init; }

    /// <summary>辅助二维参数：胶囊终点、或击退目标场地中心/单位推力方向。</summary>
    public Vector2 SecondaryPoint { get; init; }

    /// <summary>朝向弧度（游戏约定：单位前向 = <c>(sin f, cos f)</c>）。</summary>
    public float FacingRadians { get; init; }

    /// <summary>主尺寸：半径 / 外径 / 前向长度 / 击退距离。</summary>
    public float Param1 { get; init; }

    /// <summary>次尺寸：内径 / 半角弧度 / 半宽 / 击退场地有效半径或矩形半宽。</summary>
    public float Param2 { get; init; }

    /// <summary>第三尺寸：矩形后向长度 / 击退矩形有效半长。</summary>
    public float Param3 { get; init; }

    /// <summary>击退逆像子模式（仅 <see cref="HazardKind.KnockbackPreImage"/> 有效）。</summary>
    public KnockbackPreImageMode KnockbackMode { get; init; }

    /// <summary>危险生效起始时刻（秒，与求解器 <c>nowSec</c> 同时间基准）。</summary>
    public float StartSec { get; init; }

    /// <summary>危险生效结束时刻（秒；此时间之后该区域恢复安全）。</summary>
    public float EndSec { get; init; }

    /// <summary>是否处于移动或旋转状态（触发 L1 强制时空搜索与 ±0.25s 时间包络膨胀）。</summary>
    public bool IsMovingOrRotating { get; init; }

    /// <summary>移动/旋转参考基准时刻（秒；<see cref="Origin"/> 与 <see cref="FacingRadians"/> 在该时刻的值）。</summary>
    public float MotionRefSec { get; init; }

    /// <summary>线速度（yalms/s，仅移动原语非零）。</summary>
    public Vector2 LinearVelocity { get; init; }

    /// <summary>角速度（rad/s，仅旋转原语非零）。</summary>
    public float AngularVelocityRadPerSec { get; init; }

    /// <summary>引导者或归属实体 ID（协同层用于查询队友运动学）。</summary>
    public ulong OwnerEntityId { get; init; }

    /// <summary>危险权重（默认 1.0；即死机制可设更高权重）。</summary>
    public float DangerWeight { get; init; }

    /// <summary>创建圆形危险原语。</summary>
    public static HazardPrimitive CreateCircle(
        Vector2 origin,
        float radiusYalms,
        float startSec,
        float endSec,
        HazardCertainty certainty = HazardCertainty.DeterministicStatic,
        ulong ownerEntityId = 0,
        uint id = 0,
        float dangerWeight = 1f,
        bool isMoving = false,
        Vector2 linearVelocity = default,
        float motionRefSec = 0f) =>
        new()
        {
            Id = id,
            Kind = HazardKind.Circle,
            Certainty = certainty,
            Origin = origin,
            Param1 = MathF.Max(0f, radiusYalms),
            StartSec = startSec,
            EndSec = endSec,
            IsMovingOrRotating = isMoving || linearVelocity.LengthSquared() > 1e-8f,
            MotionRefSec = motionRefSec,
            LinearVelocity = linearVelocity,
            OwnerEntityId = ownerEntityId,
            DangerWeight = dangerWeight
        };

    /// <summary>创建月环危险原语（内圈安全，环形实心部分危险）。</summary>
    public static HazardPrimitive CreateDonut(
        Vector2 origin,
        float innerRadiusYalms,
        float outerRadiusYalms,
        float startSec,
        float endSec,
        HazardCertainty certainty = HazardCertainty.DeterministicStatic,
        ulong ownerEntityId = 0,
        uint id = 0,
        float dangerWeight = 1f) =>
        new()
        {
            Id = id,
            Kind = HazardKind.Donut,
            Certainty = certainty,
            Origin = origin,
            Param1 = MathF.Max(0f, outerRadiusYalms),
            Param2 = Math.Clamp(innerRadiusYalms, 0f, MathF.Max(0f, outerRadiusYalms)),
            StartSec = startSec,
            EndSec = endSec,
            OwnerEntityId = ownerEntityId,
            DangerWeight = dangerWeight
        };

    /// <summary>创建定向扇形危险原语。</summary>
    public static HazardPrimitive CreateCone(
        Vector2 origin,
        float facingRadians,
        float radiusYalms,
        float halfAngleRadians,
        float startSec,
        float endSec,
        HazardCertainty certainty = HazardCertainty.DeterministicStatic,
        ulong ownerEntityId = 0,
        uint id = 0,
        float dangerWeight = 1f,
        bool isMovingOrRotating = false,
        float angularVelocityRadPerSec = 0f,
        float motionRefSec = 0f) =>
        new()
        {
            Id = id,
            Kind = HazardKind.Cone,
            Certainty = certainty,
            Origin = origin,
            FacingRadians = facingRadians,
            Param1 = MathF.Max(0f, radiusYalms),
            Param2 = Math.Clamp(halfAngleRadians, 0f, MathF.PI),
            StartSec = startSec,
            EndSec = endSec,
            IsMovingOrRotating = isMovingOrRotating || MathF.Abs(angularVelocityRadPerSec) > 1e-6f,
            MotionRefSec = motionRefSec,
            AngularVelocityRadPerSec = angularVelocityRadPerSec,
            OwnerEntityId = ownerEntityId,
            DangerWeight = dangerWeight
        };

    /// <summary>创建定向环形扇区危险原语。</summary>
    public static HazardPrimitive CreateDonutSector(
        Vector2 origin,
        float facingRadians,
        float innerRadiusYalms,
        float outerRadiusYalms,
        float halfAngleRadians,
        float startSec,
        float endSec,
        HazardCertainty certainty = HazardCertainty.DeterministicStatic,
        ulong ownerEntityId = 0,
        uint id = 0,
        float dangerWeight = 1f,
        bool isMovingOrRotating = false,
        float angularVelocityRadPerSec = 0f,
        float motionRefSec = 0f) =>
        new()
        {
            Id = id,
            Kind = HazardKind.DonutSector,
            Certainty = certainty,
            Origin = origin,
            FacingRadians = facingRadians,
            Param1 = MathF.Max(0f, outerRadiusYalms),
            Param2 = Math.Clamp(innerRadiusYalms, 0f, MathF.Max(0f, outerRadiusYalms)),
            Param3 = Math.Clamp(halfAngleRadians, 0f, MathF.PI),
            StartSec = startSec,
            EndSec = endSec,
            IsMovingOrRotating = isMovingOrRotating || MathF.Abs(angularVelocityRadPerSec) > 1e-6f,
            MotionRefSec = motionRefSec,
            AngularVelocityRadPerSec = angularVelocityRadPerSec,
            OwnerEntityId = ownerEntityId,
            DangerWeight = dangerWeight
        };

    /// <summary>创建定向矩形（含单向直线）危险原语。</summary>
    public static HazardPrimitive CreateRect(
        Vector2 origin,
        float facingRadians,
        float lengthYalms,
        float halfWidthYalms,
        float backLengthYalms,
        float startSec,
        float endSec,
        HazardCertainty certainty = HazardCertainty.DeterministicStatic,
        ulong ownerEntityId = 0,
        uint id = 0,
        float dangerWeight = 1f,
        bool isMovingOrRotating = false,
        Vector2 linearVelocity = default,
        float angularVelocityRadPerSec = 0f,
        float motionRefSec = 0f) =>
        new()
        {
            Id = id,
            Kind = HazardKind.Rect,
            Certainty = certainty,
            Origin = origin,
            FacingRadians = facingRadians,
            Param1 = MathF.Max(0f, lengthYalms),
            Param2 = MathF.Max(0f, halfWidthYalms),
            Param3 = MathF.Max(0f, backLengthYalms),
            StartSec = startSec,
            EndSec = endSec,
            IsMovingOrRotating = isMovingOrRotating || linearVelocity.LengthSquared() > 1e-8f || MathF.Abs(angularVelocityRadPerSec) > 1e-6f,
            MotionRefSec = motionRefSec,
            LinearVelocity = linearVelocity,
            AngularVelocityRadPerSec = angularVelocityRadPerSec,
            OwnerEntityId = ownerEntityId,
            DangerWeight = dangerWeight
        };

    /// <summary>创建十字形危险原语。</summary>
    public static HazardPrimitive CreateCross(
        Vector2 origin,
        float facingRadians,
        float armLengthYalms,
        float halfWidthYalms,
        float startSec,
        float endSec,
        HazardCertainty certainty = HazardCertainty.DeterministicStatic,
        ulong ownerEntityId = 0,
        uint id = 0,
        float dangerWeight = 1f,
        bool isMovingOrRotating = false,
        float angularVelocityRadPerSec = 0f,
        float motionRefSec = 0f) =>
        new()
        {
            Id = id,
            Kind = HazardKind.Cross,
            Certainty = certainty,
            Origin = origin,
            FacingRadians = facingRadians,
            Param1 = MathF.Max(0f, armLengthYalms),
            Param2 = MathF.Max(0f, halfWidthYalms),
            StartSec = startSec,
            EndSec = endSec,
            IsMovingOrRotating = isMovingOrRotating || MathF.Abs(angularVelocityRadPerSec) > 1e-6f,
            MotionRefSec = motionRefSec,
            AngularVelocityRadPerSec = angularVelocityRadPerSec,
            OwnerEntityId = ownerEntityId,
            DangerWeight = dangerWeight
        };

    /// <summary>创建线段胶囊危险原语。</summary>
    public static HazardPrimitive CreateCapsule(
        Vector2 start,
        Vector2 end,
        float halfWidthYalms,
        float startSec,
        float endSec,
        HazardCertainty certainty = HazardCertainty.DeterministicStatic,
        ulong ownerEntityId = 0,
        uint id = 0,
        float dangerWeight = 1f) =>
        new()
        {
            Id = id,
            Kind = HazardKind.Capsule,
            Certainty = certainty,
            Origin = start,
            SecondaryPoint = end,
            Param1 = MathF.Max(0f, halfWidthYalms),
            StartSec = startSec,
            EndSec = endSec,
            OwnerEntityId = ownerEntityId,
            DangerWeight = dangerWeight
        };

    /// <summary>创建击退解析逆像危险原语（起跳后将落出安全场地者为危险）。</summary>
    public static HazardPrimitive CreateKnockbackPreImage(
        KnockbackPreImageMode mode,
        Vector2 originOrPushDir,
        Vector2 arenaCenter,
        float pushDistanceYalms,
        float arenaEffectiveParam1,
        float arenaEffectiveParam2,
        float arenaRotationRadians,
        float startSec,
        float endSec,
        uint id = 0,
        float dangerWeight = 2f) =>
        new()
        {
            Id = id,
            Kind = HazardKind.KnockbackPreImage,
            Certainty = HazardCertainty.DeterministicStatic,
            KnockbackMode = mode,
            Origin = originOrPushDir,
            SecondaryPoint = arenaCenter,
            FacingRadians = arenaRotationRadians,
            Param1 = MathF.Max(0f, pushDistanceYalms),
            Param2 = MathF.Max(0f, arenaEffectiveParam1),
            Param3 = MathF.Max(0f, arenaEffectiveParam2),
            StartSec = startSec,
            EndSec = endSec,
            DangerWeight = dangerWeight
        };

    /// <summary>返回升级为指定确定性层级后的副本（协同层用于将队友引导危险升级为硬禁区）。</summary>
    public HazardPrimitive WithCertainty(HazardCertainty certainty) => this with { Certainty = certainty };

    /// <summary>返回按 <paramref name="timeSec"/> 平移/旋转后的瞬时原语快照。</summary>
    public HazardPrimitive AtTime(float timeSec)
    {
        if (!IsMovingOrRotating)
            return this;

        var dt = timeSec - MotionRefSec;
        if (MathF.Abs(dt) < 1e-6f)
            return this;

        var offset = LinearVelocity * dt;
        var nextOrigin = Origin + offset;
        var nextSecondary = Kind == HazardKind.Capsule ? SecondaryPoint + offset : SecondaryPoint;
        var nextFacing = FacingRadians + (AngularVelocityRadPerSec * dt);
        return this with
        {
            Origin = nextOrigin,
            SecondaryPoint = nextSecondary,
            FacingRadians = nextFacing,
            MotionRefSec = timeSec
        };
    }

    /// <summary>
    /// 计算点到危险原语边界的精确 1-Lipschitz 有符号距离（负 = 危险区内，正 = 安全区外）。
    /// 直接委托 <see cref="AEAssist4.CombatRoutine.Contracts"/> 的形状内核。
    /// </summary>
    public float SignedDistance(Vector2 p)
    {
        var p3 = new Vector3(p.X, 0f, p.Y);
        var o3 = new Vector3(Origin.X, 0f, Origin.Y);

        return Kind switch
        {
            HazardKind.Circle => new AoeCircle(o3, Param1).Distance(p3),
            HazardKind.Donut => new AoeDonut(o3, Param2, Param1).Distance(p3),
            HazardKind.Cone => new AoeCone(o3, FacingRadians, Param1, Param2).Distance(p3),
            HazardKind.DonutSector => new AoeDonutSector(o3, FacingRadians, Param2, Param1, Param3).Distance(p3),
            HazardKind.Rect => new AoeRect(o3, FacingRadians, Param1, Param2, Param3).Distance(p3),
            HazardKind.Cross => new AoeCross(o3, FacingRadians, Param1, Param2).Distance(p3),
            HazardKind.Capsule => new AoeCapsule(o3, new Vector3(SecondaryPoint.X, 0f, SecondaryPoint.Y), Param1).Distance(p3),
            HazardKind.KnockbackPreImage => SignedDistanceKnockbackPreImage(p),
            _ => float.PositiveInfinity
        };
    }

    /// <summary>计算点在给定时刻 <paramref name="timeSec"/> 到危险原语边界的精确有符号距离。</summary>
    public float SignedDistanceAt(Vector2 p, float timeSec) =>
        IsMovingOrRotating ? AtTime(timeSec).SignedDistance(p) : SignedDistance(p);

    /// <summary>将点沿最短解析路径推到危险原语外侧（满足 <c>SDF >= margin</c>）。若点已安全则原样返回。</summary>
    public Vector2 ProjectOutside(Vector2 p, float margin)
    {
        if (SignedDistance(p) >= margin)
            return p;

        Span<Vector2> candidates = stackalloc Vector2[8];
        var count = EmitEscapeProjections(p, margin, candidates);
        if (count == 0)
            return p;

        var best = candidates[0];
        var bestDistSq = float.PositiveInfinity;
        for (var i = 0; i < count; i++)
        {
            var c = candidates[i];
            if (SignedDistance(c) < margin - 1e-3f)
                continue;
            var dSq = Vector2.DistanceSquared(p, c);
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                best = c;
            }
        }

        return float.IsFinite(bestDistSq) ? best : candidates[0];
    }

    /// <summary>
    /// 枚举从 <paramref name="p"/> 逃离该原语的所有解析候选投影点（例如月环的内/外圈、扇形的两侧射线与外弧、十字四角等）。
    /// </summary>
    public int EmitEscapeProjections(Vector2 p, float margin, Span<Vector2> dest)
    {
        var count = 0;
        var m = MathF.Max(0f, margin);

        switch (Kind)
        {
            case HazardKind.Circle:
            {
                var delta = p - Origin;
                var len = delta.Length();
                var dir = len > 1e-6f ? delta / len : new Vector2(1f, 0f);
                AddIfRoom(dest, ref count, Origin + (dir * (Param1 + m)));
                break;
            }
            case HazardKind.Donut:
            {
                var delta = p - Origin;
                var len = delta.Length();
                var dir = len > 1e-6f ? delta / len : new Vector2(1f, 0f);
                if (Param2 > m + 0.05f)
                    AddIfRoom(dest, ref count, Origin + (dir * MathF.Max(0f, Param2 - m)));
                else if (Param2 > m)
                    AddIfRoom(dest, ref count, Origin);
                AddIfRoom(dest, ref count, Origin + (dir * (Param1 + m)));
                break;
            }
            case HazardKind.Cone:
            case HazardKind.DonutSector:
            {
                var halfAngle = Kind == HazardKind.Cone ? Param2 : Param3;
                var innerR = Kind == HazardKind.DonutSector ? Param2 : 0f;
                var outerR = Param1;
                ToLocal(Origin, FacingRadians, p, out var fwd, out var side);

                // 两侧射线外法向投影。
                var edgeSin = MathF.Sin(halfAngle);
                var edgeCos = MathF.Cos(halfAngle);
                for (var sign = -1; sign <= 1; sign += 2)
                {
                    var s = side * sign;
                    var t = Math.Clamp((s * edgeSin) + (fwd * edgeCos), innerR, outerR);
                    var edgePtS = t * edgeSin;
                    var edgePtF = t * edgeCos;
                    // 外法线在 absSide>=0 侧为 (sideNormal = cos α, fwdNormal = -sin α)。
                    var outS = (edgePtS + (edgeCos * m)) * sign;
                    var outF = edgePtF - (edgeSin * m);
                    AddIfRoom(dest, ref count, FromLocal(Origin, FacingRadians, outF, outS));
                }

                // 径向外弧 / 内弧投影。
                var delta = p - Origin;
                var len = delta.Length();
                var radialDir = len > 1e-6f ? delta / len : DirectionFromFacing(FacingRadians);
                AddIfRoom(dest, ref count, Origin + (radialDir * (outerR + m)));
                if (innerR > m + 0.05f)
                    AddIfRoom(dest, ref count, Origin + (radialDir * MathF.Max(0f, innerR - m)));
                else if (Kind == HazardKind.Cone)
                    AddIfRoom(dest, ref count, Origin - (DirectionFromFacing(FacingRadians) * (m + 0.1f)));
                break;
            }
            case HazardKind.Rect:
            {
                ToLocal(Origin, FacingRadians, p, out var fwd, out var side);
                var hw = Param2 + m;
                var fl = Param1 + m;
                var bl = Param3 + m;
                AddIfRoom(dest, ref count, FromLocal(Origin, FacingRadians, fwd, hw));
                AddIfRoom(dest, ref count, FromLocal(Origin, FacingRadians, fwd, -hw));
                AddIfRoom(dest, ref count, FromLocal(Origin, FacingRadians, fl, side));
                AddIfRoom(dest, ref count, FromLocal(Origin, FacingRadians, -bl, side));
                break;
            }
            case HazardKind.Cross:
            {
                ToLocal(Origin, FacingRadians, p, out var fwd, out var side);
                var hw = Param2 + m;
                var len = Param1 + m;
                // 十字四个安全内角点是中心附近的最短解析逃生点！
                AddIfRoom(dest, ref count, FromLocal(Origin, FacingRadians, hw, hw));
                AddIfRoom(dest, ref count, FromLocal(Origin, FacingRadians, hw, -hw));
                AddIfRoom(dest, ref count, FromLocal(Origin, FacingRadians, -hw, hw));
                AddIfRoom(dest, ref count, FromLocal(Origin, FacingRadians, -hw, -hw));
                // 臂端投影（当站在十字臂外段时比回到中心内角更近）。
                if (MathF.Abs(fwd) > hw)
                {
                    AddIfRoom(dest, ref count, FromLocal(Origin, FacingRadians, fwd, hw));
                    AddIfRoom(dest, ref count, FromLocal(Origin, FacingRadians, fwd, -hw));
                    AddIfRoom(dest, ref count, FromLocal(Origin, FacingRadians, fwd >= 0f ? len : -len, side));
                }
                else if (MathF.Abs(side) > hw)
                {
                    AddIfRoom(dest, ref count, FromLocal(Origin, FacingRadians, hw, side));
                    AddIfRoom(dest, ref count, FromLocal(Origin, FacingRadians, -hw, side));
                    AddIfRoom(dest, ref count, FromLocal(Origin, FacingRadians, fwd, side >= 0f ? len : -len));
                }

                break;
            }
            case HazardKind.Capsule:
            {
                var ab = SecondaryPoint - Origin;
                var lenSq = ab.LengthSquared();
                var t = lenSq > 1e-6f ? Math.Clamp(Vector2.Dot(p - Origin, ab) / lenSq, 0f, 1f) : 0f;
                var closest = Origin + (ab * t);
                var delta = p - closest;
                var dLen = delta.Length();
                Vector2 normal;
                if (dLen > 1e-6f)
                {
                    normal = delta / dLen;
                    AddIfRoom(dest, ref count, closest + (normal * (Param1 + m)));
                }
                else
                {
                    var abLen = MathF.Sqrt(lenSq);
                    normal = abLen > 1e-6f ? new Vector2(-ab.Y / abLen, ab.X / abLen) : new Vector2(1f, 0f);
                    AddIfRoom(dest, ref count, closest + (normal * (Param1 + m)));
                    AddIfRoom(dest, ref count, closest - (normal * (Param1 + m)));
                }

                break;
            }
            case HazardKind.KnockbackPreImage:
            {
                AddIfRoom(dest, ref count, ProjectIntoKnockbackSafePreImage(p, m));
                break;
            }
        }

        return count;
    }

    /// <summary>向候选缓冲注入解析特征点（月环内圈中心与四向安全点、十字内角等），保障窄安全缝永不被吞没。</summary>
    public int EmitAnalyticalFeaturePoints(Vector2 referencePos, float safetyMargin, Span<Vector2> dest)
    {
        var count = 0;
        switch (Kind)
        {
            case HazardKind.Donut when Param2 > safetyMargin:
            {
                var innerSafeR = MathF.Max(0f, Param2 - safetyMargin);
                AddIfRoom(dest, ref count, Origin);
                if (innerSafeR > 0.25f)
                {
                    var delta = referencePos - Origin;
                    var len = delta.Length();
                    var toPlayer = len > 1e-5f ? delta / len : new Vector2(1f, 0f);
                    var perp = new Vector2(-toPlayer.Y, toPlayer.X);
                    var probeR = innerSafeR * 0.9f;
                    AddIfRoom(dest, ref count, Origin + (toPlayer * probeR));
                    AddIfRoom(dest, ref count, Origin - (toPlayer * probeR));
                    AddIfRoom(dest, ref count, Origin + (perp * probeR));
                    AddIfRoom(dest, ref count, Origin - (perp * probeR));
                }

                break;
            }
            case HazardKind.DonutSector when Param2 > safetyMargin:
            {
                AddIfRoom(dest, ref count, Origin);
                var backDir = -DirectionFromFacing(FacingRadians);
                AddIfRoom(dest, ref count, Origin + (backDir * (safetyMargin + 0.5f)));
                break;
            }
            case HazardKind.Cross:
            {
                var c = Param2 + safetyMargin;
                AddIfRoom(dest, ref count, FromLocal(Origin, FacingRadians, c, c));
                AddIfRoom(dest, ref count, FromLocal(Origin, FacingRadians, c, -c));
                AddIfRoom(dest, ref count, FromLocal(Origin, FacingRadians, -c, c));
                AddIfRoom(dest, ref count, FromLocal(Origin, FacingRadians, -c, -c));
                break;
            }
            case HazardKind.KnockbackPreImage:
            {
                AddIfRoom(dest, ref count, ProjectIntoKnockbackSafePreImage(referencePos, safetyMargin));
                break;
            }
        }

        return count;
    }

    /// <summary>计算原语的保守轴对齐包围盒（用于 L1 粗栅格增量更新）。</summary>
    public void ComputeAabb(out Vector2 min, out Vector2 max, float expandMargin = 0f)
    {
        ComputeInstantAabb(out min, out max, expandMargin);

        if (IsMovingOrRotating && EndSec > StartSec)
        {
            var startSnap = AtTime(StartSec);
            var endSnap = AtTime(EndSec);
            startSnap.ComputeInstantAabb(out var sMin, out var sMax, expandMargin);
            endSnap.ComputeInstantAabb(out var eMin, out var eMax, expandMargin);
            min = Vector2.Min(min, Vector2.Min(sMin, eMin));
            max = Vector2.Max(max, Vector2.Max(sMax, eMax));

            if (MathF.Abs(AngularVelocityRadPerSec) > 1e-4f)
            {
                var r = GetBoundingRadius() + expandMargin;
                min = Vector2.Min(min, Vector2.Min(startSnap.Origin, endSnap.Origin) - new Vector2(r, r));
                max = Vector2.Max(max, Vector2.Max(startSnap.Origin, endSnap.Origin) + new Vector2(r, r));
            }
        }
    }

    /// <summary>获取原语的外接近似半径（用于近邻原语对检测与解析中轴播种）。</summary>
    public float GetBoundingRadius() =>
        Kind switch
        {
            HazardKind.Circle => Param1,
            HazardKind.Donut => Param1,
            HazardKind.Cone => Param1,
            HazardKind.DonutSector => Param1,
            HazardKind.Rect => MathF.Sqrt((MathF.Max(Param1, Param3) * MathF.Max(Param1, Param3)) + (Param2 * Param2)),
            HazardKind.Cross => MathF.Sqrt((Param1 * Param1) + (Param2 * Param2)),
            HazardKind.Capsule => (Vector2.Distance(Origin, SecondaryPoint) * 0.5f) + Param1,
            HazardKind.KnockbackPreImage => Param2 + Param1,
            _ => 0f
        };

    /// <summary>获取原语几何中心（用于近邻原语对筛选）。</summary>
    public Vector2 GetNominalCenter() =>
        Kind switch
        {
            HazardKind.Capsule => (Origin + SecondaryPoint) * 0.5f,
            HazardKind.Rect => Origin + (DirectionFromFacing(FacingRadians) * ((Param1 - Param3) * 0.5f)),
            HazardKind.KnockbackPreImage => SecondaryPoint,
            _ => Origin
        };

    /// <summary>将游戏朝向弧度转为二维单位向量 <c>(sin f, cos f)</c>。</summary>
    public static Vector2 DirectionFromFacing(float facingRadians) =>
        new(MathF.Sin(facingRadians), MathF.Cos(facingRadians));

    private void ComputeInstantAabb(out Vector2 min, out Vector2 max, float expandMargin)
    {
        switch (Kind)
        {
            case HazardKind.Circle:
            case HazardKind.Donut:
            case HazardKind.Cone:
            case HazardKind.DonutSector:
            {
                var r = Param1 + expandMargin;
                min = Origin - new Vector2(r, r);
                max = Origin + new Vector2(r, r);
                break;
            }
            case HazardKind.Rect:
            {
                var c0 = FromLocal(Origin, FacingRadians, Param1, Param2);
                var c1 = FromLocal(Origin, FacingRadians, Param1, -Param2);
                var c2 = FromLocal(Origin, FacingRadians, -Param3, Param2);
                var c3 = FromLocal(Origin, FacingRadians, -Param3, -Param2);
                min = Vector2.Min(Vector2.Min(c0, c1), Vector2.Min(c2, c3)) - new Vector2(expandMargin, expandMargin);
                max = Vector2.Max(Vector2.Max(c0, c1), Vector2.Max(c2, c3)) + new Vector2(expandMargin, expandMargin);
                break;
            }
            case HazardKind.Cross:
            {
                var r = MathF.Sqrt((Param1 * Param1) + (Param2 * Param2)) + expandMargin;
                min = Origin - new Vector2(r, r);
                max = Origin + new Vector2(r, r);
                break;
            }
            case HazardKind.Capsule:
            {
                var r = Param1 + expandMargin;
                min = Vector2.Min(Origin, SecondaryPoint) - new Vector2(r, r);
                max = Vector2.Max(Origin, SecondaryPoint) + new Vector2(r, r);
                break;
            }
            case HazardKind.KnockbackPreImage:
            {
                // 击退逆像覆盖整个场地外侧，返回覆盖全场地的大包围盒。
                var r = MathF.Max(Param2, Param3) + Param1 + expandMargin + 2f;
                min = SecondaryPoint - new Vector2(r, r);
                max = SecondaryPoint + new Vector2(r, r);
                break;
            }
            default:
                min = Origin;
                max = Origin;
                break;
        }
    }

    private float SignedDistanceKnockbackPreImage(Vector2 p)
    {
        // 返回值约定与其他危险原语一致：正值 = 安全起跳点（击退后仍落于场地内），负值 = 危险起跳点（将掉出场外）。
        switch (KnockbackMode)
        {
            case KnockbackPreImageMode.DirectionalInCircle:
            {
                var landing = p + (Origin * Param1);
                return Param2 - Vector2.Distance(landing, SecondaryPoint);
            }
            case KnockbackPreImageMode.DirectionalInRect:
            {
                var landing = p + (Origin * Param1);
                var rect = new AoeRect(new Vector3(SecondaryPoint.X, 0f, SecondaryPoint.Y), FacingRadians, Param3, Param2, Param3);
                return -rect.Distance(new Vector3(landing.X, 0f, landing.Y));
            }
            case KnockbackPreImageMode.RadialInCircle:
            {
                var arena = ArenaBounds.CreateCircle(SecondaryPoint, Param2, playerEdgeInsetYalms: 0f);
                return EvaluateRadialKnockbackPreImageSdf(p, Origin, Param1, arena);
            }
            case KnockbackPreImageMode.RadialInRect:
            {
                var arena = ArenaBounds.CreateRect(SecondaryPoint, Param2, Param3, FacingRadians, playerEdgeInsetYalms: 0f);
                return EvaluateRadialKnockbackPreImageSdf(p, Origin, Param1, arena);
            }
            default:
                return float.PositiveInfinity;
        }
    }

    private Vector2 ProjectIntoKnockbackSafePreImage(Vector2 p, float margin)
    {
        switch (KnockbackMode)
        {
            case KnockbackPreImageMode.DirectionalInCircle:
            {
                var safeCenter = SecondaryPoint - (Origin * Param1);
                var safeR = MathF.Max(0f, Param2 - margin);
                var delta = p - safeCenter;
                var len = delta.Length();
                return len <= safeR ? p : (len < 1e-6f ? safeCenter : safeCenter + (delta * (safeR / len)));
            }
            case KnockbackPreImageMode.DirectionalInRect:
            {
                var safeCenter = SecondaryPoint - (Origin * Param1);
                var arena = ArenaBounds.CreateRect(safeCenter, Param2, Param3, FacingRadians, playerEdgeInsetYalms: 0f);
                return arena.ClampInside(p, applyPlayerInset: false, extraMargin: margin);
            }
            case KnockbackPreImageMode.RadialInCircle:
            case KnockbackPreImageMode.RadialInRect:
            {
                var arena = KnockbackMode == KnockbackPreImageMode.RadialInCircle
                    ? ArenaBounds.CreateCircle(SecondaryPoint, Param2, playerEdgeInsetYalms: 0f)
                    : ArenaBounds.CreateRect(SecondaryPoint, Param2, Param3, FacingRadians, playerEdgeInsetYalms: 0f);

                var delta = p - Origin;
                var len = delta.Length();
                var dir = len > 1e-5f ? delta / len : new Vector2(0f, 1f);
                if (!arena.TryRaycastExit(Origin, dir, Param2 + Param3 + Param1 + 10f, out var exitDist, out _, applyPlayerInset: false, extraMargin: margin))
                    return Origin;

                var maxLaunchDist = MathF.Max(0f, exitDist - Param1);
                return len <= maxLaunchDist ? p : Origin + (dir * maxLaunchDist);
            }
            default:
                return p;
        }
    }

    internal static float EvaluateRadialKnockbackPreImageSdf(Vector2 p, Vector2 sourceOrigin, float pushDist, in ArenaBounds effectiveArena)
    {
        var delta = p - sourceOrigin;
        var distFromOrigin = delta.Length();
        if (distFromOrigin < 1e-5f)
        {
            // 恰位于击退源点时，取四向最保守的逃生裕度（同心圆时等于 R_eff - D）。
            var worst = float.PositiveInfinity;
            Span<Vector2> dirs = stackalloc Vector2[4];
            dirs[0] = new Vector2(1f, 0f);
            dirs[1] = new Vector2(-1f, 0f);
            dirs[2] = new Vector2(0f, 1f);
            dirs[3] = new Vector2(0f, -1f);
            for (var i = 0; i < dirs.Length; i++)
            {
                if (effectiveArena.TryRaycastExit(sourceOrigin, dirs[i], 200f, out var exitD, out _, applyPlayerInset: false))
                    worst = MathF.Min(worst, exitD - pushDist);
            }

            return float.IsFinite(worst) ? worst : -pushDist;
        }

        var dir = delta / distFromOrigin;
        if (!effectiveArena.TryRaycastExit(sourceOrigin, dir, 200f, out var exitDist, out _, applyPlayerInset: false))
        {
            var landing = p + (dir * pushDist);
            return effectiveArena.SignedDistanceInside(landing, applyPlayerInset: false);
        }

        // 沿击退射线解析闭式：最大合法起跳半径 = exitDist - pushDist。
        return (exitDist - pushDist) - distFromOrigin;
    }

    private static void ToLocal(Vector2 origin, float facing, Vector2 point, out float forward, out float side)
    {
        var dx = point.X - origin.X;
        var dz = point.Y - origin.Y;
        var sin = MathF.Sin(facing);
        var cos = MathF.Cos(facing);
        forward = (dx * sin) + (dz * cos);
        side = (dx * cos) - (dz * sin);
    }

    private static Vector2 FromLocal(Vector2 origin, float facing, float forward, float side)
    {
        var sin = MathF.Sin(facing);
        var cos = MathF.Cos(facing);
        return new Vector2(
            origin.X + (forward * sin) + (side * cos),
            origin.Y + (forward * cos) - (side * sin));
    }

    private static void AddIfRoom(Span<Vector2> dest, ref int count, Vector2 pt)
    {
        if (count < dest.Length && float.IsFinite(pt.X) && float.IsFinite(pt.Y))
            dest[count++] = pt;
    }
}
