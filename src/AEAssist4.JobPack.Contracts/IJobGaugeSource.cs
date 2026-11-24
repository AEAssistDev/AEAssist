using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack;

// 量谱来源面：宿主把"当前帧的 21 份职业量谱"原样交给职业包，由包决定自己那一份怎么读。
//
// 这是 ABI 的第一层：宿主不知道任何职业的量谱结构，只负责按当前职业把对应的那一份读出来
// （Dalamud/CS 的采样在 Core 的 `MemApi` 里）；职业包把其中的 typed 量谱转成 `JobGaugePayload`。
// 所以这里刻意只放契约类型，不带 `HasPet` 之类的宿主私有读数——那些留在宿主自己的接口上。
//
// 每个属性都假定"玩家当前就是这个职业"，与宿主 `IMemApiJobGauge` 的契约一致。
public interface IJobGaugeSource
{
    // ── T 职量谱 ──────────────────────────────────────────────────────

    /// <summary>骑士量谱</summary>
    PaladinGauge Paladin { get; }
    /// <summary>战士量谱</summary>
    WarriorGauge Warrior { get; }
    /// <summary>暗黑骑士量谱</summary>
    DarkKnightGauge DarkKnight { get; }
    /// <summary>绝枪战士量谱</summary>
    GunbreakerGauge Gunbreaker { get; }

    // ── 近战 DPS 量谱 ─────────────────────────────────────────────────

    /// <summary>武僧量谱</summary>
    MonkGauge Monk { get; }
    /// <summary>龙骑量谱</summary>
    DragoonGauge Dragoon { get; }
    /// <summary>忍者量谱</summary>
    NinjaGauge Ninja { get; }
    /// <summary>武士量谱</summary>
    SamuraiGauge Samurai { get; }
    /// <summary>钐镰客量谱</summary>
    ReaperGauge Reaper { get; }
    /// <summary>蝰蛇剑士量谱</summary>
    ViperGauge Viper { get; }

    // ── 远程 DPS 量谱 ─────────────────────────────────────────────────

    /// <summary>诗人量谱</summary>
    BardGauge Bard { get; }
    /// <summary>机工士量谱</summary>
    MachinistGauge Machinist { get; }
    /// <summary>舞者量谱</summary>
    DancerGauge Dancer { get; }

    // ── 法系 DPS 量谱 ─────────────────────────────────────────────────

    /// <summary>黑魔量谱</summary>
    BlackMageGauge BlackMage { get; }
    /// <summary>召唤量谱</summary>
    SummonerGauge Summoner { get; }
    /// <summary>赤魔量谱</summary>
    RedMageGauge RedMage { get; }
    /// <summary>绘灵法师量谱</summary>
    PictomancerGauge Pictomancer { get; }

    // ── 治疗量谱 ──────────────────────────────────────────────────────

    /// <summary>白魔原始量谱；计时槽传客户端的已充能毫秒，由职业包转换成剩余时间。</summary>
    WhiteMageGauge WhiteMage { get; }
    /// <summary>学者量谱</summary>
    ScholarGauge Scholar { get; }
    /// <summary>占星量谱</summary>
    AstrologianGauge Astrologian { get; }
    /// <summary>贤者量谱</summary>
    SageGauge Sage { get; }
}
