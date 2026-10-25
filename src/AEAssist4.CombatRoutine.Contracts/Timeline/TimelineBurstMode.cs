namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>爆发时段模式：允许开窗或禁止开窗。</summary>
public enum TimelineBurstMode : byte
{
    /// <summary>允许开窗；整个 20 秒窗必须落在该时段内。</summary>
    Allowed = 0,

    /// <summary>禁止开窗；与 20 秒窗重叠即禁止。</summary>
    Forbidden = 1,
}
