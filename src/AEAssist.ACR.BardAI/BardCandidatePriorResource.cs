using System.Reflection;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;

namespace AEAssist.ACR.BardAI;

/// <summary>
/// **候选级先验的启动装载**：把嵌入 DLL 的 `candidate-prior.json` 读成
/// <see cref="BardCandidatePrior"/>，读不出就让这次装配失败。
///
/// <para>
/// 与 <see cref="BardModelBundleResource"/> 是同一种接线、不同的东西：那份给**状态**估值，
/// 这份给**动作**打分。前者烘焙进生产之前有认证门，这里没有——它的采纳判据是配对读数
/// （32 seed +0.95 % / 留出 64 seed +0.69 %，CI 下界都为正），而不是 certification 档位。
/// </para>
/// <para>
/// <b>失败即抛出，不降级。</b>理由与值模型那一侧相同：悄悄退回"没有先验"会让一次坏产物
/// 表现成"装了没差别"，而这类症状只能靠好几轮读数才看得出来。
/// </para>
/// </summary>
public static class BardCandidatePriorResource
{
    /// <summary>
    /// 嵌入资源的逻辑名。与 <c>AEAssist.ACR.BardAI.csproj</c> 里那条
    /// <c>EmbeddedResource</c> 的 <c>LogicalName</c> 必须逐字相同。
    /// </summary>
    public const string ResourceName = "AEAssist.ACR.BardAI.candidate-prior.json";

    /// <summary>装载先验。</summary>
    /// <exception cref="InvalidDataException">资源缺失或产物形状不对。</exception>
    public static BardCandidatePrior Load()
    {
        var json = ReadJson();
        return BardCandidatePrior.TryParse(json)
            ?? throw new InvalidDataException(
                $"the candidate prior '{ResourceName}' is embedded but not a candidate prior fit; " +
                "regenerate it with 'AEAssist4.BardAI.Trainer eval fit-candidates --json=<pairs dump> " +
                "--out=src/AEAssist.ACR.BardAI/Resources/candidate-prior.json'.");
    }

    /// <summary>只读原始 JSON；给测试与诊断用。</summary>
    public static string ReadJson()
    {
        var assembly = typeof(BardCandidatePriorResource).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidDataException(
                $"the candidate prior '{ResourceName}' is not embedded in {assembly.GetName().Name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
