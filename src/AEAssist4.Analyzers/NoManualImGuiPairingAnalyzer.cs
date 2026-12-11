using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AEAssist4.Analyzers;

/// <summary>
/// AEAS0009：Core 内禁止手写成对 ImGui 调用（Begin/End、Push/Pop、TreeNode、Indent/Unindent 等），须改用 <c>ImRaii</c> 或 <c>AEAssist4.ImGuiEx</c>。
/// 仅拦截 <c>Dalamud.Bindings.ImGui.ImGui</c> 上列入 <see cref="PairedCalls"/> 的静态方法；<c>AEAssist4.ImGuiEx.*</c> 命名空间豁免。
/// 栈不平衡会导致界面错位或整屏不画且无异常日志，须在编译期拦截。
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
    /// 成对的调用。分成两类看：Begin/End（含 Tree/Indent）一族与 Push/Pop 一族——两族都可以用
    /// <c>ImRaii</c> 或 <c>AEAssist4.ImGuiEx</c> 的封装替掉，区别只是封装的形状。
    /// </summary>
    private static readonly ImmutableHashSet<string> PairedCalls = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        // 窗口与容器
        "Begin",
        "End",
        "BeginChild",
        "EndChild",
        "BeginChildFrame",
        "EndChildFrame",
        "BeginGroup",
        "EndGroup",
        "BeginCombo",
        "EndCombo",
        "BeginListBox",
        "EndListBox",
        "BeginTabBar",
        "EndTabBar",
        "BeginTabItem",
        "EndTabItem",
        "BeginMenu",
        "EndMenu",
        "BeginMenuBar",
        "EndMenuBar",
        "BeginMainMenuBar",
        "EndMainMenuBar",
        "BeginTable",
        "EndTable",
        "BeginDisabled",
        "EndDisabled",
        "BeginDragDropSource",
        "EndDragDropSource",
        "BeginDragDropTarget",
        "EndDragDropTarget",
        "TreeNode",
        "TreeNodeEx",
        "TreePush",
        "TreePop",
        "Indent",
        "Unindent",
        // 弹出层 / tooltip
        "BeginPopup",
        "BeginPopupModal",
        "BeginPopupContextItem",
        "BeginPopupContextWindow",
        "BeginPopupContextVoid",
        "EndPopup",
        "BeginTooltip",
        "BeginItemTooltip",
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
        "PopTextWrapPos",
        "PushTabStop",
        "PopTabStop",
        "PushAllowKeyboardFocus",
        "PopAllowKeyboardFocus",
        "PushButtonRepeat",
        "PopButtonRepeat");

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
        context.RegisterCompilationStartAction(OnCompilationStart);
    }

    private static void OnCompilationStart(CompilationStartAnalysisContext context)
    {
        var imGuiType = context.Compilation.GetTypeByMetadataName(ImGuiType);
        if (imGuiType is null)
            return;

        context.RegisterSyntaxNodeAction(
            ctx => Analyze(ctx, imGuiType),
            SyntaxKind.InvocationExpression);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context, INamedTypeSymbol imGuiType)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;

        // 先按语法粗筛：支持 `ImGui.Xxx(...)` 与 `using static ...; Xxx(...)`，其余连符号都不用解。
        var name = invocation.Expression switch
        {
            MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
            SimpleNameSyntax simple => simple.Identifier.ValueText,
            _ => null,
        };
        if (name is null || !PairedCalls.Contains(name))
            return;

        if (context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is not IMethodSymbol methodSymbol)
            return;
        if (!SymbolEqualityComparer.Default.Equals(methodSymbol.ContainingType, imGuiType))
            return;

        if (IsExemptNamespace(context.ContainingSymbol))
            return;

        context.ReportDiagnostic(Diagnostic.Create(Rule, invocation.GetLocation(), name));
    }

    private static bool IsExemptNamespace(ISymbol? symbol)
    {
        for (var container = symbol; container is not null; container = container.ContainingSymbol)
        {
            if (container is INamespaceSymbol ns)
            {
                var display = ns.ToDisplayString();
                if (display == ExemptNamespacePrefix
                    || (display.Length > ExemptNamespacePrefix.Length
                        && display.StartsWith(ExemptNamespacePrefix, StringComparison.Ordinal)
                        && display[ExemptNamespacePrefix.Length] == '.'))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
