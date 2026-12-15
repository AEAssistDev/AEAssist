using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AEAssist4.Timeline.Scripting;

/// <summary>
/// 受控时间轴 C# 脚本执行预算与分配上限语法改写器：
/// 在通过语义安全校验后，向方法/构造器/属性访问器/局部函数/匿名函数入口注入调用深度与执行步数预算守卫，
/// 向所有循环回边（<c>while</c>/<c>do</c>/<c>for</c>/<c>foreach</c>）、<c>goto</c> 与 <c>yield</c> 注入步数扣减，
/// 并限制单次数组、<c>stackalloc</c>、字符串及集合预分配规模，防止死循环、无限递归或超大分配冻结宿主线程或钉死可回收 ALC。
/// </summary>
internal sealed class TimelineScriptExecutionGuardRewriter(SemanticModel semanticModel) : CSharpSyntaxRewriter
{
    private const string GuardFqn = "global::AEAssist4.Timeline.Scripting.__Sandbox.__TimelineScriptGuard";

    /// <summary>单次数组或集合预分配允许的最大元素数。</summary>
    internal const int MaxAllocationElements = 65_536;

    private const int MaxRank2Dimension = 256;
    private const int MaxStackAllocElements = 1_024;
    private const int IteratorEntryFuelCost = 25;

    private const string GuardHelperSource = """
        namespace AEAssist4.Timeline.Scripting.__Sandbox
        {
            internal static class __TimelineScriptGuard
            {
                private const int MaxCallDepth = 64;
                private const int MaxFuelPerInvocation = 100_000;
                private const int MaxAllocationElements = 65_536;

                [global::System.ThreadStatic]
                private static int _depth;

                [global::System.ThreadStatic]
                private static int _fuel;

                [global::System.ThreadStatic]
                private static bool _unscopedInitialized;

                [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
                internal static void Enter()
                {
                    var d = _depth;
                    if (d == 0)
                    {
                        _fuel = MaxFuelPerInvocation;
                        _unscopedInitialized = true;
                    }

                    if (d >= MaxCallDepth)
                        ThrowDepthExceeded();
                    if (--_fuel < 0)
                        ThrowFuelExceeded();

                    _depth = d + 1;
                }

                [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
                internal static void Exit()
                {
                    var d = _depth - 1;
                    if (d <= 0)
                    {
                        _depth = 0;
                        _fuel = MaxFuelPerInvocation;
                        _unscopedInitialized = true;
                    }
                    else
                    {
                        _depth = d;
                    }
                }

                [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
                internal static void Step()
                {
                    EnsureInitialized();
                    if (--_fuel < 0)
                        ThrowFuelExceeded();
                }

                [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
                internal static void StepCost(int cost)
                {
                    EnsureInitialized();
                    _fuel -= cost;
                    if (_fuel < 0)
                        ThrowFuelExceeded();
                }

                [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
                internal static int CheckAlloc(int length, int max = MaxAllocationElements)
                {
                    EnsureInitialized();
                    if (length > max)
                        ThrowAllocExceeded(length, max);
                    if (length > 0)
                    {
                        _fuel -= (length >> 4) + 1;
                        if (_fuel < 0)
                            ThrowFuelExceeded();
                    }
                    return length;
                }

                [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
                internal static uint CheckAlloc(uint length, int max = MaxAllocationElements)
                {
                    EnsureInitialized();
                    if (length > (uint)max)
                        ThrowAllocExceeded(length, max);
                    _fuel -= (int)(length >> 4) + 1;
                    if (_fuel < 0)
                        ThrowFuelExceeded();
                    return length;
                }

                internal static long CheckAlloc(long length, int max = MaxAllocationElements)
                {
                    EnsureInitialized();
                    if (length > max)
                        ThrowAllocExceeded(length, max);
                    if (length > 0)
                    {
                        _fuel -= (int)(length >> 4) + 1;
                        if (_fuel < 0)
                            ThrowFuelExceeded();
                    }
                    return length;
                }

                internal static ulong CheckAlloc(ulong length, int max = MaxAllocationElements)
                {
                    EnsureInitialized();
                    if (length > (ulong)max)
                        ThrowAllocExceeded((long)global::System.Math.Min(length, long.MaxValue), max);
                    _fuel -= (int)(length >> 4) + 1;
                    if (_fuel < 0)
                        ThrowFuelExceeded();
                    return length;
                }

                [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
                internal static T Eval<T>(global::System.Func<T> factory)
                {
                    Enter();
                    try
                    {
                        return factory();
                    }
                    finally
                    {
                        Exit();
                    }
                }

                [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
                private static void EnsureInitialized()
                {
                    if (_depth == 0 && !_unscopedInitialized)
                    {
                        _unscopedInitialized = true;
                        _fuel = MaxFuelPerInvocation;
                    }
                }

                private static void ThrowFuelExceeded() =>
                    throw new global::System.TimeoutException("Timeline script execution fuel budget exceeded.");

                private static void ThrowDepthExceeded() =>
                    throw new global::System.TimeoutException("Timeline script maximum call depth exceeded.");

                private static void ThrowAllocExceeded(long length, int max) =>
                    throw new global::System.InvalidOperationException(
                        $"Timeline script allocation size ({length}) exceeds sandbox limit ({max}).");
            }
        }
        """;

    private static readonly StatementSyntax EnterStatement =
        SyntaxFactory.ParseStatement(GuardFqn + ".Enter();");

    private static readonly StatementSyntax ExitStatement =
        SyntaxFactory.ParseStatement(GuardFqn + ".Exit();");

    private static readonly StatementSyntax SingleStepStatement =
        SyntaxFactory.ParseStatement(GuardFqn + ".Step();");

    private static readonly StatementSyntax IteratorEntryStepStatement =
        SyntaxFactory.ParseStatement($"{GuardFqn}.StepCost({IteratorEntryFuelCost});");

    /// <summary>对已通过语义与安全检查的编译单元注入运行期执行预算与分配上限守卫。</summary>
    public static CSharpCompilation RewriteCompilation(
        CSharpCompilation compilation,
        CSharpParseOptions parseOptions,
        CancellationToken cancellationToken)
    {
        var originalTrees = compilation.SyntaxTrees;
        var rewrittenTrees = new SyntaxTree[originalTrees.Length + 1];

        for (var i = 0; i < originalTrees.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tree = originalTrees[i];
            var model = compilation.GetSemanticModel(tree);
            var rewriter = new TimelineScriptExecutionGuardRewriter(model);
            var newRoot = rewriter.Visit(tree.GetRoot(cancellationToken));
            rewrittenTrees[i] = tree.WithRootAndOptions(newRoot, parseOptions);
        }

        rewrittenTrees[originalTrees.Length] = CSharpSyntaxTree.ParseText(
            GuardHelperSource,
            parseOptions,
            "__TimelineScriptGuard.g.cs",
            Encoding.UTF8,
            cancellationToken);

        return CSharpCompilation.Create(
            compilation.AssemblyName,
            rewrittenTrees,
            compilation.References,
            compilation.Options);
    }

    public override SyntaxNode? VisitMethodDeclaration(MethodDeclarationSyntax node)
    {
        if (node.Body is null && node.ExpressionBody is null)
            return base.VisitMethodDeclaration(node);

        var isIterator = ContainsYieldInCurrentFunction(node);
        var isVoid = (semanticModel.GetDeclaredSymbol(node) as IMethodSymbol)?.ReturnsVoid
            ?? IsVoidTypeSyntax(node.ReturnType);

        var updated = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!;
        if (updated.Body is not null)
        {
            var body = isIterator ? PrependIteratorEntry(updated.Body) : WrapBlockWithEnterExit(updated.Body);
            return updated.WithBody(body);
        }

        if (updated.ExpressionBody is not null)
        {
            var body = WrapExpressionWithEnterExit(updated.ExpressionBody.Expression, isVoid);
            return updated
                .WithExpressionBody(null)
                .WithSemicolonToken(default)
                .WithBody(body);
        }

        return updated;
    }

    public override SyntaxNode? VisitConstructorDeclaration(ConstructorDeclarationSyntax node)
    {
        if (node.Body is null && node.ExpressionBody is null)
            return base.VisitConstructorDeclaration(node);

        var updated = (ConstructorDeclarationSyntax)base.VisitConstructorDeclaration(node)!;
        if (updated.Body is not null)
            return updated.WithBody(WrapBlockWithEnterExit(updated.Body));

        if (updated.ExpressionBody is not null)
        {
            var body = WrapExpressionWithEnterExit(updated.ExpressionBody.Expression, isVoid: true);
            return updated
                .WithExpressionBody(null)
                .WithSemicolonToken(default)
                .WithBody(body);
        }

        return updated;
    }

    public override SyntaxNode? VisitDestructorDeclaration(DestructorDeclarationSyntax node)
    {
        if (node.Body is null && node.ExpressionBody is null)
            return base.VisitDestructorDeclaration(node);

        var updated = (DestructorDeclarationSyntax)base.VisitDestructorDeclaration(node)!;
        if (updated.Body is not null)
            return updated.WithBody(WrapBlockWithEnterExit(updated.Body));

        if (updated.ExpressionBody is not null)
        {
            var body = WrapExpressionWithEnterExit(updated.ExpressionBody.Expression, isVoid: true);
            return updated
                .WithExpressionBody(null)
                .WithSemicolonToken(default)
                .WithBody(body);
        }

        return updated;
    }

    public override SyntaxNode? VisitOperatorDeclaration(OperatorDeclarationSyntax node)
    {
        if (node.Body is null && node.ExpressionBody is null)
            return base.VisitOperatorDeclaration(node);

        var isVoid = (semanticModel.GetDeclaredSymbol(node) as IMethodSymbol)?.ReturnsVoid
            ?? IsVoidTypeSyntax(node.ReturnType);
        var updated = (OperatorDeclarationSyntax)base.VisitOperatorDeclaration(node)!;
        if (updated.Body is not null)
            return updated.WithBody(WrapBlockWithEnterExit(updated.Body));

        if (updated.ExpressionBody is not null)
        {
            var body = WrapExpressionWithEnterExit(updated.ExpressionBody.Expression, isVoid);
            return updated
                .WithExpressionBody(null)
                .WithSemicolonToken(default)
                .WithBody(body);
        }

        return updated;
    }

    public override SyntaxNode? VisitConversionOperatorDeclaration(ConversionOperatorDeclarationSyntax node)
    {
        if (node.Body is null && node.ExpressionBody is null)
            return base.VisitConversionOperatorDeclaration(node);

        var updated = (ConversionOperatorDeclarationSyntax)base.VisitConversionOperatorDeclaration(node)!;
        if (updated.Body is not null)
            return updated.WithBody(WrapBlockWithEnterExit(updated.Body));

        if (updated.ExpressionBody is not null)
        {
            var body = WrapExpressionWithEnterExit(updated.ExpressionBody.Expression, isVoid: false);
            return updated
                .WithExpressionBody(null)
                .WithSemicolonToken(default)
                .WithBody(body);
        }

        return updated;
    }

    public override SyntaxNode? VisitLocalFunctionStatement(LocalFunctionStatementSyntax node)
    {
        if (node.Body is null && node.ExpressionBody is null)
            return base.VisitLocalFunctionStatement(node);

        var isIterator = ContainsYieldInCurrentFunction(node);
        var isVoid = (semanticModel.GetDeclaredSymbol(node) as IMethodSymbol)?.ReturnsVoid
            ?? IsVoidTypeSyntax(node.ReturnType);

        var updated = (LocalFunctionStatementSyntax)base.VisitLocalFunctionStatement(node)!;
        if (updated.Body is not null)
        {
            var body = isIterator ? PrependIteratorEntry(updated.Body) : WrapBlockWithEnterExit(updated.Body);
            return updated.WithBody(body);
        }

        if (updated.ExpressionBody is not null)
        {
            var body = WrapExpressionWithEnterExit(updated.ExpressionBody.Expression, isVoid);
            return updated
                .WithExpressionBody(null)
                .WithSemicolonToken(default)
                .WithBody(body);
        }

        return updated;
    }

    public override SyntaxNode? VisitPropertyDeclaration(PropertyDeclarationSyntax node)
    {
        if (node.ExpressionBody is null)
            return base.VisitPropertyDeclaration(node);

        var updated = (PropertyDeclarationSyntax)base.VisitPropertyDeclaration(node)!;
        if (updated.ExpressionBody is null)
            return updated;

        var getterBody = WrapExpressionWithEnterExit(updated.ExpressionBody.Expression, isVoid: false);
        var getter = SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration).WithBody(getterBody);
        return updated
            .WithExpressionBody(null)
            .WithSemicolonToken(default)
            .WithAccessorList(SyntaxFactory.AccessorList(SyntaxFactory.SingletonList(getter)));
    }

    public override SyntaxNode? VisitIndexerDeclaration(IndexerDeclarationSyntax node)
    {
        if (node.ExpressionBody is null)
            return base.VisitIndexerDeclaration(node);

        var updated = (IndexerDeclarationSyntax)base.VisitIndexerDeclaration(node)!;
        if (updated.ExpressionBody is null)
            return updated;

        var getterBody = WrapExpressionWithEnterExit(updated.ExpressionBody.Expression, isVoid: false);
        var getter = SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration).WithBody(getterBody);
        return updated
            .WithExpressionBody(null)
            .WithSemicolonToken(default)
            .WithAccessorList(SyntaxFactory.AccessorList(SyntaxFactory.SingletonList(getter)));
    }

    public override SyntaxNode? VisitAccessorDeclaration(AccessorDeclarationSyntax node)
    {
        if (node.Body is null && node.ExpressionBody is null)
            return base.VisitAccessorDeclaration(node);

        var isIterator = ContainsYieldInCurrentFunction(node);
        var isVoid = !node.IsKind(SyntaxKind.GetAccessorDeclaration);

        var updated = (AccessorDeclarationSyntax)base.VisitAccessorDeclaration(node)!;
        if (updated.Body is not null)
        {
            var body = isIterator ? PrependIteratorEntry(updated.Body) : WrapBlockWithEnterExit(updated.Body);
            return updated.WithBody(body);
        }

        if (updated.ExpressionBody is not null)
        {
            var body = WrapExpressionWithEnterExit(updated.ExpressionBody.Expression, isVoid);
            return updated
                .WithExpressionBody(null)
                .WithSemicolonToken(default)
                .WithBody(body);
        }

        return updated;
    }

    public override SyntaxNode? VisitSimpleLambdaExpression(SimpleLambdaExpressionSyntax node)
    {
        var symbol = semanticModel.GetSymbolInfo(node).Symbol as IMethodSymbol;
        var updated = (SimpleLambdaExpressionSyntax)base.VisitSimpleLambdaExpression(node)!;
        if (updated.Block is not null)
            return updated.WithBlock(WrapBlockWithEnterExit(updated.Block));

        if (updated.ExpressionBody is not null && symbol is not null)
        {
            return updated
                .WithExpressionBody(null)
                .WithBlock(WrapExpressionWithEnterExit(updated.ExpressionBody, symbol.ReturnsVoid));
        }

        return updated;
    }

    public override SyntaxNode? VisitParenthesizedLambdaExpression(ParenthesizedLambdaExpressionSyntax node)
    {
        var symbol = semanticModel.GetSymbolInfo(node).Symbol as IMethodSymbol;
        var updated = (ParenthesizedLambdaExpressionSyntax)base.VisitParenthesizedLambdaExpression(node)!;
        if (updated.Block is not null)
            return updated.WithBlock(WrapBlockWithEnterExit(updated.Block));

        if (updated.ExpressionBody is not null && symbol is not null)
        {
            return updated
                .WithExpressionBody(null)
                .WithBlock(WrapExpressionWithEnterExit(updated.ExpressionBody, symbol.ReturnsVoid));
        }

        return updated;
    }

    public override SyntaxNode? VisitAnonymousMethodExpression(AnonymousMethodExpressionSyntax node)
    {
        var updated = (AnonymousMethodExpressionSyntax)base.VisitAnonymousMethodExpression(node)!;
        return updated.Block is not null
            ? updated.WithBlock(WrapBlockWithEnterExit(updated.Block))
            : updated;
    }

    public override SyntaxNode? VisitWhileStatement(WhileStatementSyntax node)
    {
        var updated = (WhileStatementSyntax)base.VisitWhileStatement(node)!;
        return updated.WithStatement(PrependLoopStep(updated.Statement));
    }

    public override SyntaxNode? VisitDoStatement(DoStatementSyntax node)
    {
        var updated = (DoStatementSyntax)base.VisitDoStatement(node)!;
        return updated.WithStatement(PrependLoopStep(updated.Statement));
    }

    public override SyntaxNode? VisitForStatement(ForStatementSyntax node)
    {
        var updated = (ForStatementSyntax)base.VisitForStatement(node)!;
        return updated.WithStatement(PrependLoopStep(updated.Statement));
    }

    public override SyntaxNode? VisitForEachStatement(ForEachStatementSyntax node)
    {
        var updated = (ForEachStatementSyntax)base.VisitForEachStatement(node)!;
        return updated.WithStatement(PrependLoopStep(updated.Statement));
    }

    public override SyntaxNode? VisitForEachVariableStatement(ForEachVariableStatementSyntax node)
    {
        var updated = (ForEachVariableStatementSyntax)base.VisitForEachVariableStatement(node)!;
        return updated.WithStatement(PrependLoopStep(updated.Statement));
    }

    public override SyntaxNode? VisitGotoStatement(GotoStatementSyntax node)
    {
        var updated = (GotoStatementSyntax)base.VisitGotoStatement(node)!;
        return SyntaxFactory.Block(SingleStepStatement, updated);
    }

    public override SyntaxNode? VisitYieldStatement(YieldStatementSyntax node)
    {
        var updated = (YieldStatementSyntax)base.VisitYieldStatement(node)!;
        return SyntaxFactory.Block(SingleStepStatement, updated);
    }

    public override SyntaxNode? VisitEqualsValueClause(EqualsValueClauseSyntax node)
    {
        var shouldWrap = ShouldWrapInitializer(node, out var targetType);
        var updated = (EqualsValueClauseSyntax)base.VisitEqualsValueClause(node)!;
        if (!shouldWrap || targetType is null)
            return updated;

        return updated.WithValue(WrapEval(updated.Value, targetType));
    }

    public override SyntaxNode? VisitConstructorInitializer(ConstructorInitializerSyntax node)
    {
        var origArgs = node.ArgumentList.Arguments;
        ITypeSymbol?[]? wrapTypes = null;
        for (var i = 0; i < origArgs.Count; i++)
        {
            var arg = origArgs[i];
            if (!arg.RefKindKeyword.IsKind(SyntaxKind.None))
                continue;
            if (semanticModel.GetConstantValue(arg.Expression).HasValue)
                continue;
            if (!TryGetEvalType(arg.Expression, out var argType))
                continue;
            wrapTypes ??= new ITypeSymbol?[origArgs.Count];
            wrapTypes[i] = argType;
        }

        var updated = (ConstructorInitializerSyntax)base.VisitConstructorInitializer(node)!;
        if (wrapTypes is null)
            return updated;

        var args = updated.ArgumentList.Arguments.ToArray();
        for (var i = 0; i < args.Length; i++)
        {
            if (wrapTypes[i] is { } argType)
                args[i] = args[i].WithExpression(WrapEval(args[i].Expression, argType));
        }
        return updated.WithArgumentList(updated.ArgumentList.WithArguments(SyntaxFactory.SeparatedList(args)));
    }

    public override SyntaxNode? VisitArrayCreationExpression(ArrayCreationExpressionSyntax node)
    {
        if (node.Initializer is not null || node.Type.RankSpecifiers.Count == 0)
            return base.VisitArrayCreationExpression(node);

        var firstRank = node.Type.RankSpecifiers[0];
        var shouldWrap = new bool[firstRank.Sizes.Count];
        var anyWrap = false;
        for (var i = 0; i < firstRank.Sizes.Count; i++)
        {
            var sizeExpr = firstRank.Sizes[i];
            if (sizeExpr is OmittedArraySizeExpressionSyntax)
                continue;
            if (IsSupportedLengthType(semanticModel.GetTypeInfo(sizeExpr).ConvertedType))
            {
                shouldWrap[i] = true;
                anyWrap = true;
            }
        }

        var updated = (ArrayCreationExpressionSyntax)base.VisitArrayCreationExpression(node)!;
        if (!anyWrap)
            return updated;

        var maxPerDim = MaxRankDimension(firstRank.Sizes.Count);

        var updatedFirstRank = updated.Type.RankSpecifiers[0];
        var newSizes = new ExpressionSyntax[updatedFirstRank.Sizes.Count];
        for (var i = 0; i < updatedFirstRank.Sizes.Count; i++)
        {
            var s = updatedFirstRank.Sizes[i];
            newSizes[i] = shouldWrap[i] ? WrapCheckAlloc(s, maxPerDim) : s;
        }

        var newFirstRank = updatedFirstRank.WithSizes(SyntaxFactory.SeparatedList(newSizes));
        var newRanks = updated.Type.RankSpecifiers.Replace(updatedFirstRank, newFirstRank);
        return updated.WithType(updated.Type.WithRankSpecifiers(newRanks));
    }

    public override SyntaxNode? VisitStackAllocArrayCreationExpression(StackAllocArrayCreationExpressionSyntax node)
    {
        if (node.Initializer is not null || node.Type is not ArrayTypeSyntax arrayType || arrayType.RankSpecifiers.Count == 0)
            return base.VisitStackAllocArrayCreationExpression(node);

        var firstRank = arrayType.RankSpecifiers[0];
        var shouldWrap = new bool[firstRank.Sizes.Count];
        var anyWrap = false;
        for (var i = 0; i < firstRank.Sizes.Count; i++)
        {
            var sizeExpr = firstRank.Sizes[i];
            if (sizeExpr is OmittedArraySizeExpressionSyntax)
                continue;
            if (IsSupportedLengthType(semanticModel.GetTypeInfo(sizeExpr).ConvertedType))
            {
                shouldWrap[i] = true;
                anyWrap = true;
            }
        }

        var updated = (StackAllocArrayCreationExpressionSyntax)base.VisitStackAllocArrayCreationExpression(node)!;
        if (!anyWrap || updated.Type is not ArrayTypeSyntax updatedArrayType)
            return updated;

        var updatedFirstRank = updatedArrayType.RankSpecifiers[0];
        var newSizes = new ExpressionSyntax[updatedFirstRank.Sizes.Count];
        for (var i = 0; i < updatedFirstRank.Sizes.Count; i++)
        {
            var s = updatedFirstRank.Sizes[i];
            newSizes[i] = shouldWrap[i] ? WrapCheckAlloc(s, MaxStackAllocElements) : s;
        }

        var newFirstRank = updatedFirstRank.WithSizes(SyntaxFactory.SeparatedList(newSizes));
        var newRanks = updatedArrayType.RankSpecifiers.Replace(updatedFirstRank, newFirstRank);
        return updated.WithType(updatedArrayType.WithRankSpecifiers(newRanks));
    }

    public override SyntaxNode? VisitObjectCreationExpression(ObjectCreationExpressionSyntax node)
    {
        var indices = FindGuardedConstructorArgumentIndices(node, node.ArgumentList);
        var wrapScriptCtor = IsGuardedScriptObjectCreation(node, out var createdType);
        var updated = (ObjectCreationExpressionSyntax)base.VisitObjectCreationExpression(node)!;
        if (indices is not null && updated.ArgumentList is not null)
            updated = updated.WithArgumentList(WrapArguments(updated.ArgumentList, indices));
        return wrapScriptCtor && createdType is not null ? WrapEval(updated, createdType) : updated;
    }

    public override SyntaxNode? VisitImplicitObjectCreationExpression(ImplicitObjectCreationExpressionSyntax node)
    {
        var indices = FindGuardedConstructorArgumentIndices(node, node.ArgumentList);
        var wrapScriptCtor = IsGuardedScriptObjectCreation(node, out var createdType);
        var updated = (ImplicitObjectCreationExpressionSyntax)base.VisitImplicitObjectCreationExpression(node)!;
        if (indices is not null)
            updated = updated.WithArgumentList(WrapArguments(updated.ArgumentList, indices));
        return wrapScriptCtor && createdType is not null ? WrapEval(updated, createdType) : updated;
    }

    public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node)
    {
        var indices = FindGuardedInvocationArgumentIndices(node);
        var updated = (InvocationExpressionSyntax)base.VisitInvocationExpression(node)!;
        return indices is not null
            ? updated.WithArgumentList(WrapArguments(updated.ArgumentList, indices))
            : updated;
    }

    private List<int>? FindGuardedConstructorArgumentIndices(SyntaxNode creationNode, ArgumentListSyntax? argumentList)
    {
        if (argumentList is null || argumentList.Arguments.Count == 0)
            return null;

        if (semanticModel.GetSymbolInfo(creationNode).Symbol is not IMethodSymbol ctor || ctor.ContainingType is not { } owner)
            return null;

        var ns = owner.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        var isGuardedCollectionOrString =
            (ns == "System" && owner.MetadataName == "String")
            || (ns == "System.Text" && owner.MetadataName == "StringBuilder")
            || (ns == "System.Collections" && owner.MetadataName == "ArrayList")
            || (ns == "System.Collections.Generic"
                && owner.MetadataName is "List`1" or "Dictionary`2" or "HashSet`1" or "Queue`1" or "Stack`1" or "PriorityQueue`2");

        if (!isGuardedCollectionOrString)
            return null;

        return MatchSizeArguments(ctor, argumentList, static name => name is "count" or "capacity" or "maxCapacity");
    }

    private List<int>? FindGuardedInvocationArgumentIndices(InvocationExpressionSyntax invocation)
    {
        if (invocation.ArgumentList.Arguments.Count == 0)
            return null;

        if (semanticModel.GetSymbolInfo(invocation).Symbol is not IMethodSymbol method || method.ContainingType is not { } owner)
            return null;

        var ns = owner.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        if (ns == "System.Linq" && owner.MetadataName == "Enumerable" && method.Name is "Range" or "Repeat")
            return MatchSizeArguments(method, invocation.ArgumentList, static name => name == "count");

        if (ns == "System" && owner.MetadataName == "String" && method.Name is "PadLeft" or "PadRight")
            return MatchSizeArguments(method, invocation.ArgumentList, static name => name == "totalWidth");

        if (ns == "System.Text" && owner.MetadataName == "StringBuilder")
        {
            return method.Name switch
            {
                "Append" => MatchSizeArguments(method, invocation.ArgumentList, static name => name == "repeatCount"),
                "EnsureCapacity" => MatchSizeArguments(method, invocation.ArgumentList, static name => name == "capacity"),
                "Insert" => MatchSizeArguments(method, invocation.ArgumentList, static name => name == "count"),
                _ => null,
            };
        }

        if (ns == "System.Collections.Generic"
            && owner.MetadataName is "List`1" or "Dictionary`2" or "HashSet`1" or "Queue`1" or "Stack`1" or "PriorityQueue`2"
            && method.Name == "EnsureCapacity")
        {
            return MatchSizeArguments(method, invocation.ArgumentList, static name => name == "capacity");
        }

        if (ns == "System" && owner.MetadataName == "Array" && method.Name == "Resize")
            return MatchSizeArguments(method, invocation.ArgumentList, static name => name == "newSize");

        if (ns == "System.Collections.Immutable" && owner.MetadataName == "ImmutableArray" && method.Name == "CreateBuilder")
            return MatchSizeArguments(method, invocation.ArgumentList, static name => name == "initialCapacity");

        return null;
    }

    private static List<int>? MatchSizeArguments(
        IMethodSymbol method,
        ArgumentListSyntax argumentList,
        Func<string, bool> parameterNameFilter)
    {
        List<int>? indices = null;
        for (var i = 0; i < argumentList.Arguments.Count; i++)
        {
            var arg = argumentList.Arguments[i];
            if (!arg.RefKindKeyword.IsKind(SyntaxKind.None))
                continue;

            IParameterSymbol? param = null;
            if (arg.NameColon is { } nameColon)
            {
                var targetName = nameColon.Name.Identifier.ValueText;
                for (var p = 0; p < method.Parameters.Length; p++)
                {
                    if (string.Equals(method.Parameters[p].Name, targetName, StringComparison.Ordinal))
                    {
                        param = method.Parameters[p];
                        break;
                    }
                }
            }
            else if (i < method.Parameters.Length)
            {
                param = method.Parameters[i];
            }

            if (param is not null
                && !param.IsParams
                && IsSupportedLengthType(param.Type)
                && parameterNameFilter(param.Name))
            {
                indices ??= [];
                indices.Add(i);
            }
        }

        return indices;
    }

    private static ArgumentListSyntax WrapArguments(ArgumentListSyntax argumentList, List<int> indices)
    {
        var args = argumentList.Arguments.ToArray();
        for (var i = 0; i < indices.Count; i++)
        {
            var idx = indices[i];
            if ((uint)idx < (uint)args.Length)
                args[idx] = args[idx].WithExpression(WrapCheckAlloc(args[idx].Expression, MaxAllocationElements));
        }
        return argumentList.WithArguments(SyntaxFactory.SeparatedList(args));
    }

    private static ExpressionSyntax WrapCheckAlloc(ExpressionSyntax sizeExpr, int maxElements)
    {
        var target = SyntaxFactory.ParseExpression(GuardFqn + ".CheckAlloc");
        var maxLiteral = SyntaxFactory.LiteralExpression(
            SyntaxKind.NumericLiteralExpression,
            SyntaxFactory.Literal(maxElements));
        var args = SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(
        [
            SyntaxFactory.Argument(sizeExpr.WithoutTrivia()),
            SyntaxFactory.Argument(maxLiteral),
        ]));
        return SyntaxFactory.InvocationExpression(target, args).WithTriviaFrom(sizeExpr);
    }

    private static BlockSyntax WrapBlockWithEnterExit(BlockSyntax body)
    {
        var tryStmt = SyntaxFactory.TryStatement()
            .WithBlock(body)
            .WithFinally(SyntaxFactory.FinallyClause(SyntaxFactory.Block(ExitStatement)));
        return SyntaxFactory.Block(EnterStatement, tryStmt);
    }

    private static BlockSyntax WrapExpressionWithEnterExit(ExpressionSyntax expression, bool isVoid)
    {
        var cleanExpr = expression.WithoutTrivia();
        StatementSyntax innerStatement;
        if (cleanExpr is ThrowExpressionSyntax throwExpr)
        {
            innerStatement = SyntaxFactory.ThrowStatement(
                throwExpr.Expression.WithLeadingTrivia(SyntaxFactory.Space));
        }
        else if (isVoid)
        {
            innerStatement = SyntaxFactory.ExpressionStatement(cleanExpr);
        }
        else
        {
            innerStatement = SyntaxFactory.ReturnStatement(
                cleanExpr.WithLeadingTrivia(SyntaxFactory.Space));
        }

        return WrapBlockWithEnterExit(SyntaxFactory.Block(innerStatement));
    }

    private static BlockSyntax PrependIteratorEntry(BlockSyntax body)
    {
        var guarded = body.WithStatements(body.Statements.Insert(0, IteratorEntryStepStatement));
        return WrapBlockWithEnterExit(guarded);
    }

    private bool ShouldWrapInitializer(EqualsValueClauseSyntax node, out ITypeSymbol? targetType)
    {
        targetType = null;
        var isFieldOrPropertyInit = node.Parent is PropertyDeclarationSyntax
            || (node.Parent is VariableDeclaratorSyntax
                {
                    Parent: VariableDeclarationSyntax
                    {
                        Parent: BaseFieldDeclarationSyntax fieldDecl
                    }
                } && !fieldDecl.Modifiers.Any(SyntaxKind.ConstKeyword));
        if (!isFieldOrPropertyInit)
            return false;

        if (node.Value is InitializerExpressionSyntax or StackAllocArrayCreationExpressionSyntax or ImplicitStackAllocArrayCreationExpressionSyntax)
            return false;

        if (semanticModel.GetConstantValue(node.Value).HasValue)
            return false;

        return TryGetEvalType(node.Value, out targetType);
    }

    private bool IsGuardedScriptObjectCreation(ExpressionSyntax creationNode, out ITypeSymbol? createdType)
    {
        createdType = null;
        if (creationNode.Parent is EqualsValueClauseSyntax eq && ShouldWrapInitializer(eq, out _))
            return false;

        if (semanticModel.GetSymbolInfo(creationNode).Symbol is not IMethodSymbol ctor
            || ctor.ContainingType is not { } owner
            || !SymbolEqualityComparer.Default.Equals(owner.ContainingAssembly, semanticModel.Compilation.Assembly))
            return false;

        if (!TryGetEvalType(creationNode, out createdType))
            return false;

        return true;
    }

    private bool TryGetEvalType(ExpressionSyntax expr, out ITypeSymbol? evalType)
    {
        var info = semanticModel.GetTypeInfo(expr);
        var type = info.ConvertedType ?? info.Type;
        if (type is null
            || type.IsRefLikeType
            || type.IsAnonymousType
            || type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer or TypeKind.Error)
        {
            evalType = null;
            return false;
        }

        evalType = type;
        return true;
    }

    private static ExpressionSyntax WrapEval(ExpressionSyntax expr, ITypeSymbol resultType)
    {
        var typeName = resultType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var target = SyntaxFactory.ParseExpression($"{GuardFqn}.Eval<{typeName}>");
        var lambda = SyntaxFactory.ParenthesizedLambdaExpression()
            .WithExpressionBody(expr.WithoutTrivia());
        var args = SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(lambda)));
        return SyntaxFactory.InvocationExpression(target, args).WithTriviaFrom(expr);
    }

    private static int MaxRankDimension(int rank) => rank switch
    {
        <= 1 => MaxAllocationElements,
        2 => MaxRank2Dimension,
        3 => 40,
        4 => 16,
        5 => 9,
        6 => 6,
        7 or 8 => 4,
        _ => 2,
    };

    private static BlockSyntax PrependLoopStep(StatementSyntax body) =>
        body is BlockSyntax block
            ? block.WithStatements(block.Statements.Insert(0, SingleStepStatement))
            : SyntaxFactory.Block(SingleStepStatement, body);

    private static bool IsVoidTypeSyntax(TypeSyntax returnType) =>
        returnType is PredefinedTypeSyntax predefined && predefined.Keyword.IsKind(SyntaxKind.VoidKeyword);

    private static bool IsSupportedLengthType(ITypeSymbol? type) =>
        type?.SpecialType is SpecialType.System_Int32
            or SpecialType.System_UInt32
            or SpecialType.System_Int64
            or SpecialType.System_UInt64;

    private static bool ContainsYieldInCurrentFunction(SyntaxNode functionNode)
    {
        foreach (var child in functionNode.ChildNodes())
        {
            if (ContainsYieldCore(child))
                return true;
        }
        return false;
    }

    private static bool ContainsYieldCore(SyntaxNode node)
    {
        if (node is YieldStatementSyntax)
            return true;

        if (node is LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax)
            return false;

        foreach (var child in node.ChildNodes())
        {
            if (ContainsYieldCore(child))
                return true;
        }
        return false;
    }
}
