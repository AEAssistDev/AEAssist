using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>量谱分区的通用载荷：按 Kind 区分具体量谱结构。</summary>
/// <remarks>
/// <para>
/// **一帧至多一个职业槽位非空**，且它必定与 <see cref="Kind"/> 一致——宿主读的是当前职业那唯一一份量谱，
/// 不会把别的职业的数据填进来充数（见 <see cref="JobGaugeKind"/> 的说明）。
/// </para>
/// <para>
/// **紧凑联合体存储**：全部 21 个职业量谱均为非托管纯值类型，内部共享同一块显式布局联合体内存，
/// 以位掩码跟踪已填充槽位，将载荷体积从 21 个可空槽位平铺压缩到单个最大量谱的量级。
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
public readonly record struct JobGaugePayload
{
    private readonly uint _filledMask;
    private readonly JobGaugeKind _activeSlot;
    private readonly JobGaugeUnion _union;

    /// <summary>构造量谱载荷（保持历史三参数主构造签名兼容）。</summary>
    public JobGaugePayload(JobGaugeKind Kind, int SchemaVersion, BardGauge? Bard)
    {
        this.Kind = Kind;
        this.SchemaVersion = SchemaVersion;
        if (Bard is { } bard)
        {
            _filledMask = Bit(JobGaugeKind.Bard);
            _activeSlot = JobGaugeKind.Bard;
            _union = new JobGaugeUnion { Bard = bard };
        }
        else
        {
            _filledMask = 0;
            _activeSlot = default;
            _union = default;
        }
    }

    /// <summary>量谱种类。</summary>
    public JobGaugeKind Kind { get; init; }

    /// <summary>载荷结构版本；宿主与 ACR 需要协商一致，不一致时分区不可用。</summary>
    public int SchemaVersion { get; init; }

    /// <summary>诗人量谱；Kind != Bard 时为 null。</summary>
    public BardGauge? Bard
    {
        get => HasSlot(JobGaugeKind.Bard) ? _union.Bard : null;
        init
        {
            if (value is { } v) { _filledMask |= Bit(JobGaugeKind.Bard); _activeSlot = JobGaugeKind.Bard; _union = new JobGaugeUnion { Bard = v }; }
            else { _filledMask &= ~Bit(JobGaugeKind.Bard); if (_filledMask == 0) _union = default; }
        }
    }

    // ── 新增职业槽位：具名 init，不进主构造器 ────────────────────────

    /// <summary>骑士量谱；Kind != Paladin 时为 null。</summary>
    public PaladinGauge? Paladin
    {
        get => HasSlot(JobGaugeKind.Paladin) ? _union.Paladin : null;
        init
        {
            if (value is { } v) { _filledMask |= Bit(JobGaugeKind.Paladin); _activeSlot = JobGaugeKind.Paladin; _union = new JobGaugeUnion { Paladin = v }; }
            else { _filledMask &= ~Bit(JobGaugeKind.Paladin); if (_filledMask == 0) _union = default; }
        }
    }

    /// <summary>战士量谱；Kind != Warrior 时为 null。</summary>
    public WarriorGauge? Warrior
    {
        get => HasSlot(JobGaugeKind.Warrior) ? _union.Warrior : null;
        init
        {
            if (value is { } v) { _filledMask |= Bit(JobGaugeKind.Warrior); _activeSlot = JobGaugeKind.Warrior; _union = new JobGaugeUnion { Warrior = v }; }
            else { _filledMask &= ~Bit(JobGaugeKind.Warrior); if (_filledMask == 0) _union = default; }
        }
    }

    /// <summary>暗黑骑士量谱；Kind != DarkKnight 时为 null。</summary>
    public DarkKnightGauge? DarkKnight
    {
        get => HasSlot(JobGaugeKind.DarkKnight) ? _union.DarkKnight : null;
        init
        {
            if (value is { } v) { _filledMask |= Bit(JobGaugeKind.DarkKnight); _activeSlot = JobGaugeKind.DarkKnight; _union = new JobGaugeUnion { DarkKnight = v }; }
            else { _filledMask &= ~Bit(JobGaugeKind.DarkKnight); if (_filledMask == 0) _union = default; }
        }
    }

    /// <summary>绝枪战士量谱；Kind != Gunbreaker 时为 null。</summary>
    public GunbreakerGauge? Gunbreaker
    {
        get => HasSlot(JobGaugeKind.Gunbreaker) ? _union.Gunbreaker : null;
        init
        {
            if (value is { } v) { _filledMask |= Bit(JobGaugeKind.Gunbreaker); _activeSlot = JobGaugeKind.Gunbreaker; _union = new JobGaugeUnion { Gunbreaker = v }; }
            else { _filledMask &= ~Bit(JobGaugeKind.Gunbreaker); if (_filledMask == 0) _union = default; }
        }
    }

    /// <summary>武僧量谱；Kind != Monk 时为 null。</summary>
    public MonkGauge? Monk
    {
        get => HasSlot(JobGaugeKind.Monk) ? _union.Monk : null;
        init
        {
            if (value is { } v) { _filledMask |= Bit(JobGaugeKind.Monk); _activeSlot = JobGaugeKind.Monk; _union = new JobGaugeUnion { Monk = v }; }
            else { _filledMask &= ~Bit(JobGaugeKind.Monk); if (_filledMask == 0) _union = default; }
        }
    }

    /// <summary>龙骑士量谱；Kind != Dragoon 时为 null。</summary>
    public DragoonGauge? Dragoon
    {
        get => HasSlot(JobGaugeKind.Dragoon) ? _union.Dragoon : null;
        init
        {
            if (value is { } v) { _filledMask |= Bit(JobGaugeKind.Dragoon); _activeSlot = JobGaugeKind.Dragoon; _union = new JobGaugeUnion { Dragoon = v }; }
            else { _filledMask &= ~Bit(JobGaugeKind.Dragoon); if (_filledMask == 0) _union = default; }
        }
    }

    /// <summary>忍者量谱；Kind != Ninja 时为 null。</summary>
    public NinjaGauge? Ninja
    {
        get => HasSlot(JobGaugeKind.Ninja) ? _union.Ninja : null;
        init
        {
            if (value is { } v) { _filledMask |= Bit(JobGaugeKind.Ninja); _activeSlot = JobGaugeKind.Ninja; _union = new JobGaugeUnion { Ninja = v }; }
            else { _filledMask &= ~Bit(JobGaugeKind.Ninja); if (_filledMask == 0) _union = default; }
        }
    }

    /// <summary>武士量谱；Kind != Samurai 时为 null。</summary>
    public SamuraiGauge? Samurai
    {
        get => HasSlot(JobGaugeKind.Samurai) ? _union.Samurai : null;
        init
        {
            if (value is { } v) { _filledMask |= Bit(JobGaugeKind.Samurai); _activeSlot = JobGaugeKind.Samurai; _union = new JobGaugeUnion { Samurai = v }; }
            else { _filledMask &= ~Bit(JobGaugeKind.Samurai); if (_filledMask == 0) _union = default; }
        }
    }

    /// <summary>钐镰客量谱；Kind != Reaper 时为 null。</summary>
    public ReaperGauge? Reaper
    {
        get => HasSlot(JobGaugeKind.Reaper) ? _union.Reaper : null;
        init
        {
            if (value is { } v) { _filledMask |= Bit(JobGaugeKind.Reaper); _activeSlot = JobGaugeKind.Reaper; _union = new JobGaugeUnion { Reaper = v }; }
            else { _filledMask &= ~Bit(JobGaugeKind.Reaper); if (_filledMask == 0) _union = default; }
        }
    }

    /// <summary>蝰蛇剑士量谱；Kind != Viper 时为 null。</summary>
    public ViperGauge? Viper
    {
        get => HasSlot(JobGaugeKind.Viper) ? _union.Viper : null;
        init
        {
            if (value is { } v) { _filledMask |= Bit(JobGaugeKind.Viper); _activeSlot = JobGaugeKind.Viper; _union = new JobGaugeUnion { Viper = v }; }
            else { _filledMask &= ~Bit(JobGaugeKind.Viper); if (_filledMask == 0) _union = default; }
        }
    }

    /// <summary>机工士量谱；Kind != Machinist 时为 null。</summary>
    public MachinistGauge? Machinist
    {
        get => HasSlot(JobGaugeKind.Machinist) ? _union.Machinist : null;
        init
        {
            if (value is { } v) { _filledMask |= Bit(JobGaugeKind.Machinist); _activeSlot = JobGaugeKind.Machinist; _union = new JobGaugeUnion { Machinist = v }; }
            else { _filledMask &= ~Bit(JobGaugeKind.Machinist); if (_filledMask == 0) _union = default; }
        }
    }

    /// <summary>舞者量谱；Kind != Dancer 时为 null。</summary>
    public DancerGauge? Dancer
    {
        get => HasSlot(JobGaugeKind.Dancer) ? _union.Dancer : null;
        init
        {
            if (value is { } v) { _filledMask |= Bit(JobGaugeKind.Dancer); _activeSlot = JobGaugeKind.Dancer; _union = new JobGaugeUnion { Dancer = v }; }
            else { _filledMask &= ~Bit(JobGaugeKind.Dancer); if (_filledMask == 0) _union = default; }
        }
    }

    /// <summary>黑魔法师量谱；Kind != BlackMage 时为 null。</summary>
    public BlackMageGauge? BlackMage
    {
        get => HasSlot(JobGaugeKind.BlackMage) ? _union.BlackMage : null;
        init
        {
            if (value is { } v) { _filledMask |= Bit(JobGaugeKind.BlackMage); _activeSlot = JobGaugeKind.BlackMage; _union = new JobGaugeUnion { BlackMage = v }; }
            else { _filledMask &= ~Bit(JobGaugeKind.BlackMage); if (_filledMask == 0) _union = default; }
        }
    }

    /// <summary>召唤师量谱；Kind != Summoner 时为 null。</summary>
    public SummonerGauge? Summoner
    {
        get => HasSlot(JobGaugeKind.Summoner) ? _union.Summoner : null;
        init
        {
            if (value is { } v) { _filledMask |= Bit(JobGaugeKind.Summoner); _activeSlot = JobGaugeKind.Summoner; _union = new JobGaugeUnion { Summoner = v }; }
            else { _filledMask &= ~Bit(JobGaugeKind.Summoner); if (_filledMask == 0) _union = default; }
        }
    }

    /// <summary>赤魔法师量谱；Kind != RedMage 时为 null。</summary>
    public RedMageGauge? RedMage
    {
        get => HasSlot(JobGaugeKind.RedMage) ? _union.RedMage : null;
        init
        {
            if (value is { } v) { _filledMask |= Bit(JobGaugeKind.RedMage); _activeSlot = JobGaugeKind.RedMage; _union = new JobGaugeUnion { RedMage = v }; }
            else { _filledMask &= ~Bit(JobGaugeKind.RedMage); if (_filledMask == 0) _union = default; }
        }
    }

    /// <summary>白魔法师量谱；Kind != WhiteMage 时为 null。</summary>
    public WhiteMageGauge? WhiteMage
    {
        get => HasSlot(JobGaugeKind.WhiteMage) ? _union.WhiteMage : null;
        init
        {
            if (value is { } v) { _filledMask |= Bit(JobGaugeKind.WhiteMage); _activeSlot = JobGaugeKind.WhiteMage; _union = new JobGaugeUnion { WhiteMage = v }; }
            else { _filledMask &= ~Bit(JobGaugeKind.WhiteMage); if (_filledMask == 0) _union = default; }
        }
    }

    /// <summary>学者量谱；Kind != Scholar 时为 null。</summary>
    public ScholarGauge? Scholar
    {
        get => HasSlot(JobGaugeKind.Scholar) ? _union.Scholar : null;
        init
        {
            if (value is { } v) { _filledMask |= Bit(JobGaugeKind.Scholar); _activeSlot = JobGaugeKind.Scholar; _union = new JobGaugeUnion { Scholar = v }; }
            else { _filledMask &= ~Bit(JobGaugeKind.Scholar); if (_filledMask == 0) _union = default; }
        }
    }

    /// <summary>占星术士量谱；Kind != Astrologian 时为 null。</summary>
    public AstrologianGauge? Astrologian
    {
        get => HasSlot(JobGaugeKind.Astrologian) ? _union.Astrologian : null;
        init
        {
            if (value is { } v) { _filledMask |= Bit(JobGaugeKind.Astrologian); _activeSlot = JobGaugeKind.Astrologian; _union = new JobGaugeUnion { Astrologian = v }; }
            else { _filledMask &= ~Bit(JobGaugeKind.Astrologian); if (_filledMask == 0) _union = default; }
        }
    }

    /// <summary>贤者量谱；Kind != Sage 时为 null。</summary>
    public SageGauge? Sage
    {
        get => HasSlot(JobGaugeKind.Sage) ? _union.Sage : null;
        init
        {
            if (value is { } v) { _filledMask |= Bit(JobGaugeKind.Sage); _activeSlot = JobGaugeKind.Sage; _union = new JobGaugeUnion { Sage = v }; }
            else { _filledMask &= ~Bit(JobGaugeKind.Sage); if (_filledMask == 0) _union = default; }
        }
    }

    /// <summary>绘灵法师量谱；Kind != Pictomancer 时为 null。</summary>
    public PictomancerGauge? Pictomancer
    {
        get => HasSlot(JobGaugeKind.Pictomancer) ? _union.Pictomancer : null;
        init
        {
            if (value is { } v) { _filledMask |= Bit(JobGaugeKind.Pictomancer); _activeSlot = JobGaugeKind.Pictomancer; _union = new JobGaugeUnion { Pictomancer = v }; }
            else { _filledMask &= ~Bit(JobGaugeKind.Pictomancer); if (_filledMask == 0) _union = default; }
        }
    }

    /// <summary>保持历史三元解构签名兼容。</summary>
    public void Deconstruct(out JobGaugeKind Kind, out int SchemaVersion, out BardGauge? Bard)
    {
        Kind = this.Kind;
        SchemaVersion = this.SchemaVersion;
        Bard = this.Bard;
    }

    /// <summary>已填充槽位数（O(1) POPCNT）。</summary>
    internal int FilledSlotCount => BitOperations.PopCount(_filledMask);

    /// <summary>与 <see cref="Kind"/> 对应的槽位是否已填充；青魔永远无槽位返回 false。</summary>
    internal bool HasSlotForKind => Kind < JobGaugeKind.BlueMage && HasSlot(Kind);

    public bool Equals(JobGaugePayload other)
    {
        if (Kind != other.Kind || SchemaVersion != other.SchemaVersion || _filledMask != other._filledMask)
            return false;
        if (_filledMask == 0)
            return true;
        if (_activeSlot != other._activeSlot)
            return false;

        return _activeSlot switch
        {
            JobGaugeKind.Paladin => _union.Paladin.Equals(other._union.Paladin),
            JobGaugeKind.Warrior => _union.Warrior.Equals(other._union.Warrior),
            JobGaugeKind.DarkKnight => _union.DarkKnight.Equals(other._union.DarkKnight),
            JobGaugeKind.Gunbreaker => _union.Gunbreaker.Equals(other._union.Gunbreaker),
            JobGaugeKind.WhiteMage => _union.WhiteMage.Equals(other._union.WhiteMage),
            JobGaugeKind.Scholar => _union.Scholar.Equals(other._union.Scholar),
            JobGaugeKind.Astrologian => _union.Astrologian.Equals(other._union.Astrologian),
            JobGaugeKind.Sage => _union.Sage.Equals(other._union.Sage),
            JobGaugeKind.Monk => _union.Monk.Equals(other._union.Monk),
            JobGaugeKind.Dragoon => _union.Dragoon.Equals(other._union.Dragoon),
            JobGaugeKind.Ninja => _union.Ninja.Equals(other._union.Ninja),
            JobGaugeKind.Samurai => _union.Samurai.Equals(other._union.Samurai),
            JobGaugeKind.Reaper => _union.Reaper.Equals(other._union.Reaper),
            JobGaugeKind.Viper => _union.Viper.Equals(other._union.Viper),
            JobGaugeKind.Bard => _union.Bard.Equals(other._union.Bard),
            JobGaugeKind.Machinist => _union.Machinist.Equals(other._union.Machinist),
            JobGaugeKind.Dancer => _union.Dancer.Equals(other._union.Dancer),
            JobGaugeKind.BlackMage => _union.BlackMage.Equals(other._union.BlackMage),
            JobGaugeKind.Summoner => _union.Summoner.Equals(other._union.Summoner),
            JobGaugeKind.RedMage => _union.RedMage.Equals(other._union.RedMage),
            JobGaugeKind.Pictomancer => _union.Pictomancer.Equals(other._union.Pictomancer),
            _ => true
        };
    }

    public override int GetHashCode()
    {
        if (_filledMask == 0)
            return HashCode.Combine(Kind, SchemaVersion, _filledMask);

        var slotHash = _activeSlot switch
        {
            JobGaugeKind.Paladin => _union.Paladin.GetHashCode(),
            JobGaugeKind.Warrior => _union.Warrior.GetHashCode(),
            JobGaugeKind.DarkKnight => _union.DarkKnight.GetHashCode(),
            JobGaugeKind.Gunbreaker => _union.Gunbreaker.GetHashCode(),
            JobGaugeKind.WhiteMage => _union.WhiteMage.GetHashCode(),
            JobGaugeKind.Scholar => _union.Scholar.GetHashCode(),
            JobGaugeKind.Astrologian => _union.Astrologian.GetHashCode(),
            JobGaugeKind.Sage => _union.Sage.GetHashCode(),
            JobGaugeKind.Monk => _union.Monk.GetHashCode(),
            JobGaugeKind.Dragoon => _union.Dragoon.GetHashCode(),
            JobGaugeKind.Ninja => _union.Ninja.GetHashCode(),
            JobGaugeKind.Samurai => _union.Samurai.GetHashCode(),
            JobGaugeKind.Reaper => _union.Reaper.GetHashCode(),
            JobGaugeKind.Viper => _union.Viper.GetHashCode(),
            JobGaugeKind.Bard => _union.Bard.GetHashCode(),
            JobGaugeKind.Machinist => _union.Machinist.GetHashCode(),
            JobGaugeKind.Dancer => _union.Dancer.GetHashCode(),
            JobGaugeKind.BlackMage => _union.BlackMage.GetHashCode(),
            JobGaugeKind.Summoner => _union.Summoner.GetHashCode(),
            JobGaugeKind.RedMage => _union.RedMage.GetHashCode(),
            JobGaugeKind.Pictomancer => _union.Pictomancer.GetHashCode(),
            _ => 0
        };
        return HashCode.Combine(Kind, SchemaVersion, _filledMask, _activeSlot, slotHash);
    }

    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Kind = ").Append(Kind)
            .Append(", SchemaVersion = ").Append(SchemaVersion);
        if (_filledMask != 0)
            builder.Append(", ActiveSlot = ").Append(_activeSlot);
        return true;
    }

    private bool HasSlot(JobGaugeKind kind) => (_filledMask & Bit(kind)) != 0;

    private static uint Bit(JobGaugeKind kind) => 1u << (int)kind;

    // 显式布局联合体：21 个非托管职业量谱重叠存放在偏移 0，共享同一段内存。
    [StructLayout(LayoutKind.Explicit)]
    private struct JobGaugeUnion
    {
        [FieldOffset(0)] public PaladinGauge Paladin;
        [FieldOffset(0)] public WarriorGauge Warrior;
        [FieldOffset(0)] public DarkKnightGauge DarkKnight;
        [FieldOffset(0)] public GunbreakerGauge Gunbreaker;
        [FieldOffset(0)] public WhiteMageGauge WhiteMage;
        [FieldOffset(0)] public ScholarGauge Scholar;
        [FieldOffset(0)] public AstrologianGauge Astrologian;
        [FieldOffset(0)] public SageGauge Sage;
        [FieldOffset(0)] public MonkGauge Monk;
        [FieldOffset(0)] public DragoonGauge Dragoon;
        [FieldOffset(0)] public NinjaGauge Ninja;
        [FieldOffset(0)] public SamuraiGauge Samurai;
        [FieldOffset(0)] public ReaperGauge Reaper;
        [FieldOffset(0)] public ViperGauge Viper;
        [FieldOffset(0)] public BardGauge Bard;
        [FieldOffset(0)] public MachinistGauge Machinist;
        [FieldOffset(0)] public DancerGauge Dancer;
        [FieldOffset(0)] public BlackMageGauge BlackMage;
        [FieldOffset(0)] public SummonerGauge Summoner;
        [FieldOffset(0)] public RedMageGauge RedMage;
        [FieldOffset(0)] public PictomancerGauge Pictomancer;
    }
}
