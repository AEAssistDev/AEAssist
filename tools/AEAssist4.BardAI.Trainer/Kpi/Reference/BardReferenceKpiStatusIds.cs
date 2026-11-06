using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 参考侧读到的状态 id。**不另建一份 id 字面量**：状态 id 取包内的权威表 <see cref="BardStatusIds"/>，
/// 事件侧只是加 <see cref="FflogsV2Gauge.StatusIdOffset"/>（buff / debuff 事件的 `ability.guid`
/// = 状态 id + 1 000 000）。
///
/// 证据（2026-10-25，本机探针；一次性脚本，不入库）：在 `artifacts/fflogs/v2-101-a195/cTRQmJwVN4rjF63H/f15`
/// （`meta.bardActorId = 195`，20 354 条事件）上逐条对齐：
///   * `cast 101`（猛者强击）5 发 → 目标为诗人的 `1000125` 五发全落在 cast 之后 531..535 ms；
///     同刻其它候选状态的最近一发都在 1 200 ms 之外。
///   * `cast 118`（战斗之声）5 发 → `1000141` 全在 +623..667 ms。
///   * `cast 25785`（光明神的最终乐章）5 发 → `1002964` 在 +623..624 ms、`1003863`（返场余音 proc）
///     在 +0 ms；两者由同一次施法授予，用时长区分（2 964 是 20 s 的增伤、3 863 是 30 s 的 proc），
///     参考侧要的是前者。
///   * `cast 107`（纷乱箭）5 发 → `1000128` / `1003862` 都在 +0..1 ms。
///   * `cast 7406`（烈毒咬箭）4 发 → boss 身上的 `1001200` 在 +1 290..1 294 ms 且 `duration = 45000`；
///     `cast 7407`（狂风蚀箭）4 发同理对应 `1001201`。
///   * 鹰眼 `1003861` 在同一份数据里出现 51 次，每次都在某个武器技能的 cast 之后 200 ms 内，且与
///     51 发辉煌箭（7 409）一一对应——它是武器技能掷出的 proc，不由单一 cast 触发，所以它的证据是
///     "施加点贴着武器技能、且被吃 proc 的那一发跟在后面"，不是"某条 cast 1:1 对齐"。
///   * 另一份独立缓存 `v2-101-a10/nNGd68rLvMRhJTHq/f1` 的计数：`1000125`×5、`1000141`×5、
///     `1001200` / `1001201` 各 15 且 `duration = 45000`、`1003861`×46、`1002692`×8，与上表一致。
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

    /// <summary>
    /// 三条爆发 buff 的时长回落值（毫秒）：实测事件带 `duration = 20000`，本值只在缺字段时使用；
    /// 与包内 `BardRolloutRules.BurstBuffDurationMs` 同值（那个是 internal，训练器读不到）。
    /// </summary>
    public const long BurstBuffDurationFallbackMs = 20_000;

    /// <summary>鹰眼的时长回落值（毫秒）：实测 `duration = 30000`，只在缺字段时使用。</summary>
    public const long HawksEyeDurationFallbackMs = 30_000;
}

