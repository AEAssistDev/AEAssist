using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AEAssist4.Analyzers;

/// <summary>
/// AEAS0009：Core 内禁止手写 ImGui 的"成对"调用（Begin/End、Push/Pop、TreeNode…）。
///
/// 判据只看两件事：调用的是 <c>Dalamud.Bindings.ImGui.ImGui</c> 上的静态方法，并且那个方法名在
/// <see cref="PairedCalls"/> 里。名字表按"有没有一个 ImRaii / ImGuiEx 的等价物"挑的，不是按
/// "所有 ImGui API"——`SameLine` / `Separator` / `Button` 这类本来就不需要配对，禁它们只会逼人
/// 为了过检查去包一层没有内容的东西。
///
/// <para><b>豁免面是命名空间 <c>AEAssist4.ImGuiEx.*</c></b>：那是唯一允许手写 ImGui 的地方
/// （封装层自己就得调裸 API）。按命名空间而不是按程序集名判，是为了让"这条规则在哪个编译里跑"与
/// "哪里允许手写"各管一件事：ImGuiEx 的封装只要写在自己的命名空间里就天然豁免。
/// 模拟器不挂这个分析器（它没有 Analyzers 引用），所以它 OpenGL 后端那几处也天然豁免。</para>
///
/// <para><b>为什么必须有这条规则</b>：栈不平衡的症状是"界面错位/整屏不画"，而它没有异常、没有日志，
/// 只靠 review 看不住（`BeginChild` 与 `EndChild` 可以隔几百行）。S17 之前那一版尝试用 DEBUG 计数器
/// 检测（`StackAudit`），结果是恒真的空转——真正的解法是让手写这件事**编不过**。</para>
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NoManualImGuiPairingAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "AEAS0009";

    /// <summary>ImGui 那个静态类的元数据名（分析器不引用 Dalamud，只按名字认）。</summary>
    private const string ImGuiType = "Dalamud.Bindings.ImGui.ImGui";

    /// <summary>允许手写 ImGui 的命名空间前缀。</summary>
    private const string ExemptNamespacePrefix = "AEAssist4.ImGuiEx";

    /// <summary>
    /// 成对的调用。分成两类看：Begin/End 一族与 Push/Pop 一族——两族都可以用
    /// <c>ImRaii</c> 或 <c>AEAssist4.ImGuiEx</c> 的封装替掉，区别只是封装的形状。
    /// </summary>
    private static readonly ImmutableHashSet<string> PairedCalls = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        // 窗口与容器
        "Begin",
        "End",
        "BeginChild",
        "EndChild",
        "BeginGroup",
        "EndGroup",
        "BeginCombo",
        "EndCombo",
        "BeginTabBar",
        "EndTabBar",
        "BeginTabItem",
        "EndTabItem",
        "BeginMenu",
        "EndMenu",
        "BeginTable",
        "EndTable",
        "TreeNode",
        "TreePop",
        // 弹出层 / tooltip
        "BeginPopup",
        "EndPopup",
        "BeginTooltip",
        "EndTooltip",
        // 栈
        "PushStyleColor",
        "PopStyleColor",
        "PushStyleVar",
        "PopStyleVar",
        "PushID",
        "PopID",
        "PushFont",
        "PopFont",
        "PushItemWidth",
        "PopItemWidth",
        "PushClipRect",
        "PopClipRect",
        "PushTextWrapPos",
        "PopTextWrapPos");

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        title: "禁手写成对的 ImGui 调用",
        messageFormat: "不得手写 ImGui.{0}()：成对的 Begin/End、Push/Pop 一律走 ImRaii 或 AEAssist4.ImGuiEx 的封装（漏一次配对就是界面错位，且没有任何异常与日志）",
        category: "Architecture",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics
        => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.InvocationExpression);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;

        // 先按语法粗筛：`ImGui.Xxx(` 之外的东西连符号都不用解。
        var name = invocation.Expression switch
        {
            MemberAccessExpressionSyntax member when member.Name.Identifier.ValueText is { } method => method,
            _ => null,
        };
        if (name is null || !PairedCalls.Contains(name))
            return;

        if (context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is not IMethodSymbol methodSymbol)
            return;
        if (methodSymbol.ContainingType?.ToDisplayString() != ImGuiType)
            return;

        if (IsExemptNamespace(context.ContainingSymbol))
            return;

        context.ReportDiagnostic(Diagnostic.Create(Rule, invocation.GetLocation(), name));
    }

    private static bool IsExemptNamespace(ISymbol? symbol)
    {
        for (var container = symbol; container is not null; container = container.ContainingSymbol)
        {
            if (container is INamespaceSymbol ns
                && ns.ToDisplayString().StartsWith(ExemptNamespacePrefix, StringComparison.Ordinal))
                return true;
        }

        return false;
    }
}
