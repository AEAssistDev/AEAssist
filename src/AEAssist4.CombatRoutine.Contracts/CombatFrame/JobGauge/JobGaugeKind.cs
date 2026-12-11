namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 职业量谱种类（覆盖 23 个战斗职业）；除 <see cref="BlueMage"/> 外均对应 <see cref="JobGaugePayload"/> 的同名可空槽位。
/// </summary>
public enum JobGaugeKind : byte
{
    /// <summary>骑士量谱。</summary>
    Paladin,
    /// <summary>战士量谱。</summary>
    Warrior,
    /// <summary>暗黑骑士量谱。</summary>
    DarkKnight,
    /// <summary>绝枪战士量谱。</summary>
    Gunbreaker,
    /// <summary>白魔法师量谱。</summary>
    WhiteMage,
    /// <summary>学者量谱。</summary>
    Scholar,
    /// <summary>占星术士量谱。</summary>
    Astrologian,
    /// <summary>贤者量谱。</summary>
    Sage,
    /// <summary>武僧量谱。</summary>
    Monk,
    /// <summary>龙骑士量谱。</summary>
    Dragoon,
    /// <summary>忍者量谱。</summary>
    Ninja,
    /// <summary>武士量谱。</summary>
    Samurai,
    /// <summary>钐镰客量谱。</summary>
    Reaper,
    /// <summary>蝰蛇剑士量谱。</summary>
    Viper,
    /// <summary>吟游诗人量谱。</summary>
    Bard,
    /// <summary>机工士量谱。</summary>
    Machinist,
    /// <summary>舞者量谱。</summary>
    Dancer,
    /// <summary>黑魔法师量谱。</summary>
    BlackMage,
    /// <summary>召唤师量谱。</summary>
    Summoner,
    /// <summary>赤魔法师量谱。</summary>
    RedMage,
    /// <summary>绘灵法师量谱。</summary>
    Pictomancer,
    /// <summary>青魔法师量谱。**游戏侧没有这个分区**，因此没有对应载荷槽位、永远不可用；留着它是为了"战斗职业"这个名字集合完整。</summary>
    BlueMage,
    /// <summary>驯兽师量谱。</summary>
    Beastmaster
}
