using System.Text.Json.Serialization;

namespace AEAssist4.TrustScriptGen.Models;

/// <summary>
/// 离线 Roslyn 抽取得到的全量副本机制与旧版配置中间表示（IR）根对象。
/// </summary>
public sealed class ExtractionCatalogIr
{
    /// <summary>IR 格式版本号。</summary>
    public int SchemaVersion { get; set; } = 1;

    /// <summary>生成时间戳（UTC ISO-8601）。</summary>
    public string GeneratedAtUtc { get; set; } = string.Empty;

    /// <summary>外部只读 BossModReborn 模块目录路径。</summary>
    public string BossModRoot { get; set; } = string.Empty;

    /// <summary>外部只读旧版 TrustConfig 目录路径。</summary>
    public string TrustConfigRoot { get; set; } = string.Empty;

    /// <summary>扫描到的 .cs 源文件总数。</summary>
    public int ScannedCsFiles { get; set; }

    /// <summary>扫描到的模块目录总数。</summary>
    public int ScannedModuleDirectories { get; set; }

    /// <summary>抽取告警列表（仅记录降级解析说明，不阻塞生成）。</summary>
    public List<string> ParseWarnings { get; set; } = [];

    /// <summary>抽取到的全部 Boss 机制模块 IR。</summary>
    public List<EncounterModuleIr> Modules { get; set; } = [];

    /// <summary>抽取到的全部区域谜题/楼层 ZoneModule IR。</summary>
    public List<ZoneModuleIr> ZoneModules { get; set; } = [];

    /// <summary>按 4 人本目录汇总的副本索引（共 103 个 4 人本）。</summary>
    public List<DungeonDirectoryIr> Dungeons { get; set; } = [];

    /// <summary>从旧版 TrustConfig 抽取并过滤净化的副本语义 IR。</summary>
    public List<LegacyDungeonIr> LegacyDungeons { get; set; } = [];

    /// <summary>在 compile-all 中被 --skip-pack 跳过保留原样的剧本包名列表。</summary>
    public List<string> SkippedPacks { get; set; } = [];
}

/// <summary>
/// 单个 Boss 机制模块的结构化 IR。
/// </summary>
public sealed class EncounterModuleIr
{
    /// <summary>模块唯一 ASCII 键名。</summary>
    public string ModuleKey { get; set; } = string.Empty;

    /// <summary>原始 C# 类名。</summary>
    public string ClassName { get; set; } = string.Empty;

    /// <summary>目标生成类名（带 Module 后缀且包内唯一）。</summary>
    public string GeneratedClassName { get; set; } = string.Empty;

    /// <summary>目标生成完全限定类型名。</summary>
    public string GeneratedTypeFullName { get; set; } = string.Empty;

    /// <summary>目标生成相对文件路径（相对 trust-packs/）。</summary>
    public string GeneratedRelativePath { get; set; } = string.Empty;

    /// <summary>原始命名空间。</summary>
    public string SourceNamespace { get; set; } = string.Empty;

    /// <summary>相对于 BossMod/Modules 的目录路径。</summary>
    public string RelativeDir { get; set; } = string.Empty;

    /// <summary>资料片名称（RealmReborn/Heavensward/...）。</summary>
    public string Expansion { get; set; } = string.Empty;

    /// <summary>内容分类（Dungeon/Raid/Savage/Ultimate/Trial/...）。</summary>
    public string Category { get; set; } = string.Empty;

    /// <summary>所属 14 分区剧本包名（如 TrustPack.ARR.Dungeons）。</summary>
    public string PackName { get; set; } = string.Empty;

    /// <summary>4 人本归属目录键（非 4 人本为空）。</summary>
    public string DungeonFolderKey { get; set; } = string.Empty;

    /// <summary>BossModInfo.GroupType 名称。</summary>
    public string GroupType { get; set; } = string.Empty;

    /// <summary>原始 GroupID（通常为 ContentFinderCondition RowId）。</summary>
    public uint GroupId { get; set; }

    /// <summary>解析得到的 TerritoryId。</summary>
    public uint TerritoryId { get; set; }

    /// <summary>主 Boss DataId（PrimaryActorOID 或 OID.Boss）。</summary>
    public uint PrimaryActorOid { get; set; }

    /// <summary>BNpcName / DynamicEvent NameID。</summary>
    public uint NameId { get; set; }

    /// <summary>支持时间轴/同步的等级（PlanLevel）。</summary>
    public int PlanLevel { get; set; }

    /// <summary>模块成熟度（Verified/Contributed/WIP/...）。</summary>
    public string Maturity { get; set; } = string.Empty;

    /// <summary>排序序号（四人本老一/老二/老三顺序）。</summary>
    public int SortOrder { get; set; }

    /// <summary>抽取到的 OID 常量表。</summary>
    public Dictionary<string, uint> Oids { get; set; } = new(StringComparer.Ordinal);

    /// <summary>抽取到的 AID 常量表。</summary>
    public Dictionary<string, uint> Aids { get; set; } = new(StringComparer.Ordinal);

    /// <summary>抽取到的 SID 常量表。</summary>
    public Dictionary<string, uint> Sids { get; set; } = new(StringComparer.Ordinal);

    /// <summary>抽取到的 IconID 常量表。</summary>
    public Dictionary<string, uint> IconIds { get; set; } = new(StringComparer.Ordinal);

    /// <summary>抽取到的 TetherID 常量表。</summary>
    public Dictionary<string, uint> TetherIds { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Boss 战场地边界 IR。</summary>
    public ArenaBoundsIr Arena { get; set; } = new();

    /// <summary>状态机阶段列表。</summary>
    public List<StatePhaseIr> Phases { get; set; } = [];

    /// <summary>模块抽取到的全部机制组件（标准 + 自定义精修骨架）。</summary>
    public List<ComponentIr> Components { get; set; } = [];

    /// <summary>跨阶段组件依赖边列表。</summary>
    public List<CrossPhaseDependencyIr> CrossPhaseDependencies { get; set; } = [];

    /// <summary>是否包含跨阶段持久组件或黑板读写。</summary>
    public bool HasCrossPhaseState { get; set; }

    /// <summary>是否包含待深度 AI 精修的自定义复杂组件。</summary>
    public bool RequiresAiRefinement { get; set; }

    /// <summary>成功直编映射的标准组件数量。</summary>
    public int StandardMappedComponentCount { get; set; }

    /// <summary>非标准自定义组件数量。</summary>
    public int CustomComponentCount { get; set; }
}

/// <summary>
/// Boss 场地边界几何 IR。
/// </summary>
public sealed class ArenaBoundsIr
{
    /// <summary>边界形状：Circle / Rect / Square / ConvexPolygon / CustomDiff / Unbounded。</summary>
    public string Shape { get; set; } = "Circle";

    /// <summary>场地中心 X 坐标。</summary>
    public float CenterX { get; set; }

    /// <summary>场地中心 Z 坐标。</summary>
    public float CenterZ { get; set; }

    /// <summary>半径或半宽。</summary>
    public float HalfWidthOrRadius { get; set; } = 20f;

    /// <summary>矩形半长。</summary>
    public float HalfLength { get; set; }

    /// <summary>旋转弧度。</summary>
    public float RotationRad { get; set; }

    /// <summary>凸多边形顶点（最多 8 个）。</summary>
    public List<Vec2Ir> PolygonVertices { get; set; } = [];

    /// <summary>差集挖空中心 X。</summary>
    public float CutoutCenterX { get; set; }

    /// <summary>差集挖空中心 Z。</summary>
    public float CutoutCenterZ { get; set; }

    /// <summary>差集挖空半径或半宽。</summary>
    public float CutoutRadiusOrHalfWidth { get; set; }

    /// <summary>差集挖空半长。</summary>
    public float CutoutHalfLength { get; set; }

    /// <summary>是否依赖玩家/主目标动态中心（如 SimpleBossModule/FATE/Hunt）。</summary>
    public bool IsDynamicCenter { get; set; }
}

/// <summary>二维平面点 IR。</summary>
public sealed class Vec2Ir
{
    /// <summary>X 坐标。</summary>
    public float X { get; set; }

    /// <summary>Z 坐标。</summary>
    public float Z { get; set; }
}

/// <summary>三维空间点 IR。</summary>
public sealed class Vec3Ir
{
    /// <summary>X 坐标。</summary>
    public float X { get; set; }

    /// <summary>Y 高度坐标。</summary>
    public float Y { get; set; }

    /// <summary>Z 坐标。</summary>
    public float Z { get; set; }
}

/// <summary>
/// 状态机阶段 IR。
/// </summary>
public sealed class StatePhaseIr
{
    /// <summary>阶段 ID（如 P1 / P2）。</summary>
    public string PhaseId { get; set; } = "P1";

    /// <summary>阶段英文/ASCII 描述名。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>进入该阶段时常驻激活的组件名列表。</summary>
    public List<string> ActivatedComponents { get; set; } = [];

    /// <summary>离开该阶段时卸载的组件名列表。</summary>
    public List<string> DeactivatedComponents { get; set; } = [];

    /// <summary>阶段内顺序状态节点列表。</summary>
    public List<StateNodeIr> States { get; set; } = [];
}

/// <summary>
/// 状态机单个状态节点 IR。
/// </summary>
public sealed class StateNodeIr
{
    /// <summary>状态 ID。</summary>
    public uint Id { get; set; }

    /// <summary>状态 ASCII 名称。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>触发类型：Timeout / CastStart / CastEnd / ComponentCondition。</summary>
    public string TriggerKind { get; set; } = "Timeout";

    /// <summary>触发关联动作 ID（CastStart / CastEnd 时有效）。</summary>
    public uint ActionId { get; set; }

    /// <summary>持续或超时秒数。</summary>
    public float DurationSec { get; set; } = 10f;

    /// <summary>进入该状态激活的组件名列表。</summary>
    public List<string> ActivatedComponents { get; set; } = [];

    /// <summary>离开该状态停用的组件名列表。</summary>
    public List<string> DeactivatedComponents { get; set; } = [];
}

/// <summary>
/// 同心多环单步 IR。
/// </summary>
public sealed class ConcentricStepIr
{
    /// <summary>环形状：Circle 或 Donut。</summary>
    public string Shape { get; set; } = "Circle";

    /// <summary>外半径。</summary>
    public float OuterRadius { get; set; } = 6f;

    /// <summary>内半径。</summary>
    public float InnerRadius { get; set; }

    /// <summary>延迟秒数。</summary>
    public float DelaySec { get; set; } = 2f;

    /// <summary>可选关联 ActionId。</summary>
    public uint ActionId { get; set; }
}

/// <summary>
/// 单个机制组件 IR（精确保留标准组件参数或自定义组件事件与跨阶段依赖）。
/// </summary>
public sealed class ComponentIr
{
    /// <summary>原始组件类名。</summary>
    public string ClassName { get; set; } = string.Empty;

    /// <summary>生成后的组件安全类名（模块内唯一）。</summary>
    public string GeneratedName { get; set; } = string.Empty;

    /// <summary>原始 BossModReborn 基类名（如 SimpleAOEs / Cleave / BossComponent）。</summary>
    public string SourceBaseClass { get; set; } = string.Empty;

    /// <summary>
    /// 映射到的 EncounterSdk 标准组件类型名：
    /// SelfTargetedAoe / LocationTargetedAoe / Voidzone / CastCounter / CastHint /
    /// ConcentricAoes / Exaflare / RotatingAoe / ChasingAoes / LineOfSightAoe / Twister /
    /// BaitAway / Cleave / Protean / StackWithCastTargets / SpreadFromCastTargets /
    /// StackWithIcon / SpreadFromIcon / StackSpreadGeneric / StrictStackSpread /
    /// StackTogether / SharedTankbuster / WildCharge / Towers / Tethers / Chains /
    /// TankSwap / Knockback / ForcedMarch / Gaze / StayMove / ThinIce /
    /// TemporaryMisdirection / DirectionalParry / AddsPriority / CleansableDebuff /
    /// DispelHint / UnavoidableDamage / PersistentObjectTracker / CustomRefinement。
    /// </summary>
    public string MappedSdkKind { get; set; } = "CustomRefinement";

    /// <summary>是否为标准直编组件（非 CustomRefinement）。</summary>
    public bool IsStandardMapped { get; set; }

    /// <summary>是否需要后续深度 AI 精修。</summary>
    public bool RequiresAiRefinement { get; set; }

    /// <summary>是否在阶段切换时保留存活（KeepOnPhaseChange => true）。</summary>
    public bool KeepOnPhaseChange { get; set; }

    /// <summary>主要与多动作 ActionId 列表。</summary>
    public List<uint> ActionIds { get; set; } = [];

    /// <summary>次要动作 ID（如 Exaflare 后续步进、CastStackSpread 分散 AID 等）。</summary>
    public uint SecondaryActionId { get; set; }

    /// <summary>关联 StatusId 列表。</summary>
    public List<uint> StatusIds { get; set; } = [];

    /// <summary>关联实体 OID / DataId 列表。</summary>
    public List<uint> Oids { get; set; } = [];

    /// <summary>头标 IconId。</summary>
    public uint IconId { get; set; }

    /// <summary>次要头标 IconId（如 IconStackSpread 分散头标）。</summary>
    public uint SecondaryIconId { get; set; }

    /// <summary>连线 TetherId。</summary>
    public uint TetherId { get; set; }

    /// <summary>几何形状：Circle / Donut / Cone / DonutSector / Rect / Cross / Capsule。</summary>
    public string ShapeKind { get; set; } = "Circle";

    /// <summary>主尺寸参数（半径 / 外径 / 长度）。</summary>
    public float Param1 { get; set; }

    /// <summary>次尺寸参数（内径 / 半角弧度 / 半宽）。</summary>
    public float Param2 { get; set; }

    /// <summary>第三尺寸参数（矩形后向长度 / 第二半径）。</summary>
    public float Param3 { get; set; }

    /// <summary>距离参数（击退 / 拉线 / 追踪步长 / 滑行距离）。</summary>
    public float Distance { get; set; }

    /// <summary>延时秒数（头标/点名到判定延迟）。</summary>
    public float DelaySec { get; set; }

    /// <summary>间隔秒数（地火/连爆/旋转间隔）。</summary>
    public float IntervalSec { get; set; }

    /// <summary>持续时间秒数。</summary>
    public float DurationSec { get; set; }

    /// <summary>最小分摊/踩塔人数。</summary>
    public int MinStacks { get; set; } = 1;

    /// <summary>最大分摊/踩塔人数。</summary>
    public int MaxStacks { get; set; } = 8;

    /// <summary>最大并发/步进次数。</summary>
    public int MaxCasts { get; set; } = 16;

    /// <summary>引导是否以目标为中心。</summary>
    public bool CenterAtTarget { get; set; }

    /// <summary>是否反向（如反向凝视或内圈安全）。</summary>
    public bool Invert { get; set; }

    /// <summary>是否无视防击退免疫。</summary>
    public bool IgnoreImmunity { get; set; }

    /// <summary>是否为吸引而非击退。</summary>
    public bool IsDrawIn { get; set; }

    /// <summary>是否可打断。</summary>
    public bool CanInterrupt { get; set; }

    /// <summary>优先目标权重。</summary>
    public int Priority { get; set; } = 80;

    /// <summary>提示类型编码（raidwide / tankbuster / interrupt / cast_hint）。</summary>
    public string HintCode { get; set; } = string.Empty;

    /// <summary>同心多环步进定义。</summary>
    public List<ConcentricStepIr> ConcentricSteps { get; set; } = [];

    /// <summary>在组件代码中通过 FindComponent&lt;T&gt; 引用的其他组件名。</summary>
    public List<string> ReferencedComponents { get; set; } = [];

    /// <summary>监听的 BossModReborn 事件回调名称列表。</summary>
    public List<string> WatchedEvents { get; set; } = [];

    /// <summary>该组件写入的跨阶段黑板键名。</summary>
    public List<string> BlackboardWriteKeys { get; set; } = [];

    /// <summary>该组件读取的跨阶段黑板键名。</summary>
    public List<string> BlackboardReadKeys { get; set; } = [];
}

/// <summary>
/// 跨阶段组件依赖边 IR。
/// </summary>
public sealed class CrossPhaseDependencyIr
{
    /// <summary>源组件名。</summary>
    public string SourceComponent { get; set; } = string.Empty;

    /// <summary>目标组件名或黑板标签。</summary>
    public string Target { get; set; } = string.Empty;

    /// <summary>依赖类别：KeepOnPhaseChange / FindComponent / PersistentOid / Blackboard。</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>关联黑板键或空间标签。</summary>
    public string BlackboardKey { get; set; } = string.Empty;
}

/// <summary>
/// 区域级谜题或深层迷宫 ZoneModule IR。
/// </summary>
public sealed class ZoneModuleIr
{
    /// <summary>原始类名。</summary>
    public string ClassName { get; set; } = string.Empty;

    /// <summary>相对目录。</summary>
    public string RelativeDir { get; set; } = string.Empty;

    /// <summary>GroupID（CFC RowId）。</summary>
    public uint GroupId { get; set; }

    /// <summary>解析后的 TerritoryId。</summary>
    public uint TerritoryId { get; set; }

    /// <summary>抽取到的 OID 常量表。</summary>
    public Dictionary<string, uint> Oids { get; set; } = new(StringComparer.Ordinal);

    /// <summary>是否包含开关/颜色解谜逻辑（如溶洞血字备忘录与珊瑚）。</summary>
    public bool HasSwitchPuzzle { get; set; }
}

/// <summary>
/// 四人副本目录聚合 IR（覆盖 103 个 4 人本）。
/// </summary>
public sealed class DungeonDirectoryIr
{
    /// <summary>目录唯一键（如 RealmReborn/Dungeon/D01Sastasha）。</summary>
    public string FolderKey { get; set; } = string.Empty;

    /// <summary>资料片名称。</summary>
    public string Expansion { get; set; } = string.Empty;

    /// <summary>目录名（如 D01Sastasha）。</summary>
    public string FolderName { get; set; } = string.Empty;

    /// <summary>所属 14 分区剧本包名。</summary>
    public string PackName { get; set; } = string.Empty;

    /// <summary>稳定 ASCII DutyKey。</summary>
    public string DutyKey { get; set; } = string.Empty;

    /// <summary>生成后的 DungeonFlow 类名。</summary>
    public string GeneratedFlowClassName { get; set; } = string.Empty;

    /// <summary>生成后的完全限定类型名。</summary>
    public string GeneratedFlowTypeFullName { get; set; } = string.Empty;

    /// <summary>解析得到的 TerritoryId。</summary>
    public uint TerritoryId { get; set; }

    /// <summary>ContentFinderCondition RowId。</summary>
    public uint ContentFinderConditionId { get; set; }

    /// <summary>最低等级。</summary>
    public byte MinLevel { get; set; }

    /// <summary>最高等级。</summary>
    public byte MaxLevel { get; set; } = 100;

    /// <summary>是否支持亲信战友。</summary>
    public bool SupportsTrust { get; set; }

    /// <summary>是否支持剧情辅助器。</summary>
    public bool SupportsDutySupport { get; set; } = true;

    /// <summary>是否融合了旧版 TrustConfig 语义。</summary>
    public bool HasLegacyConfig { get; set; }

    /// <summary>是否关联了 BossModReborn ZoneModule 解谜逻辑。</summary>
    public bool HasZoneModule { get; set; }

    /// <summary>该副本包含的 Boss 模块键列表（按出场顺序排列）。</summary>
    public List<string> BossModuleKeys { get; set; } = [];
}

/// <summary>
/// 旧版 TrustConfig 净化抽取 IR（100% 剔除 SetPos、|Y|>=200 与内联 C#）。
/// </summary>
public sealed class LegacyDungeonIr
{
    /// <summary>副本地图 TerritoryTypeId。</summary>
    public uint TerritoryId { get; set; }

    /// <summary>旧配置 DutyId。</summary>
    public uint LegacyDutyId { get; set; }

    /// <summary>融合来源文件名列表（仅 ASCII 统计计数，正文不写中文）。</summary>
    public int SourceFileCount { get; set; }

    /// <summary>由文件名推断的副本等级提示。</summary>
    public byte LevelHint { get; set; }

    /// <summary>由文件名推断是否偏向一波流。</summary>
    public bool PrefersWallToWall { get; set; }

    /// <summary>净化后的拉怪波次聚怪点列表（已剔除 SetPos 与 |Y|>=200）。</summary>
    public List<Vec3Ir> PullPositions { get; set; } = [];

    /// <summary>按单条最佳净路径的 Boss 边界切分好的有序拉怪波次段（段 i 位于 Boss i 之前）。</summary>
    public List<List<Vec3Ir>> PullSegments { get; set; } = [];

    /// <summary>净化后的机关交互点意图列表。</summary>
    public List<LegacyInteractIntentIr> InteractIntents { get; set; } = [];

    /// <summary>净化后的 Boss 房区域中心与半径。</summary>
    public List<LegacyBossAreaIr> BossAreas { get; set; } = [];

    /// <summary>强制规避技能白名单。</summary>
    public List<uint> WhitelistActionIds { get; set; } = [];

    /// <summary>忽略自动危险区技能黑名单。</summary>
    public List<uint> BlacklistActionIds { get; set; } = [];

    /// <summary>小怪/Boss 需规避技能列表。</summary>
    public List<uint> AvoidSpellActionIds { get; set; } = [];

    /// <summary>丢弃的 SetPos / 瞬移 / TriggerLines 计数。</summary>
    public int DiscardedSetPosCount { get; set; }

    /// <summary>丢弃的违规高空/地底（|Y|>=200）坐标计数。</summary>
    public int DiscardedHighAltitudeCount { get; set; }

    /// <summary>丢弃的内联 C# 脚本计数。</summary>
    public int DiscardedInlineScriptCount { get; set; }
}

/// <summary>旧版配置净化后的交互意图 IR。</summary>
public sealed class LegacyInteractIntentIr
{
    /// <summary>交互目标 DataId（0 表示无有效静态目标，生成时将被过滤）。</summary>
    public uint DataId { get; set; }

    /// <summary>交互目标坐标（已校验 |Y| &lt; 200）。</summary>
    public Vec3Ir Position { get; set; } = new();

    /// <summary>是否需要自动确认 Yes/No 弹窗。</summary>
    public bool RequiresYesNo { get; set; }
}

/// <summary>旧版配置净化后的 Boss 房边界意图 IR。</summary>
public sealed class LegacyBossAreaIr
{
    /// <summary>Boss 序号。</summary>
    public int BossIndex { get; set; }

    /// <summary>Boss 房中心坐标（已校验 |Y| &lt; 200）。</summary>
    public Vec3Ir Center { get; set; } = new();

    /// <summary>Boss 房半径。</summary>
    public float Radius { get; set; } = 18f;
}

/// <summary>
/// IR JSON 序列化选项辅助。
/// </summary>
public static class IrJson
{
    /// <summary>统一缩进 camelCase 序列化选项。</summary>
    public static readonly System.Text.Json.JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}
