using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Ai;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// 一条 plan 序列步骤的纯值声明：键、动作、插槽时机、倒计时与失败策略。
/// BardAI 包的固定起手表与训练器的对照组都用这一份形状，见 <see cref="BardOpeners"/>。
/// </summary>
/// <remarks>
/// 这里没有超时字段：步骤预算由宿主按动作种类给（动作 1 秒、药水 1.5 秒），不从这一层调。
/// Failure/Retries 对药水/道具步骤不生效——那类失败由宿主兜底（跳过本步、不中止 plan）。
/// </remarks>
internal readonly record struct SequenceStep(
    // 步骤键（plan 内唯一）。
    string Key,
    // 要执行的动作；null 表示等待。
    ActionCatalogKey? Action,
    // 插槽时机：Asap 有位置就放，SecondHalf 等本 GCD 后半段。
    WeaveTiming Weave,
    // 提交前是否先关掉本 GCD 周期（GCD 步骤用：这一拍打完就不再插东西，等下个 GCD）。
    bool HoldGcdCycle = false,
    // 起手倒计时偏移毫秒。
    long? CountdownMs = null,
    // 失败策略。
    PlanFailurePolicy Failure = PlanFailurePolicy.Retry,
    // 重试次数。
    int Retries = 2)
{
    /// <summary>
    /// GCD 步骤：以 GCD 周期为拍子。提交前先关掉本周期剩下的窗口（这一拍不再插任何技能），等下个 GCD 才打出去。
    /// </summary>
    /// <remarks>
    /// 失败策略默认 <see cref="PlanFailurePolicy.Skip"/>，**不是 Retry**：起手序列里一次没等到确认的 GCD
    /// 不该把整段起手毙掉。
    /// 真机故障（2026-10-17）：起手第 05 步 `venomous-bite` 连打三发都没等到执行事件，于是整段
    /// `opener.1g100` 中止（`AttemptTimedOut`），后面的药水 / Raging Strikes / Radiant Finale /
    /// Empyreal Arrow 一个都没按计划走——爆发的对齐全丢。
    /// 代价对比很清楚：跳过本步只损失一个 GCD，而那一发本来还有规则表兜着（填充 GCD 永远可用、
    /// 爆发技与 DoT 各有自己的规则），中止则损失整段序列。
    /// </remarks>
    public static SequenceStep Gcd(ActionCatalogKey key, long? countdown = null, PlanFailurePolicy failure = PlanFailurePolicy.Skip)
        => new(key.Value, key, WeaveTiming.Asap, HoldGcdCycle: true, CountdownMs: countdown, Failure: failure);

    /// <summary>
    /// 能力技步骤。一个 GCD 后面声明几个 O 步就是要占几个插槽——不需要额外声明"允许第三插"。
    /// </summary>
    public static SequenceStep Ogcd(
        ActionCatalogKey key,
        WeaveTiming weave = WeaveTiming.Asap,
        PlanFailurePolicy failure = PlanFailurePolicy.Retry,
        long? countdown = null)
        => new(key.Value, key, weave, CountdownMs: countdown, Failure: failure);

    /// <summary>给一整段序列编上序号码（"01.windbite"、"02.battle-voice"…），键本身可读又能看出次序。</summary>
    public static SequenceStep[] Number(params SequenceStep[] steps)
        => steps.Select((step, index) => step with { Key = $"{index + 1:D2}.{step.Key}" }).ToArray();
}
