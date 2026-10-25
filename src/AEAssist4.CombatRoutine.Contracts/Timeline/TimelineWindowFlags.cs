namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>时间轴窗口里“打不了”的种类；与模拟世界的 `FightWindow` 同义，放在 Contracts 是为了让纯值 DTO 不依赖 Simulation。</summary>
[Flags]
public enum TimelineWindowFlags : byte
{
    /// <summary>正常窗口：能选中、能打、伤害照常结算。</summary>
    None = 0,

    /// <summary>目标不可选中（Boss 上天/离场）。</summary>
    Untargetable = 1,

    /// <summary>伤害免疫（能选中、能打，但伤害不成立）。</summary>
    Invulnerable = 2,

    /// <summary>玩家被锁行动（演出/点名）。</summary>
    ActionLocked = 4,

    /// <summary>玩家死亡；清自身 buff/歌/量谱，目标 DoT 保留，复唱照常计时。</summary>
    PlayerDead = 8,
}
