namespace AEAssist4.CombatRoutine.Contracts;

// 职业量谱种类：覆盖当前全部 22 个战斗职业（含青魔）。
// 宿主按当前 JobId 选择对应载荷，一帧只填一个职业的槽位，不得用其他职业数据伪装。
// 除青魔法师外，每个成员都对应 JobGaugePayload 上一个同名的可空槽位；
// 青魔没有槽位，因为游戏侧没有这个量谱分区（见 JobGaugePayload 的说明）。
// 这里说的是"分区名字"，不是"每个成员都必然可读"：当前职业没有分区（基础职业、能工采集匠、青魔）
// 或读取失败时，帧上的量谱载荷是缺失的，不是空载荷。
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
    /// <summary>青魔法师量谱。**游戏侧没有这个分区**，因此没有对应载荷槽位、永远不可用；留着它是为了"22 个战斗职业"这个名字集合完整。</summary>
    BlueMage
}
