using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AEAssist4.Analyzers;

/// <summary>
/// AEAS0011：生产侧禁用互斥原语。
///
/// 单线程下 `lock` / `Monitor` / `Concurrent*` 没有正确性收益，却把一次帧内调用变成可能阻塞的调用，
/// 还留下"这里也许被另一条线程碰"的错觉——宿主卡帧往往从这把锁开始。
///
/// 不含 `Volatile` / `Interlocked`：宿主用它们发布**不可变快照**（`RotationManager._sessions`、
/// `CombatFramePublisher._plan`），是热重载时整体换表的手段，不是互斥；一并禁掉只会逼出一串无差别豁免。
///
/// `[ThreadStatic]` / `AsyncLocal` / `ThreadLocal` 一并禁：它们让"当前线程"成为隐式参数，
/// 一旦调用方换线程，读到的就是另一个值。
///
/// 唯一合法接缝是与后台 IO 交接的少数类型（原子写盘、职业包目录），在类型上标
/// `[SuppressMessage("AEAssist4", "AEAS0011", Justification = "…")]`；编译器按标准抑制机制处理，
/// 分析器自己不做豁免判断——否则豁免会藏进分析器代码里。
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NoSharedMutableStateAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "AEAS0011";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        title: "生产侧禁用互斥原语",
        messageFormat: "生产侧不得使用 {0}：状态只归框架线程；确属后台 IO 接缝的，在类型上标 [SuppressMessage(\"AEAssist4\", \"AEAS0011\", Justification = \"…\")]",
        category: "Threading",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "单线程生产侧不得使用 lock、Monitor、Concurrent 集合与 ThreadStatic/AsyncLocal/ThreadLocal。");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics
        => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeLock, SyntaxKind.LockStatement);
        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
        context.RegisterSyntaxNodeAction(AnalyzeMemberAccess, SyntaxKind.SimpleMemberAccessExpression);
        context.RegisterSyntaxNodeAction(AnalyzeAttribute, SyntaxKind.Attribute);
    }

    private static void AnalyzeLock(SyntaxNodeAnalysisContext context)
        => context.ReportDiagnostic(Diagnostic.Create(Rule, context.Node.GetLocation(), "lock 语句"));

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var node = (InvocationExpressionSyntax)context.Node;
        if (context.SemanticModel.GetSymbolInfo(node).Symbol is not IMethodSymbol method)
            return;
        var owner = method.ContainingType?.ToDisplayString();
        if (owner is null)
            return;
        if (owner is "System.Threading.Monitor"
            || owner.StartsWith("System.Collections.Concurrent.", System.StringComparison.Ordinal))
            context.ReportDiagnostic(Diagnostic.Create(Rule, node.GetLocation(), $"{owner}.{method.Name}"));
    }

    private static void AnalyzeMemberAccess(SyntaxNodeAnalysisContext context)
    {
        var node = (MemberAccessExpressionSyntax)context.Node;
        if (context.SemanticModel.GetSymbolInfo(node).Symbol is not IPropertySymbol property)
            return;
        var owner = property.ContainingType?.ToDisplayString();
        if (owner is "System.Threading.Monitor"
            || (owner is not null && owner.StartsWith("System.Collections.Concurrent.", System.StringComparison.Ordinal)))
            context.ReportDiagnostic(Diagnostic.Create(Rule, node.GetLocation(), $"{owner}.{property.Name}"));
    }

    private static void AnalyzeAttribute(SyntaxNodeAnalysisContext context)
    {
        var node = (AttributeSyntax)context.Node;
        if (context.SemanticModel.GetTypeInfo(node).Type?.ToDisplayString() is { } type
            && type is "System.ThreadStaticAttribute" or "System.Threading.AsyncLocal`1" or "System.Threading.ThreadLocal`1")
            context.ReportDiagnostic(Diagnostic.Create(Rule, node.GetLocation(), type));
    }
}
