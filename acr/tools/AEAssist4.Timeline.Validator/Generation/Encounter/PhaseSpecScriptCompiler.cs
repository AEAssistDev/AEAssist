using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Timeline.Scripting;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;

namespace AEAssist4.Timeline.Validator.Generation.Encounter;

/// <summary>
/// 离线阶段规格脚本编译器：使用 Roslyn 在沙箱内编译 <c>.phases.cs</c>（白名单 BCL +
/// <c>Contracts</c> + <c>Jobs</c> + 阶段规格 DSL 类型），执行黑名单安全扫描与燃料守卫改写，
/// 在可回收 <see cref="AssemblyLoadContext"/> 中运行 <see cref="IEncounterPhaseSpecScript.Configure"/>
/// 生成 <see cref="EncounterPhaseSpecDocument"/> 后立即卸载 ALC。
/// </summary>
public static class PhaseSpecScriptCompiler
{
    private static readonly CSharpParseOptions ParseOptions =
        CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Latest);

    private static readonly CSharpCompilationOptions CompilationOptions =
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            .WithOptimizationLevel(OptimizationLevel.Release)
            .WithAllowUnsafe(false)
            .WithWarningLevel(4);

    private static readonly HashSet<string> BclWhitelistFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System.Private.CoreLib.dll",
        "System.Runtime.dll",
        "System.Collections.dll",
        "System.Linq.dll",
        "System.Numerics.dll",
        "System.Numerics.Vectors.dll",
        "System.Memory.dll",
        "netstandard.dll",
    };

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
        "AEAssist4.Timeline.Validator.Generation",
        "AEAssist4.Timeline.Validator.Generation.Encounter",
    };

    private static readonly HashSet<string> AllowedValidatorDslTypes = new(StringComparer.Ordinal)
    {
        "AEAssist4.Timeline.Validator.Generation.Encounter.IEncounterPhaseSpecScript",
        "AEAssist4.Timeline.Validator.Generation.Encounter.EncounterPhaseSpecBuilder",
        "AEAssist4.Timeline.Validator.Generation.Encounter.EncounterPhaseBuilder",
        "AEAssist4.Timeline.Validator.Generation.Encounter.TriggerSpec",
        "AEAssist4.Timeline.Validator.Generation.Encounter.EncounterTriggerSpec",
        "AEAssist4.Timeline.Validator.Generation.Encounter.EncounterPhaseSpecDocument",
        "AEAssist4.Timeline.Validator.Generation.Encounter.EncounterPhaseSpecPhase",
        "AEAssist4.Timeline.Validator.Generation.Encounter.EncounterPhaseAnchor",
        "AEAssist4.Timeline.Validator.Generation.Encounter.EncounterPhaseTransitionSpec",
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

    /// <summary>从磁盘 <c>.phases.cs</c> 文件编译并执行阶段规格脚本，返回不可变阶段规格文档。</summary>
    public static EncounterPhaseSpecDocument CompileAndBuild(string scriptPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptPath);
        var fullPath = Path.GetFullPath(scriptPath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"Phase spec script file not found: {fullPath}", fullPath);

        var sourceText = File.ReadAllText(fullPath, Encoding.UTF8);
        return CompileAndBuildFromSource(sourceText, fullPath, cancellationToken);
    }

    /// <summary>从源码文本编译并执行阶段规格脚本，返回不可变阶段规格文档。</summary>
    public static EncounterPhaseSpecDocument CompileAndBuildFromSource(
        string sourceText,
        string scriptPath = "<phases.cs>",
        CancellationToken cancellationToken = default)
    {
        var (doc, _) = CompileAndBuildWithWeakRef(sourceText, scriptPath, cancellationToken);
        return doc;
    }

    /// <summary>从源码文本编译并执行阶段规格脚本，返回不可变阶段规格文档与用于卸载校验的 ALC 弱引用。</summary>
    public static (EncounterPhaseSpecDocument Document, WeakReference AlcWeakReference) CompileAndBuildWithWeakRef(
        string sourceText,
        string scriptPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourceText);
        cancellationToken.ThrowIfCancellationRequested();

        var references = ResolveMetadataReferences();
        var syntaxTree = CSharpSyntaxTree.ParseText(sourceText, ParseOptions, scriptPath, Encoding.UTF8, cancellationToken);
        var compilation = CSharpCompilation.Create(
            "PhaseSpecScript_" + Guid.NewGuid().ToString("N")[..12],
            [syntaxTree],
            references,
            CompilationOptions);

        var diagnostics = new List<TimelineScriptDiagnostic>();
        foreach (var d in compilation.GetDiagnostics(cancellationToken))
        {
            if (d.Severity == DiagnosticSeverity.Error)
                diagnostics.Add(ToScriptDiagnostic(d));
        }

        var (secDiags, classNames) = AnalyzeSecurity(compilation, cancellationToken);
        diagnostics.AddRange(secDiags);

        if (classNames.Count > 1)
        {
            diagnostics.Add(new TimelineScriptDiagnostic(
                TimelineScriptDiagnosticSeverity.Error,
                "SEC008",
                $"Phase spec script must declare a single IEncounterPhaseSpecScript class (found {classNames.Count}: {string.Join(", ", classNames)}).",
                scriptPath,
                1,
                1));
        }

        if (diagnostics.Any(static d => d.Severity == TimelineScriptDiagnosticSeverity.Error))
        {
            throw new InvalidOperationException(
                "Phase spec script failed validation: " + string.Join(" | ", diagnostics.Select(static d => d.ToString())));
        }

        var rewritten = FuelGuardRewriter.RewriteCompilation(compilation, ParseOptions, cancellationToken);

        using var peStream = new MemoryStream();
        using var pdbStream = new MemoryStream();
        var emitResult = rewritten.Emit(
            peStream,
            pdbStream,
            options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb),
            cancellationToken: cancellationToken);

        if (!emitResult.Success)
        {
            var emitErrors = emitResult.Diagnostics
                .Where(static d => d.Severity == DiagnosticSeverity.Error)
                .Select(static d => ToScriptDiagnostic(d).ToString());
            throw new InvalidOperationException("Phase spec script emit failed: " + string.Join(" | ", emitErrors));
        }

        peStream.Position = 0;
        pdbStream.Position = 0;
        return ExecuteInCollectibleAlc(peStream, pdbStream, classNames[0]);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (EncounterPhaseSpecDocument Document, WeakReference AlcWeakReference) ExecuteInCollectibleAlc(
        MemoryStream peStream,
        MemoryStream pdbStream,
        string className)
    {
        var alc = new PhaseSpecLoadContext("PhaseSpec-" + Guid.NewGuid().ToString("N")[..8]);
        var weakRef = new WeakReference(alc, trackResurrection: false);
        try
        {
            var assembly = alc.LoadFromStream(peStream, pdbStream);
            var type = assembly.GetType(className, throwOnError: true)!;
            var script = (IEncounterPhaseSpecScript)Activator.CreateInstance(type)!;
            var builder = new EncounterPhaseSpecBuilder();
            script.Configure(builder);
            var doc = builder.Build();
            return (doc, weakRef);
        }
        catch (TargetInvocationException tie) when (tie.InnerException is not null)
        {
            throw tie.InnerException;
        }
        finally
        {
            alc.Unload();
        }
    }

    private static IReadOnlyList<MetadataReference> ResolveMetadataReferences()
    {
        var references = new List<MetadataReference>(12);
        var tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string;
        if (string.IsNullOrWhiteSpace(tpa))
            throw new InvalidOperationException("TRUSTED_PLATFORM_ASSEMBLIES is unavailable in current AppContext.");

        var resolvedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var fileName = Path.GetFileName(path);
            if (!BclWhitelistFileNames.Contains(fileName) || !resolvedNames.Add(fileName) || !File.Exists(path))
                continue;
            references.Add(MetadataReference.CreateFromFile(path));
        }

        if (!resolvedNames.Contains("System.Private.CoreLib.dll") || !resolvedNames.Contains("System.Runtime.dll"))
            throw new InvalidOperationException("Failed to resolve required BCL whitelist metadata references.");

        references.Add(ResolveAssemblyReference(typeof(ITimelineJobScript).Assembly, "AEAssist4.CombatRoutine.Contracts.dll"));
        references.Add(ResolveAssemblyReference(typeof(IJobDefinition).Assembly, "AEAssist4.Jobs.dll"));
        references.Add(ResolveAssemblyReference(typeof(IEncounterPhaseSpecScript).Assembly, "AEAssist4.Timeline.Validator.dll"));
        return references;
    }

    private static PortableExecutableReference ResolveAssemblyReference(Assembly assembly, string fileName)
    {
        var location = assembly.Location;
        if (!string.IsNullOrEmpty(location) && File.Exists(location))
            return MetadataReference.CreateFromFile(location);

        var candidate = Path.Combine(AppContext.BaseDirectory, fileName);
        if (File.Exists(candidate))
            return MetadataReference.CreateFromImage(File.ReadAllBytes(candidate));

        throw new FileNotFoundException($"Unable to resolve assembly '{fileName}' for phase spec script compilation.", fileName);
    }

    private static (List<TimelineScriptDiagnostic> Diagnostics, List<string> ClassNames) AnalyzeSecurity(
        CSharpCompilation compilation,
        CancellationToken cancellationToken)
    {
        var diagnostics = new List<TimelineScriptDiagnostic>();
        var classNames = new List<string>();
        var seenLocations = new HashSet<(string FilePath, int Start, string Code)>();
        var scriptInterface = compilation.GetTypeByMetadataName(typeof(IEncounterPhaseSpecScript).FullName!);
        var validatorAssembly = compilation.GetTypeByMetadataName(typeof(IEncounterPhaseSpecScript).FullName!)?.ContainingAssembly;
        var userNamespaces = CollectUserDeclaredNamespaces(compilation, cancellationToken);

        foreach (var tree in compilation.SyntaxTrees)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var model = compilation.GetSemanticModel(tree);
            var walker = new SecurityWalker(
                compilation,
                model,
                scriptInterface,
                validatorAssembly,
                userNamespaces,
                diagnostics,
                classNames,
                seenLocations);
            walker.Visit(tree.GetRoot(cancellationToken));
        }

        classNames.Sort(StringComparer.Ordinal);
        if (classNames.Count == 0)
        {
            var firstFile = compilation.SyntaxTrees.FirstOrDefault()?.FilePath ?? "<phases.cs>";
            diagnostics.Add(new TimelineScriptDiagnostic(
                TimelineScriptDiagnosticSeverity.Error,
                "SEC008",
                "Phase spec script must declare a public sealed class implementing IEncounterPhaseSpecScript with a public parameterless constructor.",
                firstFile,
                1,
                1));
        }

        return (diagnostics, classNames);
    }

    private static HashSet<string> CollectUserDeclaredNamespaces(CSharpCompilation compilation, CancellationToken cancellationToken)
    {
        var userNamespaces = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var nsNode in tree.GetRoot(cancellationToken).DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>())
            {
                if (model.GetDeclaredSymbol(nsNode) is not INamespaceSymbol ns)
                    continue;

                for (var current = ns; current is not null && !current.IsGlobalNamespace; current = current.ContainingNamespace)
                {
                    var name = current.ToDisplayString();
                    if (!string.IsNullOrEmpty(name) && !IsBlacklistedNamespace(name) && !IsReservedNamespace(name))
                        userNamespaces.Add(name);
                }
            }
        }
        return userNamespaces;
    }

    private static bool IsReservedNamespace(string ns) =>
        string.Equals(ns, "System", StringComparison.Ordinal)
        || ns.StartsWith("System.", StringComparison.Ordinal)
        || string.Equals(ns, "Microsoft", StringComparison.Ordinal)
        || ns.StartsWith("Microsoft.", StringComparison.Ordinal)
        || string.Equals(ns, "AEAssist4", StringComparison.Ordinal)
        || ns.StartsWith("AEAssist4.", StringComparison.Ordinal);

    private static bool IsBlacklistedNamespace(string ns)
    {
        if (string.IsNullOrEmpty(ns))
            return false;

        foreach (var prefix in BlacklistedNamespacePrefixes)
        {
            if (string.Equals(ns, prefix, StringComparison.Ordinal)
                || (ns.Length > prefix.Length && ns.StartsWith(prefix, StringComparison.Ordinal) && ns[prefix.Length] == '.'))
            {
                return true;
            }
        }
        return false;
    }

    private static TimelineScriptDiagnostic ToScriptDiagnostic(Diagnostic diagnostic)
    {
        var span = diagnostic.Location.GetLineSpan();
        var filePath = string.IsNullOrEmpty(span.Path) ? "<phases.cs>" : span.Path;
        return new TimelineScriptDiagnostic(
            diagnostic.Severity == DiagnosticSeverity.Error
                ? TimelineScriptDiagnosticSeverity.Error
                : TimelineScriptDiagnosticSeverity.Warning,
            diagnostic.Id,
            diagnostic.GetMessage(),
            filePath,
            span.StartLinePosition.Line + 1,
            span.StartLinePosition.Character + 1);
    }

    private sealed class PhaseSpecLoadContext(string name) : AssemblyLoadContext(name, isCollectible: true)
    {
        protected override Assembly? Load(AssemblyName assemblyName) => assemblyName.Name switch
        {
            "AEAssist4.CombatRoutine.Contracts" => typeof(ITimelineJobScript).Assembly,
            "AEAssist4.Jobs" => typeof(IJobDefinition).Assembly,
            "AEAssist4.Timeline.Validator" => typeof(IEncounterPhaseSpecScript).Assembly,
            _ => null,
        };
    }

    private sealed class SecurityWalker(
        CSharpCompilation compilation,
        SemanticModel semanticModel,
        INamedTypeSymbol? scriptInterface,
        IAssemblySymbol? validatorAssembly,
        HashSet<string> userNamespaces,
        List<TimelineScriptDiagnostic> diagnostics,
        List<string> classNames,
        HashSet<(string FilePath, int Start, string Code)> seenLocations) : CSharpSyntaxWalker(SyntaxWalkerDepth.Token)
    {
        public override void VisitToken(SyntaxToken token)
        {
            if (token.IsKind(SyntaxKind.UnsafeKeyword))
                Report(token.GetLocation(), "SEC001", "The 'unsafe' keyword is forbidden in phase spec scripts.");
            else if (token.IsKind(SyntaxKind.AsyncKeyword))
                Report(token.GetLocation(), "SEC009", "The 'async' modifier is forbidden in phase spec scripts.");

            base.VisitToken(token);
        }

        public override void VisitDestructorDeclaration(DestructorDeclarationSyntax node)
        {
            Report(node.GetLocation(), "SEC010", "Finalizers are forbidden in phase spec scripts.");
            base.VisitDestructorDeclaration(node);
        }

        public override void VisitUnsafeStatement(UnsafeStatementSyntax node)
        {
            Report(node.UnsafeKeyword.GetLocation(), "SEC001", "Unsafe blocks are forbidden in phase spec scripts.");
            base.VisitUnsafeStatement(node);
        }

        public override void VisitFixedStatement(FixedStatementSyntax node)
        {
            Report(node.FixedKeyword.GetLocation(), "SEC002", "The 'fixed' statement is forbidden in phase spec scripts.");
            base.VisitFixedStatement(node);
        }

        public override void VisitPointerType(PointerTypeSyntax node)
        {
            Report(node.GetLocation(), "SEC003", "Pointer types are forbidden in phase spec scripts.");
            base.VisitPointerType(node);
        }

        public override void VisitPrefixUnaryExpression(PrefixUnaryExpressionSyntax node)
        {
            if (node.IsKind(SyntaxKind.AddressOfExpression) || node.IsKind(SyntaxKind.PointerIndirectionExpression))
                Report(node.GetLocation(), "SEC003", "Pointer operators ('&' / '*') are forbidden in phase spec scripts.");
            base.VisitPrefixUnaryExpression(node);
        }

        public override void VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
        {
            if (node.IsKind(SyntaxKind.PointerMemberAccessExpression))
                Report(node.GetLocation(), "SEC003", "Pointer member access ('->') is forbidden in phase spec scripts.");
            InspectSymbolNode(node);
            base.VisitMemberAccessExpression(node);
        }

        public override void VisitStackAllocArrayCreationExpression(StackAllocArrayCreationExpressionSyntax node)
        {
            var info = semanticModel.GetTypeInfo(node);
            if (info.Type is IPointerTypeSymbol || info.ConvertedType is IPointerTypeSymbol)
                Report(node.GetLocation(), "SEC004", "Pointer stackalloc is forbidden in phase spec scripts.");
            base.VisitStackAllocArrayCreationExpression(node);
        }

        public override void VisitImplicitStackAllocArrayCreationExpression(ImplicitStackAllocArrayCreationExpressionSyntax node)
        {
            var info = semanticModel.GetTypeInfo(node);
            if (info.Type is IPointerTypeSymbol || info.ConvertedType is IPointerTypeSymbol)
                Report(node.GetLocation(), "SEC004", "Pointer stackalloc is forbidden in phase spec scripts.");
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
                var raw = nameNode.ToString();
                var normalized = raw.StartsWith("global::", StringComparison.Ordinal) ? raw["global::".Length..] : raw;
                if (IsBlacklistedNamespace(normalized) || BlacklistedTypeMetadataNames.Contains(normalized))
                {
                    Report(node.GetLocation(), "SEC006", $"Namespace or type '{normalized}' is forbidden in phase spec scripts.");
                }
                else
                {
                    var symInfo = semanticModel.GetSymbolInfo(nameNode);
                    var sym = symInfo.Symbol ?? symInfo.CandidateSymbols.FirstOrDefault();
                    switch (sym)
                    {
                        case INamespaceSymbol ns:
                            var nsName = ns.IsGlobalNamespace ? string.Empty : ns.ToDisplayString();
                            if (!IsAllowedNamespace(nsName))
                                Report(node.GetLocation(), "SEC006", $"Namespace '{nsName}' is not allowlisted in phase spec scripts.");
                            break;
                        case ITypeSymbol type:
                            if (IsForbiddenType(type))
                                Report(node.GetLocation(), "SEC006", $"Type '{type.ToDisplayString()}' is forbidden in phase spec scripts.");
                            break;
                        case null when node.StaticKeyword.IsKind(SyntaxKind.None) && node.Alias is null && !IsAllowedNamespace(normalized):
                            Report(node.GetLocation(), "SEC006", $"Namespace '{normalized}' is not allowlisted in phase spec scripts.");
                            break;
                    }
                }
            }

            base.VisitUsingDirective(node);
        }

        public override void VisitAttribute(AttributeSyntax node)
        {
            var leaf = node.Name switch
            {
                SimpleNameSyntax s => s.Identifier.ValueText,
                QualifiedNameSyntax q => q.Right.Identifier.ValueText,
                AliasQualifiedNameSyntax a => a.Name.Identifier.ValueText,
                _ => null,
            };

            if (leaf is not null && ForbiddenAttributeShortNames.Contains(leaf))
            {
                Report(node.GetLocation(), "SEC005", $"Interop attribute '{leaf}' is forbidden in phase spec scripts.");
            }
            else
            {
                var attrType = semanticModel.GetTypeInfo(node).Type ?? semanticModel.GetSymbolInfo(node).Symbol?.ContainingType;
                if (attrType is not null && IsForbiddenType(attrType))
                    Report(node.GetLocation(), "SEC005", $"Attribute '{attrType.ToDisplayString()}' is forbidden in phase spec scripts.");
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

        private void ValidateDeclaredNamespace(BaseNamespaceDeclarationSyntax node)
        {
            var nsSymbol = semanticModel.GetDeclaredSymbol(node) as INamespaceSymbol;
            var nsName = nsSymbol is not null && !nsSymbol.IsGlobalNamespace ? nsSymbol.ToDisplayString() : node.Name.ToString();
            if (!string.IsNullOrEmpty(nsName) && (IsBlacklistedNamespace(nsName) || IsReservedNamespace(nsName)))
                Report(node.Name.GetLocation(), "SEC006", $"Declaring types inside reserved namespace '{nsName}' is forbidden in phase spec scripts.");
        }

        private void ValidateScriptTypeDeclaration(TypeDeclarationSyntax node)
        {
            var symbol = semanticModel.GetDeclaredSymbol(node);
            if (symbol is null || !ImplementsScriptInterface(symbol))
                return;

            var valid = true;
            for (var cur = symbol; cur is not null; cur = cur.ContainingType)
            {
                if (cur.DeclaredAccessibility != Accessibility.Public)
                {
                    Report(node.Identifier.GetLocation(), "SEC007", $"Phase spec script '{symbol.Name}' must be public.");
                    valid = false;
                    break;
                }
            }

            if (symbol.TypeKind != TypeKind.Class || !symbol.IsSealed || symbol.IsAbstract || symbol.IsGenericType)
            {
                Report(node.Identifier.GetLocation(), "SEC007", $"Phase spec script '{symbol.Name}' must be a non-abstract, non-generic sealed class.");
                valid = false;
            }

            if (!symbol.InstanceConstructors.Any(static c => c.DeclaredAccessibility == Accessibility.Public && c.Parameters.Length == 0))
            {
                Report(node.Identifier.GetLocation(), "SEC007", $"Phase spec script '{symbol.Name}' must expose a public parameterless constructor.");
                valid = false;
            }

            if (valid)
                classNames.Add(GetClrMetadataName(symbol));
        }

        private void InspectTypeInfo(SyntaxNode node)
        {
            var type = semanticModel.GetTypeInfo(node).Type;
            if (type is not null && IsForbiddenType(type))
                Report(node.GetLocation(), "SEC006", $"Type '{type.ToDisplayString()}' is forbidden in phase spec scripts.");
        }

        private void InspectSymbolNode(SyntaxNode node)
        {
            var symInfo = semanticModel.GetSymbolInfo(node);
            var symbol = symInfo.Symbol ?? symInfo.CandidateSymbols.FirstOrDefault();
            if (symbol is null)
                return;

            switch (symbol)
            {
                case INamespaceSymbol ns:
                    var nsName = ns.IsGlobalNamespace ? string.Empty : ns.ToDisplayString();
                    if (!string.IsNullOrEmpty(nsName) && !IsAllowedNamespaceOrAncestor(nsName))
                        Report(node.GetLocation(), "SEC006", $"Namespace '{nsName}' is forbidden in phase spec scripts.");
                    break;

                case ITypeSymbol type:
                    if (IsForbiddenType(type))
                        Report(node.GetLocation(), "SEC006", $"Type '{type.ToDisplayString()}' is forbidden in phase spec scripts.");
                    break;

                case IMethodSymbol or IPropertySymbol or IFieldSymbol or IEventSymbol:
                    var owner = symbol.ContainingType;
                    if (owner is not null)
                    {
                        if (IsForbiddenType(owner))
                        {
                            Report(node.GetLocation(), "SEC006", $"API '{owner.ToDisplayString()}.{symbol.Name}' is forbidden in phase spec scripts.");
                            break;
                        }

                        if (IsSystemTypeOrReflection(owner) && ForbiddenTypeMemberNames.Contains(symbol.Name))
                        {
                            Report(node.GetLocation(), "SEC006", $"Reflection API '{owner.ToDisplayString()}.{symbol.Name}' is forbidden in phase spec scripts.");
                            break;
                        }

                        if (IsSystemType(owner, "System", "Array") && symbol.Name is "CreateInstance" or "CreateInstanceFromArrayType")
                        {
                            Report(node.GetLocation(), "SEC006", $"Reflection array creation 'System.Array.{symbol.Name}' is forbidden in phase spec scripts.");
                            break;
                        }

                        if (IsSystemType(owner, "System", "String") && symbol.Name == "Create")
                        {
                            Report(node.GetLocation(), "SEC006", "Dynamic string factory 'System.String.Create' is forbidden in phase spec scripts.");
                            break;
                        }
                    }

                    if (symbol is IMethodSymbol m && IsForbiddenType(m.ReturnType))
                        Report(node.GetLocation(), "SEC006", $"Return type '{m.ReturnType.ToDisplayString()}' is forbidden in phase spec scripts.");
                    else if (symbol is IPropertySymbol p && IsForbiddenType(p.Type))
                        Report(node.GetLocation(), "SEC006", $"Property type '{p.Type.ToDisplayString()}' is forbidden in phase spec scripts.");
                    else if (symbol is IFieldSymbol f && IsForbiddenType(f.Type))
                        Report(node.GetLocation(), "SEC006", $"Field type '{f.Type.ToDisplayString()}' is forbidden in phase spec scripts.");
                    break;
            }
        }

        private bool ImplementsScriptInterface(INamedTypeSymbol symbol)
        {
            if (scriptInterface is null)
                return false;

            foreach (var iface in symbol.AllInterfaces)
            {
                if (SymbolEqualityComparer.Default.Equals(iface, scriptInterface))
                    return true;
            }
            return false;
        }

        private bool IsAllowedNamespace(string ns, bool allowGlobal = false) =>
            string.IsNullOrEmpty(ns)
                ? allowGlobal
                : !IsBlacklistedNamespace(ns) && (AllowedNamespaces.Contains(ns) || userNamespaces.Contains(ns));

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
            if (type is IArrayTypeSymbol arr)
                return IsForbiddenType(arr.ElementType);
            if (type is ITypeParameterSymbol or IErrorTypeSymbol)
                return false;

            if (type is INamedTypeSymbol named)
            {
                if (named.ContainingType is not null && IsForbiddenType(named.ContainingType))
                    return true;
                foreach (var ta in named.TypeArguments)
                {
                    if (IsForbiddenType(ta))
                        return true;
                }
            }

            var ns = type.ContainingNamespace is { IsGlobalNamespace: false } cns ? cns.ToDisplayString() : string.Empty;
            if (IsBlacklistedNamespace(ns))
                return true;

            var fullName = string.IsNullOrEmpty(ns) ? type.MetadataName : $"{ns}.{type.MetadataName}";
            if (BlacklistedTypeMetadataNames.Contains(fullName))
                return true;

            if (validatorAssembly is not null && SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, validatorAssembly))
                return !AllowedValidatorDslTypes.Contains(fullName);

            if (SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly))
                return !IsAllowedNamespace(ns, allowGlobal: true);

            return !IsAllowedNamespace(ns, allowGlobal: false);
        }

        private static bool IsSystemTypeOrReflection(ITypeSymbol type)
        {
            for (var cur = type; cur is not null; cur = cur.BaseType)
            {
                var ns = cur.ContainingNamespace is { IsGlobalNamespace: false } cns ? cns.ToDisplayString() : string.Empty;
                if ((ns == "System" && cur.MetadataName == "Type") || ns == "System.Reflection")
                    return true;
            }
            return false;
        }

        private static bool IsSystemType(ITypeSymbol type, string ns, string metadataName)
        {
            var actualNs = type.ContainingNamespace is { IsGlobalNamespace: false } cns ? cns.ToDisplayString() : string.Empty;
            return actualNs == ns && type.MetadataName == metadataName;
        }

        private static string GetClrMetadataName(INamedTypeSymbol symbol)
        {
            if (symbol.ContainingType is not null)
                return GetClrMetadataName(symbol.ContainingType) + "+" + symbol.MetadataName;
            var ns = symbol.ContainingNamespace is { IsGlobalNamespace: false } cns ? cns.ToDisplayString() : string.Empty;
            return string.IsNullOrEmpty(ns) ? symbol.MetadataName : $"{ns}.{symbol.MetadataName}";
        }

        private void Report(Location location, string code, string message)
        {
            var span = location.GetLineSpan();
            var path = string.IsNullOrEmpty(span.Path) ? "<phases.cs>" : span.Path;
            if (!seenLocations.Add((path, location.SourceSpan.Start, code)))
                return;

            diagnostics.Add(new TimelineScriptDiagnostic(
                TimelineScriptDiagnosticSeverity.Error,
                code,
                message,
                path,
                span.StartLinePosition.Line + 1,
                span.StartLinePosition.Character + 1));
        }
    }

    private sealed class FuelGuardRewriter(SemanticModel semanticModel) : CSharpSyntaxRewriter
    {
        private const string GuardFqn = "global::AEAssist4.Timeline.Validator.Generation.Encounter.__Sandbox.__PhaseSpecScriptGuard";
        private const int MaxAllocationElements = 65_536;

        private const string GuardHelperSource = """
            namespace AEAssist4.Timeline.Validator.Generation.Encounter.__Sandbox
            {
                internal static class __PhaseSpecScriptGuard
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
                            throw new global::System.TimeoutException("Phase spec script maximum call depth exceeded.");
                        if (--_fuel < 0)
                            throw new global::System.TimeoutException("Phase spec script execution fuel budget exceeded.");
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
                        if (_depth == 0 && !_unscopedInitialized)
                        {
                            _unscopedInitialized = true;
                            _fuel = MaxFuelPerInvocation;
                        }
                        if (--_fuel < 0)
                            throw new global::System.TimeoutException("Phase spec script execution fuel budget exceeded.");
                    }

                    [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
                    internal static int CheckAlloc(int length, int max = MaxAllocationElements)
                    {
                        Step();
                        if (length > max)
                            throw new global::System.InvalidOperationException($"Phase spec script allocation size ({length}) exceeds sandbox limit ({max}).");
                        return length;
                    }
                }
            }
            """;

        private static readonly StatementSyntax EnterStmt = SyntaxFactory.ParseStatement(GuardFqn + ".Enter();");
        private static readonly StatementSyntax ExitStmt = SyntaxFactory.ParseStatement(GuardFqn + ".Exit();");
        private static readonly StatementSyntax StepStmt = SyntaxFactory.ParseStatement(GuardFqn + ".Step();");

        public static CSharpCompilation RewriteCompilation(
            CSharpCompilation compilation,
            CSharpParseOptions parseOptions,
            CancellationToken cancellationToken)
        {
            var originalTrees = compilation.SyntaxTrees;
            var rewritten = new SyntaxTree[originalTrees.Length + 1];
            for (var i = 0; i < originalTrees.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var tree = originalTrees[i];
                var model = compilation.GetSemanticModel(tree);
                var newRoot = new FuelGuardRewriter(model).Visit(tree.GetRoot(cancellationToken));
                rewritten[i] = tree.WithRootAndOptions(newRoot, parseOptions);
            }

            rewritten[originalTrees.Length] = CSharpSyntaxTree.ParseText(
                GuardHelperSource,
                parseOptions,
                "__PhaseSpecScriptGuard.g.cs",
                Encoding.UTF8,
                cancellationToken);

            return CSharpCompilation.Create(compilation.AssemblyName, rewritten, compilation.References, compilation.Options);
        }

        public override SyntaxNode? VisitMethodDeclaration(MethodDeclarationSyntax node)
        {
            if (node.Body is null && node.ExpressionBody is null)
                return base.VisitMethodDeclaration(node);

            var isVoid = (semanticModel.GetDeclaredSymbol(node) as IMethodSymbol)?.ReturnsVoid
                ?? (node.ReturnType is PredefinedTypeSyntax p && p.Keyword.IsKind(SyntaxKind.VoidKeyword));
            var updated = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!;
            if (updated.Body is not null)
                return updated.WithBody(WrapBlock(updated.Body));
            if (updated.ExpressionBody is not null)
                return updated.WithExpressionBody(null).WithSemicolonToken(default).WithBody(WrapExpr(updated.ExpressionBody.Expression, isVoid));
            return updated;
        }

        public override SyntaxNode? VisitConstructorDeclaration(ConstructorDeclarationSyntax node)
        {
            if (node.Body is null && node.ExpressionBody is null)
                return base.VisitConstructorDeclaration(node);

            var updated = (ConstructorDeclarationSyntax)base.VisitConstructorDeclaration(node)!;
            if (updated.Body is not null)
                return updated.WithBody(WrapBlock(updated.Body));
            if (updated.ExpressionBody is not null)
                return updated.WithExpressionBody(null).WithSemicolonToken(default).WithBody(WrapExpr(updated.ExpressionBody.Expression, isVoid: true));
            return updated;
        }

        public override SyntaxNode? VisitLocalFunctionStatement(LocalFunctionStatementSyntax node)
        {
            if (node.Body is null && node.ExpressionBody is null)
                return base.VisitLocalFunctionStatement(node);

            var isVoid = (semanticModel.GetDeclaredSymbol(node) as IMethodSymbol)?.ReturnsVoid
                ?? (node.ReturnType is PredefinedTypeSyntax p && p.Keyword.IsKind(SyntaxKind.VoidKeyword));
            var updated = (LocalFunctionStatementSyntax)base.VisitLocalFunctionStatement(node)!;
            if (updated.Body is not null)
                return updated.WithBody(WrapBlock(updated.Body));
            if (updated.ExpressionBody is not null)
                return updated.WithExpressionBody(null).WithSemicolonToken(default).WithBody(WrapExpr(updated.ExpressionBody.Expression, isVoid));
            return updated;
        }

        public override SyntaxNode? VisitWhileStatement(WhileStatementSyntax node)
        {
            var updated = (WhileStatementSyntax)base.VisitWhileStatement(node)!;
            return updated.WithStatement(PrependStep(updated.Statement));
        }

        public override SyntaxNode? VisitDoStatement(DoStatementSyntax node)
        {
            var updated = (DoStatementSyntax)base.VisitDoStatement(node)!;
            return updated.WithStatement(PrependStep(updated.Statement));
        }

        public override SyntaxNode? VisitForStatement(ForStatementSyntax node)
        {
            var updated = (ForStatementSyntax)base.VisitForStatement(node)!;
            return updated.WithStatement(PrependStep(updated.Statement));
        }

        public override SyntaxNode? VisitForEachStatement(ForEachStatementSyntax node)
        {
            var updated = (ForEachStatementSyntax)base.VisitForEachStatement(node)!;
            return updated.WithStatement(PrependStep(updated.Statement));
        }

        public override SyntaxNode? VisitGotoStatement(GotoStatementSyntax node) =>
            SyntaxFactory.Block(StepStmt, (GotoStatementSyntax)base.VisitGotoStatement(node)!);

        public override SyntaxNode? VisitArrayCreationExpression(ArrayCreationExpressionSyntax node)
        {
            if (node.Initializer is not null || node.Type.RankSpecifiers.Count == 0)
                return base.VisitArrayCreationExpression(node);

            var firstRank = node.Type.RankSpecifiers[0];
            if (firstRank.Sizes.Count != 1 || firstRank.Sizes[0] is OmittedArraySizeExpressionSyntax)
                return base.VisitArrayCreationExpression(node);

            var sizeType = semanticModel.GetTypeInfo(firstRank.Sizes[0]).ConvertedType;
            if (sizeType?.SpecialType != SpecialType.System_Int32)
                return base.VisitArrayCreationExpression(node);

            var updated = (ArrayCreationExpressionSyntax)base.VisitArrayCreationExpression(node)!;
            var uFirst = updated.Type.RankSpecifiers[0];
            var checkTarget = SyntaxFactory.ParseExpression(GuardFqn + ".CheckAlloc");
            var maxLit = SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression, SyntaxFactory.Literal(MaxAllocationElements));
            var wrapped = SyntaxFactory.InvocationExpression(
                checkTarget,
                SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(
                [
                    SyntaxFactory.Argument(uFirst.Sizes[0].WithoutTrivia()),
                    SyntaxFactory.Argument(maxLit),
                ])));
            var newFirst = uFirst.WithSizes(SyntaxFactory.SingletonSeparatedList<ExpressionSyntax>(wrapped));
            return updated.WithType(updated.Type.WithRankSpecifiers(updated.Type.RankSpecifiers.Replace(uFirst, newFirst)));
        }

        private static BlockSyntax PrependStep(StatementSyntax body) =>
            body is BlockSyntax b
                ? b.WithStatements(b.Statements.Insert(0, StepStmt))
                : SyntaxFactory.Block(StepStmt, body);

        private static BlockSyntax WrapBlock(BlockSyntax body) =>
            SyntaxFactory.Block(
                EnterStmt,
                SyntaxFactory.TryStatement()
                    .WithBlock(body)
                    .WithFinally(SyntaxFactory.FinallyClause(SyntaxFactory.Block(ExitStmt))));

        private static BlockSyntax WrapExpr(ExpressionSyntax expr, bool isVoid)
        {
            var clean = expr.WithoutTrivia();
            StatementSyntax stmt = clean is ThrowExpressionSyntax te
                ? SyntaxFactory.ThrowStatement(te.Expression.WithLeadingTrivia(SyntaxFactory.Space))
                : isVoid
                    ? SyntaxFactory.ExpressionStatement(clean)
                    : SyntaxFactory.ReturnStatement(clean.WithLeadingTrivia(SyntaxFactory.Space));
            return WrapBlock(SyntaxFactory.Block(stmt));
        }
    }
}
