namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 游戏职业的唯一标识，值即 ClassJob 表 RowId（如 Bard = 23）。
/// 用于 <see cref="RotationInfo.SupportedJobs"/> 职业匹配与帧内职业快照；
/// 收录全部可玩职业（含基础职业与能工/采集匠），保证宿主映射任意玩家职业时都是"已知职业"。
/// 注意与 <see cref="JobGaugeKind"/> 区分：那是量谱载荷种类序号，数值与游戏 RowId 无关。
/// </summary>
public enum JobId : uint
{
    /// <summary>剑术师（GLA），骑士的基础职业。</summary>
    Gladiator = 1,
    /// <summary>格斗家（PGL），武僧的基础职业。</summary>
    Pugilist = 2,
    /// <summary>斧术师（MRD），战士的基础职业。</summary>
    Marauder = 3,
    /// <summary>枪术师（LNC），龙骑士的基础职业。</summary>
    Lancer = 4,
    /// <summary>弓箭手（ARC），吟游诗人的基础职业。</summary>
    Archer = 5,
    /// <summary>幻术师（CNJ），白魔法师的基础职业。</summary>
    Conjurer = 6,
    /// <summary>咒术师（THM），黑魔法师的基础职业。</summary>
    Thaumaturge = 7,
    /// <summary>刻木匠（CRP）。</summary>
    Carpenter = 8,
    /// <summary>锻铁匠（BSM）。</summary>
    Blacksmith = 9,
    /// <summary>铸甲匠（ARM）。</summary>
    Armorer = 10,
    /// <summary>雕金匠（GSM）。</summary>
    Goldsmith = 11,
    /// <summary>制革匠（LTW）。</summary>
    Leatherworker = 12,
    /// <summary>裁衣匠（WVR）。</summary>
    Weaver = 13,
    /// <summary>炼金术士（ALC）。</summary>
    Alchemist = 14,
    /// <summary>烹调师（CUL）。</summary>
    Culinarian = 15,
    /// <summary>采矿工（MIN）。</summary>
    Miner = 16,
    /// <summary>园艺工（BTN）。</summary>
    Botanist = 17,
    /// <summary>捕鱼人（FSH）。</summary>
    Fisher = 18,
    /// <summary>骑士（PLD）。</summary>
    Paladin = 19,
    /// <summary>武僧（MNK）。</summary>
    Monk = 20,
    /// <summary>战士（WAR）。</summary>
    Warrior = 21,
    /// <summary>龙骑士（DRG）。</summary>
    Dragoon = 22,
    /// <summary>吟游诗人（BRD）。</summary>
    Bard = 23,
    /// <summary>白魔法师（WHM）。</summary>
    WhiteMage = 24,
    /// <summary>黑魔法师（BLM）。</summary>
    BlackMage = 25,
    /// <summary>秘术师（ACN），召唤师/学者的基础职业。</summary>
    Arcanist = 26,
    /// <summary>召唤师（SMN）。</summary>
    Summoner = 27,
    /// <summary>学者（SCH）。</summary>
    Scholar = 28,
    /// <summary>双剑士（ROG），忍者的基础职业。</summary>
    Rogue = 29,
    /// <summary>忍者（NIN）。</summary>
    Ninja = 30,
    /// <summary>机工士（MCH）。</summary>
    Machinist = 31,
    /// <summary>暗黑骑士（DRK）。</summary>
    DarkKnight = 32,
    /// <summary>占星术士（AST）。</summary>
    Astrologian = 33,
    /// <summary>武士（SAM）。</summary>
    Samurai = 34,
    /// <summary>赤魔法师（RDM）。</summary>
    RedMage = 35,
    /// <summary>青魔法师（BLU）。</summary>
    BlueMage = 36,
    /// <summary>绝枪战士（GNB）。</summary>
    Gunbreaker = 37,
    /// <summary>舞者（DNC）。</summary>
    Dancer = 38,
    /// <summary>钐镰客（RPR）。</summary>
    Reaper = 39,
    /// <summary>贤者（SGE）。</summary>
    Sage = 40,
    /// <summary>蝰蛇剑士（VPR）。</summary>
    Viper = 41,
    /// <summary>绘灵法师（PCT）。</summary>
    Pictomancer = 42,
    /// <summary>驯兽师（BST，限定职业）。</summary>
    Beastmaster = 43
}
