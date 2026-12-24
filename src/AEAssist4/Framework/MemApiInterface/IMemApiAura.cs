namespace AEAssist4.Framework.MemApi;

/// <summary>玩家位移、跨区与占用状态位标志（零分配只读枚举，由 <see cref="IMemApiAura.ReadLocomotionFlags"/> 返回）。</summary>
[Flags]
public enum PlayerLocomotionFlags : byte
{
    /// <summary>无特殊位移或占用状态。</summary>
    None = 0,
    /// <summary>玩家处于跳跃或跳板腾空态（ConditionFlag.Jumping / Jumping61）。</summary>
    IsJumping = 1 << 0,
    /// <summary>玩家处于区域切换/读图态（ConditionFlag.BetweenAreas / BetweenAreas51）。</summary>
    IsBetweenAreas = 1 << 1,
    /// <summary>玩家被游戏事件、过场、骑乘等状态占用（对应 <see cref="IMemApiAura.IsPlayerOccupied"/>）。</summary>
    IsOccupied = 1 << 2
}

// 战斗/区域状态 MemApi 接口。
// 本接口仅暴露非帧内的全局环境标量（IsInCombat / IsBetweenAreas / IsPlayerOccupied / ReadLocomotionFlags）。
// 状态与 Aura 的详细查询统一走每帧的 StatusSnapshot 与 FrameQuery（见 MemApi/AGENTS.md 的"环境面"一节）。
public interface IMemApiAura
{
    /// <summary>是否处于战斗状态</summary>
    bool IsInCombat();
    /// <summary>是否处于区域切换（读图）状态</summary>
    bool IsBetweenAreas();
    /// <summary>
    /// 玩家是否被游戏状态占住、此刻不该提交动作（骑乘 / 过场 / 任务事件 / 潜水 / 游泳 / 镶嵌 …）。
    /// <para>与 <see cref="IsBetweenAreas"/> 分开：读图是宿主单独报的一位事实（`ACR state:` 那行里它自己一位），
    /// 这个方法覆盖的是其余那些"游戏不会执行我们请求的动作、甚至会把我们带到一个不想要的状态里去"的情形
    /// ——骑乘时用动作**会下坐骑**。</para>
    /// </summary>
    bool IsPlayerOccupied();
    /// <summary>读取玩家当前的跳跃/读图/占用复合状态标志；来源不可用或未覆写时返回 <see cref="PlayerLocomotionFlags.None"/>。</summary>
    PlayerLocomotionFlags ReadLocomotionFlags() => PlayerLocomotionFlags.None;
}
