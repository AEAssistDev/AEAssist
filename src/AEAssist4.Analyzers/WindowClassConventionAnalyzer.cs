using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AEAssist4.Analyzers;

/// <summary>
/// AEAS0005：ImGui 窗口类必须放在 Framework/Windows 命名空间，并通过 [Service] 注册。
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WindowClassConventionAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "AEAS0005";

    private const string WindowFqn = "Dalamud.Interface.Windowing.Window";
    private const string ServiceAttributeFqn = "AEAssist4.Framework.Di.ServiceAttribute";
    private const string WindowsNamespace = "AEAssist4.Framework.Windows";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        title: "Window 类需放在 Framework/Windows 并标记 [Service]",
        messageFormat: "继承 Dalamud Window 的类必须位于 AEAssist4.Framework.Windows，声明 internal sealed，并标记 [Service] 由 DI 注册",
        category: "Architecture",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics
        => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.ClassDeclaration, SyntaxKind.RecordDeclaration);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context)
    {
        var declaration = (TypeDeclarationSyntax)context.Node;
        if (context.SemanticModel.GetDeclaredSymbol(declaration, context.CancellationToken) is not INamedTypeSymbol type)
            return;

        var windowType = context.Compilation.GetTypeByMetadataName(WindowFqn);
        if (windowType is null || !DerivesFrom(type, windowType))
            return;

        var isInWindowsNamespace = type.ContainingNamespace.ToDisplayString() == WindowsNamespace;
        var isInternal = type.DeclaredAccessibility == Accessibility.Internal;
        var isSealed = type.IsSealed;
        var hasServiceAttribute = HasAttribute(type, ServiceAttributeFqn);

        if (!isInWindowsNamespace || !isInternal || !isSealed || !hasServiceAttribute)
            context.ReportDiagnostic(Diagnostic.Create(Rule, declaration.Identifier.GetLocation()));
    }

    private static bool DerivesFrom(INamedTypeSymbol type, INamedTypeSymbol baseType)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, baseType))
                return true;
        }

        return false;
    }

    private static bool HasAttribute(INamedTypeSymbol type, string attributeFqn) => type.GetAttributes()
        .Any(attr => attr.AttributeClass?.ToDisplayString() == attributeFqn);
}
