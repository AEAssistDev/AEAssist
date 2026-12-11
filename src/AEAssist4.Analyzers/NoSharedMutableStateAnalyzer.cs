using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AEAssist4.Analyzers;

/// <summary>
/// AEAS0011：生产侧禁用互斥原语与线程局部隐式状态。
/// 单线程下互斥原语无正确性收益却引入阻塞风险；不禁止 <c>Volatile</c> / <c>Interlocked</c>（用于发布不可变快照）。
/// 后台 IO 接缝需在类型上标 <c>[SuppressMessage("AEAssist4", "AEAS0011", Justification = "...")]</c> 显式豁免。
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
        description: "单线程生产侧不得使用 lock、Monitor、System.Threading.Lock、Concurrent 集合与 ThreadStatic/AsyncLocal/ThreadLocal。");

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

        context.RegisterSyntaxNodeAction(AnalyzeLock, SyntaxKind.LockStatement);
        context.RegisterSyntaxNodeAction(
            ctx => AnalyzeAttribute(ctx, symbols),
            SyntaxKind.Attribute);
        context.RegisterSyntaxNodeAction(
            ctx => AnalyzeFieldDeclaration(ctx, symbols),
            SyntaxKind.FieldDeclaration);
        context.RegisterSyntaxNodeAction(
            ctx => AnalyzePropertyDeclaration(ctx, symbols),
            SyntaxKind.PropertyDeclaration);
        context.RegisterSyntaxNodeAction(
            ctx => AnalyzeLocalDeclaration(ctx, symbols),
            SyntaxKind.LocalDeclarationStatement);
        context.RegisterSyntaxNodeAction(
            ctx => AnalyzeObjectCreation(ctx, symbols),
            SyntaxKind.ObjectCreationExpression,
            SyntaxKind.ImplicitObjectCreationExpression);
        context.RegisterSyntaxNodeAction(
            ctx => AnalyzeInvocation(ctx, symbols),
            SyntaxKind.InvocationExpression);
        context.RegisterSyntaxNodeAction(
            ctx => AnalyzeMemberAccess(ctx, symbols),
            SyntaxKind.SimpleMemberAccessExpression);
    }

    private static void AnalyzeLock(SyntaxNodeAnalysisContext context)
        => context.ReportDiagnostic(Diagnostic.Create(Rule, context.Node.GetLocation(), "lock 语句"));

    private static void AnalyzeAttribute(SyntaxNodeAnalysisContext context, WellKnownSymbols symbols)
    {
        var node = (AttributeSyntax)context.Node;
        var attrType = context.SemanticModel.GetTypeInfo(node, context.CancellationToken).Type as INamedTypeSymbol
            ?? context.SemanticModel.GetSymbolInfo(node, context.CancellationToken).Symbol?.ContainingType;

        if (attrType is not null && symbols.IsThreadStaticAttribute(attrType))
            context.ReportDiagnostic(Diagnostic.Create(Rule, node.GetLocation(), attrType.ToDisplayString()));
    }

    private static void AnalyzeFieldDeclaration(SyntaxNodeAnalysisContext context, WellKnownSymbols symbols)
    {
        var node = (FieldDeclarationSyntax)context.Node;
        ReportIfForbiddenType(context, node.Declaration.Type, symbols);
    }

    private static void AnalyzePropertyDeclaration(SyntaxNodeAnalysisContext context, WellKnownSymbols symbols)
    {
        var node = (PropertyDeclarationSyntax)context.Node;
        ReportIfForbiddenType(context, node.Type, symbols);
    }

    private static void AnalyzeLocalDeclaration(SyntaxNodeAnalysisContext context, WellKnownSymbols symbols)
    {
        var node = (LocalDeclarationStatementSyntax)context.Node;
        ReportIfForbiddenType(context, node.Declaration.Type, symbols);
    }

    private static void AnalyzeObjectCreation(SyntaxNodeAnalysisContext context, WellKnownSymbols symbols)
    {
        var node = (BaseObjectCreationExpressionSyntax)context.Node;
        if (context.SemanticModel.GetTypeInfo(node, context.CancellationToken).Type is not INamedTypeSymbol createdType)
            return;

        if (!symbols.IsForbiddenStateType(createdType))
            return;

        // 字段/局部变量/属性的直接初始化器如果声明类型本身已命中禁止类型，跳过对象创建处避免同行双报。
        if (IsDirectInitializerOfForbiddenDeclaration(node, context.SemanticModel, symbols, context.CancellationToken))
            return;

        context.ReportDiagnostic(Diagnostic.Create(Rule, node.GetLocation(), createdType.ToDisplayString()));
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context, WellKnownSymbols symbols)
    {
        var node = (InvocationExpressionSyntax)context.Node;
        if (context.SemanticModel.GetSymbolInfo(node, context.CancellationToken).Symbol is not IMethodSymbol method)
            return;

        var owner = method.ContainingType;
        if (owner is not null && symbols.IsForbiddenMemberOwner(owner))
        {
            context.ReportDiagnostic(
                Diagnostic.Create(Rule, node.GetLocation(), $"{owner.ToDisplayString()}.{method.Name}"));
        }
    }

    private static void AnalyzeMemberAccess(SyntaxNodeAnalysisContext context, WellKnownSymbols symbols)
    {
        var node = (MemberAccessExpressionSyntax)context.Node;
        var symbol = context.SemanticModel.GetSymbolInfo(node, context.CancellationToken).Symbol;
        if (symbol is not (IPropertySymbol or IFieldSymbol))
            return;

        var owner = symbol.ContainingType;
        if (owner is not null && symbols.IsForbiddenMemberOwner(owner))
        {
            context.ReportDiagnostic(
                Diagnostic.Create(Rule, node.GetLocation(), $"{owner.ToDisplayString()}.{symbol.Name}"));
        }
    }

    private static void ReportIfForbiddenType(
        SyntaxNodeAnalysisContext context,
        TypeSyntax typeSyntax,
        WellKnownSymbols symbols)
    {
        if (context.SemanticModel.GetTypeInfo(typeSyntax, context.CancellationToken).Type is not INamedTypeSymbol type)
            return;

        if (symbols.IsForbiddenStateType(type))
            context.ReportDiagnostic(Diagnostic.Create(Rule, typeSyntax.GetLocation(), type.ToDisplayString()));
    }

    private static bool IsDirectInitializerOfForbiddenDeclaration(
        BaseObjectCreationExpressionSyntax node,
        SemanticModel semanticModel,
        WellKnownSymbols symbols,
        System.Threading.CancellationToken ct)
    {
        if (node.Parent is not EqualsValueClauseSyntax equals)
            return false;

        TypeSyntax? declaredTypeSyntax = equals.Parent switch
        {
            VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: FieldDeclarationSyntax or LocalDeclarationStatementSyntax } varDecl }
                => varDecl.Type,
            PropertyDeclarationSyntax propDecl => propDecl.Type,
            _ => null,
        };

        if (declaredTypeSyntax is null)
            return false;

        return semanticModel.GetTypeInfo(declaredTypeSyntax, ct).Type is INamedTypeSymbol declaredType
            && symbols.IsForbiddenStateType(declaredType);
    }

    // 缓存一次编译内用于符号比对的互斥原语与线程局部状态类型。
    private sealed class WellKnownSymbols
    {
        private readonly INamedTypeSymbol? _monitor;
        private readonly INamedTypeSymbol? _threadStaticAttribute;
        private readonly ImmutableHashSet<INamedTypeSymbol> _forbiddenStateTypes;

        public WellKnownSymbols(Compilation compilation)
        {
            _monitor = compilation.GetTypeByMetadataName("System.Threading.Monitor");
            _threadStaticAttribute = compilation.GetTypeByMetadataName("System.ThreadStaticAttribute");

            var builder = ImmutableHashSet.CreateBuilder<INamedTypeSymbol>(SymbolEqualityComparer.Default);
            AddIfPresent(builder, compilation, "System.Threading.AsyncLocal`1");
            AddIfPresent(builder, compilation, "System.Threading.ThreadLocal`1");
            AddIfPresent(builder, compilation, "System.Threading.Lock");
            _forbiddenStateTypes = builder.ToImmutable();
        }

        public bool IsThreadStaticAttribute(INamedTypeSymbol type)
            => _threadStaticAttribute is not null
                && SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, _threadStaticAttribute);

        public bool IsForbiddenStateType(INamedTypeSymbol type)
            => _forbiddenStateTypes.Contains(type.OriginalDefinition)
                || IsConcurrentCollectionNamespace(type.ContainingNamespace);

        public bool IsForbiddenMemberOwner(INamedTypeSymbol owner)
            => (_monitor is not null && SymbolEqualityComparer.Default.Equals(owner.OriginalDefinition, _monitor))
                || IsForbiddenStateType(owner);

        private static bool IsConcurrentCollectionNamespace(INamespaceSymbol? ns)
            => ns is { Name: "Concurrent", ContainingNamespace: { Name: "Collections", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } };

        private static void AddIfPresent(
            ImmutableHashSet<INamedTypeSymbol>.Builder builder,
            Compilation compilation,
            string metadataName)
        {
            if (compilation.GetTypeByMetadataName(metadataName) is { } symbol)
                builder.Add(symbol);
        }
    }
}
