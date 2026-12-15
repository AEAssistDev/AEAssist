namespace AEAssist4.Timeline.Validator.Generation.Encounter;

/// <summary>玩家防御/功能性技能分类（用于 4 信号机制蒸馏与缓存过滤）。</summary>
public enum DefensiveActionCategory : byte
{
    /// <summary>防击退技能（仅限亲疏自行 7548 与沉稳咏唱 7559）。</summary>
    AntiKnockback = 0,

    /// <summary>换坦挑衅/退避主信号（挑衅 7533、退避 7537）。</summary>
    TankSwap = 1,

    /// <summary>坦克盾姿切换（仅作为换坦的次级佐证，不可独立触发）。</summary>
    TankStance = 2,

    /// <summary>团队减伤技能（含职能减、远敏团减、法系/近战团减、坦克团减、治疗团减与坦克 LB1–LB3）。</summary>
    PartyMitigation = 3,

    /// <summary>坦克单体减伤及治疗单保技能。</summary>
    TankPersonalMitigation = 4,
}

/// <summary>防御/功能性技能目录条目。</summary>
public sealed record DefensiveActionInfo(
    uint ActionId,
    string Name,
    DefensiveActionCategory Category,
    long DurationMs);

/// <summary>
/// 玩家防御、换坦与防击退技能静态目录：
/// 用于 FFLogs v2 <c>Friendlies/Casts</c> 采样白名单与事件 4 信号机制蒸馏。
/// 严禁收录任何爆发/输出技能（如 7389 原初的解放）。
/// </summary>
public static class DefensiveActionCatalog
{
    /// <summary>防击退响应检测前向容差（技能命中后至多延迟 300ms 记录）。</summary>
    public const long AntiKnockbackWindowBeforeMs = 300;

    /// <summary>防击退响应检测后向容差（覆盖 6000ms 持续时间 + 200ms 判定容差）。</summary>
    public const long AntiKnockbackWindowAfterMs = 6_200;

    /// <summary>换坦双向检测前向窗口（命中前 4500ms 读条期间）。</summary>
    public const long TankSwapWindowBeforeMs = 4_500;

    /// <summary>换坦双向检测后向窗口（命中后 8500ms 换坦操作）。</summary>
    public const long TankSwapWindowAfterMs = 8_500;

    /// <summary>盾姿切换作为换坦次级佐证的最小开场时间偏移（过滤开场 5s 内开盾）。</summary>
    public const long TankStanceMinOffsetMs = 5_000;

    private static readonly Dictionary<uint, DefensiveActionInfo> Actions = BuildCatalog();

    private static Dictionary<uint, DefensiveActionInfo> BuildCatalog()
    {
        var entries = new DefensiveActionInfo[]
        {
            // 防击退（仅 7548 亲疏自行 与 7559 沉稳咏唱；绝不收录 7389 原初的解放等输出技能）
            new(7548, "Arm's Length", DefensiveActionCategory.AntiKnockback, 6_000),
            new(7559, "Surecast", DefensiveActionCategory.AntiKnockback, 6_000),

            // 换坦主信号
            new(7533, "Provoke", DefensiveActionCategory.TankSwap, 0),
            new(7537, "Shirk", DefensiveActionCategory.TankSwap, 0),

            // 坦克盾姿切换（仅作开场 5s 后次级佐证）
            new(28, "Iron Will", DefensiveActionCategory.TankStance, 0),
            new(48, "Defiance", DefensiveActionCategory.TankStance, 0),
            new(3629, "Grit", DefensiveActionCategory.TankStance, 0),
            new(16142, "Royal Guard", DefensiveActionCategory.TankStance, 0),
            new(32065, "Release Iron Will", DefensiveActionCategory.TankStance, 0),
            new(32066, "Release Defiance", DefensiveActionCategory.TankStance, 0),
            new(32067, "Release Grit", DefensiveActionCategory.TankStance, 0),
            new(32068, "Release Royal Guard", DefensiveActionCategory.TankStance, 0),

            // 团队减伤：职能通用
            new(7535, "Reprisal", DefensiveActionCategory.PartyMitigation, 15_000),
            new(7549, "Feint", DefensiveActionCategory.PartyMitigation, 15_000),
            new(7560, "Addle", DefensiveActionCategory.PartyMitigation, 15_000),

            // 团队减伤：远敏
            new(7405, "Troubadour", DefensiveActionCategory.PartyMitigation, 15_000),
            new(16889, "Tactician", DefensiveActionCategory.PartyMitigation, 15_000),
            new(16012, "Shield Samba", DefensiveActionCategory.PartyMitigation, 15_000),

            // 团队减伤：DPS
            new(25857, "Magick Barrier", DefensiveActionCategory.PartyMitigation, 10_000),
            new(65, "Mantra", DefensiveActionCategory.PartyMitigation, 15_000),

            // 团队减伤：坦克群体
            new(3540, "Divine Veil", DefensiveActionCategory.PartyMitigation, 30_000),
            new(7385, "Passage of Arms", DefensiveActionCategory.PartyMitigation, 8_000),
            new(7388, "Shake It Off", DefensiveActionCategory.PartyMitigation, 30_000),
            new(16471, "Dark Missionary", DefensiveActionCategory.PartyMitigation, 15_000),
            new(16160, "Heart of Light", DefensiveActionCategory.PartyMitigation, 15_000),

            // 团队减伤：治疗群体
            new(16536, "Temperance", DefensiveActionCategory.PartyMitigation, 20_000),
            new(25862, "Liturgy of the Bell", DefensiveActionCategory.PartyMitigation, 20_000),
            new(7433, "Plenary Indulgence", DefensiveActionCategory.PartyMitigation, 10_000),
            new(188, "Sacred Soil", DefensiveActionCategory.PartyMitigation, 15_000),
            new(16538, "Fey Illumination", DefensiveActionCategory.PartyMitigation, 20_000),
            new(25868, "Expedient", DefensiveActionCategory.PartyMitigation, 20_000),
            new(3585, "Deployment Tactics", DefensiveActionCategory.PartyMitigation, 30_000),
            new(16546, "Consolation", DefensiveActionCategory.PartyMitigation, 30_000),
            new(37013, "Seraphism", DefensiveActionCategory.PartyMitigation, 20_000),
            new(3613, "Collective Unconscious", DefensiveActionCategory.PartyMitigation, 18_000),
            new(16559, "Neutral Sect", DefensiveActionCategory.PartyMitigation, 20_000),
            new(25874, "Macrocosmos", DefensiveActionCategory.PartyMitigation, 15_000),
            new(37025, "Sun Sign", DefensiveActionCategory.PartyMitigation, 15_000),
            new(24298, "Kerachole", DefensiveActionCategory.PartyMitigation, 15_000),
            new(24310, "Holos", DefensiveActionCategory.PartyMitigation, 20_000),
            new(24311, "Panhaima", DefensiveActionCategory.PartyMitigation, 15_000),
            new(37035, "Philosophia", DefensiveActionCategory.PartyMitigation, 20_000),

            // 坦克 LB1–LB3
            new(197, "Shield Wall", DefensiveActionCategory.PartyMitigation, 10_000),
            new(198, "Stronghold", DefensiveActionCategory.PartyMitigation, 12_000),
            new(199, "Last Bastion", DefensiveActionCategory.PartyMitigation, 8_000),
            new(4240, "Land Waker", DefensiveActionCategory.PartyMitigation, 8_000),
            new(4241, "Dark Force", DefensiveActionCategory.PartyMitigation, 8_000),
            new(4242, "Gunmetal Soul", DefensiveActionCategory.PartyMitigation, 8_000),

            // 坦克个人减伤与无敌：职能通用
            new(7531, "Rampart", DefensiveActionCategory.TankPersonalMitigation, 20_000),

            // 骑士个人减伤
            new(20, "Sentinel", DefensiveActionCategory.TankPersonalMitigation, 15_000),
            new(36920, "Guardian", DefensiveActionCategory.TankPersonalMitigation, 15_000),
            new(3542, "Sheltron", DefensiveActionCategory.TankPersonalMitigation, 8_000),
            new(25746, "Holy Sheltron", DefensiveActionCategory.TankPersonalMitigation, 8_000),
            new(7382, "Intervention", DefensiveActionCategory.TankPersonalMitigation, 8_000),
            new(22, "Bulwark", DefensiveActionCategory.TankPersonalMitigation, 10_000),
            new(30, "Hallowed Ground", DefensiveActionCategory.TankPersonalMitigation, 10_000),

            // 战士个人减伤
            new(44, "Vengeance", DefensiveActionCategory.TankPersonalMitigation, 15_000),
            new(36923, "Damnation", DefensiveActionCategory.TankPersonalMitigation, 15_000),
            new(3551, "Raw Intuition", DefensiveActionCategory.TankPersonalMitigation, 8_000),
            new(25751, "Bloodwhetting", DefensiveActionCategory.TankPersonalMitigation, 8_000),
            new(16464, "Nascent Flash", DefensiveActionCategory.TankPersonalMitigation, 8_000),
            new(3552, "Thrill of Battle", DefensiveActionCategory.TankPersonalMitigation, 10_000),
            new(43, "Holmgang", DefensiveActionCategory.TankPersonalMitigation, 10_000),

            // 暗黑骑士个人减伤
            new(3636, "Shadow Wall", DefensiveActionCategory.TankPersonalMitigation, 15_000),
            new(36927, "Shadowed Vigil", DefensiveActionCategory.TankPersonalMitigation, 15_000),
            new(7393, "The Blackest Night", DefensiveActionCategory.TankPersonalMitigation, 7_000),
            new(25754, "Oblation", DefensiveActionCategory.TankPersonalMitigation, 10_000),
            new(3634, "Dark Mind", DefensiveActionCategory.TankPersonalMitigation, 10_000),
            new(3638, "Living Dead", DefensiveActionCategory.TankPersonalMitigation, 10_000),

            // 绝枪战士个人减伤
            new(16148, "Nebula", DefensiveActionCategory.TankPersonalMitigation, 15_000),
            new(36935, "Great Nebula", DefensiveActionCategory.TankPersonalMitigation, 15_000),
            new(16161, "Heart of Stone", DefensiveActionCategory.TankPersonalMitigation, 8_000),
            new(25758, "Heart of Corundum", DefensiveActionCategory.TankPersonalMitigation, 8_000),
            new(16140, "Camouflage", DefensiveActionCategory.TankPersonalMitigation, 20_000),
            new(16152, "Superbolide", DefensiveActionCategory.TankPersonalMitigation, 10_000),

            // 治疗单体减伤/护盾
            new(7432, "Divine Benison", DefensiveActionCategory.TankPersonalMitigation, 15_000),
            new(25861, "Aquaveil", DefensiveActionCategory.TankPersonalMitigation, 8_000),
            new(7434, "Excogitation", DefensiveActionCategory.TankPersonalMitigation, 15_000),
            new(25867, "Protraction", DefensiveActionCategory.TankPersonalMitigation, 10_000),
            new(16556, "Celestial Intersection", DefensiveActionCategory.TankPersonalMitigation, 15_000),
            new(25873, "Exaltation", DefensiveActionCategory.TankPersonalMitigation, 8_000),
            new(24300, "Taurochole", DefensiveActionCategory.TankPersonalMitigation, 15_000),
            new(24302, "Haima", DefensiveActionCategory.TankPersonalMitigation, 15_000),
        };

        var map = new Dictionary<uint, DefensiveActionInfo>(entries.Length);
        foreach (var entry in entries)
            map.Add(entry.ActionId, entry);
        return map;
    }

    /// <summary>技能是否属于已收录的玩家防御/功能性技能。</summary>
    public static bool Contains(uint actionId) => Actions.ContainsKey(actionId);

    /// <summary>尝试查询技能分类与持续时长。</summary>
    public static bool TryGet(uint actionId, out DefensiveActionInfo info) =>
        Actions.TryGetValue(actionId, out info!);

    /// <summary>枚举全部已收录技能条目。</summary>
    public static IReadOnlyCollection<DefensiveActionInfo> All => Actions.Values;
}
