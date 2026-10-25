using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Framework.MemApi;
// 职业量表 MemApi 接口。
//
// **返回的就是契约量谱类型**，本目录不再为量谱另开一套 DTO：两边是同一批事实，各写一份的下场是
// 加字段时只改两处（`BardGaugeData` 就对不上过——它给的是 LastSong + CodaCount，契约给的是三个 Coda 槽）。
// 接口引用契约类型是先例而非例外：`IMemApiClient.CurrentJob` 返回的 `JobId` 本身就是契约类型。
//
// 每个属性都假定"玩家当前就是这个职业"——宿主按当前职业只取对应的那一个（分发在 `JobGaugeMapping`）。

public interface IMemApiJobGauge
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

    /// <summary>白魔量谱</summary>
    WhiteMageGauge WhiteMage { get; }
    /// <summary>学者量谱</summary>
    ScholarGauge Scholar { get; }
    /// <summary>占星量谱</summary>
    AstrologianGauge Astrologian { get; }
    /// <summary>贤者量谱</summary>
    SageGauge Sage { get; }

    // ── 宠物 ──────────────────────────────────────────────────────────

    /// <summary>是否有宠物/召唤物</summary>
    bool HasPet { get; }
}
