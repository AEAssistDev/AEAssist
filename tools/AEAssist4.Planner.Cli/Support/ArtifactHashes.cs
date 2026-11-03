using System.Globalization;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;

namespace AEAssist4.Planner.Cli;

/// <summary>
/// 产物头的四个哈希工具方法。
///
/// <para>
/// 它们是"这次跑用的到底是什么"的凭据，每个都由对应的真实事实拼成：
/// 事实表的内容、模型相关的读数、策略的名字。
/// 事实表哈希与机制哈希只许调 <see cref="PlanModelIdentity"/>，不许在调用侧再拼一次串。
/// </para>
/// </summary>
internal static class ArtifactHashes
{
    // 事实表哈希：共享层的唯一定义。
    internal static string FactsHashOf() => PlanModelIdentity.FactsHash;

    // 机制哈希：共享层的唯一定义（起点状态从内核拿）。
    internal static string MechanicsHashOf(IPlanningKernel kernel) =>
        PlanModelIdentity.MechanicsHashOf(((BardPlanningKernel)kernel).CreateStart());

    // 模型哈希：这次产出的标签规模与 V 的量级（标签口径变了它就会变）。
    internal static string ModelHashOf(int labelCount, float value) =>
        Sha256(string.Create(CultureInfo.InvariantCulture, $"labels={labelCount};v={value:F4}"));

    // 策略哈希：策略名 + schema（换策略必须换哈希）。
    internal static string PolicyHashOf(string policyName) =>
        Sha256($"{policyName};{PlannerArtifactHeader.CurrentSchema};{PlannerArtifactHeader.CurrentVersion}");

    internal static string Sha256(string value) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(value)));
}
