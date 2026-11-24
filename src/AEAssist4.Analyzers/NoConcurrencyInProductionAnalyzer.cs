using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AEAssist4.Analyzers;

/// <summary>
/// AEAS0010：生产侧禁用线程、并行与阻塞等待。
///
/// 宿主与生产级 ACR 只跑在 Dalamud 框架线程上：`App` 是唯一的 `IFramework.Update` 订阅点
/// （AEAS0003），每帧逻辑由它同步驱动，游戏内存、ACR 决策、ImGui 都只在这条线程上碰。
/// 引入后台线程的代价不是"多一段并发代码"，而是状态被两条线程看到、帧内可见性与顺序不再由
/// 代码顺序保证、热重载时线程可能活过 `AssemblyLoadContext`。
///
/// 本规则禁两类写法：
/// 1. 引入新执行流：`Task.Run` / `TaskFactory.StartNew` / `Parallel.*` / `ThreadPool` /
///    `new Thread` / `Timer` / `Channel` / `CancellationTokenSource` / 返回裸 `Task` 或 `void`
///    的 `async` 方法。
/// 2. 在框架线程上阻塞：`Task.Wait` / `Task&lt;T&gt;.Result` / `GetAwaiter().GetResult()` /
///    `Thread.Sleep` / `Task.Delay(...).Wait()`。热重载已经会在框架线程上同步等一次 UI 会话排空，
///    再叠一次无界等待就是死锁。
///
/// 返回 `ContextFreeTask` / `ValueTask` 的 `async` 方法不受限制：它们不捕获同步上下文，是 Core
/// 异步出口的既定形态。确有必要的接缝用 `[SuppressMessage("AEAssist4", "AEAS0010", Justification = "…")]`
/// （类型级或方法级均可，编译器按标准抑制机制处理），这样"哪里可以有线程"在源码里只有那几处。
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NoConcurrencyInProductionAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "AEAS0010";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        title: "生产侧禁用线程与阻塞等待",
        messageFormat: "生产侧不得使用 {0}：宿主与 ACR 只在框架线程同步执行（见 AEAS0003）；确需线程的接缝用 [SuppressMessage(\"AEAssist4\", \"AEAS0010\")] 标注并写明理由",
        category: "Threading",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "宿主与生产级 ACR 必须单线程：禁止 Task.Run、Parallel、Thread、Timer、Channel 与在框架线程上的阻塞等待。");

    private static readonly ImmutableHashSet<string> ConcurrentTypes = ImmutableHashSet.Create(
        "System.Threading.Thread",
        "System.Threading.Timer",
        "System.Threading.PeriodicTimer",
        "System.Threading.SemaphoreSlim",
        "System.Threading.Semaphore",
        "System.Threading.Mutex",
        "System.Threading.ManualResetEvent",
        "System.Threading.ManualResetEventSlim",
        "System.Threading.AutoResetEvent",
        "System.Threading.CountdownEvent",
        "System.Threading.Barrier",
        "System.Threading.ReaderWriterLockSlim",
        "System.Threading.CancellationTokenSource",
        "System.Threading.ThreadLocal");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics
        => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
        context.RegisterSyntaxNodeAction(AnalyzeObjectCreation, SyntaxKind.ObjectCreationExpression);
        context.RegisterSyntaxNodeAction(AnalyzeMemberAccess, SyntaxKind.SimpleMemberAccessExpression);
        context.RegisterSyntaxNodeAction(AnalyzeAsyncMethod, SyntaxKind.MethodDeclaration, SyntaxKind.LocalFunctionStatement);
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var node = (InvocationExpressionSyntax)context.Node;
        if (context.SemanticModel.GetSymbolInfo(node).Symbol is not IMethodSymbol method)
            return;
        var owner = method.ContainingType?.ToDisplayString();
        if (owner is not null && IsForbiddenCall(owner, method.Name))
            context.ReportDiagnostic(Diagnostic.Create(Rule, node.GetLocation(), $"{owner}.{method.Name}"));
    }

    private static void AnalyzeObjectCreation(SyntaxNodeAnalysisContext context)
    {
        var node = (ObjectCreationExpressionSyntax)context.Node;
        if (context.SemanticModel.GetTypeInfo(node).Type?.ToDisplayString() is not { } type)
            return;
        if (ConcurrentTypes.Contains(type))
            context.ReportDiagnostic(Diagnostic.Create(Rule, node.GetLocation(), type));
    }

    private static void AnalyzeMemberAccess(SyntaxNodeAnalysisContext context)
    {
        var node = (MemberAccessExpressionSyntax)context.Node;
        if (context.SemanticModel.GetSymbolInfo(node).Symbol is not IPropertySymbol property)
            return;
        var owner = property.ContainingType?.ToDisplayString();
        if (owner is not null && owner.StartsWith("System.Threading.Tasks.Task<", System.StringComparison.Ordinal)
            && property.Name == "Result")
            context.ReportDiagnostic(Diagnostic.Create(Rule, node.GetLocation(), $"{owner}.Result"));
    }

    private static void AnalyzeAsyncMethod(SyntaxNodeAnalysisContext context)
    {
        SyntaxTokenList modifiers;
        SyntaxNode declared;
        if (context.Node is MethodDeclarationSyntax method)
        {
            modifiers = method.Modifiers;
            declared = method;
        }
        else if (context.Node is LocalFunctionStatementSyntax local)
        {
            modifiers = local.Modifiers;
            declared = local;
        }
        else
        {
            return;
        }

        if (!modifiers.Any(SyntaxKind.AsyncKeyword))
            return;
        if (context.SemanticModel.GetDeclaredSymbol(declared, context.CancellationToken) is not IMethodSymbol symbol)
            return;
        if (IsContextFree(symbol.ReturnType))
            return;
        context.ReportDiagnostic(Diagnostic.Create(Rule, context.Node.GetLocation(), "async 返回裸 Task/void"));
    }

    private static bool IsContextFree(ITypeSymbol type) => type.ToDisplayString() is
        "AEAssist4.Framework.Async.ContextFreeTask" or "System.Threading.Tasks.ValueTask" or
        "System.Threading.Tasks.ValueTask<T>";

    private static bool IsForbiddenCall(string owner, string member) => owner switch
    {
        "System.Threading.Tasks.Task" => member is "Run" or "Wait" or "WaitAll" or "WaitAny" or "Delay",
        "System.Threading.Tasks.TaskFactory" => member is "StartNew",
        "System.Threading.Tasks.Parallel" => member is "For" or "ForEach" or "Invoke",
        "System.Threading.ThreadPool" => member is "QueueUserWorkItem" or "UnsafeQueueUserWorkItem",
        "System.Threading.Thread" => member is "Sleep" or "SpinWait",
        "System.Threading.SpinWait" => member is "SpinUntil",
        "System.Threading.Channels.Channel" => member is "CreateBounded" or "CreateUnbounded",
        "System.Threading.CancellationTokenSource" => member is "CreateLinkedTokenSource",
        "System.Runtime.CompilerServices.TaskAwaiter" => member is "GetResult",
        "System.Runtime.CompilerServices.TaskAwaiter`1" => member is "GetResult",
        _ => false,
    };
}
