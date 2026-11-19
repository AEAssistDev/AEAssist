namespace AEAssist4.CombatRoutine.Training;

/// <summary>
/// 重放与保真测量共用的稳定字符串/阈值。测试与报告按这些值判断"没打出去"的原因，改字面量会同时改两侧。
/// </summary>
public static class FidelityReplayFacts
{
    /// <summary>日志 `damage.guid` 里状态伤害的偏移：`guid = 1_000_000 + statusId`。</summary>
    public const uint StatusGuidOffset = 1_000_000;

    /// <summary>世界已接收、但战斗结束前没轮到的尝试所带的拒绝理由。</summary>
    public const string StrandedQueueReason = "queued but never fired before the fight ended";
}
