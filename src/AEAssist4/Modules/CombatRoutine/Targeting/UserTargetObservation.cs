using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

// 用户目标观察来源。
public enum TargetObservationOrigin : byte
{
    /// <summary>玩家手动选中。</summary>
    User,
    /// <summary>程序（脚本/宿主）指定。</summary>
    Programmatic,
    /// <summary>清除观察。</summary>
    Clear
}

/// <summary>一次用户目标观察的纯值（宿主内部，非 ABI）；由快照源在采样时上报给目标记忆。</summary>
public readonly record struct UserTargetObservation(
    TargetObservationOrigin Origin,
    // 目标对象 id。
    ulong ObjectId,
    // 目标类别；未知为 null。
    CombatEntityCategory? Category,
    // 观察时刻（单调毫秒）。
    long ObservedAtMs,
    // 目标 DataId（0 表示未知/未上报）。
    uint DataId = 0);
