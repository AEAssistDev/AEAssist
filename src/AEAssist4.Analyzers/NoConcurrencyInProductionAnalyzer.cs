using System;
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
///    `new Thread` / `Timer` / `Channel` / `CancellationTokenSource` / `ThreadLocal&lt;T&gt;` /
///    返回裸 `Task` 或 `void` 的 `async` 方法、局部函数、Lambda 与匿名方法。
/// 2. 在框架线程上阻塞：`Task.Wait` / `Task&lt;T&gt;.Result` / 各类 `*Awaiter.GetResult()` /
///    `Thread.Sleep` / `Task.Delay(...).Wait()`。热重载已经会在框架线程上同步等一次 UI 会话排空，
///    再叠一次无界等待就是死锁。
///
/// 返回 `ContextFreeTask` / `ContextFreeTask&lt;T&gt;` / `ValueTask` / `ValueTask&lt;T&gt;` 的 `async` 方法不受限制：
/// 它们不捕获同步上下文，是 Core 异步出口的既定形态。确有必要的接缝用
/// `[SuppressMessage("AEAssist4", "AEAS0010", Justification = "…")]` 标注。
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

    private static readonly string[] ConcurrentTypeMetadataNames =
    {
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
        "System.Threading.ThreadLocal`1",
    };

    private static readonly string[] AwaiterMetadataNames =
    {
        "System.Runtime.CompilerServices.TaskAwaiter",
        "System.Runtime.CompilerServices.TaskAwaiter`1",
        "System.Runtime.CompilerServices.ConfiguredTaskAwaitable+ConfiguredTaskAwaiter",
        "System.Runtime.CompilerServices.ConfiguredTaskAwaitable`1+ConfiguredTaskAwaiter",
        "System.Runtime.CompilerServices.ValueTaskAwaiter",
        "System.Runtime.CompilerServices.ValueTaskAwaiter`1",
        "System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable+ConfiguredValueTaskAwaiter",
        "System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable`1+ConfiguredValueTaskAwaiter",
    };

    private static readonly string[] ContextFreeMetadataNames =
    {
        "AEAssist4.Framework.Async.ContextFreeTask",
        "AEAssist4.Framework.Async.ContextFreeTask`1",
        "System.Threading.Tasks.ValueTask",
        "System.Threading.Tasks.ValueTask`1",
    };

    private static readonly ImmutableHashSet<string> CandidateMethodNames = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "Run",
        "Wait",
        "WaitAll",
        "WaitAny",
        "Delay",
        "StartNew",
        "For",
        "ForEach",
        "ForAsync",
        "ForEachAsync",
        "Invoke",
        "QueueUserWorkItem",
        "UnsafeQueueUserWorkItem",
        "Sleep",
        "SpinWait",
        "SpinUntil",
        "CreateBounded",
        "CreateUnbounded",
        "CreateLinkedTokenSource",
        "GetResult");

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
        var symbols = new WellKnownSymbols(context.Compilation);

        context.RegisterSyntaxNodeAction(
            ctx => AnalyzeInvocation(ctx, symbols),
            SyntaxKind.InvocationExpression);
        context.RegisterSyntaxNodeAction(
            ctx => AnalyzeObjectCreation(ctx, symbols),
            SyntaxKind.ObjectCreationExpression,
            SyntaxKind.ImplicitObjectCreationExpression);
        context.RegisterSyntaxNodeAction(
            ctx => AnalyzeMemberAccess(ctx, symbols),
            SyntaxKind.SimpleMemberAccessExpression);
        context.RegisterSyntaxNodeAction(
            ctx => AnalyzeAsyncCallable(ctx, symbols),
            SyntaxKind.MethodDeclaration,
            SyntaxKind.LocalFunctionStatement,
            SyntaxKind.ParenthesizedLambdaExpression,
            SyntaxKind.SimpleLambdaExpression,
            SyntaxKind.AnonymousMethodExpression);
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context, WellKnownSymbols symbols)
    {
        var node = (InvocationExpressionSyntax)context.Node;
        var invokedName = ExtractInvokedName(node.Expression);
        if (invokedName is null || !CandidateMethodNames.Contains(invokedName))
            return;

        if (context.SemanticModel.GetSymbolInfo(node, context.CancellationToken).Symbol is not IMethodSymbol method)
            return;

        var owner = method.ContainingType;
        if (owner is not null && symbols.IsForbiddenCall(owner, method.Name))
        {
            context.ReportDiagnostic(
                Diagnostic.Create(Rule, node.GetLocation(), $"{owner.ToDisplayString()}.{method.Name}"));
        }
    }

    private static void AnalyzeObjectCreation(SyntaxNodeAnalysisContext context, WellKnownSymbols symbols)
    {
        var node = (BaseObjectCreationExpressionSyntax)context.Node;
        if (context.SemanticModel.GetTypeInfo(node, context.CancellationToken).Type is not INamedTypeSymbol createdType)
            return;

        if (symbols.IsConcurrentType(createdType))
        {
            context.ReportDiagnostic(
                Diagnostic.Create(Rule, node.GetLocation(), createdType.ToDisplayString()));
        }
    }

    private static void AnalyzeMemberAccess(SyntaxNodeAnalysisContext context, WellKnownSymbols symbols)
    {
        var node = (MemberAccessExpressionSyntax)context.Node;
        if (node.Name.Identifier.ValueText != "Result")
            return;

        if (context.SemanticModel.GetSymbolInfo(node, context.CancellationToken).Symbol is not IPropertySymbol property)
            return;

        var owner = property.ContainingType;
        if (owner is not null && symbols.IsTaskOfT(owner))
        {
            context.ReportDiagnostic(
                Diagnostic.Create(Rule, node.GetLocation(), $"{owner.ToDisplayString()}.Result"));
        }
    }

    private static void AnalyzeAsyncCallable(SyntaxNodeAnalysisContext context, WellKnownSymbols symbols)
    {
        IMethodSymbol? symbol = null;

        switch (context.Node)
        {
            case MethodDeclarationSyntax method:
                if (!method.Modifiers.Any(SyntaxKind.AsyncKeyword))
                    return;
                symbol = context.SemanticModel.GetDeclaredSymbol(method, context.CancellationToken);
                break;

            case LocalFunctionStatementSyntax local:
                if (!local.Modifiers.Any(SyntaxKind.AsyncKeyword))
                    return;
                symbol = context.SemanticModel.GetDeclaredSymbol(local, context.CancellationToken) as IMethodSymbol;
                break;

            case AnonymousFunctionExpressionSyntax anonymous:
                if (!anonymous.AsyncKeyword.IsKind(SyntaxKind.AsyncKeyword))
                    return;
                symbol = context.SemanticModel.GetSymbolInfo(anonymous, context.CancellationToken).Symbol as IMethodSymbol;
                break;

            default:
                return;
        }

        if (symbol is null || symbols.IsContextFree(symbol.ReturnType))
            return;

        context.ReportDiagnostic(Diagnostic.Create(Rule, context.Node.GetLocation(), "async 返回裸 Task/void"));
    }

    private static string? ExtractInvokedName(ExpressionSyntax expression) => expression switch
    {
        MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
        SimpleNameSyntax simple => simple.Identifier.ValueText,
        MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
        _ => null,
    };

    // 缓存一次编译内用于符号比对的 BCL 与 Core 类型，避免逐节点 ToDisplayString()。
    private sealed class WellKnownSymbols
    {
        private readonly INamedTypeSymbol? _task;
        private readonly INamedTypeSymbol? _taskOfT;
        private readonly INamedTypeSymbol? _taskFactory;
        private readonly INamedTypeSymbol? _taskFactoryOfT;
        private readonly INamedTypeSymbol? _parallel;
        private readonly INamedTypeSymbol? _threadPool;
        private readonly INamedTypeSymbol? _thread;
        private readonly INamedTypeSymbol? _spinWait;
        private readonly INamedTypeSymbol? _channel;
        private readonly INamedTypeSymbol? _cts;
        private readonly ImmutableHashSet<INamedTypeSymbol> _concurrentTypes;
        private readonly ImmutableHashSet<INamedTypeSymbol> _awaiterTypes;
        private readonly ImmutableHashSet<INamedTypeSymbol> _contextFreeTypes;

        public WellKnownSymbols(Compilation compilation)
        {
            _task = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task");
            _taskOfT = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1");
            _taskFactory = compilation.GetTypeByMetadataName("System.Threading.Tasks.TaskFactory");
            _taskFactoryOfT = compilation.GetTypeByMetadataName("System.Threading.Tasks.TaskFactory`1");
            _parallel = compilation.GetTypeByMetadataName("System.Threading.Tasks.Parallel");
            _threadPool = compilation.GetTypeByMetadataName("System.Threading.ThreadPool");
            _thread = compilation.GetTypeByMetadataName("System.Threading.Thread");
            _spinWait = compilation.GetTypeByMetadataName("System.Threading.SpinWait");
            _channel = compilation.GetTypeByMetadataName("System.Threading.Channels.Channel");
            _cts = compilation.GetTypeByMetadataName("System.Threading.CancellationTokenSource");

            _concurrentTypes = BuildTypeSet(compilation, ConcurrentTypeMetadataNames);
            _awaiterTypes = BuildTypeSet(compilation, AwaiterMetadataNames);
            _contextFreeTypes = BuildTypeSet(compilation, ContextFreeMetadataNames);
        }

        public bool IsConcurrentType(INamedTypeSymbol type)
            => _concurrentTypes.Contains(type.OriginalDefinition);

        public bool IsTaskOfT(INamedTypeSymbol type)
            => _taskOfT is not null && SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, _taskOfT);

        public bool IsContextFree(ITypeSymbol type)
            => type is INamedTypeSymbol named && _contextFreeTypes.Contains(named.OriginalDefinition);

        public bool IsForbiddenCall(INamedTypeSymbol owner, string member)
        {
            var def = owner.OriginalDefinition;
            var cmp = SymbolEqualityComparer.Default;

            if (member == "GetResult" && _awaiterTypes.Contains(def))
                return true;

            if (cmp.Equals(def, _task))
                return member is "Run" or "Wait" or "WaitAll" or "WaitAny" or "Delay";

            if (cmp.Equals(def, _taskFactory) || cmp.Equals(def, _taskFactoryOfT))
                return member == "StartNew";

            if (cmp.Equals(def, _parallel))
                return member is "For" or "ForEach" or "ForAsync" or "ForEachAsync" or "Invoke";

            if (cmp.Equals(def, _threadPool))
                return member is "QueueUserWorkItem" or "UnsafeQueueUserWorkItem";

            if (cmp.Equals(def, _thread))
                return member is "Sleep" or "SpinWait";

            if (cmp.Equals(def, _spinWait))
                return member == "SpinUntil";

            if (cmp.Equals(def, _channel))
                return member is "CreateBounded" or "CreateUnbounded";

            if (cmp.Equals(def, _cts))
                return member == "CreateLinkedTokenSource";

            return false;
        }

        private static ImmutableHashSet<INamedTypeSymbol> BuildTypeSet(Compilation compilation, string[] metadataNames)
        {
            var builder = ImmutableHashSet.CreateBuilder<INamedTypeSymbol>(SymbolEqualityComparer.Default);
            foreach (var name in metadataNames)
            {
                if (compilation.GetTypeByMetadataName(name) is { } symbol)
                    builder.Add(symbol);
            }

            return builder.ToImmutable();
        }
    }
}
