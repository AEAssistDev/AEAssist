using System;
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
/// 禁的是四类历史上容易被混用的取法：`Environment.TickCount`/`TickCount64`（自开机、15.6ms 粒度，
/// 与帧时钟不同起点）、`DateTime`/`DateTimeOffset.Now/UtcNow`（墙上时钟，会被 NTP/用户/时区回拨）、
/// `Stopwatch.GetTimestamp()/StartNew()` 与 `new Stopwatch()`（绕过插件级单调基准）、
/// `TimeProvider.System`（绕过可注入时钟）。
///
/// 白名单是唯一实现 `Clock` 本身——它每一行都是这条规则要禁的 API，而"恰好一个类型例外"
/// 正是这条规则想表达的意思（同 AEAS0003 放行 App）。后台缓存需要墙上 UTC 时间戳等明确接缝，
/// 按仓内规范使用 `[SuppressMessage("AEAssist4", "AEAS0008", Justification = "…")]` 标注。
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

    private static readonly ImmutableHashSet<string> ForbiddenMemberNames = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "TickCount",
        "TickCount64",
        "Now",
        "UtcNow",
        "GetTimestamp",
        "StartNew",
        "System");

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
            ctx => AnalyzeMemberAccess(ctx, symbols),
            SyntaxKind.SimpleMemberAccessExpression);
        // `using static System.Environment;` 之后可以直接写 TickCount64——没有成员访问节点，
        // 只能从标识符本身找绑定；先按名字预过滤避免对所有标识符触发语义解析。
        context.RegisterSyntaxNodeAction(
            ctx => AnalyzeIdentifier(ctx, symbols),
            SyntaxKind.IdentifierName);

        if (symbols.HasStopwatch)
        {
            context.RegisterSyntaxNodeAction(
                ctx => AnalyzeObjectCreation(ctx, symbols),
                SyntaxKind.ObjectCreationExpression,
                SyntaxKind.ImplicitObjectCreationExpression);
        }
    }

    private static void AnalyzeMemberAccess(SyntaxNodeAnalysisContext context, WellKnownSymbols symbols)
    {
        var node = (MemberAccessExpressionSyntax)context.Node;
        if (!ForbiddenMemberNames.Contains(node.Name.Identifier.ValueText))
            return;

        ReportMember(context, context.SemanticModel.GetSymbolInfo(node, context.CancellationToken).Symbol, node, symbols);
    }

    private static void AnalyzeIdentifier(SyntaxNodeAnalysisContext context, WellKnownSymbols symbols)
    {
        var node = (IdentifierNameSyntax)context.Node;
        // 成员访问里右侧那个标识符由上面那条处理，别报两次。
        if (node.Parent is MemberAccessExpressionSyntax access && access.Name == node)
            return;

        if (!ForbiddenMemberNames.Contains(node.Identifier.ValueText))
            return;

        ReportMember(context, context.SemanticModel.GetSymbolInfo(node, context.CancellationToken).Symbol, node, symbols);
    }

    private static void AnalyzeObjectCreation(SyntaxNodeAnalysisContext context, WellKnownSymbols symbols)
    {
        var node = (BaseObjectCreationExpressionSyntax)context.Node;
        if (context.SemanticModel.GetTypeInfo(node, context.CancellationToken).Type is not INamedTypeSymbol createdType)
            return;

        if (!symbols.IsStopwatch(createdType))
            return;

        if (IsAllowedClockOwner(context.ContainingSymbol, symbols))
            return;

        context.ReportDiagnostic(Diagnostic.Create(Rule, node.GetLocation(), "new System.Diagnostics.Stopwatch()"));
    }

    private static void ReportMember(
        SyntaxNodeAnalysisContext context,
        ISymbol? symbol,
        SyntaxNode node,
        WellKnownSymbols symbols)
    {
        if (symbol is not (IMethodSymbol or IPropertySymbol or IFieldSymbol))
            return;

        var owner = symbol.ContainingType;
        if (owner is null || !symbols.IsForbiddenMember(owner, symbol.Name))
            return;

        if (IsAllowedClockOwner(context.ContainingSymbol, symbols))
            return;

        context.ReportDiagnostic(
            Diagnostic.Create(Rule, node.GetLocation(), $"{owner.ToDisplayString()}.{symbol.Name}"));
    }

    private static bool IsAllowedClockOwner(ISymbol? containingSymbol, WellKnownSymbols symbols)
    {
        var type = containingSymbol as INamedTypeSymbol ?? containingSymbol?.ContainingType;
        return type is not null && symbols.IsAllowedClockOwner(type);
    }

    // 缓存一次编译内用于时钟检测的 BCL 与 Clock 类型符号。
    private sealed class WellKnownSymbols
    {
        private readonly INamedTypeSymbol? _environment;
        private readonly INamedTypeSymbol? _dateTime;
        private readonly INamedTypeSymbol? _dateTimeOffset;
        private readonly INamedTypeSymbol? _stopwatch;
        private readonly INamedTypeSymbol? _timeProvider;
        private readonly INamedTypeSymbol? _allowedClock;

        public WellKnownSymbols(Compilation compilation)
        {
            _environment = compilation.GetTypeByMetadataName("System.Environment");
            _dateTime = compilation.GetTypeByMetadataName("System.DateTime");
            _dateTimeOffset = compilation.GetTypeByMetadataName("System.DateTimeOffset");
            _stopwatch = compilation.GetTypeByMetadataName("System.Diagnostics.Stopwatch");
            _timeProvider = compilation.GetTypeByMetadataName("System.TimeProvider");
            _allowedClock = compilation.GetTypeByMetadataName("AEAssist4.Framework.Services.Clock");
        }

        public bool HasStopwatch => _stopwatch is not null;

        public bool IsStopwatch(INamedTypeSymbol type)
            => _stopwatch is not null && SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, _stopwatch);

        public bool IsAllowedClockOwner(INamedTypeSymbol type)
            => _allowedClock is not null && SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, _allowedClock);

        public bool IsForbiddenMember(INamedTypeSymbol containingType, string memberName)
        {
            var cmp = SymbolEqualityComparer.Default;
            if (cmp.Equals(containingType, _environment))
                return memberName is "TickCount" or "TickCount64";
            if (cmp.Equals(containingType, _dateTime) || cmp.Equals(containingType, _dateTimeOffset))
                return memberName is "Now" or "UtcNow";
            if (cmp.Equals(containingType, _stopwatch))
                return memberName is "GetTimestamp" or "StartNew";
            if (cmp.Equals(containingType, _timeProvider))
                return memberName == "System";
            return false;
        }
    }
}
