using System.Reflection;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI;

/// <summary>
/// **L2 位策略的启动装载**：把嵌入 DLL 的 `directive-policy.txt` 读成 <see cref="DirectiveNet"/>。
///
/// <para>
/// 与 <see cref="BardCandidatePriorResource"/> 是同一种接线：宿主那里只有一个 DLL，所以策略权重
/// 必须是嵌入资源而不是旁边一个文件。区别在**失败语义更硬**——先验缺失还能退回"没有先验"，
/// 而位策略缺失等于指挥层整段消失（每一组都按"放行"处理），那与 T3 验收过的行为不是一个东西，
/// 所以这里读不出来就让整个装配失败。
/// </para>
/// <para>
/// 产物是 G1 蒸馏训练（`two-layer-train --teacher=g1`）的落盘件，逐字节可复现；
/// 重新生成命令写在异常消息里，与先验那份同一个风格。
/// </para>
/// </summary>
public static class DirectivePolicyResource
{
    /// <summary>
    /// 嵌入资源的逻辑名。与 <c>AEAssist.ACR.BardAI.csproj</c> 里那条
    /// <c>EmbeddedResource</c> 的 <c>LogicalName</c> 必须逐字相同。
    /// </summary>
    public const string ResourceName = "AEAssist.ACR.BardAI.directive-policy.txt";

    /// <summary>装载位策略。</summary>
    /// <exception cref="InvalidDataException">资源缺失或产物形状不对。</exception>
    public static DirectiveNet Load()
    {
        var text = ReadText();
        return DirectiveNet.TryParse(text, out var net) && net is not null
            ? net
            : throw new InvalidDataException(
                $"the directive policy '{ResourceName}' is embedded but not a '{DirectiveNet.FormatTag}' document " +
                $"(expected {DirectiveNet.InputCount} inputs and {DirectiveNet.OutputCount} outputs); " +
                "regenerate it with 'AEAssist4.BardAI.Trainer two-layer-train --teacher=g1 " +
                "--model=src/AEAssist.ACR.BardAI/Resources/directive-policy.txt'.");
    }

    /// <summary>只读原始文本；给测试与诊断用。</summary>
    public static string ReadText()
    {
        var assembly = typeof(DirectivePolicyResource).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidDataException(
                $"the directive policy '{ResourceName}' is not embedded in {assembly.GetName().Name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>仅供诊断：这份资源来自哪个程序集（断言"包内那份"与"测试读的那份"同一份时用）。</summary>
    public static Assembly Assembly => typeof(DirectivePolicyResource).Assembly;
}

