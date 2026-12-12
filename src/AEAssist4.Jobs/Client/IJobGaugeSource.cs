using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs;

/// <summary>
/// 宿主向职业定义提供的强类型量谱只读来源，仅包含契约类型并假定玩家当前处于对应职业。
/// </summary>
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

    /// <summary>白魔原始量谱；计时槽传客户端的已充能毫秒，由职业定义转换成剩余时间。</summary>
    WhiteMageGauge WhiteMage { get; }
    /// <summary>学者量谱</summary>
    ScholarGauge Scholar { get; }
    /// <summary>占星量谱</summary>
    AstrologianGauge Astrologian { get; }
    /// <summary>贤者量谱</summary>
    SageGauge Sage { get; }

    // ── 限定职业量谱 ──────────────────────────────────────────────────

    /// <summary>驯兽师量谱</summary>
    BeastmasterGauge Beastmaster { get; }
}
