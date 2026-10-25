using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Framework.MemApi;
// 客户端本地玩家信息 MemApi 接口。

public interface IMemApiClient
{
    /// <summary>是否已登录角色</summary>
    bool IsLoggedIn { get; }

    /// <summary>本地玩家信息</summary>
    PlayerInfo? LocalPlayer { get; }

    /// <summary>本地玩家当前职业；未登录或职业行数据未知为 null（视为未知职业）</summary>
    JobId? CurrentJob { get; }

    /// <summary>本地玩家是否死亡</summary>
    bool IsDead { get; }

    /// <summary>本地玩家是否有当前目标</summary>
    bool HasTarget { get; }
}
