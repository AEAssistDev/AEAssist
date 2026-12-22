using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Trust;

/// <summary>副本语义检查点类别（严禁包含旧版 SetPos 步进路点）。</summary>
public enum DungeonCheckpointKind : byte
{
    /// <summary>走廊小怪拉怪/推进锚点。</summary>
    PullAnchor = 0,

    /// <summary>需交互的机关/门锁/NPC 检查点。</summary>
    Interactable = 1,

    /// <summary>Boss 战场地检查点（携带精确 <see cref="ArenaBoundsDto"/>）。</summary>
    BossArena = 2,

    /// <summary>副本捷径传送点。</summary>
    Shortcut = 3
}

/// <summary>机制覆写规则的职能过滤器（1 Territory 单文件内按职能参数化）。</summary>
public enum ManifestRoleFilter : byte
{
    /// <summary>全职能生效。</summary>
    Any = 0,

    /// <summary>仅坦克生效。</summary>
    Tank = 1,

    /// <summary>仅治疗生效。</summary>
    Healer = 2,

    /// <summary>仅近战生效。</summary>
    Melee = 3,

    /// <summary>仅远敏生效。</summary>
    Ranged = 4,

    /// <summary>仅法系生效。</summary>
    Caster = 5,

    /// <summary>非坦克生效。</summary>
    NonTank = 6,

    /// <summary>非治疗生效。</summary>
    NonHealer = 7,

    /// <summary>全部输出职能（近战/远敏/法系）生效。</summary>
    Dps = 8
}

/// <summary>机制覆写规则的小队/入口模式过滤器。</summary>
public enum ManifestModeFilter : byte
{
    /// <summary>任意模式均生效。</summary>
    Any = 0,

    /// <summary>仅亲信 NPC 协同模式生效。</summary>
    NpcTrust = 1,

    /// <summary>仅高难/真人小队模式生效。</summary>
    HumanParty = 2,

    /// <summary>仅剧情辅助器入口生效。</summary>
    DutySupport = 3,

    /// <summary>仅常规任务搜索器入口生效。</summary>
    DutyFinder = 4
}

/// <summary>Boss 场地边界序列化形状类别。</summary>
public enum ManifestArenaShape : byte
{
    /// <summary>无固定边界。</summary>
    Unbounded = 0,

    /// <summary>圆形场地。</summary>
    Circle = 1,

    /// <summary>旋转矩形场地。</summary>
    Rect = 2,

    /// <summary>凸多边形场地。</summary>
    ConvexPolygon = 3
}

/// <summary>机制覆写规则动作类别。</summary>
public enum MechanicOverrideKind : byte
{
    /// <summary>强制按指定几何参数生成危险原语。</summary>
    ForceHazard = 0,

    /// <summary>强制忽略该技能的自动危险区。</summary>
    IgnoreHazard = 1,

    /// <summary>读条期间前往指定锚点站位。</summary>
    StayAtPoint = 2,

    /// <summary>读条结束前强制背对施法者。</summary>
    FaceAway = 3,

    /// <summary>与队友分摊集合。</summary>
    StackOnAlly = 4,

    /// <summary>分散远离队友。</summary>
    Spread = 5,

    /// <summary>按击退解析逆像或防击退处理。</summary>
    Knockback = 6,

    /// <summary>跟随亲信 NPC 参考点（仅 NpcTrustMode 生效）。</summary>
    FollowNpc = 7,

    /// <summary>优先转火指定 DataId 机制目标。</summary>
    PriorityTarget = 8
}

/// <summary>三维坐标序列化载体。</summary>
[Serializable]
public sealed class Vec3Dto
{
    /// <summary>世界 X 坐标。</summary>
    public float X { get; set; }

    /// <summary>世界 Y 坐标（高度）。</summary>
    public float Y { get; set; }

    /// <summary>世界 Z 坐标。</summary>
    public float Z { get; set; }

    /// <summary>转换为 <see cref="Vector3"/>。</summary>
    public Vector3 ToVector3() => new(X, Y, Z);

    /// <summary>投影为 XZ 平面 <see cref="Vector2"/>。</summary>
    public Vector2 ToVector2XZ() => new(X, Z);

    /// <summary>从 <see cref="Vector3"/> 创建 DTO。</summary>
    public static Vec3Dto FromVector3(Vector3 v) => new() { X = v.X, Y = v.Y, Z = v.Z };
}

/// <summary>二维平面（X, Z）坐标序列化载体。</summary>
[Serializable]
public sealed class Vec2Dto
{
    /// <summary>世界 X 坐标。</summary>
    public float X { get; set; }

    /// <summary>世界 Z 坐标。</summary>
    public float Z { get; set; }

    /// <summary>转换为 <see cref="Vector2"/>。</summary>
    public Vector2 ToVector2() => new(X, Z);

    /// <summary>从 <see cref="Vector2"/> 创建 DTO。</summary>
    public static Vec2Dto FromVector2(Vector2 v) => new() { X = v.X, Z = v.Y };
}

/// <summary>Boss 场地边界序列化描述。</summary>
[Serializable]
public sealed class ArenaBoundsDto
{
    /// <summary>场地形状。</summary>
    public ManifestArenaShape Shape { get; set; } = ManifestArenaShape.Circle;

    /// <summary>场地中心坐标（X, Z）。</summary>
    public Vec2Dto Center { get; set; } = new();

    /// <summary>圆形半径或矩形半宽（yalms）。</summary>
    public float Param1 { get; set; } = 20f;

    /// <summary>矩形半长（yalms）。</summary>
    public float Param2 { get; set; } = 20f;

    /// <summary>矩形旋转弧度。</summary>
    public float RotationRadians { get; set; }

    /// <summary>玩家地形边缘碰撞内缩量（默认 0.5y）。</summary>
    public float PlayerEdgeInsetYalms { get; set; } = ArenaBounds.DefaultPlayerEdgeInsetYalms;

    /// <summary>凸多边形顶点列表（仅 <see cref="ManifestArenaShape.ConvexPolygon"/> 使用）。</summary>
    public List<Vec2Dto> Vertices { get; set; } = [];

    /// <summary>转换为不可变值类型 <see cref="ArenaBounds"/>。</summary>
    public ArenaBounds ToArenaBounds()
    {
        var center = (Center ?? new Vec2Dto()).ToVector2();
        var inset = MathF.Max(0f, PlayerEdgeInsetYalms);

        switch (Shape)
        {
            case ManifestArenaShape.Circle:
                return ArenaBounds.CreateCircle(center, MathF.Max(1f, Param1), inset);

            case ManifestArenaShape.Rect:
                return ArenaBounds.CreateRect(center, MathF.Max(1f, Param1), MathF.Max(1f, Param2), RotationRadians, inset);

            case ManifestArenaShape.ConvexPolygon when Vertices is { Count: >= 3 }:
                var pts = new Vector2[Vertices.Count];
                for (var i = 0; i < Vertices.Count; i++)
                    pts[i] = (Vertices[i] ?? new Vec2Dto()).ToVector2();
                return ArenaBounds.CreateConvexPolygon(pts, inset);

            default:
                return ArenaBounds.CreateUnbounded();
        }
    }

    /// <summary>规范化场地参数。</summary>
    public void Normalize()
    {
        Center ??= new Vec2Dto();
        Vertices ??= [];
        Param1 = float.IsFinite(Param1) ? MathF.Max(0f, Param1) : 20f;
        Param2 = float.IsFinite(Param2) ? MathF.Max(0f, Param2) : 20f;
        RotationRadians = float.IsFinite(RotationRadians) ? RotationRadians : 0f;
        PlayerEdgeInsetYalms = float.IsFinite(PlayerEdgeInsetYalms)
            ? Math.Clamp(PlayerEdgeInsetYalms, 0f, 2f)
            : ArenaBounds.DefaultPlayerEdgeInsetYalms;
    }
}

/// <summary>副本拓扑清单中的单个语义检查点。</summary>
[Serializable]
public sealed class DungeonCheckpoint
{
    /// <summary>检查点唯一标识。</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>检查点语义类别。</summary>
    public DungeonCheckpointKind Kind { get; set; } = DungeonCheckpointKind.PullAnchor;

    /// <summary>地面目标锚点世界坐标。</summary>
    public Vec3Dto Position { get; set; } = new();

    /// <summary>到达判定半径（yalms，默认 1.5y）。</summary>
    public float ArrivalRadiusYalms { get; set; } = 1.5f;

    /// <summary>可选关联交互体/机关/Boss 的 DataId（0 表示不限）。</summary>
    public uint TargetDataId { get; set; }

    /// <summary>可选交互目标名称键（ASCII）。</summary>
    public string TargetName { get; set; } = string.Empty;

    /// <summary>交互后是否需要确认 SelectYesno 弹窗。</summary>
    public bool RequiresYesNoConfirm { get; set; }

    /// <summary>到达后是否等待小队成员靠拢。</summary>
    public bool WaitForParty { get; set; }

    /// <summary>是否要求清空周边小怪/脱离战斗后再推进下一步。</summary>
    public bool WaitForCombatClear { get; set; } = true;

    /// <summary>是否忽略战斗状态强行推进（例如特殊脱战机关）。</summary>
    public bool IgnoreCombatState { get; set; }

    /// <summary>Boss 战场地精确边界（仅 <see cref="DungeonCheckpointKind.BossArena"/> 填写）。</summary>
    public ArenaBoundsDto? ArenaBounds { get; set; }

    /// <summary>可选独立外部脚本钩子标识（例如溶洞珊瑚颜色变量名）。</summary>
    public string? ScriptHookId { get; set; }

    /// <summary>规范化检查点字段。</summary>
    public void Normalize(int index)
    {
        Id = string.IsNullOrWhiteSpace(Id) ? $"step-{index}" : Id.Trim();
        Position ??= new Vec3Dto();
        ArrivalRadiusYalms = float.IsFinite(ArrivalRadiusYalms) ? Math.Clamp(ArrivalRadiusYalms, 0.3f, 15f) : 1.5f;
        TargetName ??= string.Empty;
        ArenaBounds?.Normalize();
    }
}

/// <summary>副本机制覆写规则项（支持职能与模式过滤，消除按职业复制配置）。</summary>
[Serializable]
public sealed class MechanicOverrideRule
{
    /// <summary>规则标识。</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>匹配的敌方技能 ActionId（0 表示通配或事件类规则）。</summary>
    public uint ActionId { get; set; }

    /// <summary>覆写行为类别。</summary>
    public MechanicOverrideKind Kind { get; set; } = MechanicOverrideKind.ForceHazard;

    /// <summary>职能过滤条件。</summary>
    public ManifestRoleFilter RoleFilter { get; set; } = ManifestRoleFilter.Any;

    /// <summary>小队/入口模式过滤条件。</summary>
    public ManifestModeFilter ModeFilter { get; set; } = ManifestModeFilter.Any;

    /// <summary>强制覆盖的几何形状类别（仅 <see cref="MechanicOverrideKind.ForceHazard"/> 等有效）。</summary>
    public HazardKind? OverrideHazardKind { get; set; }

    /// <summary>危险归属确定性覆写（默认确定性静态）。</summary>
    public HazardCertainty Certainty { get; set; } = HazardCertainty.DeterministicStatic;

    /// <summary>主尺寸：圆半径 / 月环外径 / 直线长度 / 扇形半径 / 击退距离。</summary>
    public float RadiusOrLengthYalms { get; set; }

    /// <summary>次尺寸：月环内径 / 矩形半宽 / 十字半宽。</summary>
    public float InnerRadiusOrHalfWidthYalms { get; set; }

    /// <summary>扇形半角（角度制，0–180）。</summary>
    public float HalfAngleDegrees { get; set; } = 45f;

    /// <summary>默认持续秒数（若无读条剩余时间时采用）。</summary>
    public float DurationSec { get; set; } = 4.0f;

    /// <summary>可选固定锚点坐标（如 StayAtPoint）。</summary>
    public Vec3Dto? AnchorPoint { get; set; }

    /// <summary>优先转火目标 DataId（仅 <see cref="MechanicOverrideKind.PriorityTarget"/> 有效）。</summary>
    public uint PriorityTargetDataId { get; set; }

    /// <summary>ASCII 备注。</summary>
    public string? Note { get; set; }

    /// <summary>按当前玩家职能、小队协同模式与入口模式判定规则是否命中。</summary>
    public bool Matches(JobRole? role, PartyPlayMode partyMode, DutyEntryMode entryMode)
    {
        if (!MatchesRole(role))
            return false;

        return ModeFilter switch
        {
            ManifestModeFilter.Any => true,
            ManifestModeFilter.NpcTrust => partyMode == PartyPlayMode.NpcTrustMode,
            ManifestModeFilter.HumanParty => partyMode == PartyPlayMode.HumanPartyMode,
            ManifestModeFilter.DutySupport => entryMode == DutyEntryMode.DutySupport,
            ManifestModeFilter.DutyFinder => entryMode == DutyEntryMode.DutyFinder,
            _ => true
        };
    }

    private bool MatchesRole(JobRole? role) => RoleFilter switch
    {
        ManifestRoleFilter.Any => true,
        ManifestRoleFilter.Tank => role == JobRole.Tank,
        ManifestRoleFilter.Healer => role == JobRole.Healer,
        ManifestRoleFilter.Melee => role == JobRole.MeleeDps,
        ManifestRoleFilter.Ranged => role == JobRole.RangedDps,
        ManifestRoleFilter.Caster => role == JobRole.MagicDps,
        ManifestRoleFilter.NonTank => role is not null && role != JobRole.Tank,
        ManifestRoleFilter.NonHealer => role is not null && role != JobRole.Healer,
        ManifestRoleFilter.Dps => role is JobRole.MeleeDps or JobRole.RangedDps or JobRole.MagicDps,
        _ => true
    };

    /// <summary>规范化规则字段。</summary>
    public void Normalize(int index)
    {
        Id = string.IsNullOrWhiteSpace(Id) ? $"rule-{index}" : Id.Trim();
        RadiusOrLengthYalms = float.IsFinite(RadiusOrLengthYalms) ? MathF.Max(0f, RadiusOrLengthYalms) : 0f;
        InnerRadiusOrHalfWidthYalms = float.IsFinite(InnerRadiusOrHalfWidthYalms) ? MathF.Max(0f, InnerRadiusOrHalfWidthYalms) : 0f;
        HalfAngleDegrees = float.IsFinite(HalfAngleDegrees) ? Math.Clamp(HalfAngleDegrees, 1f, 180f) : 45f;
        DurationSec = float.IsFinite(DurationSec) ? Math.Clamp(DurationSec, 0.2f, 30f) : 4.0f;
    }
}

/// <summary>
/// 1 Territory = 1 JSON 的副本拓扑清单与机制覆写集（三层正交配置之第 2 与第 3 层）。
/// 严禁在 JSON 内联 C# 源码；复杂机关统一通过 <see cref="ScriptPath"/> 引用独立 <c>.cs</c> 文件并经
/// <c>AEAssist4.Timeline.Scripting</c> 在进本前预编译加载。
/// </summary>
[Serializable]
public sealed class DungeonManifest
{
    /// <summary>当前副本清单 Schema 最新版本号（支持严格 N→N+1 单步迁移）。</summary>
    public const int CurrentSchemaVersion = 2;

    /// <summary>清单 Schema 版本号。</summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>副本所在地图 TerritoryId（全局唯一主键）。</summary>
    public uint TerritoryId { get; set; }

    /// <summary>副本对应的 ContentFinderCondition 行 ID。</summary>
    public uint ContentFinderConditionId { get; set; }

    /// <summary>ASCII 副本标识键（如 sastasha / worqor-zormor）。</summary>
    public string DutyKey { get; set; } = string.Empty;

    /// <summary>副本最低进入等级。</summary>
    public int MinLevel { get; set; } = 1;

    /// <summary>副本同步最高等级。</summary>
    public int MaxLevel { get; set; } = 100;

    /// <summary>是否支持亲信战友入口。</summary>
    public bool SupportsTrust { get; set; }

    /// <summary>是否支持剧情辅助器入口。</summary>
    public bool SupportsDutySupport { get; set; } = true;

    /// <summary>是否支持常规任务搜索器入口。</summary>
    public bool SupportsDutyFinder { get; set; } = true;

    /// <summary>
    /// 可选独立 C# 脚本相对路径（仅允许 <c>.cs</c> 相对文件路径，严禁写入内联源码）。
    /// </summary>
    public string? ScriptPath { get; set; }

    /// <summary>有序语义检查点序列。</summary>
    public List<DungeonCheckpoint> Checkpoints { get; set; } = [];

    /// <summary>强制加入自动避险的技能白名单（对应旧版 NeedAddDangerAreaList）。</summary>
    public List<uint> HazardWhitelistActionIds { get; set; } = [];

    /// <summary>忽略自动避险的技能黑名单（对应旧版 NeedIgnoreWhenAutoAddDangerArea）。</summary>
    public List<uint> HazardBlacklistActionIds { get; set; } = [];

    /// <summary>需要重点规避的怪物读条技能列表（对应旧版 MonsterSpellNeedAvoidList）。</summary>
    public List<uint> AvoidSpellActionIds { get; set; } = [];

    /// <summary>参数化机制覆写规则集（按职能/模式在单文件内过滤）。</summary>
    public List<MechanicOverrideRule> MechanicOverrides { get; set; } = [];

    /// <summary>检测 <see cref="ScriptPath"/> 是否包含违规内联 C# 代码或非法的路径特征。</summary>
    public bool HasDisallowedInlineScript() => IsDisallowedScriptPath(ScriptPath);

    /// <summary>校验独立脚本路径字符串是否合法（拒绝换行、代码片段与目录穿越）。</summary>
    public static bool IsDisallowedScriptPath(string? scriptPath)
    {
        if (string.IsNullOrWhiteSpace(scriptPath))
            return false;

        var trimmed = scriptPath.Trim();
        if (trimmed.Contains('\n') || trimmed.Contains('\r') || trimmed.Contains(';') || trimmed.Contains('{') || trimmed.Contains('}'))
            return true;

        if (trimmed.Contains("class ", StringComparison.Ordinal) || trimmed.Contains("using ", StringComparison.Ordinal))
            return true;

        if (Path.IsPathRooted(trimmed) || trimmed.Contains("..", StringComparison.Ordinal))
            return true;

        return !trimmed.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>规范化全部清单字段并去重技能黑白名单。</summary>
    public DungeonManifest Normalize()
    {
        DutyKey = string.IsNullOrWhiteSpace(DutyKey) ? $"territory-{TerritoryId}" : DutyKey.Trim();
        MinLevel = Math.Clamp(MinLevel, 1, 100);
        MaxLevel = Math.Clamp(MaxLevel, MinLevel, 100);

        Checkpoints ??= [];
        for (var i = Checkpoints.Count - 1; i >= 0; i--)
        {
            if (Checkpoints[i] is null)
                Checkpoints.RemoveAt(i);
            else
                Checkpoints[i].Normalize(i);
        }

        HazardWhitelistActionIds = DeduplicateNonZero(HazardWhitelistActionIds);
        HazardBlacklistActionIds = DeduplicateNonZero(HazardBlacklistActionIds);
        AvoidSpellActionIds = DeduplicateNonZero(AvoidSpellActionIds);

        MechanicOverrides ??= [];
        for (var i = MechanicOverrides.Count - 1; i >= 0; i--)
        {
            if (MechanicOverrides[i] is null)
                MechanicOverrides.RemoveAt(i);
            else
                MechanicOverrides[i].Normalize(i);
        }

        if (string.IsNullOrWhiteSpace(ScriptPath))
            ScriptPath = null;
        else
            ScriptPath = ScriptPath.Trim();

        return this;
    }

    private static List<uint> DeduplicateNonZero(List<uint>? source)
    {
        if (source is null || source.Count == 0)
            return [];

        var seen = new HashSet<uint>();
        var result = new List<uint>(source.Count);
        for (var i = 0; i < source.Count; i++)
        {
            var id = source[i];
            if (id != 0 && seen.Add(id))
                result.Add(id);
        }

        return result;
    }
}
