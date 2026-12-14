using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AEAssist4.Analyzers;

/// <summary>
/// AEAS0007：[Module] 只能标记 IModule 或 IModuleStartup 实现类。
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ModuleAttributeTargetAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "AEAS0007";

    private const string ModuleAttributeFqn = "AEAssist4.Framework.Modules.ModuleAttribute";
    private const string IModuleFqn = "AEAssist4.Framework.Modules.IModule";
    private const string IModuleStartupFqn = "AEAssist4.Framework.Modules.IModuleStartup";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        title: "[Module] 只能标记模块类型",
        messageFormat: "[Module] 只能标记实现 IModule 或 IModuleStartup 的类",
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

        if (!HasAttribute(type, ModuleAttributeFqn))
            return;

        if (Implements(type, IModuleFqn) || Implements(type, IModuleStartupFqn))
            return;

        context.ReportDiagnostic(Diagnostic.Create(Rule, declaration.Identifier.GetLocation()));
    }

    private static bool Implements(INamedTypeSymbol type, string interfaceFqn) => type.AllInterfaces
        .Any(i => i.ToDisplayString() == interfaceFqn);

    private static bool HasAttribute(INamedTypeSymbol type, string attributeFqn) => type.GetAttributes()
        .Any(attr => attr.AttributeClass?.ToDisplayString() == attributeFqn);
}
