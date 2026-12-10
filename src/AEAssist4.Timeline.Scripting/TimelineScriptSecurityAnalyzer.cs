using System.Collections.Immutable;
using AEAssist4.CombatRoutine.Contracts;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AEAssist4.Timeline.Scripting;

/// <summary>
/// 受控时间轴 C# 脚本的编译期安全扫描器：
/// 基于 Roslyn <see cref="CSharpSyntaxWalker"/> 与 <see cref="SemanticModel"/> 阻断不安全代码、
/// 本机互操作特性、黑名单命名空间/类型及反射调用，并强制要求至少存在一个带公共无参构造函数的
/// <c>public sealed class</c> 实现 <see cref="ITimelineScript"/>。
/// </summary>
public static class TimelineScriptSecurityAnalyzer
{
    /// <summary>安全规则版本（参与编译缓存哈希键计算）。</summary>
    public const string SecurityRuleVersion = "sec-v1";

    private static readonly string[] BlacklistedNamespacePrefixes =
    [
        "System.IO",
        "System.Net",
        "System.Reflection",
        "System.Threading",
        "System.Runtime.InteropServices",
        "System.Runtime.Loader",
    ];

    private static readonly HashSet<string> BlacklistedTypeMetadataNames = new(StringComparer.Ordinal)
    {
        "System.Diagnostics.Process",
        "System.Diagnostics.ProcessStartInfo",
        "System.Environment",
        "System.AppDomain",
        "System.GC",
        "System.Activator",
    };

    private static readonly HashSet<string> ForbiddenTypeMemberNames = new(StringComparer.Ordinal)
    {
        "GetMethod",
        "GetMethods",
        "GetField",
        "GetFields",
        "GetProperty",
        "GetProperties",
        "GetConstructor",
        "GetConstructors",
        "GetMember",
        "GetMembers",
        "GetEvent",
        "GetEvents",
        "InvokeMember",
        "Assembly",
        "GetType",
    };

    private static readonly HashSet<string> ForbiddenAttributeShortNames = new(StringComparer.Ordinal)
    {
        "DllImport",
        "DllImportAttribute",
        "LibraryImport",
        "LibraryImportAttribute",
        "UnmanagedCallersOnly",
        "UnmanagedCallersOnlyAttribute",
    };

    /// <summary>分析编译单元并产出安全诊断与合法的 <see cref="ITimelineScript"/> 实现类名列表。</summary>
    public static (IReadOnlyList<TimelineScriptDiagnostic> Diagnostics, IReadOnlyList<string> ScriptClassNames) Analyze(
        CSharpCompilation compilation)
    {
        ArgumentNullException.ThrowIfNull(compilation);

        var diagnostics = new List<TimelineScriptDiagnostic>();
        var scriptClassNames = new List<string>();
        var seenLocations = new HashSet<(string FilePath, int Start, string Code)>();
        var scriptInterface = compilation.GetTypeByMetadataName(typeof(ITimelineScript).FullName!);

        foreach (var tree in compilation.SyntaxTrees)
        {
            var semanticModel = compilation.GetSemanticModel(tree);
            var walker = new SecurityWalker(semanticModel, scriptInterface, diagnostics, scriptClassNames, seenLocations);
            walker.Visit(tree.GetRoot());
        }

        if (scriptClassNames.Count == 0)
        {
            var firstFile = compilation.SyntaxTrees.FirstOrDefault()?.FilePath ?? "<script>";
            diagnostics.Add(new TimelineScriptDiagnostic(
                TimelineScriptDiagnosticSeverity.Error,
                "SEC008",
                "Timeline script must declare at least one public sealed class implementing ITimelineScript with a public parameterless constructor.",
                firstFile,
                1,
                1));
        }

        return (diagnostics, scriptClassNames);
    }

    private sealed class SecurityWalker(
        SemanticModel semanticModel,
        INamedTypeSymbol? scriptInterface,
        List<TimelineScriptDiagnostic> diagnostics,
        List<string> scriptClassNames,
        HashSet<(string FilePath, int Start, string Code)> seenLocations) : CSharpSyntaxWalker(SyntaxWalkerDepth.Token)
    {
        public override void VisitToken(SyntaxToken token)
        {
            if (token.IsKind(SyntaxKind.UnsafeKeyword))
                Report(token.GetLocation(), "SEC001", "The 'unsafe' keyword is forbidden in timeline scripts.");

            base.VisitToken(token);
        }

        public override void VisitUnsafeStatement(UnsafeStatementSyntax node)
        {
            Report(node.UnsafeKeyword.GetLocation(), "SEC001", "Unsafe blocks are forbidden in timeline scripts.");
            base.VisitUnsafeStatement(node);
        }

        public override void VisitFixedStatement(FixedStatementSyntax node)
        {
            Report(node.FixedKeyword.GetLocation(), "SEC002", "The 'fixed' statement is forbidden in timeline scripts.");
            base.VisitFixedStatement(node);
        }

        public override void VisitPointerType(PointerTypeSyntax node)
        {
            Report(node.GetLocation(), "SEC003", "Pointer types are forbidden in timeline scripts.");
            base.VisitPointerType(node);
        }

        public override void VisitPrefixUnaryExpression(PrefixUnaryExpressionSyntax node)
        {
            if (node.IsKind(SyntaxKind.AddressOfExpression) || node.IsKind(SyntaxKind.PointerIndirectionExpression))
                Report(node.GetLocation(), "SEC003", "Pointer operators ('&' / '*') are forbidden in timeline scripts.");
            base.VisitPrefixUnaryExpression(node);
        }

        public override void VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
        {
            if (node.IsKind(SyntaxKind.PointerMemberAccessExpression))
                Report(node.GetLocation(), "SEC003", "Pointer member access ('->') is forbidden in timeline scripts.");

            InspectSymbolNode(node);
            base.VisitMemberAccessExpression(node);
        }

        public override void VisitStackAllocArrayCreationExpression(StackAllocArrayCreationExpressionSyntax node)
        {
            var typeInfo = semanticModel.GetTypeInfo(node);
            if (typeInfo.Type is IPointerTypeSymbol || typeInfo.ConvertedType is IPointerTypeSymbol)
                Report(node.GetLocation(), "SEC004", "Pointer stackalloc is forbidden in timeline scripts.");
            base.VisitStackAllocArrayCreationExpression(node);
        }

        public override void VisitImplicitStackAllocArrayCreationExpression(ImplicitStackAllocArrayCreationExpressionSyntax node)
        {
            var typeInfo = semanticModel.GetTypeInfo(node);
            if (typeInfo.Type is IPointerTypeSymbol || typeInfo.ConvertedType is IPointerTypeSymbol)
                Report(node.GetLocation(), "SEC004", "Pointer stackalloc is forbidden in timeline scripts.");
            base.VisitImplicitStackAllocArrayCreationExpression(node);
        }

        public override void VisitUsingDirective(UsingDirectiveSyntax node)
        {
            var rawName = node.Name?.ToString();
            if (!string.IsNullOrWhiteSpace(rawName))
            {
                var normalized = rawName.StartsWith("global::", StringComparison.Ordinal)
                    ? rawName["global::".Length..]
                    : rawName;

                if (IsBlacklistedNamespaceOrTypeName(normalized))
                {
                    Report(node.GetLocation(), "SEC006", $"Namespace or type '{normalized}' is forbidden in timeline scripts.");
                }
            }

            base.VisitUsingDirective(node);
        }

        public override void VisitAttribute(AttributeSyntax node)
        {
            var syntaxName = ExtractLeafName(node.Name);
            if (syntaxName is not null && ForbiddenAttributeShortNames.Contains(syntaxName))
            {
                Report(node.GetLocation(), "SEC005", $"Interop attribute '{syntaxName}' is forbidden in timeline scripts.");
            }
            else
            {
                var attrType = semanticModel.GetTypeInfo(node).Type
                    ?? semanticModel.GetSymbolInfo(node).Symbol?.ContainingType;
                if (attrType is not null && IsForbiddenType(attrType))
                {
                    Report(node.GetLocation(), "SEC005", $"Attribute '{attrType.ToDisplayString()}' is forbidden in timeline scripts.");
                }
            }

            base.VisitAttribute(node);
        }

        public override void VisitIdentifierName(IdentifierNameSyntax node)
        {
            InspectSymbolNode(node);
            base.VisitIdentifierName(node);
        }

        public override void VisitGenericName(GenericNameSyntax node)
        {
            InspectSymbolNode(node);
            base.VisitGenericName(node);
        }

        public override void VisitObjectCreationExpression(ObjectCreationExpressionSyntax node)
        {
            InspectTypeInfo(node);
            base.VisitObjectCreationExpression(node);
        }

        public override void VisitImplicitObjectCreationExpression(ImplicitObjectCreationExpressionSyntax node)
        {
            InspectTypeInfo(node);
            base.VisitImplicitObjectCreationExpression(node);
        }

        public override void VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            InspectSymbolNode(node);
            base.VisitInvocationExpression(node);
        }

        public override void VisitClassDeclaration(ClassDeclarationSyntax node)
        {
            var symbol = semanticModel.GetDeclaredSymbol(node);
            if (symbol is not null && ImplementsScriptInterface(symbol))
            {
                var valid = true;
                if (!IsEffectivelyPublic(symbol))
                {
                    Report(node.Identifier.GetLocation(), "SEC007",
                        $"Timeline script class '{symbol.Name}' implementing ITimelineScript must be public.");
                    valid = false;
                }

                if (!symbol.IsSealed || symbol.IsAbstract || symbol.IsGenericType)
                {
                    Report(node.Identifier.GetLocation(), "SEC007",
                        $"Timeline script class '{symbol.Name}' implementing ITimelineScript must be a non-abstract, non-generic sealed class.");
                    valid = false;
                }

                var hasPublicParameterlessCtor = symbol.InstanceConstructors.Any(static c =>
                    c.DeclaredAccessibility == Accessibility.Public && c.Parameters.Length == 0);
                if (!hasPublicParameterlessCtor)
                {
                    Report(node.Identifier.GetLocation(), "SEC007",
                        $"Timeline script class '{symbol.Name}' must expose a public parameterless constructor.");
                    valid = false;
                }

                if (valid)
                    scriptClassNames.Add(GetClrMetadataName(symbol));
            }

            base.VisitClassDeclaration(node);
        }

        private void InspectTypeInfo(SyntaxNode node)
        {
            var type = semanticModel.GetTypeInfo(node).Type;
            if (type is not null && IsForbiddenType(type))
                Report(node.GetLocation(), "SEC006", $"Type '{type.ToDisplayString()}' is forbidden in timeline scripts.");
        }

        private void InspectSymbolNode(SyntaxNode node)
        {
            var symbolInfo = semanticModel.GetSymbolInfo(node);
            var symbol = symbolInfo.Symbol ?? symbolInfo.CandidateSymbols.FirstOrDefault();
            if (symbol is null)
                return;

            switch (symbol)
            {
                case INamespaceSymbol ns:
                {
                    var nsName = GetNamespaceName(ns);
                    if (IsBlacklistedNamespace(nsName))
                        Report(node.GetLocation(), "SEC006", $"Namespace '{nsName}' is forbidden in timeline scripts.");
                    break;
                }

                case ITypeSymbol type:
                    if (IsForbiddenType(type))
                        Report(node.GetLocation(), "SEC006", $"Type '{type.ToDisplayString()}' is forbidden in timeline scripts.");
                    break;

                case IMethodSymbol or IPropertySymbol or IFieldSymbol or IEventSymbol:
                {
                    var owner = symbol.ContainingType;
                    if (owner is not null)
                    {
                        if (IsForbiddenType(owner))
                        {
                            Report(node.GetLocation(), "SEC006", $"API '{owner.ToDisplayString()}.{symbol.Name}' is forbidden in timeline scripts.");
                            break;
                        }

                        if (IsSystemType(owner) && ForbiddenTypeMemberNames.Contains(symbol.Name))
                        {
                            Report(node.GetLocation(), "SEC006", $"Reflection API 'System.Type.{symbol.Name}' is forbidden in timeline scripts.");
                            break;
                        }
                    }

                    if (symbol is IMethodSymbol method && IsForbiddenType(method.ReturnType))
                        Report(node.GetLocation(), "SEC006", $"Return type '{method.ReturnType.ToDisplayString()}' is forbidden in timeline scripts.");
                    else if (symbol is IPropertySymbol prop && IsForbiddenType(prop.Type))
                        Report(node.GetLocation(), "SEC006", $"Property type '{prop.Type.ToDisplayString()}' is forbidden in timeline scripts.");
                    break;
                }
            }
        }

        private bool ImplementsScriptInterface(INamedTypeSymbol symbol)
        {
            if (scriptInterface is not null)
            {
                foreach (var iface in symbol.AllInterfaces)
                {
                    if (SymbolEqualityComparer.Default.Equals(iface, scriptInterface))
                        return true;
                }
                return false;
            }

            foreach (var iface in symbol.AllInterfaces)
            {
                if (string.Equals(iface.ToDisplayString(), typeof(ITimelineScript).FullName, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static bool IsEffectivelyPublic(INamedTypeSymbol symbol)
        {
            for (var current = symbol; current is not null; current = current.ContainingType)
            {
                if (current.DeclaredAccessibility != Accessibility.Public)
                    return false;
            }
            return true;
        }

        private static string GetClrMetadataName(INamedTypeSymbol symbol)
        {
            if (symbol.ContainingType is not null)
                return GetClrMetadataName(symbol.ContainingType) + "+" + symbol.MetadataName;

            var ns = GetNamespaceName(symbol.ContainingNamespace);
            return string.IsNullOrEmpty(ns) ? symbol.MetadataName : ns + "." + symbol.MetadataName;
        }

        private static bool IsForbiddenType(ITypeSymbol type)
        {
            if (type is IPointerTypeSymbol)
                return true;

            if (type is IArrayTypeSymbol array)
                return IsForbiddenType(array.ElementType);

            var ns = GetNamespaceName(type.ContainingNamespace);
            if (IsBlacklistedNamespace(ns))
                return true;

            var fullName = string.IsNullOrEmpty(ns) ? type.MetadataName : ns + "." + type.MetadataName;
            return BlacklistedTypeMetadataNames.Contains(fullName);
        }

        private static bool IsSystemType(ITypeSymbol type)
            => string.Equals(GetNamespaceName(type.ContainingNamespace), "System", StringComparison.Ordinal)
                && string.Equals(type.MetadataName, "Type", StringComparison.Ordinal);

        private static bool IsBlacklistedNamespaceOrTypeName(string name)
        {
            if (IsBlacklistedNamespace(name))
                return true;
            return BlacklistedTypeMetadataNames.Contains(name);
        }

        private static bool IsBlacklistedNamespace(string ns)
        {
            if (string.IsNullOrEmpty(ns))
                return false;

            for (var i = 0; i < BlacklistedNamespacePrefixes.Length; i++)
            {
                var prefix = BlacklistedNamespacePrefixes[i];
                if (string.Equals(ns, prefix, StringComparison.Ordinal)
                    || (ns.Length > prefix.Length && ns.StartsWith(prefix, StringComparison.Ordinal) && ns[prefix.Length] == '.'))
                {
                    return true;
                }
            }

            return false;
        }

        private static string GetNamespaceName(INamespaceSymbol? ns)
        {
            if (ns is null || ns.IsGlobalNamespace)
                return string.Empty;
            return ns.ToDisplayString();
        }

        private static string? ExtractLeafName(NameSyntax name) => name switch
        {
            SimpleNameSyntax simple => simple.Identifier.ValueText,
            QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
            AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
            _ => null,
        };

        private void Report(Location location, string code, string message)
        {
            var lineSpan = location.GetLineSpan();
            var filePath = string.IsNullOrEmpty(lineSpan.Path) ? "<script>" : lineSpan.Path;
            var start = location.SourceSpan.Start;
            if (!seenLocations.Add((filePath, start, code)))
                return;

            var line = lineSpan.StartLinePosition.Line + 1;
            var col = lineSpan.StartLinePosition.Character + 1;
            diagnostics.Add(new TimelineScriptDiagnostic(TimelineScriptDiagnosticSeverity.Error, code, message, filePath, line, col));
        }
    }
}
