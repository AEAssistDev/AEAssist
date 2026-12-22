using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Trust;

/// <summary>
/// 内置绝本/高难攻略流派预设标识（零代码热切换）。
/// </summary>
public enum StrategyPresetKind : byte
{
    /// <summary>用户自定义 JSON 流派配置。</summary>
    Custom = 0,

    /// <summary>日服 Game8 主流攻略流派。</summary>
    Game8 = 1,

    /// <summary>国服莫古力（Moogle）主流攻略流派。</summary>
    Moogle = 2,

    /// <summary>国服野队一套（WildUnified）主流攻略流派。</summary>
    WildUnified = 3,

    /// <summary>欧美服 NA PF（Pastebin / Hector）主流攻略流派。</summary>
    NaPf = 4
}

/// <summary>
/// 光之暴走 / 拓扑换位交换对规约（声明式 JSON 条目）。
/// </summary>
[Serializable]
public sealed class StrategySwapPair
{
    /// <summary>适用拓扑形态标签（ASCII，如 <c>bowtie</c>、<c>hourglass</c>、<c>ring</c>、<c>ps_dup_east</c>）。</summary>
    public string TopologyTag { get; set; } = string.Empty;

    /// <summary>参与交换的首个槽位序号（0..7）。</summary>
    public int SlotIndexA { get; set; }

    /// <summary>参与交换的第二个槽位序号（0..7）。</summary>
    public int SlotIndexB { get; set; }

    /// <summary>深拷贝当前交换对。</summary>
    public StrategySwapPair Clone() => new()
    {
        TopologyTag = TopologyTag,
        SlotIndexA = SlotIndexA,
        SlotIndexB = SlotIndexB
    };
}

/// <summary>
/// 声明式 Y 字 / 回返锚点模板条目（JSON 可序列化）。
/// </summary>
[Serializable]
public sealed class StrategyAnchorPoint
{
    /// <summary>锚点模板标签（ASCII，如 <c>y_north</c>、<c>y_sw</c>、<c>y_se</c>）。</summary>
    public string Tag { get; set; } = string.Empty;

    /// <summary>相对场地中心的偏移坐标（X, Z，yalms）。</summary>
    public Vec2Dto OffsetXZ { get; set; } = new();

    /// <summary>优先分配给该锚点的职能位（可选）。</summary>
    public PartyPosition PreferredPosition { get; set; } = PartyPosition.None;

    /// <summary>在该锚点推荐锁定的朝向弧度。</summary>
    public float FacingRadians { get; set; }

    /// <summary>深拷贝当前锚点模板。</summary>
    public StrategyAnchorPoint Clone() => new()
    {
        Tag = Tag,
        OffsetXZ = OffsetXZ is null ? new Vec2Dto() : new Vec2Dto { X = OffsetXZ.X, Z = OffsetXZ.Z },
        PreferredPosition = PreferredPosition,
        FacingRadians = FacingRadians
    };
}

/// <summary>
/// 流派附带的疾跑预留窗口声明 DTO（可导出为 <see cref="SprintWindowHint"/> 或 <see cref="SprintWindowDeclaration"/>）。
/// </summary>
[Serializable]
public sealed class StrategySprintWindowDto
{
    /// <summary>关联阶段 ID（可选 ASCII 标识）。</summary>
    public string? PhaseId { get; set; }

    /// <summary>疾跑标签（如 <c>sprint_required</c>、<c>mandatory_sprint</c>）。</summary>
    public string Tag { get; set; } = TimelineSprintReservationAdvisor.MandatorySprintTag;

    /// <summary>窗口起始时间偏移（秒）。</summary>
    public float WindowStartSec { get; set; }

    /// <summary>窗口结束时间偏移（秒）。</summary>
    public float WindowEndSec { get; set; }

    /// <summary>是否为硬性强制疾跑窗。</summary>
    public bool IsMandatory { get; set; } = true;

    /// <summary>转换为时间轴预留提示。</summary>
    public SprintWindowHint ToSprintWindowHint() =>
        new(
            string.IsNullOrWhiteSpace(PhaseId) ? null : PhaseId.Trim(),
            (long)MathF.Round(MathF.Max(0f, WindowStartSec) * 1000f),
            string.IsNullOrWhiteSpace(Tag) ? TimelineSprintReservationAdvisor.MandatorySprintTag : Tag.Trim(),
            IsMandatory);

    /// <summary>转换为 8 类原语中的 <see cref="SprintWindowDeclaration"/>。</summary>
    public SprintWindowDeclaration ToDeclaration(uint ruleId, byte stageIndex = 0) => new()
    {
        RuleId = ruleId,
        StageIndex = stageIndex,
        PhaseId = string.IsNullOrWhiteSpace(PhaseId) ? null : PhaseId.Trim(),
        Tag = string.IsNullOrWhiteSpace(Tag) ? TimelineSprintReservationAdvisor.MandatorySprintTag : Tag.Trim(),
        Priority = IsMandatory ? SprintDirectivePriority.MandatoryHard : SprintDirectivePriority.ContingencySafety,
        WindowStartSec = MathF.Max(0f, WindowStartSec),
        WindowEndSec = MathF.Max(WindowStartSec, WindowEndSec),
        DeadlineSec = MathF.Max(WindowStartSec, WindowEndSec),
        IsMandatory = IsMandatory
    };

    /// <summary>深拷贝当前疾跑窗口 DTO。</summary>
    public StrategySprintWindowDto Clone() => new()
    {
        PhaseId = PhaseId,
        Tag = Tag,
        WindowStartSec = WindowStartSec,
        WindowEndSec = WindowEndSec,
        IsMandatory = IsMandatory
    };
}

/// <summary>
/// 攻略流派 JSON 校验结果（值类型）。
/// </summary>
public readonly record struct StrategyProfileValidationResult(bool IsValid, string? ErrorMessage);

/// <summary>
/// 声明式攻略流派 JSON 模型（领域无关，零代码热切换攻略流派）。
/// 抽离 8 人 <c>RoleRank</c> 优先级序列、顺逆时针旋转偏好、PlayStation/光暴交换表、Y 字锚点模板与疾跑预留标签；
/// 规范化后预烘焙定长查找数组，供 Layer 1 / Layer 2 热路径以 O(1) 零堆分配读取。
/// </summary>
[Serializable]
public sealed class StrategyProfile
{
    /// <summary>当前支持的策略配置 Schema 版本号。</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>标准 8 人小队职能总数。</summary>
    public const int StandardPartySize = 8;

    /// <summary>非对称 RoleRank 最高优先级（Rank 0）的让位驻留确认阈值（秒）。</summary>
    public const float HighPriorityYieldDwellSec = 0.75f;

    /// <summary>非对称 RoleRank 最低优先级（Rank 7）的让位驻留确认阈值（秒）。</summary>
    public const float LowPriorityYieldDwellSec = 0.45f;

    /// <summary>默认无职能位时的基线让位驻留确认阈值（秒）。</summary>
    public const float DefaultYieldDwellSec = 0.55f;

    // 预烘焙定长 O(1) 查找表（热路径严格 0 B 分配）。
    private readonly int[] _rankByPosition = new int[9];
    private readonly int[] _symbolOrderByEnum = new int[5];
    private bool _tablesBaked;

    /// <summary>配置 Schema 版本号（固定为 1）。</summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>流派稳定 ASCII 标识符（如 <c>game8</c>、<c>moogle</c>、<c>wild-unified</c>、<c>na-pf</c>）。</summary>
    public string ProfileId { get; set; } = "game8";

    /// <summary>流派展示代号（纯 ASCII，符合 AEAS0001）。</summary>
    public string DisplayCode { get; set; } = "Game8";

    /// <summary>所属内置预设枚举。</summary>
    public StrategyPresetKind PresetKind { get; set; } = StrategyPresetKind.Game8;

    /// <summary>8 人 <c>RoleRank</c> 优先级序列（索引 0 为最高优先级，索引 7 为最低优先级，必须精确覆盖 MT..D4 全部 8 位）。</summary>
    public List<PartyPosition> RolePriorityOrder { get; set; } =
    [
        PartyPosition.H1,
        PartyPosition.MT,
        PartyPosition.ST,
        PartyPosition.D1,
        PartyPosition.D2,
        PartyPosition.D3,
        PartyPosition.D4,
        PartyPosition.H2
    ];

    /// <summary>旋转/绕场机制是否偏好顺时针（true = 顺时针，false = 逆时针）。</summary>
    public bool PreferClockwise { get; set; } = true;

    /// <summary>场地基准北向偏转角（弧度，默认 0 表示正北基准）。</summary>
    public float ArenaNorthReferenceRad { get; set; }

    /// <summary>PlayStation 4 组符号排序表（必须精确包含 Circle/Cross/Triangle/Square 各 1 次）。</summary>
    public List<PairSymbol> PlayStationOrder { get; set; } =
    [
        PairSymbol.Circle,
        PairSymbol.Triangle,
        PairSymbol.Square,
        PairSymbol.Cross
    ];

    /// <summary>PlayStation 右侧/东侧半场是否采用逆序排列（如 Remote/Mid 不同流派对东侧的倒序习惯）。</summary>
    public bool PlayStationRightSideReverse { get; set; }

    /// <summary>PlayStation / 光之暴走等拓扑换位交换对表。</summary>
    public List<StrategySwapPair> SwapTable { get; set; } = [];

    /// <summary>Y 字回返锚点模板序列（供 <see cref="TemporalAnchorConstraint"/> 零硬编码查询）。</summary>
    public List<StrategyAnchorPoint> YAnchorTemplates { get; set; } = [];

    /// <summary>疾跑跨阶段预留标签清单（与 <see cref="TimelineSprintReservationAdvisor"/> 协同）。</summary>
    public List<string> SprintReservationTags { get; set; } =
    [
        TimelineSprintReservationAdvisor.SprintRequiredTag,
        TimelineSprintReservationAdvisor.MandatorySprintTag
    ];

    /// <summary>流派附带的声明式疾跑预留窗口列表。</summary>
    public List<StrategySprintWindowDto> SprintWindows { get; set; } = [];

    /// <summary>规范化字段并烘焙 O(1) 零分配查找表。</summary>
    public StrategyProfile Normalize()
    {
        SchemaVersion = SchemaVersion <= 0 ? CurrentSchemaVersion : SchemaVersion;
        ProfileId = string.IsNullOrWhiteSpace(ProfileId) ? "custom" : ProfileId.Trim();
        DisplayCode = string.IsNullOrWhiteSpace(DisplayCode) ? ProfileId : DisplayCode.Trim();
        RolePriorityOrder ??= [];
        PlayStationOrder ??= [];
        SwapTable ??= [];
        YAnchorTemplates ??= [];
        SprintReservationTags ??= [];
        SprintWindows ??= [];

        BakeLookupTables();
        return this;
    }

    /// <summary>校验配置合法性（检查 8 职能完备唯一性、4 符号完备唯一性、交换索引界限与版本号）。</summary>
    public StrategyProfileValidationResult Validate()
    {
        if (SchemaVersion != CurrentSchemaVersion)
            return new StrategyProfileValidationResult(false, $"Unsupported StrategyProfile schemaVersion: {SchemaVersion}.");

        if (string.IsNullOrWhiteSpace(ProfileId))
            return new StrategyProfileValidationResult(false, "ProfileId is required.");

        if (RolePriorityOrder is null || RolePriorityOrder.Count != StandardPartySize)
            return new StrategyProfileValidationResult(false, "RolePriorityOrder must contain exactly 8 unique PartyPosition entries.");

        var roleMask = 0;
        for (var i = 0; i < RolePriorityOrder.Count; i++)
        {
            var pos = RolePriorityOrder[i];
            if (pos is < PartyPosition.MT or > PartyPosition.D4)
                return new StrategyProfileValidationResult(false, $"Invalid PartyPosition '{pos}' in RolePriorityOrder.");

            var bit = 1 << ((int)pos - 1);
            if ((roleMask & bit) != 0)
                return new StrategyProfileValidationResult(false, $"Duplicate PartyPosition '{pos}' in RolePriorityOrder.");

            roleMask |= bit;
        }

        if (roleMask != 0xFF)
            return new StrategyProfileValidationResult(false, "RolePriorityOrder must cover all 8 positions MT..D4.");

        if (PlayStationOrder is null || PlayStationOrder.Count != 4)
            return new StrategyProfileValidationResult(false, "PlayStationOrder must contain exactly 4 unique PairSymbol entries.");

        var symbolMask = 0;
        for (var i = 0; i < PlayStationOrder.Count; i++)
        {
            var sym = PlayStationOrder[i];
            if (sym is < PairSymbol.Circle or > PairSymbol.Square)
                return new StrategyProfileValidationResult(false, $"Invalid PairSymbol '{sym}' in PlayStationOrder.");

            var bit = 1 << ((int)sym - 1);
            if ((symbolMask & bit) != 0)
                return new StrategyProfileValidationResult(false, $"Duplicate PairSymbol '{sym}' in PlayStationOrder.");

            symbolMask |= bit;
        }

        if (SwapTable is not null)
        {
            for (var i = 0; i < SwapTable.Count; i++)
            {
                var pair = SwapTable[i];
                if (pair is null)
                    return new StrategyProfileValidationResult(false, "SwapTable contains a null entry.");
                if ((uint)pair.SlotIndexA >= StandardPartySize || (uint)pair.SlotIndexB >= StandardPartySize)
                    return new StrategyProfileValidationResult(false, $"SwapTable index out of range [0..7] at entry {i}.");
            }
        }

        return new StrategyProfileValidationResult(true, null);
    }

    /// <summary>
    /// 查询指定职能位的 <c>RoleRank</c>（0 = 最高优先级，7 = 最低优先级；未指定职能位返回 4，热路径 0 B 分配）。
    /// </summary>
    public int GetRoleRank(PartyPosition position)
    {
        if (!_tablesBaked)
            BakeLookupTables();

        var idx = (int)position;
        if ((uint)idx < (uint)_rankByPosition.Length && _rankByPosition[idx] >= 0)
            return _rankByPosition[idx];

        return 4;
    }

    /// <summary>
    /// 按非对称 <c>RoleRank</c> 计算被动补位期的让位连续驻留确认阈值（高优 Rank 0 = 0.75s → 低优 Rank 7 = 0.45s，热路径 0 B 分配）。
    /// 数学保证双客户端同跑时低优先级一方先让位并施放 1.5s Tabu 锁，实现 1 步收敛 0 震荡。
    /// </summary>
    public float GetAsymmetricYieldDwellSec(PartyPosition position)
    {
        if (position == PartyPosition.None)
            return DefaultYieldDwellSec;

        var rank = Math.Clamp(GetRoleRank(position), 0, StandardPartySize - 1);
        var ratio = rank / (float)(StandardPartySize - 1);
        return HighPriorityYieldDwellSec - (ratio * (HighPriorityYieldDwellSec - LowPriorityYieldDwellSec));
    }

    /// <summary>查询 PlayStation 符号在当前流派中的排位序号（0..3，无符号返回 -1，热路径 0 B 分配）。</summary>
    public int GetPlayStationSymbolOrder(PairSymbol symbol)
    {
        if (!_tablesBaked)
            BakeLookupTables();

        var idx = (int)symbol;
        return (uint)idx < (uint)_symbolOrderByEnum.Length ? _symbolOrderByEnum[idx] : -1;
    }

    /// <summary>按模板索引查询 Y 字回返锚点偏移坐标与推荐朝向（热路径 0 B 分配）。</summary>
    public bool TryGetYAnchor(int templateIndex, Vector2 arenaCenterXZ, out Vector2 worldAnchorXZ, out float facingRad)
    {
        if (YAnchorTemplates is not null && (uint)templateIndex < (uint)YAnchorTemplates.Count)
        {
            var item = YAnchorTemplates[templateIndex];
            if (item is not null)
            {
                var offset = item.OffsetXZ is not null ? item.OffsetXZ.ToVector2() : Vector2.Zero;
                worldAnchorXZ = arenaCenterXZ + RotateOffset(offset, ArenaNorthReferenceRad, PreferClockwise);
                facingRad = item.FacingRadians + ArenaNorthReferenceRad;
                return true;
            }
        }

        worldAnchorXZ = arenaCenterXZ;
        facingRad = 0f;
        return false;
    }

    /// <summary>判断给定标签是否匹配当前流派的疾跑预留标签集（热路径 0 B 分配）。</summary>
    public bool MatchesSprintReservationTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return false;

        if (TimelineSprintReservationAdvisor.IsMandatorySprintTag(tag))
            return true;

        if (SprintReservationTags is null)
            return false;

        for (var i = 0; i < SprintReservationTags.Count; i++)
        {
            if (string.Equals(SprintReservationTags[i], tag, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>按当前流派的顺/逆时针与基准北向偏好变换相对场地中心的坐标。</summary>
    public Vector2 ApplyStrategyTransform(Vector2 pointXZ, Vector2 arenaCenterXZ, float extraRotationRad = 0f)
    {
        var rel = pointXZ - arenaCenterXZ;
        rel = RotateOffset(rel, ArenaNorthReferenceRad + extraRotationRad, PreferClockwise);
        return arenaCenterXZ + rel;
    }

    /// <summary>深拷贝当前流派配置（用于防外部篡改内置预设）。</summary>
    public StrategyProfile Clone()
    {
        var copy = new StrategyProfile
        {
            SchemaVersion = SchemaVersion,
            ProfileId = ProfileId,
            DisplayCode = DisplayCode,
            PresetKind = PresetKind,
            RolePriorityOrder = RolePriorityOrder is null ? [] : new List<PartyPosition>(RolePriorityOrder),
            PreferClockwise = PreferClockwise,
            ArenaNorthReferenceRad = ArenaNorthReferenceRad,
            PlayStationOrder = PlayStationOrder is null ? [] : new List<PairSymbol>(PlayStationOrder),
            PlayStationRightSideReverse = PlayStationRightSideReverse,
            SwapTable = SwapTable is null ? [] : SwapTable.ConvertAll(static p => p.Clone()),
            YAnchorTemplates = YAnchorTemplates is null ? [] : YAnchorTemplates.ConvertAll(static a => a.Clone()),
            SprintReservationTags = SprintReservationTags is null ? [] : new List<string>(SprintReservationTags),
            SprintWindows = SprintWindows is null ? [] : SprintWindows.ConvertAll(static w => w.Clone())
        };
        return copy.Normalize();
    }

    /// <summary>创建内置预设之一（<c>Game8</c> / <c>Moogle</c> / <c>WildUnified</c> / <c>NaPf</c>）。</summary>
    public static StrategyProfile CreatePreset(StrategyPresetKind preset) => preset switch
    {
        StrategyPresetKind.Game8 => CreateGame8Preset(),
        StrategyPresetKind.Moogle => CreateMooglePreset(),
        StrategyPresetKind.WildUnified => CreateWildUnifiedPreset(),
        StrategyPresetKind.NaPf => CreateNaPfPreset(),
        _ => CreateGame8Preset()
    };

    private static StrategyProfile CreateGame8Preset() => new StrategyProfile
    {
        SchemaVersion = CurrentSchemaVersion,
        ProfileId = "game8",
        DisplayCode = "Game8",
        PresetKind = StrategyPresetKind.Game8,
        RolePriorityOrder =
        [
            PartyPosition.H1, PartyPosition.MT, PartyPosition.ST, PartyPosition.D1,
            PartyPosition.D2, PartyPosition.D3, PartyPosition.D4, PartyPosition.H2
        ],
        PreferClockwise = true,
        ArenaNorthReferenceRad = 0f,
        PlayStationOrder = [PairSymbol.Circle, PairSymbol.Triangle, PairSymbol.Square, PairSymbol.Cross],
        PlayStationRightSideReverse = false,
        SwapTable =
        [
            new StrategySwapPair { TopologyTag = "bowtie", SlotIndexA = 0, SlotIndexB = 3 },
            new StrategySwapPair { TopologyTag = "hourglass", SlotIndexA = 1, SlotIndexB = 2 },
            new StrategySwapPair { TopologyTag = "ps_dup_west", SlotIndexA = 0, SlotIndexB = 1 }
        ],
        YAnchorTemplates =
        [
            new StrategyAnchorPoint { Tag = "y_north", OffsetXZ = new Vec2Dto { X = 0f, Z = -6.5f }, PreferredPosition = PartyPosition.MT, FacingRadians = 0f },
            new StrategyAnchorPoint { Tag = "y_sw", OffsetXZ = new Vec2Dto { X = -5.6f, Z = 4.2f }, PreferredPosition = PartyPosition.H1, FacingRadians = -2.2f },
            new StrategyAnchorPoint { Tag = "y_se", OffsetXZ = new Vec2Dto { X = 5.6f, Z = 4.2f }, PreferredPosition = PartyPosition.H2, FacingRadians = 2.2f }
        ],
        SprintReservationTags =
        [
            TimelineSprintReservationAdvisor.SprintRequiredTag,
            TimelineSprintReservationAdvisor.MandatorySprintTag,
            "game8_ct_sprint",
            "game8_panto_sprint"
        ]
    }.Normalize();

    private static StrategyProfile CreateMooglePreset() => new StrategyProfile
    {
        SchemaVersion = CurrentSchemaVersion,
        ProfileId = "moogle",
        DisplayCode = "Moogle",
        PresetKind = StrategyPresetKind.Moogle,
        RolePriorityOrder =
        [
            PartyPosition.MT, PartyPosition.ST, PartyPosition.H1, PartyPosition.H2,
            PartyPosition.D1, PartyPosition.D2, PartyPosition.D3, PartyPosition.D4
        ],
        PreferClockwise = true,
        ArenaNorthReferenceRad = 0f,
        PlayStationOrder = [PairSymbol.Circle, PairSymbol.Cross, PairSymbol.Triangle, PairSymbol.Square],
        PlayStationRightSideReverse = true,
        SwapTable =
        [
            new StrategySwapPair { TopologyTag = "bowtie", SlotIndexA = 0, SlotIndexB = 4 },
            new StrategySwapPair { TopologyTag = "hourglass", SlotIndexA = 1, SlotIndexB = 5 },
            new StrategySwapPair { TopologyTag = "ps_dup_east", SlotIndexA = 4, SlotIndexB = 5 }
        ],
        YAnchorTemplates =
        [
            new StrategyAnchorPoint { Tag = "y_north", OffsetXZ = new Vec2Dto { X = 0f, Z = -7.0f }, PreferredPosition = PartyPosition.MT, FacingRadians = 0f },
            new StrategyAnchorPoint { Tag = "y_sw", OffsetXZ = new Vec2Dto { X = -6.0f, Z = 4.5f }, PreferredPosition = PartyPosition.D1, FacingRadians = -2.1f },
            new StrategyAnchorPoint { Tag = "y_se", OffsetXZ = new Vec2Dto { X = 6.0f, Z = 4.5f }, PreferredPosition = PartyPosition.D2, FacingRadians = 2.1f }
        ],
        SprintReservationTags =
        [
            TimelineSprintReservationAdvisor.SprintRequiredTag,
            TimelineSprintReservationAdvisor.MandatorySprintTag,
            "moogle_ct_sprint",
            "moogle_panto_sprint"
        ]
    }.Normalize();

    private static StrategyProfile CreateWildUnifiedPreset() => new StrategyProfile
    {
        SchemaVersion = CurrentSchemaVersion,
        ProfileId = "wild-unified",
        DisplayCode = "WildUnified",
        PresetKind = StrategyPresetKind.WildUnified,
        RolePriorityOrder =
        [
            PartyPosition.MT, PartyPosition.H1, PartyPosition.D1, PartyPosition.D3,
            PartyPosition.ST, PartyPosition.H2, PartyPosition.D2, PartyPosition.D4
        ],
        PreferClockwise = true,
        ArenaNorthReferenceRad = 0f,
        PlayStationOrder = [PairSymbol.Circle, PairSymbol.Cross, PairSymbol.Square, PairSymbol.Triangle],
        PlayStationRightSideReverse = false,
        SwapTable =
        [
            new StrategySwapPair { TopologyTag = "bowtie", SlotIndexA = 2, SlotIndexB = 5 },
            new StrategySwapPair { TopologyTag = "hourglass", SlotIndexA = 0, SlotIndexB = 3 },
            new StrategySwapPair { TopologyTag = "ps_dup_east", SlotIndexA = 5, SlotIndexB = 6 }
        ],
        YAnchorTemplates =
        [
            new StrategyAnchorPoint { Tag = "y_north", OffsetXZ = new Vec2Dto { X = 0f, Z = -6.0f }, PreferredPosition = PartyPosition.MT, FacingRadians = 0f },
            new StrategyAnchorPoint { Tag = "y_sw", OffsetXZ = new Vec2Dto { X = -5.2f, Z = 3.8f }, PreferredPosition = PartyPosition.H1, FacingRadians = -2.25f },
            new StrategyAnchorPoint { Tag = "y_se", OffsetXZ = new Vec2Dto { X = 5.2f, Z = 3.8f }, PreferredPosition = PartyPosition.H2, FacingRadians = 2.25f }
        ],
        SprintReservationTags =
        [
            TimelineSprintReservationAdvisor.SprintRequiredTag,
            TimelineSprintReservationAdvisor.MandatorySprintTag,
            "wild_ct_sprint",
            "wild_panto_sprint"
        ]
    }.Normalize();

    private static StrategyProfile CreateNaPfPreset() => new StrategyProfile
    {
        SchemaVersion = CurrentSchemaVersion,
        ProfileId = "na-pf",
        DisplayCode = "NaPf",
        PresetKind = StrategyPresetKind.NaPf,
        RolePriorityOrder =
        [
            PartyPosition.H1, PartyPosition.H2, PartyPosition.MT, PartyPosition.ST,
            PartyPosition.D1, PartyPosition.D2, PartyPosition.D3, PartyPosition.D4
        ],
        PreferClockwise = false,
        ArenaNorthReferenceRad = 0f,
        PlayStationOrder = [PairSymbol.Cross, PairSymbol.Square, PairSymbol.Circle, PairSymbol.Triangle],
        PlayStationRightSideReverse = true,
        SwapTable =
        [
            new StrategySwapPair { TopologyTag = "bowtie", SlotIndexA = 1, SlotIndexB = 4 },
            new StrategySwapPair { TopologyTag = "hourglass", SlotIndexA = 2, SlotIndexB = 5 },
            new StrategySwapPair { TopologyTag = "ps_dup_west", SlotIndexA = 1, SlotIndexB = 2 }
        ],
        YAnchorTemplates =
        [
            new StrategyAnchorPoint { Tag = "y_north", OffsetXZ = new Vec2Dto { X = 0f, Z = -7.5f }, PreferredPosition = PartyPosition.H1, FacingRadians = 0f },
            new StrategyAnchorPoint { Tag = "y_sw", OffsetXZ = new Vec2Dto { X = -6.5f, Z = 4.0f }, PreferredPosition = PartyPosition.MT, FacingRadians = -2.15f },
            new StrategyAnchorPoint { Tag = "y_se", OffsetXZ = new Vec2Dto { X = 6.5f, Z = 4.0f }, PreferredPosition = PartyPosition.ST, FacingRadians = 2.15f }
        ],
        SprintReservationTags =
        [
            TimelineSprintReservationAdvisor.SprintRequiredTag,
            TimelineSprintReservationAdvisor.MandatorySprintTag,
            "napf_ct_sprint",
            "napf_panto_sprint"
        ]
    }.Normalize();

    private void BakeLookupTables()
    {
        Array.Fill(_rankByPosition, -1);
        if (RolePriorityOrder is not null)
        {
            for (var i = 0; i < RolePriorityOrder.Count && i < StandardPartySize; i++)
            {
                var idx = (int)RolePriorityOrder[i];
                if ((uint)idx < (uint)_rankByPosition.Length && _rankByPosition[idx] < 0)
                    _rankByPosition[idx] = i;
            }
        }

        Array.Fill(_symbolOrderByEnum, -1);
        if (PlayStationOrder is not null)
        {
            for (var i = 0; i < PlayStationOrder.Count && i < 4; i++)
            {
                var idx = (int)PlayStationOrder[i];
                if ((uint)idx < (uint)_symbolOrderByEnum.Length && _symbolOrderByEnum[idx] < 0)
                    _symbolOrderByEnum[idx] = i;
            }
        }

        _tablesBaked = true;
    }

    private static Vector2 RotateOffset(Vector2 offset, float angleRad, bool clockwise)
    {
        var mirrored = clockwise ? offset : new Vector2(-offset.X, offset.Y);
        if (MathF.Abs(angleRad) <= 1e-5f)
            return mirrored;

        var cos = MathF.Cos(angleRad);
        var sin = MathF.Sin(angleRad);
        return new Vector2((mirrored.X * cos) - (mirrored.Y * sin), (mirrored.X * sin) + (mirrored.Y * cos));
    }
}

/// <summary>
/// 攻略流派 JSON 序列化器、校验加载器与零代码热切换目录。
/// 内置 4 套主流流派预设（<c>Game8</c> / <c>Moogle</c> / <c>WildUnified</c> / <c>NaPf</c>），支持运行期原子切换与自定义 JSON 加载。
/// </summary>
public sealed class StrategyProfileCatalog
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private readonly Dictionary<string, StrategyProfile> _profiles = new(StringComparer.OrdinalIgnoreCase);
    private StrategyProfile _activeProfile;
    private int _profileVersion = 1;

    /// <summary>构造攻略流派目录并预载 4 套内置预设（默认激活 <see cref="StrategyPresetKind.Game8"/>）。</summary>
    public StrategyProfileCatalog(StrategyPresetKind defaultPreset = StrategyPresetKind.Game8)
    {
        RegisterBuiltIn(StrategyPresetKind.Game8);
        RegisterBuiltIn(StrategyPresetKind.Moogle);
        RegisterBuiltIn(StrategyPresetKind.WildUnified);
        RegisterBuiltIn(StrategyPresetKind.NaPf);
        _activeProfile = StrategyProfile.CreatePreset(defaultPreset);
        _profiles[_activeProfile.ProfileId] = _activeProfile;
    }

    /// <summary>当前激活的攻略流派配置（热路径可直接读取）。</summary>
    public StrategyProfile ActiveProfile => _activeProfile;

    /// <summary>当前流派切换版本号（每次热切换严格单调递增，供下游触发重算）。</summary>
    public int ProfileVersion => _profileVersion;

    /// <summary>当前目录中已注册的流派数量。</summary>
    public int Count => _profiles.Count;

    /// <summary>将流派配置序列化为标准 JSON 文本。</summary>
    public static string SerializeToJson(StrategyProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return JsonSerializer.Serialize(profile, SerializerOptions);
    }

    /// <summary>解析并校验流派 JSON 文本（不抛异常版本）。</summary>
    public static bool TryDeserializeAndValidate(
        string json,
        out StrategyProfile? profile,
        out string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            profile = null;
            errorMessage = "StrategyProfile JSON is empty.";
            return false;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<StrategyProfile>(json, SerializerOptions);
            if (parsed is null)
            {
                profile = null;
                errorMessage = "StrategyProfile JSON deserialized to null.";
                return false;
            }

            parsed.Normalize();
            var validation = parsed.Validate();
            if (!validation.IsValid)
            {
                profile = null;
                errorMessage = validation.ErrorMessage;
                return false;
            }

            profile = parsed;
            errorMessage = null;
            return true;
        }
        catch (JsonException ex)
        {
            profile = null;
            errorMessage = ex.Message;
            return false;
        }
    }

    /// <summary>按内置预设枚举执行零代码热切换。</summary>
    public StrategyProfile SelectPreset(StrategyPresetKind preset)
    {
        var profile = StrategyProfile.CreatePreset(preset);
        _profiles[profile.ProfileId] = profile;
        _activeProfile = profile;
        _profileVersion++;
        return profile;
    }

    /// <summary>按已注册的 <c>ProfileId</c> 执行零代码热切换。</summary>
    public bool TrySelectById(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId) || !_profiles.TryGetValue(profileId.Trim(), out var found))
            return false;

        _activeProfile = found;
        _profileVersion++;
        return true;
    }

    /// <summary>注册或覆盖一份已校验的流派配置，并可选立即切换为激活流派。</summary>
    public StrategyProfileValidationResult RegisterOrUpdate(StrategyProfile profile, bool activate = false)
    {
        if (profile is null)
            return new StrategyProfileValidationResult(false, "StrategyProfile cannot be null.");

        var copy = profile.Clone();
        var validation = copy.Validate();
        if (!validation.IsValid)
            return validation;

        _profiles[copy.ProfileId] = copy;
        if (activate)
        {
            _activeProfile = copy;
            _profileVersion++;
        }

        return validation;
    }

    /// <summary>从 JSON 文本热加载、校验并立即切换激活流派（失败时保留原激活流派不变）。</summary>
    public StrategyProfileValidationResult TryHotSwitchFromJson(string json)
    {
        if (!TryDeserializeAndValidate(json, out var parsed, out var error) || parsed is null)
            return new StrategyProfileValidationResult(false, error);

        _profiles[parsed.ProfileId] = parsed;
        _activeProfile = parsed;
        _profileVersion++;
        return new StrategyProfileValidationResult(true, null);
    }

    /// <summary>按标识查询已注册的流派配置。</summary>
    public bool TryGetProfile(string profileId, out StrategyProfile profile) =>
        _profiles.TryGetValue(profileId, out profile!);

    private void RegisterBuiltIn(StrategyPresetKind preset)
    {
        var profile = StrategyProfile.CreatePreset(preset);
        _profiles[profile.ProfileId] = profile;
    }
}
