using AEAssist4.CombatRoutine.JobFacts;

namespace AEAssist.ACR.MachinistAI;

// 扇形的一次扫描结果，供选招、毒菌刷新预测和自动选敌评分共用。
internal readonly record struct MachinistConeCoverage(int Hits, bool IncludesTarget, long? ThirdDotRemainingMs, long MissingDotMs)
{
    public bool IsPack => Hits >= MachinistJobFacts.AoeMinimumTargets;

    public bool NeedsBioblaster(long delayMs)
        => ThirdDotRemainingMs <= delayMs + MachinistJobFacts.BioblasterRefreshMs;
}
