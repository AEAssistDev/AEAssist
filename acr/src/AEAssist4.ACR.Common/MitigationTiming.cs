using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>按当前穿插容量和生效余量判断两段减伤能否在命中前完成。</summary>
public static class MitigationTiming
{
    public static bool CanFollowUp(in ExecutionWindow window, long remainingMs)
    {
        const long minimumLeadMs = 1_600;
        const long applicationMs = 650;
        var nextSlot = (window.WeaveLockBudgetMs ?? 600) + (window.EstimatedLatencyMs ?? 0) + (window.SafetyMarginMs ?? 0);
        var earliest = window.RemainingWeaveCapacity >= 2 ? nextSlot : Math.Max(nextSlot, window.GcdRemainingMs ?? 0);
        return remainingMs >= Math.Max(minimumLeadMs, earliest + applicationMs);
    }
}
