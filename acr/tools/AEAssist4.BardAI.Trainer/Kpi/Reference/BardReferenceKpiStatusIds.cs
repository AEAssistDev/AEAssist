using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 参考侧读到的状态 id。不另建一份 id 字面量：状态 id 取包内的权威表 <see cref="BardStatusIds"/>，事件侧只是加 <see cref="FflogsV2Gauge.StatusIdOffset"/>（buff / debuff 事件的 `ability.guid` = 状态 id + 1 000 000）。
/// 证据来自一次性本机探针（不入库）：逐条对齐 cast 与随后 531..667 ms 内的状态施加；光明神同刻另有 30 秒的返场余音 proc（3 863），用时长区分。鹰眼是武器技能掷出的 proc，不由单一 cast 触发。
/// </summary>
internal static class BardReferenceKpiStatusIds
{
    /// <summary>猛者强击（125）在事件里的 guid：1000125。</summary>
    public const long RagingStrikes = (long)BardStatusIds.RagingStrikes + FflogsV2Gauge.StatusIdOffset;

    /// <summary>战斗之声（141）在事件里的 guid：1000141。</summary>
    public const long BattleVoice = (long)BardStatusIds.BattleVoice + FflogsV2Gauge.StatusIdOffset;

    /// <summary>光明神的最终乐章增伤（2 964，按尾声层数 2 %/层）在事件里的 guid：1002964。</summary>
    public const long RadiantFinale = (long)BardStatusIds.RadiantFinale + FflogsV2Gauge.StatusIdOffset;

    /// <summary>鹰眼 proc（3 861）在事件里的 guid：1003861；由武器技能掷出、被辉煌箭 / 影噬箭消耗。</summary>
    public const long HawksEye = (long)BardStatusIds.HawksEye + FflogsV2Gauge.StatusIdOffset;

    /// <summary>烈毒咬箭的 debuff（1 200）在事件里的 guid：1001200。</summary>
    public const long CausticBite = (long)BardStatusIds.CausticBite + FflogsV2Gauge.StatusIdOffset;

    /// <summary>狂风蚀箭的 debuff（1 201）在事件里的 guid：1001201。</summary>
    public const long Stormbite = (long)BardStatusIds.Stormbite + FflogsV2Gauge.StatusIdOffset;

    /// <summary>三条爆发 buff 的时长回落值（毫秒）：只在事件缺 `duration` 时使用；与包内 internal 的 `BardRolloutRules.BurstBuffDurationMs` 同值（训练器读不到）。</summary>
    public const long BurstBuffDurationFallbackMs = 20_000;

    /// <summary>鹰眼的时长回落值（毫秒）：只在事件缺 `duration` 时使用。</summary>
    public const long HawksEyeDurationFallbackMs = 30_000;
}
