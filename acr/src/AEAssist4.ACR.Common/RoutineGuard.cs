using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>统一的职业、存活、非 PvP 与有效等级准入守卫。</summary>
public static class RoutineGuard
{
    /// <summary>读取当前生效等级（等级同步时优先取同步等级，未知时返回 0）。</summary>
    public static byte EffectiveLevel(ICombatFrame frame) =>
        (frame.Encounter.IsLevelSynced == true ? frame.Encounter.SyncedLevel : frame.Player.Level) ?? 0;

    /// <summary>检查本地玩家是否为预期职业、未死亡、未处于 PvP，且有效等级位于指定闭区间内。</summary>
    public static bool TryActiveLevel(ICombatFrame frame, JobId expectedJob, byte minLevel, byte maxLevel, out byte level)
    {
        level = EffectiveLevel(frame);
        return frame.Player.JobId == expectedJob
            && frame.Player.IsDead != true
            && frame.Encounter.IsPvp != true
            && level >= minLevel
            && level <= maxLevel;
    }
}
