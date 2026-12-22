using System.Numerics;
using System.Runtime.CompilerServices;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Trust.EncounterSdk;

/// <summary>定长 8 顶点的二维坐标内联缓冲（零堆分配）。</summary>
[InlineArray(8)]
public struct SdkVector2Buffer8
{
    private Vector2 _element0;
}

/// <summary>SDK 危险区域几何形状类型。</summary>
public enum SdkHazardShape : byte
{
    /// <summary>圆形。</summary>
    Circle = 0,
    /// <summary>月环（内圈安全，环形区域危险）。</summary>
    Donut = 1,
    /// <summary>定向扇形。</summary>
    Cone = 2,
    /// <summary>定向环形扇区。</summary>
    DonutSector = 3,
    /// <summary>定向矩形（支持前向与后向长度）。</summary>
    Rect = 4,
    /// <summary>十字形。</summary>
    Cross = 5,
    /// <summary>线段胶囊。</summary>
    Capsule = 6,
    /// <summary>凸多边形（最多 8 个顶点）。</summary>
    Polygon = 7
}

/// <summary>SDK 危险原语归属确定性层级。</summary>
public enum SdkHazardCertainty : byte
{
    /// <summary>确定性静态或既定轨道危险。</summary>
    DeterministicStatic = 0,
    /// <summary>由本地玩家自身引导的动态危险。</summary>
    SelfOwnedDynamic = 1,
    /// <summary>由队友引导的动态危险。</summary>
    AllyOwnedDynamic = 2
}

/// <summary>
/// 统一危险原语规约（纯值类型，零堆分配，供宿主桥接至 v1/v2 求解器）。
/// </summary>
public readonly struct SdkHazardSpec
{
    /// <summary>稳定原语 ID（跨帧迟滞关联）。</summary>
    public uint Id { get; init; }

    /// <summary>几何形状类别。</summary>
    public SdkHazardShape Shape { get; init; }

    /// <summary>归属确定性层级。</summary>
    public SdkHazardCertainty Certainty { get; init; }

    /// <summary>形状原点或圆心（X, Z）。</summary>
    public Vector2 OriginXZ { get; init; }

    /// <summary>辅助二维坐标（如胶囊终点）。</summary>
    public Vector2 SecondaryXZ { get; init; }

    /// <summary>朝向弧度（游戏约定 <c>(sin f, cos f)</c>）。</summary>
    public float FacingRad { get; init; }

    /// <summary>主尺寸：半径 / 外半径 / 前向长度。</summary>
    public float Param1 { get; init; }

    /// <summary>次尺寸：内半径 / 半角弧度 / 半宽。</summary>
    public float Param2 { get; init; }

    /// <summary>第三尺寸：矩形后向长度。</summary>
    public float Param3 { get; init; }

    /// <summary>凸多边形顶点缓冲（仅 <see cref="SdkHazardShape.Polygon"/> 有效）。</summary>
    public SdkVector2Buffer8 PolygonVertices { get; init; }

    /// <summary>凸多边形有效顶点数量（0..8）。</summary>
    public byte VertexCount { get; init; }

    /// <summary>归属/引导实体 ObjectId。</summary>
    public ulong OwnerEntityId { get; init; }

    /// <summary>生效起始时刻（秒）。</summary>
    public float StartSec { get; init; }

    /// <summary>生效结束时刻（秒）。</summary>
    public float EndSec { get; init; }

    /// <summary>危险权重（默认 1.0；即死机制可设更高）。</summary>
    public float DangerWeight { get; init; }

    /// <summary>是否处于移动或旋转状态。</summary>
    public bool IsMovingOrRotating { get; init; }

    /// <summary>运动参考基准时刻（秒）。</summary>
    public float MotionRefSec { get; init; }

    /// <summary>线速度（yalms/s）。</summary>
    public Vector2 LinearVelocity { get; init; }

    /// <summary>角速度（rad/s）。</summary>
    public float AngularVelocityRadPerSec { get; init; }

    /// <summary>是否为穿尾连波型危险（如地火/追踪圈）。</summary>
    public bool IsTrailingWave { get; init; }

    /// <summary>ActionEffect 已确认结算的时刻（秒，&lt;= 0 表示尚未收到确认）。</summary>
    public float ActionEffectConfirmedAtSec { get; init; }

    /// <summary>创建圆形危险规约。</summary>
    public static SdkHazardSpec Circle(
        Vector2 originXZ,
        float radiusYalms,
        float startSec,
        float endSec,
        SdkHazardCertainty certainty = SdkHazardCertainty.DeterministicStatic,
        ulong ownerEntityId = 0UL,
        uint id = 0u,
        float dangerWeight = 1f,
        bool isTrailingWave = false,
        float actionEffectConfirmedAtSec = 0f) =>
        new()
        {
            Id = id,
            Shape = SdkHazardShape.Circle,
            Certainty = certainty,
            OriginXZ = originXZ,
            Param1 = MathF.Max(0f, radiusYalms),
            OwnerEntityId = ownerEntityId,
            StartSec = startSec,
            EndSec = endSec,
            DangerWeight = dangerWeight,
            IsTrailingWave = isTrailingWave,
            ActionEffectConfirmedAtSec = actionEffectConfirmedAtSec
        };

    /// <summary>创建月环危险规约。</summary>
    public static SdkHazardSpec Donut(
        Vector2 originXZ,
        float innerRadiusYalms,
        float outerRadiusYalms,
        float startSec,
        float endSec,
        SdkHazardCertainty certainty = SdkHazardCertainty.DeterministicStatic,
        ulong ownerEntityId = 0UL,
        uint id = 0u,
        float dangerWeight = 1f) =>
        new()
        {
            Id = id,
            Shape = SdkHazardShape.Donut,
            Certainty = certainty,
            OriginXZ = originXZ,
            Param1 = MathF.Max(0f, outerRadiusYalms),
            Param2 = MathF.Max(0f, innerRadiusYalms),
            OwnerEntityId = ownerEntityId,
            StartSec = startSec,
            EndSec = endSec,
            DangerWeight = dangerWeight
        };

    /// <summary>创建定向扇形危险规约。</summary>
    public static SdkHazardSpec Cone(
        Vector2 originXZ,
        float facingRad,
        float radiusYalms,
        float halfAngleRad,
        float startSec,
        float endSec,
        SdkHazardCertainty certainty = SdkHazardCertainty.DeterministicStatic,
        ulong ownerEntityId = 0UL,
        uint id = 0u,
        float dangerWeight = 1f,
        bool isRotating = false,
        float angularVelocityRadPerSec = 0f,
        float motionRefSec = 0f) =>
        new()
        {
            Id = id,
            Shape = SdkHazardShape.Cone,
            Certainty = certainty,
            OriginXZ = originXZ,
            FacingRad = facingRad,
            Param1 = MathF.Max(0f, radiusYalms),
            Param2 = Math.Clamp(halfAngleRad, 0f, MathF.PI),
            OwnerEntityId = ownerEntityId,
            StartSec = startSec,
            EndSec = endSec,
            DangerWeight = dangerWeight,
            IsMovingOrRotating = isRotating || MathF.Abs(angularVelocityRadPerSec) > 1e-5f,
            AngularVelocityRadPerSec = angularVelocityRadPerSec,
            MotionRefSec = motionRefSec
        };

    /// <summary>创建定向矩形危险规约。</summary>
    public static SdkHazardSpec Rect(
        Vector2 originXZ,
        float facingRad,
        float lengthYalms,
        float halfWidthYalms,
        float startSec,
        float endSec,
        float backLengthYalms = 0f,
        SdkHazardCertainty certainty = SdkHazardCertainty.DeterministicStatic,
        ulong ownerEntityId = 0UL,
        uint id = 0u,
        float dangerWeight = 1f,
        bool isRotating = false,
        float angularVelocityRadPerSec = 0f,
        float motionRefSec = 0f) =>
        new()
        {
            Id = id,
            Shape = SdkHazardShape.Rect,
            Certainty = certainty,
            OriginXZ = originXZ,
            FacingRad = facingRad,
            Param1 = MathF.Max(0f, lengthYalms),
            Param2 = MathF.Max(0f, halfWidthYalms),
            Param3 = MathF.Max(0f, backLengthYalms),
            OwnerEntityId = ownerEntityId,
            StartSec = startSec,
            EndSec = endSec,
            DangerWeight = dangerWeight,
            IsMovingOrRotating = isRotating || MathF.Abs(angularVelocityRadPerSec) > 1e-5f,
            AngularVelocityRadPerSec = angularVelocityRadPerSec,
            MotionRefSec = motionRefSec
        };

    /// <summary>创建十字形危险规约。</summary>
    public static SdkHazardSpec Cross(
        Vector2 originXZ,
        float facingRad,
        float lengthYalms,
        float halfWidthYalms,
        float startSec,
        float endSec,
        SdkHazardCertainty certainty = SdkHazardCertainty.DeterministicStatic,
        ulong ownerEntityId = 0UL,
        uint id = 0u,
        float dangerWeight = 1f) =>
        new()
        {
            Id = id,
            Shape = SdkHazardShape.Cross,
            Certainty = certainty,
            OriginXZ = originXZ,
            FacingRad = facingRad,
            Param1 = MathF.Max(0f, lengthYalms),
            Param2 = MathF.Max(0f, halfWidthYalms),
            OwnerEntityId = ownerEntityId,
            StartSec = startSec,
            EndSec = endSec,
            DangerWeight = dangerWeight
        };

    /// <summary>创建凸多边形危险规约（最多 8 顶点，零堆分配）。</summary>
    public static SdkHazardSpec Polygon(
        ReadOnlySpan<Vector2> vertices,
        float startSec,
        float endSec,
        SdkHazardCertainty certainty = SdkHazardCertainty.DeterministicStatic,
        ulong ownerEntityId = 0UL,
        uint id = 0u,
        float dangerWeight = 1f)
    {
        var buffer = default(SdkVector2Buffer8);
        var count = Math.Min(vertices.Length, 8);
        var centroid = Vector2.Zero;
        for (var i = 0; i < count; i++)
        {
            buffer[i] = vertices[i];
            centroid += vertices[i];
        }
        if (count > 0)
            centroid /= count;

        return new SdkHazardSpec
        {
            Id = id,
            Shape = SdkHazardShape.Polygon,
            Certainty = certainty,
            OriginXZ = centroid,
            PolygonVertices = buffer,
            VertexCount = (byte)count,
            OwnerEntityId = ownerEntityId,
            StartSec = startSec,
            EndSec = endSec,
            DangerWeight = dangerWeight
        };
    }
}

/// <summary>场地边界几何形状类型。</summary>
public enum SdkArenaShape : byte
{
    /// <summary>无固定场地边界（例如迷宫走廊）。</summary>
    Unbounded = 0,
    /// <summary>圆形场地。</summary>
    Circle = 1,
    /// <summary>可旋转矩形场地。</summary>
    Rect = 2,
    /// <summary>凸多边形场地（最多 8 顶点）。</summary>
    ConvexPolygon = 3,
    /// <summary>自定义差集场地（外边界减去中心或指定挖空洞）。</summary>
    CustomDiff = 4
}

/// <summary>
/// SDK 场地边界值描述（零堆分配）。
/// </summary>
public readonly struct SdkArenaBounds
{
    /// <summary>默认玩家边缘碰撞内缩量（0.5y）。</summary>
    public const float DefaultEdgeInsetYalms = 0.5f;

    /// <summary>边界形状类别。</summary>
    public SdkArenaShape Shape { get; init; }

    /// <summary>场地中心（X, Z）。</summary>
    public Vector2 CenterXZ { get; init; }

    /// <summary>圆形半径或矩形半宽。</summary>
    public float HalfWidthOrRadius { get; init; }

    /// <summary>矩形半长。</summary>
    public float HalfLength { get; init; }

    /// <summary>旋转朝向弧度。</summary>
    public float RotationRad { get; init; }

    /// <summary>玩家边缘内缩量（默认 0.5y）。</summary>
    public float PlayerEdgeInsetYalms { get; init; }

    /// <summary>凸多边形顶点缓冲（最多 8 个）。</summary>
    public SdkVector2Buffer8 Vertices { get; init; }

    /// <summary>凸多边形有效顶点数。</summary>
    public byte VertexCount { get; init; }

    /// <summary>差集挖空洞中心（仅 <see cref="SdkArenaShape.CustomDiff"/>）。</summary>
    public Vector2 CutoutCenterXZ { get; init; }

    /// <summary>差集挖空洞半径或半宽。</summary>
    public float CutoutRadiusOrHalfWidth { get; init; }

    /// <summary>差集挖空洞半长（0 表示圆形洞，&gt;0 表示矩形洞）。</summary>
    public float CutoutHalfLength { get; init; }

    /// <summary>创建无界场地。</summary>
    public static SdkArenaBounds Unbounded() => new() { Shape = SdkArenaShape.Unbounded };

    /// <summary>创建圆形场地。</summary>
    public static SdkArenaBounds Circle(Vector2 centerXZ, float radiusYalms, float edgeInsetYalms = DefaultEdgeInsetYalms) =>
        new()
        {
            Shape = SdkArenaShape.Circle,
            CenterXZ = centerXZ,
            HalfWidthOrRadius = MathF.Max(0f, radiusYalms),
            PlayerEdgeInsetYalms = MathF.Max(0f, edgeInsetYalms)
        };

    /// <summary>创建可旋转矩形场地。</summary>
    public static SdkArenaBounds Rect(
        Vector2 centerXZ,
        float halfWidthYalms,
        float halfLengthYalms,
        float rotationRad = 0f,
        float edgeInsetYalms = DefaultEdgeInsetYalms) =>
        new()
        {
            Shape = SdkArenaShape.Rect,
            CenterXZ = centerXZ,
            HalfWidthOrRadius = MathF.Max(0f, halfWidthYalms),
            HalfLength = MathF.Max(0f, halfLengthYalms),
            RotationRad = rotationRad,
            PlayerEdgeInsetYalms = MathF.Max(0f, edgeInsetYalms)
        };

    /// <summary>创建凸多边形场地。</summary>
    public static SdkArenaBounds ConvexPolygon(ReadOnlySpan<Vector2> vertices, float edgeInsetYalms = DefaultEdgeInsetYalms)
    {
        var buffer = default(SdkVector2Buffer8);
        var count = Math.Min(vertices.Length, 8);
        var centroid = Vector2.Zero;
        for (var i = 0; i < count; i++)
        {
            buffer[i] = vertices[i];
            centroid += vertices[i];
        }
        if (count > 0)
            centroid /= count;

        return new SdkArenaBounds
        {
            Shape = SdkArenaShape.ConvexPolygon,
            CenterXZ = centroid,
            Vertices = buffer,
            VertexCount = (byte)count,
            PlayerEdgeInsetYalms = MathF.Max(0f, edgeInsetYalms)
        };
    }

    /// <summary>创建外圆/外框减去内部挖空洞的差集场地。</summary>
    public static SdkArenaBounds CustomDiff(
        Vector2 centerXZ,
        float outerRadiusOrHalfWidth,
        float outerHalfLength,
        Vector2 cutoutCenterXZ,
        float cutoutRadiusOrHalfWidth,
        float cutoutHalfLength = 0f,
        float edgeInsetYalms = DefaultEdgeInsetYalms) =>
        new()
        {
            Shape = SdkArenaShape.CustomDiff,
            CenterXZ = centerXZ,
            HalfWidthOrRadius = MathF.Max(0f, outerRadiusOrHalfWidth),
            HalfLength = MathF.Max(0f, outerHalfLength),
            CutoutCenterXZ = cutoutCenterXZ,
            CutoutRadiusOrHalfWidth = MathF.Max(0f, cutoutRadiusOrHalfWidth),
            CutoutHalfLength = MathF.Max(0f, cutoutHalfLength),
            PlayerEdgeInsetYalms = MathF.Max(0f, edgeInsetYalms)
        };
}

/// <summary>SDK 走位目标类别。</summary>
public enum SdkGoalKind : byte
{
    /// <summary>固定坐标锚点。</summary>
    PointAnchor = 0,
    /// <summary>踩塔/分摊圆盘。</summary>
    SoakDisk = 1,
    /// <summary>跟随队友分摊。</summary>
    StackOnAlly = 2,
    /// <summary>跟随亲信 NPC 参考点。</summary>
    FollowNpc = 3,
    /// <summary>远离某中心或禁区圆。</summary>
    StayOutside = 4
}

/// <summary>SDK 走位目标规约（纯值类型）。</summary>
public readonly struct SdkGoalSpec
{
    /// <summary>目标类别。</summary>
    public SdkGoalKind Kind { get; init; }

    /// <summary>目标 XZ 坐标。</summary>
    public Vector2 TargetXZ { get; init; }

    /// <summary>作用半径（踩塔半径 / 分摊半径 / 远离最小距离）。</summary>
    public float RadiusYalms { get; init; }

    /// <summary>关联实体 ID（如分摊队友或亲信 NPC）。</summary>
    public ulong TargetEntityId { get; init; }

    /// <summary>目标权重。</summary>
    public float Weight { get; init; }

    /// <summary>生效起始时刻（秒）。</summary>
    public float StartSec { get; init; }

    /// <summary>生效结束时刻（秒）。</summary>
    public float EndSec { get; init; }

    /// <summary>到达死区半径（雅尔姆）。</summary>
    public float DeadbandYalms { get; init; }

    /// <summary>是否为必达硬目标。</summary>
    public bool IsMandatory { get; init; }
}

/// <summary>8 人槽位组合匹配模式（映射至 Trust v2 槽位求解器）。</summary>
public enum SdkSlotAssignmentMode : byte
{
    /// <summary>优先级队列匹配。</summary>
    PriorityQueue = 0,
    /// <summary>4 组双人符号配对。</summary>
    SymbolPairing = 1,
    /// <summary>拓扑防交叉换位。</summary>
    TopologyUncrossing = 2,
    /// <summary>双人分摊职能配平。</summary>
    RoleBalancedPairStack = 3,
    /// <summary>动态层数/序号重排。</summary>
    DynamicStackRank = 4
}

/// <summary>成对点名符号标识。</summary>
public enum SdkPairSymbol : byte
{
    /// <summary>无符号。</summary>
    None = 0,
    /// <summary>圆形。</summary>
    Circle = 1,
    /// <summary>叉形。</summary>
    Cross = 2,
    /// <summary>三角。</summary>
    Triangle = 3,
    /// <summary>方形。</summary>
    Square = 4
}

/// <summary>槽位输出保持（Uptime）职能亲和偏好，用于在合法攻略候选槽位内最小化全队输出损失。</summary>
public enum SlotUptimeAffinity : byte
{
    /// <summary>无特殊输出亲和偏好（按攻略基线与移动距离分配）。</summary>
    Default = 0,
    /// <summary>近战最大输出保持（优先分配给近战 DPS 与双坦克，避免离 Boss 丢 GCD）。</summary>
    MeleeMaxUptime = 1,
    /// <summary>法系与读条治疗低移动保读条（优先分配给法系与治疗，叠加更强移动惩罚减少断条）。</summary>
    CasterLowMove = 2,
    /// <summary>远程高机动灵活位（优先分配给远敏等全移动无损职业）。</summary>
    RangedFlex = 3,
    /// <summary>外圈/远端引导位（优先分配给远敏等无损引导职业，避免拉走近战）。</summary>
    OuterBait = 4
}

/// <summary>单个离散候选槽位规约（纯值类型）。</summary>
public readonly struct SdkSlotCandidate
{
    /// <summary>槽位稳定序号（0..7）。</summary>
    public byte SlotIndex { get; init; }

    /// <summary>槽位世界锚点（X, Z）。</summary>
    public Vector2 AnchorXZ { get; init; }

    /// <summary>核心占用半径（雅尔姆）。</summary>
    public float CoreRadiusYalms { get; init; }

    /// <summary>配对符号。</summary>
    public SdkPairSymbol Symbol { get; init; }

    /// <summary>配对/分组 ID。</summary>
    public byte PairGroupId { get; init; }

    /// <summary>攻略推荐职能位。</summary>
    public PartyPosition PreferredPosition { get; init; }

    /// <summary>允许占领该槽位的职能位掩码。</summary>
    public PartyPositionMask AllowedPositions { get; init; }

    /// <summary>是否为致命必踩槽位。</summary>
    public bool IsVitalSlot { get; init; }

    /// <summary>槽位输出保持（Uptime）职能亲和偏好（默认 <see cref="SlotUptimeAffinity.Default"/>）。</summary>
    public SlotUptimeAffinity UptimeAffinity { get; init; }
}

/// <summary>8 槽位定长内联缓冲（零堆分配）。</summary>
[InlineArray(8)]
public struct SdkSlotBuffer8
{
    private SdkSlotCandidate _element0;
}

/// <summary>8 人槽位分配规约（纯值类型，零堆分配）。</summary>
public readonly struct SdkSlotAssignmentSpec
{
    /// <summary>规则稳定 ID。</summary>
    public uint RuleId { get; init; }

    /// <summary>阶段内波次序号（0..7）。</summary>
    public byte StageIndex { get; init; }

    /// <summary>组合匹配模式。</summary>
    public SdkSlotAssignmentMode Mode { get; init; }

    /// <summary>有效槽位数量（0..8）。</summary>
    public byte SlotCount { get; init; }

    /// <summary>定长 8 槽位缓冲。</summary>
    public SdkSlotBuffer8 Slots { get; init; }

    /// <summary>判定结算时刻（秒）。</summary>
    public float ResolveAtSec { get; init; }

    /// <summary>允许参与本次分配的小队成员位掩码。</summary>
    public PartyBitMask AllowedPartyMask { get; init; }
}

/// <summary>耦合距离带原语类型。</summary>
public enum SdkCoupledBandKind : byte
{
    /// <summary>双边距离带（如拉线断裂最小距或双人靠近最大距）。</summary>
    PairDistanceBand = 0,
    /// <summary>极值引导（最远/最近引导）。</summary>
    ExtremumBait = 1,
    /// <summary>友方水晶/冰柱 Minkowski 禁区保护带。</summary>
    AllyCrystalMinkowski = 2
}

/// <summary>双边距离带 / 极值引导 / 友方水晶禁区规约（纯值类型）。</summary>
public readonly struct SdkCoupledBandSpec
{
    /// <summary>规则稳定 ID。</summary>
    public uint RuleId { get; init; }

    /// <summary>耦合距离带类型。</summary>
    public SdkCoupledBandKind Kind { get; init; }

    /// <summary>关联伙伴或锚点实体 ID。</summary>
    public ulong PartnerEntityId { get; init; }

    /// <summary>固定锚点 XZ 坐标（实体不可用时的回退参考点）。</summary>
    public Vector2 AnchorXZ { get; init; }

    /// <summary>最小允许距离（雅尔姆）。</summary>
    public float MinDistanceYalms { get; init; }

    /// <summary>最大允许距离（雅尔姆，0 表示无上限）。</summary>
    public float MaxDistanceYalms { get; init; }

    /// <summary>额外排斥/膨胀半径（雅尔姆）。</summary>
    public float ExclusionRadiusYalms { get; init; }

    /// <summary>生效起始时刻（秒）。</summary>
    public float StartSec { get; init; }

    /// <summary>生效结束时刻（秒）。</summary>
    public float EndSec { get; init; }

    /// <summary>权重。</summary>
    public float Weight { get; init; }
}

/// <summary>时间回返（Return）锚点与定身前锁向规约（纯值类型）。</summary>
public readonly struct SdkTemporalAnchorSpec
{
    /// <summary>规则稳定 ID。</summary>
    public uint RuleId { get; init; }

    /// <summary>回返放置/生效的 XZ 锚点。</summary>
    public Vector2 AnchorXZ { get; init; }

    /// <summary>定身前需要锁定的目标朝向弧度。</summary>
    public float LockFacingRad { get; init; }

    /// <summary>是否启用朝向锁定。</summary>
    public bool HasFacingLock { get; init; }

    /// <summary>回返生效时刻（秒）。</summary>
    public float ReturnAtSec { get; init; }

    /// <summary>定身前锁向截止时刻（秒）。</summary>
    public float FreezeBeforeSec { get; init; }

    /// <summary>锚点容差半径（雅尔姆）。</summary>
    public float AnchorRadiusYalms { get; init; }
}

/// <summary>分身/场外幻影投影危险规约（纯值类型）。</summary>
public readonly struct SdkCloneProjectionSpec
{
    /// <summary>分身实体 ID。</summary>
    public ulong CloneEntityId { get; init; }

    /// <summary>本体/关联源实体 ID。</summary>
    public ulong SourceEntityId { get; init; }

    /// <summary>投影原点（X, Z）。</summary>
    public Vector2 OriginXZ { get; init; }

    /// <summary>投影朝向弧度。</summary>
    public float FacingRad { get; init; }

    /// <summary>投影攻击形状。</summary>
    public SdkHazardShape Shape { get; init; }

    /// <summary>主尺寸参数。</summary>
    public float Param1 { get; init; }

    /// <summary>次尺寸参数。</summary>
    public float Param2 { get; init; }

    /// <summary>第三尺寸参数。</summary>
    public float Param3 { get; init; }

    /// <summary>结算时刻（秒）。</summary>
    public float ResolveAtSec { get; init; }
}

/// <summary>Debuff 波次规约（多波倒计时分散/分摊/净化）。</summary>
public readonly struct SdkDebuffWaveSpec
{
    /// <summary>波次稳定 ID。</summary>
    public uint WaveId { get; init; }

    /// <summary>关联状态 StatusId。</summary>
    public uint StatusId { get; init; }

    /// <summary>受影响小队成员位掩码。</summary>
    public PartyBitMask AffectedPartyMask { get; init; }

    /// <summary>波次建议聚集/避让参考点（X, Z）。</summary>
    public Vector2 TargetXZ { get; init; }

    /// <summary>波次影响半径（雅尔姆）。</summary>
    public float RadiusYalms { get; init; }

    /// <summary>波次结算时刻（秒）。</summary>
    public float ResolveAtSec { get; init; }

    /// <summary>是否要求分散。</summary>
    public bool RequiresSpread { get; init; }

    /// <summary>是否要求分摊。</summary>
    public bool RequiresStack { get; init; }

    /// <summary>是否需要康复净化。</summary>
    public bool CleanseRequired { get; init; }
}

/// <summary>穿尾行进波（地火 / 追踪连爆）规约（纯值类型）。</summary>
public readonly struct SdkTrailingWaveSpec
{
    /// <summary>波次稳定 ID。</summary>
    public uint WaveId { get; init; }

    /// <summary>当前波头原点（X, Z）。</summary>
    public Vector2 OriginXZ { get; init; }

    /// <summary>行进单位方向向量（X, Z）。</summary>
    public Vector2 DirectionXZ { get; init; }

    /// <summary>单次爆炸半径（雅尔姆）。</summary>
    public float RadiusYalms { get; init; }

    /// <summary>相邻两步前进距离（雅尔姆）。</summary>
    public float StepDistanceYalms { get; init; }

    /// <summary>相邻两步间隔（秒）。</summary>
    public float IntervalSec { get; init; }

    /// <summary>下一跳命中时刻（秒）。</summary>
    public float FirstHitAtSec { get; init; }

    /// <summary>剩余爆炸步数。</summary>
    public int RemainingSteps { get; init; }

    /// <summary>最近一次 ActionEffect 确认时刻（秒，&lt;= 0 表示预测）。</summary>
    public float ActionEffectConfirmedAtSec { get; init; }
}

/// <summary>运动学与控场覆写类型。</summary>
public enum SdkKinematicsKind : byte
{
    /// <summary>热病（禁止移动与动作）。</summary>
    Pyretic = 0,
    /// <summary>冻结/冰花（判定时必须持续移动）。</summary>
    Freezing = 1,
    /// <summary>加速度炸弹（判定时必须静止）。</summary>
    Acceleration = 2,
    /// <summary>凝视（背对原点）。</summary>
    Gaze = 3,
    /// <summary>击退/吸引。</summary>
    Knockback = 4,
    /// <summary>强制移动。</summary>
    ForcedMarch = 5,
    /// <summary>冰面滑行。</summary>
    ThinIce = 6,
    /// <summary>错乱指路（旋转指针）。</summary>
    Misdirection = 7
}

/// <summary>运动学与控场覆写规约（纯值类型）。</summary>
public readonly struct SdkKinematicsSpec
{
    /// <summary>运动学机制类型。</summary>
    public SdkKinematicsKind Kind { get; init; }

    /// <summary>机制原点（凝视/径向击退源）。</summary>
    public Vector2 OriginXZ { get; init; }

    /// <summary>方向弧度（定向击退 / 强制移动偏移角）。</summary>
    public float DirectionRad { get; init; }

    /// <summary>位移距离（击退 / 强制移动 / 冰滑距离，雅尔姆）。</summary>
    public float DistanceYalms { get; init; }

    /// <summary>生效起始时刻（秒）。</summary>
    public float StartSec { get; init; }

    /// <summary>生效结束/判定时刻（秒）。</summary>
    public float EndSec { get; init; }

    /// <summary>是否为径向（从原点向外推开或拉近）。</summary>
    public bool IsRadial { get; init; }

    /// <summary>防击退免疫状态是否可豁免本机制。</summary>
    public bool ImmuneCanNegate { get; init; }

    /// <summary>受影响小队成员位掩码。</summary>
    public PartyBitMask TargetPartyMask { get; init; }

    /// <summary>附加参数（如状态 ExtraParam 或正负方向标志）。</summary>
    public int ExtraParam { get; init; }
}

/// <summary>疾跑调度窗口优先级。</summary>
public enum SdkSprintPriority : byte
{
    /// <summary>必交硬需求（不交必死，允许 Hard PONR 断条抢交）。</summary>
    MandatoryHard = 0,
    /// <summary>应急安全保障窗口。</summary>
    ContingencySafety = 1,
    /// <summary>输出 Uptime 优化窗口。</summary>
    UptimeOptimization = 2
}

/// <summary>非阻塞疾跑窗口规约（纯值类型）。</summary>
public readonly struct SdkSprintWindowSpec
{
    /// <summary>窗口稳定 ID。</summary>
    public uint WindowId { get; init; }

    /// <summary>疾跑窗口优先级。</summary>
    public SdkSprintPriority Priority { get; init; }

    /// <summary>最早可开疾跑时刻（秒）。</summary>
    public float StartSec { get; init; }

    /// <summary>最晚须开启疾跑时刻（秒）。</summary>
    public float EndSec { get; init; }

    /// <summary>预计需覆盖的最小位移距离（雅尔姆）。</summary>
    public float MinDistanceYalms { get; init; }

    /// <summary>ASCII 原因编码（零中文）。</summary>
    public string ReasonCode { get; init; }
}

/// <summary>优先目标类别。</summary>
public enum SdkPriorityTargetKind : byte
{
    /// <summary>转火击杀小怪。</summary>
    FocusAdd = 0,
    /// <summary>打断敌人读条。</summary>
    Interrupt = 1,
    /// <summary>驱散敌方增益。</summary>
    Dispel = 2,
    /// <summary>特定引导目标。</summary>
    BaitTarget = 3
}

/// <summary>转火/打断/驱散优先目标规约（纯值类型）。</summary>
public readonly struct SdkPriorityTargetSpec
{
    /// <summary>目标实体 ObjectId。</summary>
    public ulong EntityId { get; init; }

    /// <summary>目标 DataId。</summary>
    public uint DataId { get; init; }

    /// <summary>优先目标类别。</summary>
    public SdkPriorityTargetKind Kind { get; init; }

    /// <summary>优先级（数值越大越优先）。</summary>
    public int Priority { get; init; }

    /// <summary>ASCII 原因编码（零中文）。</summary>
    public string ReasonCode { get; init; }
}

/// <summary>2D 战术雷达标注类别。</summary>
public enum SdkRadarMarkerKind : byte
{
    /// <summary>持久地标点（如 NL-1/NL-2/NL-3）。</summary>
    Landmark = 0,
    /// <summary>走位路点。</summary>
    Waypoint = 1,
    /// <summary>文本提示标注。</summary>
    TextHint = 2,
    /// <summary>两点连线。</summary>
    LineLink = 3,
    /// <summary>圆环范围标注。</summary>
    CircleRing = 4
}

/// <summary>2D 战术雷达标注规约（纯值类型）。</summary>
public readonly struct SdkRadarMarkerSpec
{
    /// <summary>标注稳定 ID。</summary>
    public uint Id { get; init; }

    /// <summary>标注类别。</summary>
    public SdkRadarMarkerKind Kind { get; init; }

    /// <summary>主坐标（X, Z）。</summary>
    public Vector2 PosXZ { get; init; }

    /// <summary>终点坐标（仅 <see cref="SdkRadarMarkerKind.LineLink"/> 使用）。</summary>
    public Vector2 SecondaryXZ { get; init; }

    /// <summary>半径（雅尔姆）。</summary>
    public float RadiusYalms { get; init; }

    /// <summary>RGBA 打包颜色（默认 0 由宿主配色）。</summary>
    public uint ColorRgba { get; init; }

    /// <summary>ASCII 短标签（如 "NL-1"）。</summary>
    public string Label { get; init; }

    /// <summary>过期时刻（秒，0 表示长期显示直至组件撤下）。</summary>
    public float ExpiresAtSec { get; init; }
}

/// <summary>战斗协同提示类别。</summary>
public enum SdkCombatHintKind : byte
{
    /// <summary>坦克换仇。</summary>
    TankSwap = 0,
    /// <summary>减伤窗口。</summary>
    Mitigation = 1,
    /// <summary>驱散敌方增益。</summary>
    Dispel = 2,
    /// <summary>康复驱散友方负面状态。</summary>
    Cleanse = 3,
    /// <summary>定向格挡/反击方向避让。</summary>
    DirectionalParry = 4,
    /// <summary>全屏 AOE 伤害预警。</summary>
    Raidwide = 5,
    /// <summary>打断提示。</summary>
    Interrupt = 6
}

/// <summary>战斗协同提示规约（纯值类型）。</summary>
public readonly struct SdkCombatHintSpec
{
    /// <summary>提示类别。</summary>
    public SdkCombatHintKind Kind { get; init; }

    /// <summary>来源实体 ObjectId。</summary>
    public ulong SourceEntityId { get; init; }

    /// <summary>作用目标 ObjectId。</summary>
    public ulong TargetEntityId { get; init; }

    /// <summary>关联动作或状态 ID。</summary>
    public uint ActionOrStatusId { get; init; }

    /// <summary>触发/生效时刻（秒）。</summary>
    public float TriggerAtSec { get; init; }

    /// <summary>参考方向弧度（如定向格挡被封锁的朝向）。</summary>
    public float DirectionRad { get; init; }

    /// <summary>方向半角（弧度）。</summary>
    public float ArcHalfAngleRad { get; init; }

    /// <summary>严重度等级（1..5）。</summary>
    public byte Severity { get; init; }

    /// <summary>ASCII 提示编码（零中文）。</summary>
    public string HintCode { get; init; }
}
