namespace AEAssist4.Simulation;

/// <summary>模拟实体的中立对象类别（不依赖 Dalamud 的 <c>ObjectKind</c>，数值与游戏对象类别对齐）。</summary>
public enum SimObjectKind : byte
{
    /// <summary>无/未指定。</summary>
    None = 0,
    /// <summary>玩家角色。</summary>
    Pc = 1,
    /// <summary>战斗 NPC。</summary>
    BattleNpc = 2,
    /// <summary>事件 NPC。</summary>
    EventNpc = 3,
    /// <summary>宝箱。</summary>
    Treasure = 4,
    /// <summary>以太之光。</summary>
    Aetheryte = 5,
    /// <summary>采集点。</summary>
    GatheringPoint = 6,
    /// <summary>事件物体。</summary>
    EventObj = 7,
    /// <summary>坐骑。</summary>
    Mount = 8,
    /// <summary>宠物。</summary>
    Companion = 9,
    /// <summary>雇员。</summary>
    Retainer = 10,
    /// <summary>区域物体。</summary>
    Area = 11,
    /// <summary>房屋物体。</summary>
    Housing = 12,
    /// <summary>过场物体。</summary>
    Cutscene = 13,
    /// <summary>幻卡桌。</summary>
    CardStand = 14,
    /// <summary>时尚配饰。</summary>
    Ornament = 15,
}
