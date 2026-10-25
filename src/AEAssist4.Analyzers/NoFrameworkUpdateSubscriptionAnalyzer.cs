using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AEAssist4.Analyzers;

/// <summary>
/// AEAS0003：禁直接订阅 IFramework.Update。每帧逻辑须实现 IFrameworkUpdate（声明 Priority），由 App 统一收集。
/// 整个 Core 唯一的 IFramework.Update 入口在 App（白名单 AEAssist4.App）。
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NoFrameworkUpdateSubscriptionAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "AEAS0003";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        title: "禁直接订阅 IFramework.Update",
        messageFormat: "不得直接 IFramework.Update += ...；实现 IFrameworkUpdate（声明 Priority）由 App 统一收集（唯一入口在 App）",
        category: "Architecture",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics
        => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.AddAssignmentExpression);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context)
    {
        var assign = (AssignmentExpressionSyntax)context.Node;
        if (context.SemanticModel.GetSymbolInfo(assign.Left).Symbol is not IEventSymbol ev) return;
        if (ev.Name != "Update") return;

        var owner = ev.ContainingType;
        if (owner is null || owner.Name != "IFramework"
            || !owner.ContainingNamespace.ToDisplayString().StartsWith("Dalamud", System.StringComparison.Ordinal))
            return;

        // App 是唯一允许的 Update 入口。
        var containingType = context.ContainingSymbol as INamedTypeSymbol ?? context.ContainingSymbol?.ContainingType;
        if (IsAllowedFrameworkUpdateOwner(containingType))
            return;

        context.ReportDiagnostic(Diagnostic.Create(Rule, assign.GetLocation()));
    }

    private static bool IsAllowedFrameworkUpdateOwner(INamedTypeSymbol? type) =>
        type?.ToDisplayString() == "AEAssist4.App";
}
