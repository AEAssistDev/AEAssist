using System.Collections.Immutable;
using AEAssist4.CombatRoutine.Contracts;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AEAssist4.Timeline.Scripting;

/// <summary>
/// 受控时间轴 C# 脚本的编译期安全扫描器：
/// 基于 Roslyn <see cref="CSharpSyntaxWalker"/> 与 <see cref="SemanticModel"/>，结合安全命名空间白名单与显式黑名单，
/// 阻断不安全代码、本机互操作/初始化特性、危险命名空间/类型及反射调用，并强制要求至少存在一个带公共无参构造函数的
/// <c>public sealed class</c> 实现目标脚本契约接口（<see cref="ITimelineJobScript"/> 或 <see cref="ITimelineEncounterScript"/>）。
/// </summary>
public static class TimelineScriptSecurityAnalyzer
{
    /// <summary>安全规则版本（参与编译缓存哈希键计算）。</summary>
    public const string SecurityRuleVersion = "sec-v5";

    private static readonly HashSet<string> AllowedNamespaces = new(StringComparer.Ordinal)
    {
        "System",
        "System.Collections",
        "System.Collections.Generic",
        "System.Collections.Immutable",
        "System.Globalization",
        "System.Linq",
        "System.Numerics",
        "System.Text",
        "AEAssist4.CombatRoutine.Contracts",
        "AEAssist4.Jobs",
    };

    private static readonly string[] BlacklistedNamespacePrefixes =
    [
        "System.IO",
        "System.Net",
        "System.Reflection",
        "System.Threading",
        "System.Runtime.InteropServices",
        "System.Runtime.Loader",
        "System.Runtime.CompilerServices",
        "System.Runtime.ExceptionServices",
        "System.Diagnostics",
    ];

    private static readonly HashSet<string> BlacklistedTypeMetadataNames = new(StringComparer.Ordinal)
    {
        "System.Diagnostics.Process",
        "System.Diagnostics.ProcessStartInfo",
        "System.Environment",
        "System.AppDomain",
        "System.AppContext",
        "System.GC",
        "System.Activator",
        "System.Delegate",
        "System.MulticastDelegate",
        "System.RuntimeTypeHandle",
        "System.RuntimeMethodHandle",
        "System.RuntimeFieldHandle",
        "System.ModuleHandle",
        "System.TypedReference",
        "System.ArgIterator",
        "System.RuntimeArgumentHandle",
        "System.MarshalByRefObject",
        "System.Numerics.BigInteger",
        "AEAssist4.CombatRoutine.Contracts.TimelineRepositoryLayout",
        "AEAssist4.Jobs.JobCatalog",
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
        "GetNestedType",
        "GetNestedTypes",
        "GetInterface",
        "GetInterfaces",
        "GetInterfaceMap",
        "GetDefaultMembers",
        "FindMembers",
        "FindInterfaces",
        "InvokeMember",
        "Assembly",
        "Module",
        "TypeHandle",
        "TypeInitializer",
        "GetType",
        "GetTypeFromHandle",
        "GetTypeFromProgID",
        "GetTypeFromCLSID",
        "ReflectionOnlyGetType",
    };

    private static readonly HashSet<string> ForbiddenAttributeShortNames = new(StringComparer.Ordinal)
    {
        "DllImport",
        "DllImportAttribute",
        "LibraryImport",
        "LibraryImportAttribute",
        "UnmanagedCallersOnly",
        "UnmanagedCallersOnlyAttribute",
        "ModuleInitializer",
        "ModuleInitializerAttribute",
        "UnsafeAccessor",
        "UnsafeAccessorAttribute",
    };

    /// <summary>分析编译单元并产出安全诊断与按序号排序的合法 <see cref="ITimelineJobScript"/> 实现类名列表。</summary>
    public static (IReadOnlyList<TimelineScriptDiagnostic> Diagnostics, IReadOnlyList<string> ScriptClassNames) Analyze(
        CSharpCompilation compilation,
        CancellationToken cancellationToken = default)
        => Analyze(compilation, TimelineScriptKind.Job, cancellationToken);

    /// <summary>按指定脚本种类分析编译单元并产出安全诊断与按序号排序的合法脚本实现类名列表。</summary>
    public static (IReadOnlyList<TimelineScriptDiagnostic> Diagnostics, IReadOnlyList<string> ScriptClassNames) Analyze(
        CSharpCompilation compilation,
        TimelineScriptKind kind,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(compilation);
        cancellationToken.ThrowIfCancellationRequested();

        var targetInterfaceType = kind == TimelineScriptKind.Encounter
            ? typeof(ITimelineEncounterScript)
            : typeof(ITimelineJobScript);
        var diagnostics = new List<TimelineScriptDiagnostic>();
        var scriptClassNames = new List<string>();
        var seenLocations = new HashSet<(string FilePath, int Start, string Code)>();
        var scriptInterface = compilation.GetTypeByMetadataName(targetInterfaceType.FullName!);
        var userNamespaces = CollectUserDeclaredNamespaces(compilation, cancellationToken);

        foreach (var tree in compilation.SyntaxTrees)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var semanticModel = compilation.GetSemanticModel(tree);
            var walker = new SecurityWalker(
                compilation,
                semanticModel,
                scriptInterface,
                targetInterfaceType,
                userNamespaces,
                diagnostics,
                scriptClassNames,
                seenLocations);
            walker.Visit(tree.GetRoot(cancellationToken));
        }

        scriptClassNames.Sort(StringComparer.Ordinal);

        if (scriptClassNames.Count == 0)
        {
            var firstFile = compilation.SyntaxTrees.FirstOrDefault()?.FilePath ?? "<script>";
            diagnostics.Add(new TimelineScriptDiagnostic(
                TimelineScriptDiagnosticSeverity.Error,
                "SEC008",
                $"Timeline script must declare at least one public sealed class implementing {targetInterfaceType.Name} with a public parameterless constructor.",
                firstFile,
                1,
                1));
        }

        return (diagnostics, scriptClassNames);
    }

    private static HashSet<string> CollectUserDeclaredNamespaces(
        CSharpCompilation compilation,
        CancellationToken cancellationToken)
    {
        var userNamespaces = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tree in compilation.SyntaxTrees)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var semanticModel = compilation.GetSemanticModel(tree);
            foreach (var nsNode in tree.GetRoot(cancellationToken).DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>())
            {
                if (semanticModel.GetDeclaredSymbol(nsNode) is not INamespaceSymbol ns)
                    continue;

                for (var current = ns; current is not null && !current.IsGlobalNamespace; current = current.ContainingNamespace)
                {
                    var name = GetNamespaceName(current);
                    if (!string.IsNullOrEmpty(name)
                        && !IsBlacklistedNamespace(name)
                        && !IsReservedNamespace(name))
                    {
                        userNamespaces.Add(name);
                    }
                }
            }
        }
        return userNamespaces;
    }

    private static bool IsReservedNamespace(string ns)
        => string.Equals(ns, "System", StringComparison.Ordinal)
            || ns.StartsWith("System.", StringComparison.Ordinal)
            || string.Equals(ns, "Microsoft", StringComparison.Ordinal)
            || ns.StartsWith("Microsoft.", StringComparison.Ordinal)
            || string.Equals(ns, "AEAssist4", StringComparison.Ordinal)
            || ns.StartsWith("AEAssist4.", StringComparison.Ordinal);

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

    private sealed class SecurityWalker(
        CSharpCompilation compilation,
        SemanticModel semanticModel,
        INamedTypeSymbol? scriptInterface,
        Type targetInterfaceType,
        HashSet<string> userNamespaces,
        List<TimelineScriptDiagnostic> diagnostics,
        List<string> scriptClassNames,
        HashSet<(string FilePath, int Start, string Code)> seenLocations) : CSharpSyntaxWalker(SyntaxWalkerDepth.Token)
    {
        public override void VisitToken(SyntaxToken token)
        {
            if (token.IsKind(SyntaxKind.UnsafeKeyword))
                Report(token.GetLocation(), "SEC001", "The 'unsafe' keyword is forbidden in timeline scripts.");
            else if (token.IsKind(SyntaxKind.AsyncKeyword))
                Report(token.GetLocation(), "SEC009", "The 'async' modifier is forbidden in timeline scripts.");

            base.VisitToken(token);
        }

        public override void VisitDestructorDeclaration(DestructorDeclarationSyntax node)
        {
            Report(node.GetLocation(), "SEC010", "Finalizers (destructors) are forbidden in timeline scripts.");
            base.VisitDestructorDeclaration(node);
        }

        public override void VisitArrayCreationExpression(ArrayCreationExpressionSyntax node)
        {
            foreach (var rank in node.Type.RankSpecifiers)
            {
                if (rank.Sizes.Count > 16)
                    Report(rank.GetLocation(), "SEC006", "Multidimensional arrays with rank > 16 are forbidden in timeline scripts.");
            }
            base.VisitArrayCreationExpression(node);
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

        public override void VisitNamespaceDeclaration(NamespaceDeclarationSyntax node)
        {
            ValidateDeclaredNamespace(node);
            base.VisitNamespaceDeclaration(node);
        }

        public override void VisitFileScopedNamespaceDeclaration(FileScopedNamespaceDeclarationSyntax node)
        {
            ValidateDeclaredNamespace(node);
            base.VisitFileScopedNamespaceDeclaration(node);
        }

        public override void VisitUsingDirective(UsingDirectiveSyntax node)
        {
            if (node.Name is { } nameNode)
            {
                var rawName = nameNode.ToString();
                var normalized = rawName.StartsWith("global::", StringComparison.Ordinal)
                    ? rawName["global::".Length..]
                    : rawName;

                if (IsBlacklistedNamespaceOrTypeName(normalized))
                {
                    Report(node.GetLocation(), "SEC006", $"Namespace or type '{normalized}' is forbidden in timeline scripts.");
                }
                else
                {
                    var symbolInfo = semanticModel.GetSymbolInfo(nameNode);
                    var symbol = symbolInfo.Symbol ?? symbolInfo.CandidateSymbols.FirstOrDefault();
                    switch (symbol)
                    {
                        case INamespaceSymbol ns:
                            var nsName = GetNamespaceName(ns);
                            if (!IsAllowedNamespace(nsName))
                                Report(node.GetLocation(), "SEC006", $"Namespace '{nsName}' is not allowlisted in timeline scripts.");
                            break;
                        case ITypeSymbol type:
                            if (IsForbiddenType(type))
                                Report(node.GetLocation(), "SEC006", $"Type '{type.ToDisplayString()}' is forbidden in timeline scripts.");
                            break;
                        case null when node.StaticKeyword.IsKind(SyntaxKind.None) && node.Alias is null && !IsAllowedNamespace(normalized):
                            Report(node.GetLocation(), "SEC006", $"Namespace '{normalized}' is not allowlisted in timeline scripts.");
                            break;
                    }
                }
            }

            base.VisitUsingDirective(node);
        }

        private void ValidateDeclaredNamespace(BaseNamespaceDeclarationSyntax node)
        {
            var nsSymbol = semanticModel.GetDeclaredSymbol(node) as INamespaceSymbol;
            var nsName = nsSymbol is not null
                ? GetNamespaceName(nsSymbol)
                : node.Name.ToString();

            if (!string.IsNullOrEmpty(nsName) && (IsBlacklistedNamespace(nsName) || IsReservedNamespace(nsName)))
                Report(node.Name.GetLocation(), "SEC006", $"Declaring types inside reserved namespace '{nsName}' is forbidden in timeline scripts.");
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
            InspectSymbolNode(node);
            base.VisitObjectCreationExpression(node);
        }

        public override void VisitImplicitObjectCreationExpression(ImplicitObjectCreationExpressionSyntax node)
        {
            InspectTypeInfo(node);
            InspectSymbolNode(node);
            base.VisitImplicitObjectCreationExpression(node);
        }

        public override void VisitElementAccessExpression(ElementAccessExpressionSyntax node)
        {
            InspectTypeInfo(node);
            InspectSymbolNode(node);
            base.VisitElementAccessExpression(node);
        }

        public override void VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            InspectSymbolNode(node);
            base.VisitInvocationExpression(node);
        }

        public override void VisitClassDeclaration(ClassDeclarationSyntax node)
        {
            ValidateScriptTypeDeclaration(node);
            base.VisitClassDeclaration(node);
        }

        public override void VisitRecordDeclaration(RecordDeclarationSyntax node)
        {
            ValidateScriptTypeDeclaration(node);
            base.VisitRecordDeclaration(node);
        }

        public override void VisitStructDeclaration(StructDeclarationSyntax node)
        {
            ValidateScriptTypeDeclaration(node);
            base.VisitStructDeclaration(node);
        }

        private void ValidateScriptTypeDeclaration(TypeDeclarationSyntax node)
        {
            var symbol = semanticModel.GetDeclaredSymbol(node);
            if (symbol is null || !ImplementsScriptInterface(symbol))
                return;

            var valid = true;
            if (!IsEffectivelyPublic(symbol))
            {
                Report(node.Identifier.GetLocation(), "SEC007",
                    $"Timeline script type '{symbol.Name}' implementing {targetInterfaceType.Name} must be public.");
                valid = false;
            }

            if (symbol.TypeKind != TypeKind.Class || !symbol.IsSealed || symbol.IsAbstract || symbol.IsGenericType)
            {
                Report(node.Identifier.GetLocation(), "SEC007",
                    $"Timeline script type '{symbol.Name}' implementing {targetInterfaceType.Name} must be a non-abstract, non-generic sealed class.");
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
                    if (!string.IsNullOrEmpty(nsName) && !IsAllowedNamespaceOrAncestor(nsName))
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

                        if (IsSystemTypeOrReflection(owner) && ForbiddenTypeMemberNames.Contains(symbol.Name))
                        {
                            Report(node.GetLocation(), "SEC006", $"Reflection API '{owner.ToDisplayString()}.{symbol.Name}' is forbidden in timeline scripts.");
                            break;
                        }

                        if (IsSystemArray(owner) && symbol.Name is "CreateInstance" or "CreateInstanceFromArrayType")
                        {
                            Report(node.GetLocation(), "SEC006", $"Dynamic reflection array creation 'System.Array.{symbol.Name}' is forbidden in timeline scripts.");
                            break;
                        }

                        if (IsSystemString(owner) && string.Equals(symbol.Name, "Create", StringComparison.Ordinal))
                        {
                            Report(node.GetLocation(), "SEC006", "Dynamic string factory 'System.String.Create' is forbidden in timeline scripts.");
                            break;
                        }
                    }

                    if (symbol is IMethodSymbol method)
                    {
                        if (IsForbiddenType(method.ReturnType))
                        {
                            Report(node.GetLocation(), "SEC006", $"Return type '{method.ReturnType.ToDisplayString()}' is forbidden in timeline scripts.");
                            break;
                        }

                        for (var i = 0; i < method.TypeArguments.Length; i++)
                        {
                            if (IsForbiddenType(method.TypeArguments[i]))
                            {
                                Report(node.GetLocation(), "SEC006", $"Type argument '{method.TypeArguments[i].ToDisplayString()}' is forbidden in timeline scripts.");
                                break;
                            }
                        }
                    }
                    else if (symbol is IPropertySymbol prop && IsForbiddenType(prop.Type))
                    {
                        Report(node.GetLocation(), "SEC006", $"Property type '{prop.Type.ToDisplayString()}' is forbidden in timeline scripts.");
                    }
                    else if (symbol is IFieldSymbol field && IsForbiddenType(field.Type))
                    {
                        Report(node.GetLocation(), "SEC006", $"Field type '{field.Type.ToDisplayString()}' is forbidden in timeline scripts.");
                    }
                    else if (symbol is IEventSymbol ev && IsForbiddenType(ev.Type))
                    {
                        Report(node.GetLocation(), "SEC006", $"Event type '{ev.Type.ToDisplayString()}' is forbidden in timeline scripts.");
                    }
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
                if (string.Equals(iface.ToDisplayString(), targetInterfaceType.FullName, StringComparison.Ordinal))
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

        private bool IsAllowedNamespace(string ns, bool allowGlobal = false)
        {
            if (string.IsNullOrEmpty(ns))
                return allowGlobal;

            if (IsBlacklistedNamespace(ns))
                return false;

            return AllowedNamespaces.Contains(ns) || userNamespaces.Contains(ns);
        }

        private bool IsAllowedNamespaceOrAncestor(string ns)
        {
            if (IsAllowedNamespace(ns))
                return true;

            if (IsBlacklistedNamespace(ns))
                return false;

            foreach (var allowed in AllowedNamespaces)
            {
                if (allowed.Length > ns.Length && allowed.StartsWith(ns, StringComparison.Ordinal) && allowed[ns.Length] == '.')
                    return true;
            }

            foreach (var userNs in userNamespaces)
            {
                if (userNs.Length > ns.Length && userNs.StartsWith(ns, StringComparison.Ordinal) && userNs[ns.Length] == '.')
                    return true;
            }

            return false;
        }

        private bool IsForbiddenType(ITypeSymbol type)
        {
            if (type is IPointerTypeSymbol or IFunctionPointerTypeSymbol)
                return true;

            if (type is IArrayTypeSymbol array)
                return IsForbiddenType(array.ElementType);

            if (type is ITypeParameterSymbol or IErrorTypeSymbol)
                return false;

            if (type is INamedTypeSymbol named)
            {
                if (named.ContainingType is not null && IsForbiddenType(named.ContainingType))
                    return true;

                for (var i = 0; i < named.TypeArguments.Length; i++)
                {
                    if (IsForbiddenType(named.TypeArguments[i]))
                        return true;
                }
            }

            var ns = GetNamespaceName(type.ContainingNamespace);
            if (IsBlacklistedNamespace(ns))
                return true;

            var fullName = string.IsNullOrEmpty(ns) ? type.MetadataName : ns + "." + type.MetadataName;
            if (BlacklistedTypeMetadataNames.Contains(fullName))
                return true;

            if (SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly))
                return !IsAllowedNamespace(ns, allowGlobal: true);

            return !IsAllowedNamespace(ns, allowGlobal: false);
        }

        private static bool IsSystemTypeOrReflection(ITypeSymbol type)
        {
            for (var current = type; current is not null; current = current.BaseType)
            {
                var ns = GetNamespaceName(current.ContainingNamespace);
                if (string.Equals(ns, "System", StringComparison.Ordinal)
                    && string.Equals(current.MetadataName, "Type", StringComparison.Ordinal))
                {
                    return true;
                }

                if (string.Equals(ns, "System.Reflection", StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static bool IsSystemArray(ITypeSymbol type)
            => string.Equals(GetNamespaceName(type.ContainingNamespace), "System", StringComparison.Ordinal)
                && string.Equals(type.MetadataName, "Array", StringComparison.Ordinal);

        private static bool IsSystemString(ITypeSymbol type)
            => string.Equals(GetNamespaceName(type.ContainingNamespace), "System", StringComparison.Ordinal)
                && string.Equals(type.MetadataName, "String", StringComparison.Ordinal);

        private static bool IsBlacklistedNamespaceOrTypeName(string name)
        {
            if (IsBlacklistedNamespace(name))
                return true;
            return BlacklistedTypeMetadataNames.Contains(name);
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
