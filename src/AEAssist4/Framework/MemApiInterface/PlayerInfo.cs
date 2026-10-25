using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Framework.MemApi;

// 本地玩家的纯值信息。
public sealed record PlayerInfo(
    // 角色名。
    string Name,
    // 等级。
    byte Level,
    // 当前职业；未知为 null。
    JobId? ClassJobId,
    // 实体 ObjectId。
    uint EntityId);
