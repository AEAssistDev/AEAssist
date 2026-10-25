using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AEAssist4.Analyzers;

/// <summary>
/// AEAS0006：IFrameworkUpdate 实现类必须通过 [Service] 注册，供 App 统一收集进 Update 管线。
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class FrameworkUpdateServiceAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "AEAS0006";

    private const string IFrameworkUpdateFqn = "AEAssist4.Framework.Lifecycle.IFrameworkUpdate";
    private const string ServiceAttributeFqn = "AEAssist4.Framework.Di.ServiceAttribute";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        title: "IFrameworkUpdate 实现类必须标记 [Service]",
        messageFormat: "实现 IFrameworkUpdate 的类必须标记 [Service]，由 App 从 DI 容器统一收集进 Update 管线",
        category: "Architecture",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics
        => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.ClassDeclaration);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context)
    {
        var declaration = (ClassDeclarationSyntax)context.Node;
        if (context.SemanticModel.GetDeclaredSymbol(declaration) is not INamedTypeSymbol type)
            return;

        if (!Implements(type, IFrameworkUpdateFqn) || HasAttribute(type, ServiceAttributeFqn))
            return;

        context.ReportDiagnostic(Diagnostic.Create(Rule, declaration.Identifier.GetLocation()));
    }

    private static bool Implements(INamedTypeSymbol type, string interfaceFqn) => type.AllInterfaces
        .Any(i => i.ToDisplayString() == interfaceFqn);

    private static bool HasAttribute(INamedTypeSymbol type, string attributeFqn) => type.GetAttributes()
        .Any(attr => attr.AttributeClass?.ToDisplayString() == attributeFqn);
}
