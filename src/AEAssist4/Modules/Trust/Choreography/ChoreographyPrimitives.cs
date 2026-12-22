using System.Numerics;
using System.Runtime.CompilerServices;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;

namespace AEAssist4.Trust;

/// <summary>
/// 8 人槽位组合匹配模式（领域无关，零副本硬编码）。
/// </summary>
public enum SlotAssignmentMode : byte
{
    /// <summary>独立槽位优先级队列匹配（适用 8×8 匈牙利精确最优解）。</summary>
    PriorityQueue = 0,

    /// <summary>4 组双人符号配对（如 ○/×/△/□ 远近线配对与两侧换位，触发 Exact B&amp;B）。</summary>
    SymbolPairing = 1,

    /// <summary>拓扑防交叉换位（如 6 链/8 人环网去交叉边，触发 Exact B&amp;B）。</summary>
    TopologyUncrossing = 2,

    /// <summary>双人分摊职能配平（Support + DPS 均衡分组，触发 Exact B&amp;B）。</summary>
    RoleBalancedPairStack = 3,

    /// <summary>按动态层数/序号重排 8 人队列（支持匈牙利或 B&amp;B）。</summary>
    DynamicStackRank = 4
}

/// <summary>
/// 通用成对点名符号标识（PlayStation 等 4 对双人符号配对）。
/// </summary>
public enum PairSymbol : byte
{
    /// <summary>无符号。</summary>
    None = 0,

    /// <summary>圆形符号（○）。</summary>
    Circle = 1,

    /// <summary>叉形符号（×）。</summary>
    Cross = 2,

    /// <summary>三角符号（△）。</summary>
    Triangle = 3,

    /// <summary>方形符号（□）。</summary>
    Square = 4
}

/// <summary>
/// 槽位或成员分组标签（用于属性预分组剪枝与队列分流）。
/// </summary>
public enum SlotGroupTag : byte
{
    /// <summary>无分组限制。</summary>
    None = 0,

    /// <summary>A 组 / 轻锐 1 组。</summary>
    GroupA = 1,

    /// <summary>B 组 / 轻锐 2 组。</summary>
    GroupB = 2,

    /// <summary>踩塔槽位。</summary>
    Tower = 3,

    /// <summary>连线引导槽位。</summary>
    Tether = 4,

    /// <summary>净化/特殊状态组（如死宣/红蓝分组）。</summary>
    SpecialStatus = 5
}

/// <summary>
/// 槽位半场/方位偏好标记。
/// </summary>
public enum SlotSidePreference : byte
{
    /// <summary>不限方位。</summary>
    Any = 0,

    /// <summary>左侧 / 西侧半场。</summary>
    WestOrLeft = 1,

    /// <summary>右侧 / 东侧半场。</summary>
    EastOrRight = 2,

    /// <summary>北侧半场。</summary>
    North = 3,

    /// <summary>南侧半场。</summary>
    South = 4
}

/// <summary>
/// 单个离散候选槽位规约（纯值类型，零堆分配）。
/// </summary>
public readonly struct ChoreographySlotCandidate
{
    /// <summary>槽位在当前规则内的稳定序号（0..7）。</summary>
    public byte SlotIndex { get; init; }

    /// <summary>槽位世界锚点坐标（X, Z）。</summary>
    public Vector2 AnchorXZ { get; init; }

    /// <summary>槽位核心占用判定半径（yalms；≤0 时使用默认 1.8y，塔类机制填真实塔半径）。</summary>
    public float CoreRadiusYalms { get; init; }

    /// <summary>槽位关联的成对符号（无符号限制时为 <see cref="PairSymbol.None"/>）。</summary>
    public PairSymbol Symbol { get; init; }

    /// <summary>成对或同组标识（相同非零值表示同一配对/分摊组，用于距离带、防交叉与职能配平校验）。</summary>
    public byte PairGroupId { get; init; }

    /// <summary>槽位所属半场偏好。</summary>
    public SlotSidePreference Side { get; init; }

    /// <summary>槽位分组标签。</summary>
    public SlotGroupTag GroupTag { get; init; }

    /// <summary>攻略标准推荐职能位（可选；非 <see cref="PartyPosition.None"/> 时作为标准槽位优先基线）。</summary>
    public PartyPosition PreferredPosition { get; init; }

    /// <summary>允许占领该槽位的职能掩码（默认 <see cref="PartyPositionMask.All"/>）。</summary>
    public PartyPositionMask AllowedPositions { get; init; }

    /// <summary>是否属于必踩/致命空缺槽位（队友阵亡时优先补位）。</summary>
    public bool IsVitalSlot { get; init; }

    /// <summary>槽位输出保持（Uptime）职能亲和偏好（默认 <see cref="SlotUptimeAffinity.Default"/>）。</summary>
    public SlotUptimeAffinity UptimeAffinity { get; init; }

    /// <summary>获取有效核心半径（未指定时默认 1.8y）。</summary>
    public float EffectiveCoreRadiusYalms => CoreRadiusYalms > 0.1f ? CoreRadiusYalms : 1.8f;

    /// <summary>获取有效允许职能掩码（未指定 0 时视为全员允许）。</summary>
    public PartyPositionMask EffectiveAllowedPositions =>
        AllowedPositions == PartyPositionMask.None ? PartyPositionMask.All : AllowedPositions;
}

/// <summary>
/// 8 槽位定长内联值类型缓冲（C# InlineArray，零堆分配）。
/// </summary>
[InlineArray(8)]
public struct ChoreographySlotBuffer8
{
    private ChoreographySlotCandidate _element0;
}

/// <summary>
/// 原语 1：8 人槽位分配规则（优先级队列 / PlayStation 符号配对 / 拓扑防交叉交换 / 双人职能配平）。
/// </summary>
public readonly struct SlotAssignmentRule
{
    /// <summary>规则最大槽位数（标准 8 人高难小队）。</summary>
    public const int MaxSlots = 8;

    private readonly ChoreographySlotBuffer8 _slots;

    /// <summary>规则唯一稳定标识（跨帧识别同一机制段以维持重绑定状态机与 Tabu 锁）。</summary>
    public uint RuleId { get; init; }

    /// <summary>所属剧本阶段序号（0..7）。</summary>
    public byte StageIndex { get; init; }

    /// <summary>所属条件分支标识（0 = 公共必发，1..3 = 特定分支）。</summary>
    public byte BranchId { get; init; }

    /// <summary>机制开始时刻（秒，用于计算启动保护期 <c>t_elapsed</c>）。</summary>
    public float ActivateAtSec { get; init; }

    /// <summary>机制快照结算时刻（秒，用于计算 <c>t_rem</c> 与承诺锁死期）。</summary>
    public float ResolveAtSec { get; init; }

    /// <summary>组合匹配模式。</summary>
    public SlotAssignmentMode Mode { get; init; }

    /// <summary>场地中心坐标（X, Z，用于按流派旋转槽位与拓扑环序）。</summary>
    public Vector2 ArenaCenterXZ { get; init; }

    /// <summary>附加坐标系旋转偏移（弧度）。</summary>
    public float RotationOffsetRad { get; init; }

    /// <summary>是否按 <see cref="StrategyProfile"/> 的顺/逆时针与基准北向偏好旋转槽位坐标。</summary>
    public bool ApplyStrategyRotation { get; init; }

    /// <summary>同对成员允许的最小距离（yalms；≤0 表示无下限）。</summary>
    public float PairMinDistanceYalms { get; init; }

    /// <summary>同对成员允许的最大距离（yalms；≤0 表示无上限）。</summary>
    public float PairMaxDistanceYalms { get; init; }

    /// <summary>是否强制同对连线拓扑不交叉。</summary>
    public bool EnforceNonCrossing { get; init; }

    /// <summary>是否强制同组双人 Support + DPS 职能配平。</summary>
    public bool EnforceRoleBalance { get; init; }

    /// <summary>有效槽位数量（0..8）。</summary>
    public byte SlotCount { get; init; }

    /// <summary>使用固定槽位切片构造 <see cref="SlotAssignmentRule"/>（零堆分配）。</summary>
    public static SlotAssignmentRule Create(
        uint ruleId,
        byte stageIndex,
        float activateAtSec,
        float resolveAtSec,
        SlotAssignmentMode mode,
        ReadOnlySpan<ChoreographySlotCandidate> slots,
        Vector2 arenaCenterXZ = default,
        float rotationOffsetRad = 0f,
        bool applyStrategyRotation = false,
        float pairMinDistanceYalms = 0f,
        float pairMaxDistanceYalms = 0f,
        bool enforceNonCrossing = false,
        bool enforceRoleBalance = false,
        byte branchId = 0)
    {
        var count = Math.Min(slots.Length, MaxSlots);
        var buf = default(ChoreographySlotBuffer8);
        for (var i = 0; i < count; i++)
            buf[i] = slots[i];

        return new SlotAssignmentRule(buf)
        {
            RuleId = ruleId,
            StageIndex = stageIndex,
            BranchId = branchId,
            ActivateAtSec = activateAtSec,
            ResolveAtSec = resolveAtSec,
            Mode = mode,
            ArenaCenterXZ = arenaCenterXZ,
            RotationOffsetRad = rotationOffsetRad,
            ApplyStrategyRotation = applyStrategyRotation,
            PairMinDistanceYalms = pairMinDistanceYalms,
            PairMaxDistanceYalms = pairMaxDistanceYalms,
            EnforceNonCrossing = enforceNonCrossing,
            EnforceRoleBalance = enforceRoleBalance,
            SlotCount = (byte)count
        };
    }

    private SlotAssignmentRule(ChoreographySlotBuffer8 slots)
    {
        _slots = slots;
    }

    /// <summary>读取指定索引的槽位定义（0..SlotCount-1）。</summary>
    public ChoreographySlotCandidate GetSlot(int index)
    {
        if ((uint)index >= SlotCount)
            return default;

        return _slots[index];
    }

    /// <summary>将有效槽位零分配拷贝到目标缓冲，返回写入条数。</summary>
    public int CopySlotsTo(Span<ChoreographySlotCandidate> destination)
    {
        var count = Math.Min(SlotCount, destination.Length);
        for (var i = 0; i < count; i++)
            destination[i] = _slots[i];

        return count;
    }

    /// <summary>判断该规则是否存在成对/群组强耦合（需启用 Exact Branch-and-Bound）。</summary>
    public bool RequiresCoupledExactSearch =>
        Mode is SlotAssignmentMode.SymbolPairing
            or SlotAssignmentMode.TopologyUncrossing
            or SlotAssignmentMode.RoleBalancedPairStack
        || EnforceNonCrossing
        || EnforceRoleBalance
        || PairMinDistanceYalms > 0f
        || PairMaxDistanceYalms > 0f;
}

/// <summary>
/// 分身延迟投影机制类别。
/// </summary>
public enum CloneProjectedMechanicKind : byte
{
    /// <summary>投影几何危险区（如分身大圈、分散、扇形、直线）。</summary>
    Hazard = 0,

    /// <summary>投影目标安全站位锚点。</summary>
    AnchorPosition = 1,

    /// <summary>投影静止/停手指令（如未来观测静止命令）。</summary>
    StillnessCommand = 2,

    /// <summary>投影必须移动指令（如未来观测行动命令）。</summary>
    MoveCommand = 3,

    /// <summary>投影分摊/大圈/分散点名并映射到对应玩家实体。</summary>
    ShareOrDefamation = 4,

    /// <summary>投影分身间连线关系回溯到玩家搭档。</summary>
    TetherPartner = 5
}

/// <summary>
/// 原语 2：<c>Player ↔ Clone</c> 实体映射与分身演出延迟回放规则（纯值类型，零堆分配）。
/// </summary>
public readonly struct CloneProjectionRule
{
    /// <summary>规则唯一稳定标识。</summary>
    public uint RuleId { get; init; }

    /// <summary>分身演出回放落入的目标阶段序号（0..7）。</summary>
    public byte StageIndex { get; init; }

    /// <summary>所属条件分支标识（0 = 公共必发）。</summary>
    public byte BranchId { get; init; }

    /// <summary>真实玩家实体 ID。</summary>
    public ulong PlayerEntityId { get; init; }

    /// <summary>对应的分身实体 ID。</summary>
    public ulong CloneEntityId { get; init; }

    /// <summary>若分身连线或分摊指向另一名玩家/分身，此处记录其映射实体 ID。</summary>
    public ulong PartnerEntityId { get; init; }

    /// <summary>观测到分身演出的逻辑时刻（秒）。</summary>
    public float ObservedAtSec { get; init; }

    /// <summary>从观测到真实结算的延迟时长（秒）。</summary>
    public float ReplayDelaySec { get; init; }

    /// <summary>显式指定的真实结算时刻（秒；≤0 时自动按 <c>ObservedAtSec + ReplayDelaySec</c> 计算）。</summary>
    public float ExplicitReplayAtSec { get; init; }

    /// <summary>投影效果持续时长（秒，默认 0.35s）。</summary>
    public float DurationSec { get; init; }

    /// <summary>场地中心（X, Z，用于镜像或旋转坐标映射）。</summary>
    public Vector2 ArenaCenterXZ { get; init; }

    /// <summary>分身演出时的位置（X, Z）。</summary>
    public Vector2 CloneOriginXZ { get; init; }

    /// <summary>分身演出时的朝向弧度。</summary>
    public float CloneFacingRad { get; init; }

    /// <summary>是否相对场地中心做中心镜像映射到真实结算点。</summary>
    public bool MirrorAcrossCenter { get; init; }

    /// <summary>附加坐标系旋转偏移（弧度）。</summary>
    public float RotationOffsetRad { get; init; }

    /// <summary>投影机制语义类别。</summary>
    public CloneProjectedMechanicKind ProjectedKind { get; init; }

    /// <summary>是否携带需要延迟重放的几何危险原语。</summary>
    public bool HasProjectedHazard { get; init; }

    /// <summary>待延迟重放的几何危险原语模板（展开时会自动重写原点/朝向/起止时刻与归属玩家 ID）。</summary>
    public HazardPrimitive ProjectedHazard { get; init; }

    /// <summary>若为锚点投影，表示预设目标锚点（未填时由分身坐标经变换推导）。</summary>
    public Vector2 ProjectedAnchorXZ { get; init; }

    /// <summary>是否显式提供了 <see cref="ProjectedAnchorXZ"/>。</summary>
    public bool HasExplicitAnchor { get; init; }

    /// <summary>计算有效真实结算时刻（秒）。</summary>
    public float EffectiveReplayAtSec =>
        ExplicitReplayAtSec > 0f ? ExplicitReplayAtSec : ObservedAtSec + MathF.Max(0f, ReplayDelaySec);

    /// <summary>将分身空间坐标按中心镜像与旋转偏移变换至真实结算空间坐标。</summary>
    public Vector2 ProjectPoint(Vector2 pointXZ)
    {
        var rel = pointXZ - ArenaCenterXZ;
        if (MirrorAcrossCenter)
            rel = -rel;

        if (MathF.Abs(RotationOffsetRad) > 1e-5f)
        {
            var cos = MathF.Cos(RotationOffsetRad);
            var sin = MathF.Sin(RotationOffsetRad);
            rel = new Vector2((rel.X * cos) - (rel.Y * sin), (rel.X * sin) + (rel.Y * cos));
        }

        return ArenaCenterXZ + rel;
    }

    /// <summary>将分身朝向弧度按镜像与旋转偏移变换至真实结算朝向弧度。</summary>
    public float ProjectFacing(float facingRad)
    {
        var result = facingRad;
        if (MirrorAcrossCenter)
            result += MathF.PI;
        return result + RotationOffsetRad;
    }
}

/// <summary>
/// Debuff 倒计时档位分类（短 / 中 / 长 / 自定义）。
/// </summary>
public enum DebuffTier : byte
{
    /// <summary>短倒计时档位（如 ~11s 首波）。</summary>
    Short = 0,

    /// <summary>中倒计时档位（如 ~21s 次波）。</summary>
    Medium = 1,

    /// <summary>长倒计时档位（如 ~31s/40s 末波）。</summary>
    Long = 2,

    /// <summary>自定义单波倒计时。</summary>
    Custom = 3
}

/// <summary>
/// Debuff 到期结算或传染状态机展开的行为模式。
/// </summary>
public enum DebuffWaveBehavior : byte
{
    /// <summary>到期释放圆形分散/大圈 AOE。</summary>
    SpreadCircle = 0,

    /// <summary>到期释放内圈安全的月环 AOE。</summary>
    DonutSafeInner = 1,

    /// <summary>到期需要分摊集合。</summary>
    StackGroup = 2,

    /// <summary>到期按面向释放定向扇形。</summary>
    ConeBait = 3,

    /// <summary>到期传染状态给邻近队友并推进下一轮状态机（如 Hello World 毒/大圈/分摊传染链）。</summary>
    ContagionPass = 4,

    /// <summary>到期要求踩塔/撞实体净化。</summary>
    EntityInteractOrTower = 5,

    /// <summary>到期成为凝视视线源（如 Shadoweye）。</summary>
    GazeOrigin = 6
}

/// <summary>
/// 原语 3：短 / 中 / 长倒计时 Debuff 与多轮传染状态机展开规则（纯值类型，零堆分配）。
/// </summary>
public readonly struct DebuffWaveExpander
{
    /// <summary>规则唯一稳定标识。</summary>
    public uint RuleId { get; init; }

    /// <summary>起始展开阶段序号（0..7）。</summary>
    public byte BaseStageIndex { get; init; }

    /// <summary>所属条件分支标识（0 = 公共必发）。</summary>
    public byte BranchId { get; init; }

    /// <summary>携带 Debuff 的实体 ID。</summary>
    public ulong OwnerEntityId { get; init; }

    /// <summary>关联状态 ID（领域无关，仅做追踪/诊断标识）。</summary>
    public uint StatusId { get; init; }

    /// <summary>倒计时档位（短 / 中 / 长）。</summary>
    public DebuffTier Tier { get; init; }

    /// <summary>到期展开的结算行为类别。</summary>
    public DebuffWaveBehavior Behavior { get; init; }

    /// <summary>Debuff 赋予时刻（秒）。</summary>
    public float AppliedAtSec { get; init; }

    /// <summary>首波持续时长（秒；结算时刻 = <c>AppliedAtSec + DurationSec</c>）。</summary>
    public float DurationSec { get; init; }

    /// <summary>展开后危险区外半径（yalms）。</summary>
    public float OuterRadiusYalms { get; init; }

    /// <summary>展开后月环内安全半径（yalms，仅月环生效）。</summary>
    public float InnerRadiusYalms { get; init; }

    /// <summary>扇形半角弧度（仅扇形生效）。</summary>
    public float HalfAngleRad { get; init; }

    /// <summary>单波快照生效时长（秒，默认 0.35s）。</summary>
    public float SnapshotDurationSec { get; init; }

    /// <summary>当前所属波次序号（0=短, 1=中, 2=长）。</summary>
    public byte WaveIndex { get; init; }

    /// <summary>若为多轮传染链，指定需要向前展开的总轮次数（1..6，默认 1）。</summary>
    public byte TotalWaves { get; init; }

    /// <summary>多轮传染链中相邻两轮的固定间隔（秒）。</summary>
    public float WaveIntervalSec { get; init; }

    /// <summary>是否为闭环传染链（展开时将自动生成跨阶段 <c>ContagionChain</c> 因果边与免疫窗口）。</summary>
    public bool IsContagionChain { get; init; }

    /// <summary>传染传递接触半径（yalms）。</summary>
    public float ContagionRadiusYalms { get; init; }

    /// <summary>传染完成后赋予原持有者的免疫状态时长（秒）。</summary>
    public float PostPassImmunitySec { get; init; }

    /// <summary>展开锚点坐标（若 <see cref="HasFixedAnchor"/> 为 true 则锚定该坐标，否则回退至持有者当前坐标）。</summary>
    public Vector2 AnchorXZ { get; init; }

    /// <summary>是否使用固定坐标锚点。</summary>
    public bool HasFixedAnchor { get; init; }

    /// <summary>计算首波预计结算时刻（秒）。</summary>
    public float FirstResolveAtSec => AppliedAtSec + MathF.Max(0f, DurationSec);
}

/// <summary>
/// 耦合关系约束类别（距离带 / 极值引导 / 友方水晶 Minkowski 保护）。
/// </summary>
public enum CoupledConstraintKind : byte
{
    /// <summary>双边闭区间距离带 <c>d(A, B) ∈ [MinDistanceYalms, MaxDistanceYalms]</c>（如 Mid Glitch [20, 26]y）。</summary>
    DistanceBand = 0,

    /// <summary>双边下界距离约束 <c>d(A, B) ≥ MinDistanceYalms</c>（如 Remote Glitch ≥35y / 光暴链 ≥8y）。</summary>
    MinDistanceOnly = 1,

    /// <summary>双边上界距离约束 <c>d(A, B) ≤ MaxDistanceYalms</c>（如暗黑龙诗链 ≤26y / 近线）。</summary>
    MaxDistanceOnly = 2,

    /// <summary>最远玩家引导（确保目标实体为距源点最远者）。</summary>
    FarthestBait = 3,

    /// <summary>最近玩家引导（确保目标实体为距源点最近者）。</summary>
    NearestBait = 4,

    /// <summary>友方实体/水晶保护禁区（Minkowski 和膨胀避让：<c>ProtectedRadius + PlayerAoeRadius</c>，如 Fragment of Fate）。</summary>
    FriendlyExclusionMinkowski = 5,

    /// <summary>连线拦截约束（目标实体须处于源点与被连线者线段之间）。</summary>
    TetherIntercept = 6
}

/// <summary>
/// 原语 4：双边连线距离带、最远/最近引导与友方水晶 Minkowski 禁区约束（纯值类型，零堆分配）。
/// </summary>
public readonly struct CoupledBandConstraint
{
    /// <summary>规则唯一稳定标识。</summary>
    public uint RuleId { get; init; }

    /// <summary>所属剧本阶段序号（0..7）。</summary>
    public byte StageIndex { get; init; }

    /// <summary>所属条件分支标识（0 = 公共必发）。</summary>
    public byte BranchId { get; init; }

    /// <summary>耦合约束类别。</summary>
    public CoupledConstraintKind Kind { get; init; }

    /// <summary>主体实体 ID（通常为玩家或引导者）。</summary>
    public ulong EntityAId { get; init; }

    /// <summary>关联搭档或目标实体 ID（静态友方水晶/引导源时可为 0 并使用 <see cref="StaticAnchorXZ"/>）。</summary>
    public ulong EntityBId { get; init; }

    /// <summary>静态参考坐标（如友方水晶中心或引导发射源位置）。</summary>
    public Vector2 StaticAnchorXZ { get; init; }

    /// <summary>约束生效起始时刻（秒）。</summary>
    public float ActivateAtSec { get; init; }

    /// <summary>约束结算时刻（秒）。</summary>
    public float ResolveAtSec { get; init; }

    /// <summary>双边距离带下界（yalms）。</summary>
    public float MinDistanceYalms { get; init; }

    /// <summary>双边距离带上界（yalms；≤0 表示无上限）。</summary>
    public float MaxDistanceYalms { get; init; }

    /// <summary>被保护友方实体自身半径（yalms，仅 <see cref="CoupledConstraintKind.FriendlyExclusionMinkowski"/> 生效）。</summary>
    public float ProtectedRadiusYalms { get; init; }

    /// <summary>玩家身上携带的 AOE 爆炸半径（yalms，与 <see cref="ProtectedRadiusYalms"/> 做 Minkowski 相加）。</summary>
    public float PlayerAoeRadiusYalms { get; init; }

    /// <summary>搭档偏移触发连续距离带重投影时的抗抖死区（默认 0.40y）。</summary>
    public float ContinuousDeadzoneYalms { get; init; }

    /// <summary>是否允许在距离带偏移时触发离散换槽（遵循 #51 裁决 4，默认 false：连续微调优先于离散换位）。</summary>
    public bool AllowDiscreteSwap { get; init; }

    /// <summary>约束权重（默认 1.0）。</summary>
    public float Weight { get; init; }

    /// <summary>计算友方保护禁区的 Minkowski 等效安全排除半径：<c>ProtectedRadius + PlayerAoeRadius</c>。</summary>
    public float EffectiveMinkowskiExclusionRadiusYalms =>
        MathF.Max(0f, ProtectedRadiusYalms) + MathF.Max(0f, PlayerAoeRadiusYalms);

    /// <summary>获取有效连续重投影死区（未指定时默认 0.40y）。</summary>
    public float EffectiveDeadzoneYalms => ContinuousDeadzoneYalms > 0f ? ContinuousDeadzoneYalms : 0.40f;

    /// <summary>校验给定距离是否满足当前距离带约束（返回 0 表示合法，正值表示越界距离）。</summary>
    public float ComputeDistanceViolation(float distanceYalms)
    {
        var minViol = Kind is CoupledConstraintKind.DistanceBand or CoupledConstraintKind.MinDistanceOnly
                      && MinDistanceYalms > 0f && distanceYalms < MinDistanceYalms
            ? MinDistanceYalms - distanceYalms
            : 0f;

        var maxViol = Kind is CoupledConstraintKind.DistanceBand or CoupledConstraintKind.MaxDistanceOnly
                      && MaxDistanceYalms > 0f && distanceYalms > MaxDistanceYalms
            ? distanceYalms - MaxDistanceYalms
            : 0f;

        return minViol + maxViol;
    }
}

/// <summary>
/// 原语 5：回返时空锚点约束（<c>p(t_ret^+) = p(t_place)</c> 等式约束 + 定身前朝向锁定，纯值类型，零堆分配）。
/// </summary>
public readonly struct TemporalAnchorConstraint
{
    /// <summary>规则唯一稳定标识。</summary>
    public uint RuleId { get; init; }

    /// <summary>放置回返锚点所处的阶段序号（0..7）。</summary>
    public byte PlacementStageIndex { get; init; }

    /// <summary>触发回返并结算的阶段序号（0..7，通常大于 <see cref="PlacementStageIndex"/>）。</summary>
    public byte ReturnStageIndex { get; init; }

    /// <summary>所属条件分支标识（0 = 公共必发）。</summary>
    public byte BranchId { get; init; }

    /// <summary>归属玩家实体 ID。</summary>
    public ulong OwnerEntityId { get; init; }

    /// <summary>记录回返锚点坐标的逻辑时刻 <c>t_place</c>（秒）。</summary>
    public float PlaceAtSec { get; init; }

    /// <summary>回返前强制眩晕/定身触发时刻 <c>t_stun</c>（秒；≤0 时回退至 <see cref="ReturnAtSec"/>）。</summary>
    public float StunAtSec { get; init; }

    /// <summary>实际传送回返并结算的时刻 <c>t_ret</c>（秒）。</summary>
    public float ReturnAtSec { get; init; }

    /// <summary>是否已真实记录落点坐标（放置阶段过后置 true）。</summary>
    public bool HasRecordedAnchor { get; init; }

    /// <summary>已真实记录的回返落点世界坐标（X, Z）。</summary>
    public Vector2 RecordedAnchorXZ { get; init; }

    /// <summary>期望规划的回返锚点坐标（放置前使用；或由 <see cref="StrategyProfile"/> Y 字模板注入）。</summary>
    public Vector2 DesiredAnchorXZ { get; init; }

    /// <summary>锚点落点允许误差半径（yalms，默认 0.50y）。</summary>
    public float AnchorToleranceYalms { get; init; }

    /// <summary>是否要求在 <c>t_stun</c> 之前提前锁定角色朝向（因为 Return 只记坐标不记朝向）。</summary>
    public bool RequiresPreStunFacingLock { get; init; }

    /// <summary>显式锁定的目标朝向弧度（当 <see cref="FaceAwayFromGazeSource"/> 为 false 时直接使用）。</summary>
    public float LockedFacingRad { get; init; }

    /// <summary>是否自动根据凝视源坐标计算背对朝向。</summary>
    public bool FaceAwayFromGazeSource { get; init; }

    /// <summary>回返后生效的凝视源坐标（如沙漏/中场 Shadoweye 中心）。</summary>
    public Vector2 GazeSourceXZ { get; init; }

    /// <summary>凝视禁止弧半角宽度（弧度，默认 π/4）。</summary>
    public float GazeHalfAngleRad { get; init; }

    /// <summary>是否要求在 Layer 1 剧本图中生成反向交集边 <c>ReturnStage → PlacementStage</c>。</summary>
    public bool RequireBackwardIntersection { get; init; }

    /// <summary>是否从当前 <see cref="StrategyProfile"/> 的 Y 字锚点模板读取推荐落点。</summary>
    public bool UseStrategyYAnchorTemplate { get; init; }

    /// <summary>Y 字锚点模板索引（0 基）。</summary>
    public byte TemplateSlotIndex { get; init; }

    /// <summary>获取有效眩晕锁向基准时刻（秒）。</summary>
    public float EffectiveStunAtSec => StunAtSec > 0f ? StunAtSec : ReturnAtSec;

    /// <summary>获取有效锚点容差半径（未指定时默认 0.50y）。</summary>
    public float EffectiveToleranceYalms => AnchorToleranceYalms > 0.05f ? AnchorToleranceYalms : 0.50f;
}

/// <summary>
/// 原语 6：多波步进穿尾规约 + <c>ActionEffect</c> 实测即时解封标记（纯值类型，零堆分配）。
/// </summary>
public readonly struct TrailingWaveSpec
{
    /// <summary>规则唯一稳定标识。</summary>
    public uint RuleId { get; init; }

    /// <summary>所属剧本阶段序号（0..7）。</summary>
    public byte StageIndex { get; init; }

    /// <summary>所属条件分支标识（0 = 公共必发）。</summary>
    public byte BranchId { get; init; }

    /// <summary>首波中心世界坐标（X, Z）。</summary>
    public Vector2 OriginXZ { get; init; }

    /// <summary>相邻两波之间的空间步进向量（X, Z，yalms）。</summary>
    public Vector2 StepVectorXZ { get; init; }

    /// <summary>单波几何朝向弧度（矩形/十字等形状生效）。</summary>
    public float FacingRad { get; init; }

    /// <summary>单波危险几何形状类别（Circle / Rect / Cross 等）。</summary>
    public HazardKind ShapeKind { get; init; }

    /// <summary>主尺寸（圆半径 / 矩形前长 / 十字臂长）。</summary>
    public float Param1 { get; init; }

    /// <summary>次尺寸（矩形半宽 / 十字半宽 / 月环内径）。</summary>
    public float Param2 { get; init; }

    /// <summary>第三尺寸（矩形后向长度）。</summary>
    public float Param3 { get; init; }

    /// <summary>首波服务端快照时刻（秒）。</summary>
    public float FirstWaveSnapAtSec { get; init; }

    /// <summary>相邻两波快照间隔（秒，如 1.0s~1.5s）。</summary>
    public float WaveIntervalSec { get; init; }

    /// <summary>总波次数（1..16）。</summary>
    public byte WaveCount { get; init; }

    /// <summary>单波快照持续时间（秒，默认 0.10s）。</summary>
    public float ActiveDurationSec { get; init; }

    /// <summary>已收到实测 <c>ActionEffect</c> 确认结算的最高波次索引（-1 表示尚未实测确认任何波次）。</summary>
    public sbyte ConfirmedWaveIndex { get; init; }

    /// <summary>实测 <c>ActionEffect</c> 到达并确认结算的逻辑时刻（秒；<c>NaN</c> 或 <c>&lt; 0</c> 表示未确认）。</summary>
    public float ConfirmedResolvedAtSec { get; init; }

    /// <summary>返回指定波次是否已获得实测 <c>ActionEffect</c> 即时解封确认。</summary>
    public bool IsWaveConfirmedByActionEffect(int waveIndex) =>
        ConfirmedWaveIndex >= 0
        && waveIndex >= 0
        && waveIndex <= ConfirmedWaveIndex
        && float.IsFinite(ConfirmedResolvedAtSec)
        && ConfirmedResolvedAtSec >= 0f;

    /// <summary>返回标记了实测 <c>ActionEffect</c> 解封时间戳的新副本。</summary>
    public TrailingWaveSpec WithActionEffectConfirmed(byte waveIndex, float confirmedResolvedAtSec)
    {
        var nextWave = Math.Max(ConfirmedWaveIndex, (sbyte)Math.Min(waveIndex, (byte)sbyte.MaxValue));
        return this with
        {
            ConfirmedWaveIndex = nextWave,
            ConfirmedResolvedAtSec = confirmedResolvedAtSec
        };
    }
}

/// <summary>
/// 非位移自由度与复合位移变换类别。
/// </summary>
public enum KinematicsOverrideKind : byte
{
    /// <summary>无特殊运动学覆写。</summary>
    None = 0,

    /// <summary>绝对静止（Stillness / 加速度炸弹：快照前切断全部位移与平 A）。</summary>
    Stillness = 1,

    /// <summary>热病禁动与禁技能（Pyretic）。</summary>
    Pyretic = 2,

    /// <summary>冻结禁动（DeepFreeze）。</summary>
    DeepFreeze = 3,

    /// <summary>强制保持移动（Motion / 行动命令）。</summary>
    MustMove = 4,

    /// <summary>凝视背对（GazeAway：禁止面向凝视源）。</summary>
    GazeAway = 5,

    /// <summary>击退位移变换（Knockback，受真实防击退免疫 Buff 门控）。</summary>
    Knockback = 6,

    /// <summary>强制移动向量变换（ForcedMarch：按锁定时朝向偏移移动固定距离）。</summary>
    ForcedMarch = 7,

    /// <summary>击退 + 强制移动复合变换（先施加击退再沿锁定朝向执行强制移动）。</summary>
    KnockbackThenForcedMarch = 8
}

/// <summary>
/// 原语 7：静止 / 移动 / 凝视 / 击退+强制移动复合运动学覆写规约（纯值类型，零堆分配）。
/// </summary>
public readonly struct KinematicsOverrideSpec
{
    /// <summary>规则唯一稳定标识。</summary>
    public uint RuleId { get; init; }

    /// <summary>所属剧本阶段序号（0..7）。</summary>
    public byte StageIndex { get; init; }

    /// <summary>所属条件分支标识（0 = 公共必发）。</summary>
    public byte BranchId { get; init; }

    /// <summary>覆写类别。</summary>
    public KinematicsOverrideKind Kind { get; init; }

    /// <summary>作用目标实体 ID（0 表示作用于本机/全员）。</summary>
    public ulong TargetEntityId { get; init; }

    /// <summary>机制快照或生效起始时刻（秒）。</summary>
    public float StartSec { get; init; }

    /// <summary>机制预计结束时刻（秒）。</summary>
    public float EndSec { get; init; }

    /// <summary>是否已真实观测到状态移除或结算完成（供静止/热病解禁红线判定）。</summary>
    public bool StatusRemovedOrResolved { get; init; }

    /// <summary>凝视源或径向击退源世界坐标（X, Z）。</summary>
    public Vector2 SourceOriginXZ { get; init; }

    /// <summary>凝视禁止弧半角宽度（弧度，默认 π/4）。</summary>
    public float GazeHalfAngleRad { get; init; }

    /// <summary>击退位移距离（yalms）。</summary>
    public float KnockbackDistanceYalms { get; init; }

    /// <summary>是否为定向击退（false 表示自 <see cref="SourceOriginXZ"/> 向外的径向击退）。</summary>
    public bool IsDirectionalKnockback { get; init; }

    /// <summary>定向击退单位推力方向（仅 <see cref="IsDirectionalKnockback"/> 为 true 时使用）。</summary>
    public Vector2 KnockbackDirectionXZ { get; init; }

    /// <summary>该击退是否无视防击退免疫技能。</summary>
    public bool IgnoresAntiKnockback { get; init; }

    /// <summary>强制移动总位移距离（yalms）。</summary>
    public float ForcedMarchDistanceYalms { get; init; }

    /// <summary>强制移动持续时长（秒）。</summary>
    public float ForcedMarchDurationSec { get; init; }

    /// <summary>强制移动相对角色当前朝向的偏转角（弧度：0=前，π=后，+π/2=右，-π/2=左）。</summary>
    public float ForcedMarchAngleOffsetRad { get; init; }

    /// <summary>
    /// 计算击退与/或强制移动复合变换后的理论落点坐标（严格遵守防击退免疫红线）。
    /// </summary>
    public Vector2 ComputeCompoundLanding(
        Vector2 startXZ,
        float playerFacingRad,
        bool hasObservedAntiKnockbackImmunity)
    {
        var pos = startXZ;

        if (Kind is KinematicsOverrideKind.Knockback or KinematicsOverrideKind.KnockbackThenForcedMarch
            && KnockbackDistanceYalms > 0f
            && (IgnoresAntiKnockback || !hasObservedAntiKnockbackImmunity))
        {
            Vector2 pushDir;
            if (IsDirectionalKnockback)
            {
                var len = KnockbackDirectionXZ.Length();
                pushDir = len > 1e-5f ? KnockbackDirectionXZ / len : Vector2.Zero;
            }
            else
            {
                var radial = pos - SourceOriginXZ;
                var len = radial.Length();
                pushDir = len > 1e-5f ? radial / len : HazardPrimitive.DirectionFromFacing(playerFacingRad);
            }

            pos += pushDir * KnockbackDistanceYalms;
        }

        if (Kind is KinematicsOverrideKind.ForcedMarch or KinematicsOverrideKind.KnockbackThenForcedMarch
            && ForcedMarchDistanceYalms > 0f)
        {
            var marchDir = HazardPrimitive.DirectionFromFacing(playerFacingRad + ForcedMarchAngleOffsetRad);
            pos += marchDir * ForcedMarchDistanceYalms;
        }

        return pos;
    }
}

/// <summary>
/// 原语 8：强制 / 软疾跑窗口声明（挂接时间轴 63s 跨阶段预留与运动学疾跑 PONR 规划）。
/// </summary>
public readonly struct SprintWindowDeclaration
{
    /// <summary>规则唯一稳定标识。</summary>
    public uint RuleId { get; init; }

    /// <summary>所属剧本阶段序号（0..7）。</summary>
    public byte StageIndex { get; init; }

    /// <summary>所属条件分支标识（0 = 公共必发）。</summary>
    public byte BranchId { get; init; }

    /// <summary>关联时间轴阶段标识（可选 ASCII 标识）。</summary>
    public string? PhaseId { get; init; }

    /// <summary>疾跑标签（如 <c>sprint_required</c>、<c>mandatory_sprint</c> 或软窗标签）。</summary>
    public string? Tag { get; init; }

    /// <summary>疾跑优先级分级。</summary>
    public SprintDirectivePriority Priority { get; init; }

    /// <summary>疾跑最早允许开启时刻（秒）。</summary>
    public float WindowStartSec { get; init; }

    /// <summary>疾跑窗口结束时刻（秒）。</summary>
    public float WindowEndSec { get; init; }

    /// <summary>本窗口必须抵达目标的硬截止时刻（秒；≤0 时回退至 <see cref="WindowEndSec"/>）。</summary>
    public float DeadlineSec { get; init; }

    /// <summary>该窗口内需要覆盖的最小跑动总距离（yalms）。</summary>
    public float MinDistanceYalms { get; init; }

    /// <summary>是否属于硬性强制疾跑窗（触发 63s 前瞻预留封锁非致命疾跑）。</summary>
    public bool IsMandatory { get; init; }

    /// <summary>将本声明转换为供 <see cref="TimelineSprintReservationAdvisor"/> 消费的 <see cref="SprintWindowHint"/>。</summary>
    public SprintWindowHint ToSprintWindowHint()
    {
        var effectiveTag = string.IsNullOrWhiteSpace(Tag)
            ? (IsMandatory ? TimelineSprintReservationAdvisor.MandatorySprintTag : "soft_sprint")
            : Tag;
        var offsetMs = (long)MathF.Round(MathF.Max(0f, WindowStartSec) * 1000f);
        return new SprintWindowHint(
            PhaseId,
            offsetMs,
            effectiveTag,
            IsMandatory || Priority == SprintDirectivePriority.MandatoryHard);
    }
}
