namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>量谱分区的通用载荷：按 Kind 区分具体量谱结构。</summary>
/// <remarks>
/// <para>
/// **一帧至多一个职业槽位非空**，且它必定与 <see cref="Kind"/> 一致——宿主读的是当前职业那唯一一份量谱，
/// 不会把别的职业的数据填进来充数（见 <see cref="JobGaugeKind"/> 的说明）。
/// </para>
/// <para>
/// **加职业只能走具名 `init` 属性**（下面这批），不许往主构造器追位置参数：追加位置参数会同时改掉构造函数
/// 与生成的 `Deconstruct` 签名，只要某个已编译的旧 ACR 包 `new` 过或解构过这个类型，它就会在加载期炸成
/// 整目录失败。`Bard` 是历史位置参数，保持原样不动。
/// </para>
/// <para>
/// **<see cref="SchemaVersion"/> 固定为 1**：加职业槽位不改已有槽位的结构语义，旧宿主遇到新槽位给 `null`，
/// 旧 ACR 忽略多余槽位。只有当某个职业的槽位结构发生破坏性变化时才需要动它，而那种改动本仓一律禁止。
/// </para>
/// <para>
/// 青魔法师没有槽位：游戏侧没有这个量谱分区（宿主读的 Dalamud 与 FFXIVClientStructs 都没有对应结构），
/// 青魔的技能槽是另一套 API。不要为它编一个量谱类型来"凑齐 22"。
/// </para>
/// </remarks>
public readonly record struct JobGaugePayload(
    // 量谱种类。
    JobGaugeKind Kind,
    // 载荷结构版本；宿主与 ACR 需要协商一致，不一致时分区不可用。
    int SchemaVersion,
    // 诗人量谱；Kind != Bard 时为 null。
    BardGauge? Bard)
{
    // ── 新增职业槽位：具名 init，不进主构造器 ────────────────────────

    /// <summary>骑士量谱；Kind != Paladin 时为 null。</summary>
    public PaladinGauge? Paladin { get; init; }

    /// <summary>战士量谱；Kind != Warrior 时为 null。</summary>
    public WarriorGauge? Warrior { get; init; }

    /// <summary>暗黑骑士量谱；Kind != DarkKnight 时为 null。</summary>
    public DarkKnightGauge? DarkKnight { get; init; }

    /// <summary>绝枪战士量谱；Kind != Gunbreaker 时为 null。</summary>
    public GunbreakerGauge? Gunbreaker { get; init; }

    /// <summary>武僧量谱；Kind != Monk 时为 null。</summary>
    public MonkGauge? Monk { get; init; }

    /// <summary>龙骑士量谱；Kind != Dragoon 时为 null。</summary>
    public DragoonGauge? Dragoon { get; init; }

    /// <summary>忍者量谱；Kind != Ninja 时为 null。</summary>
    public NinjaGauge? Ninja { get; init; }

    /// <summary>武士量谱；Kind != Samurai 时为 null。</summary>
    public SamuraiGauge? Samurai { get; init; }

    /// <summary>钐镰客量谱；Kind != Reaper 时为 null。</summary>
    public ReaperGauge? Reaper { get; init; }

    /// <summary>蝰蛇剑士量谱；Kind != Viper 时为 null。</summary>
    public ViperGauge? Viper { get; init; }

    /// <summary>机工士量谱；Kind != Machinist 时为 null。</summary>
    public MachinistGauge? Machinist { get; init; }

    /// <summary>舞者量谱；Kind != Dancer 时为 null。</summary>
    public DancerGauge? Dancer { get; init; }

    /// <summary>黑魔法师量谱；Kind != BlackMage 时为 null。</summary>
    public BlackMageGauge? BlackMage { get; init; }

    /// <summary>召唤师量谱；Kind != Summoner 时为 null。</summary>
    public SummonerGauge? Summoner { get; init; }

    /// <summary>赤魔法师量谱；Kind != RedMage 时为 null。</summary>
    public RedMageGauge? RedMage { get; init; }

    /// <summary>白魔法师量谱；Kind != WhiteMage 时为 null。</summary>
    public WhiteMageGauge? WhiteMage { get; init; }

    /// <summary>学者量谱；Kind != Scholar 时为 null。</summary>
    public ScholarGauge? Scholar { get; init; }

    /// <summary>占星术士量谱；Kind != Astrologian 时为 null。</summary>
    public AstrologianGauge? Astrologian { get; init; }

    /// <summary>贤者量谱；Kind != Sage 时为 null。</summary>
    public SageGauge? Sage { get; init; }

    /// <summary>绘灵法师量谱；Kind != Pictomancer 时为 null。</summary>
    public PictomancerGauge? Pictomancer { get; init; }
}
