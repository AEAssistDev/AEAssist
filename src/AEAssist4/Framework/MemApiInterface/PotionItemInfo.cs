using AEAssist4.Config;

namespace AEAssist4.Framework.MemApi;

// 爆发药的可展示信息，供宿主设置界面列出"这一属性下有哪些药可选"。
/// <summary>一瓶爆发药。</summary>
public readonly record struct PotionItemInfo(
    // 物品 id（Item 表 RowId），也就是提交时要用的实际 id。
    uint ItemId,
    // 物品名（已按当前客户端语言本地化）。
    string Name,
    // 该药强化的主属性。
    PotionStat Stat,
    // 物品品级。用于按新旧排序——品级越高越新，界面里把新的排前面。
    uint ItemLevel);
