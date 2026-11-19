using System.Security.Cryptography;
using System.Text;

using AEAssist.ACR.BardAI.Policy;

namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>候选域扣留规则在什么条件下生效。</summary>
internal enum HoldMode
{
    /// <summary>本圈爆发窗头还没交齐时（锚点有效且 <c>BurstStepIndex &lt; BurstHead.Count</c>）。</summary>
    BurstHead,

    /// <summary>全程（诊断用：把一个动作真的从候选域里拿掉）。</summary>
    Always,
}

/// <summary>
/// 候选域扣留规则：满足条件时把 <see cref="Actions"/> 里的动作剔出候选域。
///
/// <para>
/// 它只服务评估：<see cref="PairedScenarioCommand"/> 用它把「扣住某一发」当成一次可配对的装配差异
/// 来表达，而不必改生产包的裁剪 ledger。判据与当年那次撤销过的改动同形
/// （`artifacts/analysis/value-iter-2.md`：锚点有效 + 窗头没交齐）。
/// </para>
/// </summary>
/// <param name="Actions">被扣留的动作（规范 id）。</param>
/// <param name="Mode">生效条件。</param>
internal sealed record HoldRule(IReadOnlyList<uint> Actions, HoldMode Mode)
{
    /// <summary>不扣留任何候选。</summary>
    public static HoldRule None { get; } = new([], HoldMode.BurstHead);

    /// <summary>是否会真的剔掉候选。</summary>
    public bool IsActive => Actions.Count > 0;
}

/// <summary>
/// 一次评估里被判定的**策略装配**：排班表 + 两个排班容差 + 候选域扣留规则。
///
/// <para>
/// 配对评估的前提是「两侧只差被判定的那一项」，所以两侧的**全部**可调面都要能装进一个值里，
/// 并且能压成一个指纹：指纹相同就是「其实没换」，`--paired` 当场拒绝。
/// 装配指纹 = <see cref="ScheduleFingerprint"/> 的原文（排班表 + 两个容差）再拼上扣留规则，
/// 所以它既覆盖 `scenario-v1` 报告里的 `scheduleHash`，又覆盖报告里没有的那一项。
/// </para>
/// <para>
/// <see cref="Label"/> 只是人读的名字，**不进指纹**：换个标签不算换了装配。
/// </para>
/// </summary>
/// <param name="Label">人读标签（进报告与快照，不进指纹）。</param>
/// <param name="Plan">排班表。</param>
/// <param name="Parameters">两个排班容差。</param>
/// <param name="Hold">候选域扣留规则。</param>
internal sealed record PolicyAssembly(
    string Label,
    SchedulePlan Plan,
    BardPolicyParameters Parameters,
    HoldRule Hold)
{
    /// <summary>生产出厂装配：`SchedulePlan.Default` + `BardPolicyParameters.Default`，不扣留候选。</summary>
    public static PolicyAssembly Default { get; } =
        new("production-default", SchedulePlan.Default, BardPolicyParameters.Default, HoldRule.None);

    /// <summary>排班指纹（只覆盖排班表与两个容差，与 `scenario-v1` 的 `scheduleHash` 同口径）。</summary>
    public string ScheduleHash => ScheduleFingerprint.Of(Plan, Parameters);

    /// <summary>装配指纹：排班原文 + 扣留规则，SHA-256 小写十六进制。</summary>
    public string Hash => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(CanonicalText())));

    /// <summary>指纹覆盖的原文（两个装配指纹不同时，先看这里差在哪一行）。</summary>
    public string CanonicalText()
    {
        var builder = new StringBuilder();
        builder.Append("policy-assembly-v1\n");
        builder.Append(ScheduleFingerprint.CanonicalText(Plan, Parameters));
        foreach (var actionId in Hold.Actions)
            builder.Append("hold ").Append(actionId).Append('\n');
        if (Hold.IsActive)
            builder.Append("hold-mode ").Append(Hold.Mode == HoldMode.Always ? "always" : "burst-head").Append('\n');
        return builder.ToString();
    }

    /// <summary>装配的一行人读摘要（控制台与报告的 `baseline=` / `candidate=` 行）。</summary>
    public string Describe() => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"{Label} hash={Hash} scheduleHash={ScheduleHash} "
        + $"songCutWeaveLeadMs={Parameters.SongCutWeaveLeadMs} burstStepSkipGraceMs={Parameters.BurstStepSkipGraceMs} "
        + $"hold={(Hold.IsActive ? string.Join(',', Hold.Actions) + "/" + (Hold.Mode == HoldMode.Always ? "always" : "burst-head") : "-")}");
}
