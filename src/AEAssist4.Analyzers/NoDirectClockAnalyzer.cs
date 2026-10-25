using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AEAssist4.Analyzers;

/// <summary>
/// AEAS0008：禁在 Core 里直接取时间。
///
/// 全仓只有一个"现在"：`IClock.ElapsedMs`（插件启动起的单调毫秒，Framework/Services/Clock.cs）。
/// 帧时间轴内则一律用 `frame.Header.SampledAtMs`——它是这个时钟的每帧采样，不该重复取。
///
/// 禁的是三类历史上真的被混用过的取法：`Environment.TickCount64`（自开机、15.6ms 粒度，
/// 与帧时钟不同起点）、`DateTime.Now/UtcNow`（墙上时钟，会被 NTP/用户/时区回拨）、
/// `Stopwatch.GetTimestamp()/StartNew()`（自开机，插件级基准要靠 IClock 减掉启动点）。
/// 混用的后果不是"差一点点"：plan 的步骤预算算的是两个时间戳之差，跨时基会变成大负数而静默失效。
///
/// 白名单是唯一实现 `Clock` 本身——它每一行都是这条规则要禁的 API，而"恰好一个类型例外"
/// 正是这条规则想表达的意思（同 AEAS0003 放行 App）。用 `#pragma` 会把实现细节摊在源码里，
/// 还容易被顺手搬走。
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NoDirectClockAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "AEAS0008";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        title: "禁直接取时间",
        messageFormat: "不得直接使用 {0}；帧内用 frame.Header.SampledAtMs，帧外用 IClock（Framework/Services/Clock.cs）",
        category: "Time",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "全仓只有一个单调时钟 IClock；帧时间轴内一律用 frame.Header.SampledAtMs。");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics
        => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeMemberAccess, SyntaxKind.SimpleMemberAccessExpression);
        // `using static System.Environment;` 之后可以直接写 TickCount64——没有成员访问节点，
        // 只能从标识符本身找绑定。
        context.RegisterSyntaxNodeAction(AnalyzeIdentifier, SyntaxKind.IdentifierName);
    }

    private static void AnalyzeMemberAccess(SyntaxNodeAnalysisContext context)
    {
        var node = (MemberAccessExpressionSyntax)context.Node;
        Report(context, context.SemanticModel.GetSymbolInfo(node).Symbol, node);
    }

    private static void AnalyzeIdentifier(SyntaxNodeAnalysisContext context)
    {
        // 成员访问里右侧那个标识符由上面那条处理，别报两次。
        if (context.Node.Parent is MemberAccessExpressionSyntax access && access.Name == context.Node)
            return;
        Report(context, context.SemanticModel.GetSymbolInfo(context.Node).Symbol, context.Node);
    }

    private static void Report(SyntaxNodeAnalysisContext context, ISymbol? symbol, SyntaxNode node)
    {
        if (symbol is not (IMethodSymbol or IPropertySymbol or IFieldSymbol))
            return;
        var owner = symbol.ContainingType?.ToDisplayString();
        if (owner is null || !IsForbidden(owner, symbol.Name))
            return;
        if (IsAllowedClockOwner(context.ContainingSymbol as INamedTypeSymbol ?? context.ContainingSymbol?.ContainingType))
            return;
        context.ReportDiagnostic(Diagnostic.Create(Rule, node.GetLocation(), $"{owner}.{symbol.Name}"));
    }

    private static bool IsForbidden(string containingType, string memberName) => containingType switch
    {
        "System.Environment" => memberName is "TickCount" or "TickCount64",
        "System.DateTime" or "System.DateTimeOffset" => memberName is "Now" or "UtcNow",
        "System.Diagnostics.Stopwatch" => memberName is "GetTimestamp" or "StartNew",
        _ => false,
    };

    private static bool IsAllowedClockOwner(INamedTypeSymbol? type) =>
        type?.ToDisplayString() == "AEAssist4.Framework.Services.Clock";
}
