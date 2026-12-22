using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Services;
using AEAssist4.Timeline.Scripting;
using AEAssist4.Trust.EncounterSdk;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;

namespace AEAssist4.Trust;

/// <summary>Trust 源码脚本诊断严重级别。</summary>
public enum TrustScriptDiagnosticSeverity : byte
{
    /// <summary>信息。</summary>
    Info = 0,

    /// <summary>警告。</summary>
    Warning = 1,

    /// <summary>错误（阻断加载）。</summary>
    Error = 2
}

/// <summary>单个待编译的 Trust C# 源码文件描述。</summary>
public readonly record struct TrustScriptSource(
    string RelativePath,
    string FullPath,
    string SourceText);

/// <summary>Trust C# 源码安全扫描或 Roslyn 编译诊断条目。</summary>
public readonly record struct TrustScriptDiagnostic(
    TrustScriptDiagnosticSeverity Severity,
    string Id,
    string Message,
    string FilePath,
    int Line,
    int Column);

/// <summary>单副本按需 Roslyn 编译与磁盘缓存装载结果。</summary>
public sealed class TrustScriptCompileResult
{
    /// <summary>构造单副本编译结果。</summary>
    public TrustScriptCompileResult(
        bool success,
        bool fromCache,
        string contentHash,
        double elapsedMs,
        int sourceFileCount,
        TrustPackLoadContext? loadContext,
        Assembly? assembly,
        IReadOnlyList<TrustScriptDiagnostic> diagnostics,
        string? errorSummary = null,
        string? cacheDllPath = null)
    {
        Success = success;
        FromCache = fromCache;
        ContentHash = contentHash;
        ElapsedMs = elapsedMs;
        SourceFileCount = sourceFileCount;
        LoadContext = loadContext;
        Assembly = assembly;
        Diagnostics = diagnostics;
        ErrorSummary = errorSummary;
        CacheDllPath = cacheDllPath;
    }

    /// <summary>是否编译/加载成功。</summary>
    public bool Success { get; }

    /// <summary>是否直接命中内容哈希磁盘缓存。</summary>
    public bool FromCache { get; }

    /// <summary>内容指纹哈希（64 位小写 SHA-256）。</summary>
    public string ContentHash { get; }

    /// <summary>本次编译或缓存装载耗时（毫秒）。</summary>
    public double ElapsedMs { get; }

    /// <summary>参与本次编译的源码文件数量。</summary>
    public int SourceFileCount { get; }

    /// <summary>可回收程序集加载上下文（成功时非空，由调用方接管生命周期并负责卸载）。</summary>
    public TrustPackLoadContext? LoadContext { get; }

    /// <summary>装载后的程序集实例（成功时非空）。</summary>
    public Assembly? Assembly { get; }

    /// <summary>安全扫描与编译器诊断列表。</summary>
    public IReadOnlyList<TrustScriptDiagnostic> Diagnostics { get; }

    /// <summary>首个错误摘要（成功时为 null）。</summary>
    public string? ErrorSummary { get; }

    /// <summary>对应磁盘缓存 DLL 路径。</summary>
    public string? CacheDllPath { get; }
}

/// <summary>
/// Trust v4 进本按需单副本 Roslyn 编译器与内容哈希磁盘缓存引擎：
/// 1. 仅编译当前进入副本所需的 1~N 个 <c>.cs</c> 源码文件（绝不编译无关副本）；
/// 2. 编译前执行轻量语法树安全静态扫描，明确阻断 <c>SetPos</c>/<c>SetPosition</c>、<c>System.IO</c>/<c>System.Net</c>/<c>System.Threading</c> 与 <c>unsafe</c>；
/// 3. 缓存指纹严格按 <c>SHA256("trust-script-v1" + EncounterSdk MVID + Contracts MVID + Core MVID + 排序后的相对路径与源码文本)</c> 计算；
/// 4. 磁盘缓存原子落盘于 <c>TrustScripts/.cache/{hash}.dll/.pdb/.sha256</c>，并以 <see cref="File.ReadAllBytes(string)"/> → <see cref="MemoryStream"/>
///    装入可回收 <see cref="TrustPackLoadContext"/>（永不锁盘、切本或热重载可完整 GC 卸载）。
/// </summary>
public static class TrustScriptCompiler
{
    /// <summary>源码内容哈希版本盐值。</summary>
    public const string CacheVersionSalt = "trust-script-v1";

    private const string EncounterSdkSimpleName = "AEAssist4.Trust.EncounterSdk";

    private const string ImplicitGlobalUsingsSource =
        "global using System;\n" +
        "global using System.Collections.Generic;\n" +
        "global using System.Linq;\n";

    private static readonly CSharpParseOptions ParseOptions =
        CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Latest);

    private static readonly CSharpCompilationOptions CompilationOptions =
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            .WithOptimizationLevel(OptimizationLevel.Release)
            .WithAllowUnsafe(false)
            .WithNullableContextOptions(NullableContextOptions.Enable)
            .WithWarningLevel(4);

    /// <summary>计算单副本源码集合的确定性内容指纹（64 位小写 SHA-256）。</summary>
    public static string ComputeSourceHash(IReadOnlyList<TrustScriptSource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);

        var sorted = SortSourcesDeterministic(sources);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        AppendLengthPrefixedUtf8(sha, CacheVersionSalt);
        AppendAssemblyMvid(sha, typeof(EncounterModule).Assembly);
        AppendAssemblyMvid(sha, typeof(CombatFrame).Assembly);
        AppendAssemblyMvid(sha, typeof(TrustScriptCompiler).Assembly);

        for (var i = 0; i < sorted.Length; i++)
        {
            AppendLengthPrefixedUtf8(sha, NormalizeRelativePath(sorted[i].RelativePath));
            AppendLengthPrefixedUtf8(sha, sorted[i].SourceText);
        }

        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    /// <summary>
    /// 对给定源码集合执行轻量安全静态扫描（禁止 <c>unsafe</c>、<c>SetPos</c>/<c>SetPosition</c> 与
    /// <c>System.IO</c>/<c>System.Net</c>/<c>System.Threading</c>），并返回解析好的语法树以复用编译。
    /// </summary>
    public static IReadOnlyList<TrustScriptDiagnostic> ScanSafety(
        IReadOnlyList<TrustScriptSource> sources,
        out SyntaxTree[] parsedTrees)
    {
        ArgumentNullException.ThrowIfNull(sources);

        parsedTrees = new SyntaxTree[sources.Count];
        List<TrustScriptDiagnostic>? violations = null;

        for (var i = 0; i < sources.Count; i++)
        {
            var src = sources[i];
            var tree = CSharpSyntaxTree.ParseText(
                src.SourceText,
                ParseOptions,
                src.FullPath,
                Encoding.UTF8);
            parsedTrees[i] = tree;

            ScanTreeSafety(tree, src.FullPath, ref violations);
        }

        return violations is not null ? violations : [];
    }

    /// <summary>
    /// 按需编译或从内容哈希磁盘缓存装载单个副本的 1~N 个 <c>.cs</c> 源码文件。
    /// </summary>
    public static TrustScriptCompileResult CompileOrLoadFromCache(
        IReadOnlyList<TrustScriptSource> sources,
        string cacheDirectory,
        string? coreAssemblyDirectory = null,
        bool bypassCache = false,
        IComputeClock? computeClock = null,
        string? contextNamePrefix = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        if (sources.Count == 0)
            throw new ArgumentException("At least one source file is required.", nameof(sources));
        if (string.IsNullOrWhiteSpace(cacheDirectory))
            throw new ArgumentException("Cache directory is required.", nameof(cacheDirectory));

        var clock = computeClock ?? new Clock();
        var startUs = clock.ElapsedMicroseconds;

        var sorted = SortSourcesDeterministic(sources);
        var contentHash = ComputeSourceHash(sorted);
        var cacheDllPath = Path.Combine(cacheDirectory, contentHash + ".dll");
        var cachePdbPath = Path.Combine(cacheDirectory, contentHash + ".pdb");
        var cacheShaPath = Path.Combine(cacheDirectory, contentHash + ".sha256");
        var alcPrefix = string.IsNullOrWhiteSpace(contextNamePrefix) ? "TrustDuty" : contextNamePrefix;
        var alcName = $"{alcPrefix}-{contentHash[..12]}";

        // 1. 优先尝试命中内容哈希磁盘缓存（仅通过安全扫描且成功编译的源码才可能落盘，命中后跳过语法解析实现 <5ms 装载）。
        if (!bypassCache && File.Exists(cacheDllPath) && File.Exists(cacheShaPath))
        {
            var cached = TryLoadFromDiskCache(
                cacheDllPath,
                cachePdbPath,
                cacheShaPath,
                contentHash,
                sorted.Length,
                alcName,
                clock,
                startUs);
            if (cached is not null)
                return cached;
        }

        // 2. 冷编译前一律先执行语法树安全静态扫描，确保恶意覆写源码绝不被编译或写入磁盘缓存。
        var safetyViolations = ScanSafety(sorted, out var parsedTrees);
        if (safetyViolations.Count > 0)
        {
            var elapsedMs = Math.Max(0L, clock.ElapsedMicroseconds - startUs) * 0.001;
            var summary = FormatDiagnosticSummary(safetyViolations[0]);
            return new TrustScriptCompileResult(
                success: false,
                fromCache: false,
                contentHash: contentHash,
                elapsedMs: elapsedMs,
                sourceFileCount: sorted.Length,
                loadContext: null,
                assembly: null,
                diagnostics: safetyViolations,
                errorSummary: summary);
        }

        // 3. 冷编译仅当前副本的 1~N 个源码文件，并原子落盘缓存。
        return CompileFresh(
            sorted,
            parsedTrees,
            cacheDirectory,
            cacheDllPath,
            cachePdbPath,
            cacheShaPath,
            contentHash,
            alcName,
            coreAssemblyDirectory,
            clock,
            startUs);
    }

    private static TrustScriptCompileResult? TryLoadFromDiskCache(
        string cacheDllPath,
        string cachePdbPath,
        string cacheShaPath,
        string contentHash,
        int sourceFileCount,
        string alcName,
        IComputeClock clock,
        long startUs)
    {
        byte[] dllBytes;
        byte[]? pdbBytes;
        try
        {
            var expectedSha = File.ReadAllText(cacheShaPath, Encoding.UTF8).Trim();
            if (expectedSha.Length != 64)
                return null;

            dllBytes = File.ReadAllBytes(cacheDllPath);
            var actualSha = Convert.ToHexStringLower(SHA256.HashData(dllBytes));
            if (!string.Equals(expectedSha, actualSha, StringComparison.OrdinalIgnoreCase))
                return null;

            pdbBytes = File.Exists(cachePdbPath) ? File.ReadAllBytes(cachePdbPath) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        var alc = new TrustPackLoadContext(alcName);
        try
        {
            using var peStream = new MemoryStream(dllBytes, writable: false);
            Assembly assembly;
            if (pdbBytes is not null)
            {
                using var pdbStream = new MemoryStream(pdbBytes, writable: false);
                assembly = alc.LoadFromStream(peStream, pdbStream);
            }
            else
            {
                assembly = alc.LoadFromStream(peStream);
            }

            var elapsedMs = Math.Max(0L, clock.ElapsedMicroseconds - startUs) * 0.001;
            return new TrustScriptCompileResult(
                success: true,
                fromCache: true,
                contentHash: contentHash,
                elapsedMs: elapsedMs,
                sourceFileCount: sourceFileCount,
                loadContext: alc,
                assembly: assembly,
                diagnostics: [],
                errorSummary: null,
                cacheDllPath: cacheDllPath);
        }
        catch (Exception ex) when (ex is IOException or BadImageFormatException or FileLoadException)
        {
            alc.Unload();
            return null;
        }
    }

    private static TrustScriptCompileResult CompileFresh(
        TrustScriptSource[] sortedSources,
        SyntaxTree[] parsedTrees,
        string cacheDirectory,
        string cacheDllPath,
        string cachePdbPath,
        string cacheShaPath,
        string contentHash,
        string alcName,
        string? coreAssemblyDirectory,
        IComputeClock clock,
        long startUs)
    {
        IReadOnlyList<MetadataReference> references;
        try
        {
            references = ResolveMetadataReferences(coreAssemblyDirectory);
        }
        catch (Exception ex)
        {
            var elapsedMs = Math.Max(0L, clock.ElapsedMicroseconds - startUs) * 0.001;
            var diag = new TrustScriptDiagnostic(
                TrustScriptDiagnosticSeverity.Error,
                "TRUST-REF",
                $"Failed to resolve metadata references: {ex.Message}",
                sortedSources[0].FullPath,
                1,
                1);
            return new TrustScriptCompileResult(
                success: false,
                fromCache: false,
                contentHash: contentHash,
                elapsedMs: elapsedMs,
                sourceFileCount: sortedSources.Length,
                loadContext: null,
                assembly: null,
                diagnostics: [diag],
                errorSummary: FormatDiagnosticSummary(diag),
                cacheDllPath: cacheDllPath);
        }

        // 附加与 trust-packs/Directory.Build.props 对齐的隐式全局 using（仅限安全命名空间）。
        var allTrees = new SyntaxTree[parsedTrees.Length + 1];
        allTrees[0] = CSharpSyntaxTree.ParseText(
            ImplicitGlobalUsingsSource,
            ParseOptions,
            "__TrustScriptImplicitUsings.g.cs",
            Encoding.UTF8);
        Array.Copy(parsedTrees, 0, allTrees, 1, parsedTrees.Length);

        var compilation = CSharpCompilation.Create(
            "TrustDuty_" + contentHash[..16],
            allTrees,
            references,
            CompilationOptions);

        using var peStream = new MemoryStream();
        using var pdbStream = new MemoryStream();
        var emitOptions = new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb);
        var emitResult = compilation.Emit(peStream, pdbStream, options: emitOptions);

        var diagnostics = new List<TrustScriptDiagnostic>();
        TrustScriptDiagnostic? firstError = null;
        for (var i = 0; i < emitResult.Diagnostics.Length; i++)
        {
            var d = emitResult.Diagnostics[i];
            if (d.Severity is not (DiagnosticSeverity.Error or DiagnosticSeverity.Warning))
                continue;

            var converted = ToDiagnostic(d);
            diagnostics.Add(converted);
            if (d.Severity == DiagnosticSeverity.Error && firstError is null)
                firstError = converted;
        }

        if (!emitResult.Success || firstError is not null)
        {
            var elapsedMs = Math.Max(0L, clock.ElapsedMicroseconds - startUs) * 0.001;
            var summary = firstError is { } err
                ? FormatDiagnosticSummary(err)
                : "Roslyn emit failed with unspecified error.";
            return new TrustScriptCompileResult(
                success: false,
                fromCache: false,
                contentHash: contentHash,
                elapsedMs: elapsedMs,
                sourceFileCount: sortedSources.Length,
                loadContext: null,
                assembly: null,
                diagnostics: diagnostics,
                errorSummary: summary,
                cacheDllPath: cacheDllPath);
        }

        var dllBytes = peStream.ToArray();
        var pdbBytes = pdbStream.ToArray();
        TryWriteCacheAtomic(cacheDirectory, cacheDllPath, cachePdbPath, cacheShaPath, dllBytes, pdbBytes);

        var alc = new TrustPackLoadContext(alcName);
        try
        {
            peStream.Position = 0;
            pdbStream.Position = 0;
            var assembly = alc.LoadFromStream(peStream, pdbStream);
            var elapsedMs = Math.Max(0L, clock.ElapsedMicroseconds - startUs) * 0.001;

            return new TrustScriptCompileResult(
                success: true,
                fromCache: false,
                contentHash: contentHash,
                elapsedMs: elapsedMs,
                sourceFileCount: sortedSources.Length,
                loadContext: alc,
                assembly: assembly,
                diagnostics: diagnostics,
                errorSummary: null,
                cacheDllPath: cacheDllPath);
        }
        catch (Exception ex)
        {
            alc.Unload();
            var elapsedMs = Math.Max(0L, clock.ElapsedMicroseconds - startUs) * 0.001;
            var diag = new TrustScriptDiagnostic(
                TrustScriptDiagnosticSeverity.Error,
                "TRUST-LOAD",
                $"Failed to load compiled duty assembly: {ex.Message}",
                sortedSources[0].FullPath,
                1,
                1);
            diagnostics.Add(diag);
            return new TrustScriptCompileResult(
                success: false,
                fromCache: false,
                contentHash: contentHash,
                elapsedMs: elapsedMs,
                sourceFileCount: sortedSources.Length,
                loadContext: null,
                assembly: null,
                diagnostics: diagnostics,
                errorSummary: FormatDiagnosticSummary(diag),
                cacheDllPath: cacheDllPath);
        }
    }

    private static IReadOnlyList<MetadataReference> ResolveMetadataReferences(string? coreAssemblyDirectory)
    {
        var baseRefs = TimelineScriptMetadataReferences.Resolve(coreAssemblyDirectory);
        var references = new List<MetadataReference>(baseRefs.Count + 1);
        var hasEncounterSdk = false;

        for (var i = 0; i < baseRefs.Count; i++)
        {
            var r = baseRefs[i];
            references.Add(r);

            var display = r.Display;
            if (!hasEncounterSdk
                && !string.IsNullOrEmpty(display)
                && string.Equals(Path.GetFileNameWithoutExtension(display), EncounterSdkSimpleName, StringComparison.OrdinalIgnoreCase))
            {
                hasEncounterSdk = true;
            }
        }

        if (!hasEncounterSdk)
        {
            var sdkRef = ResolveEncounterSdkReference(coreAssemblyDirectory);
            if (sdkRef is not null)
                references.Add(sdkRef);
        }

        return references;
    }

    private static MetadataReference? ResolveEncounterSdkReference(string? coreAssemblyDirectory)
    {
        var sdkAssembly = typeof(EncounterModule).Assembly;
        var loc = sdkAssembly.Location;
        if (!string.IsNullOrEmpty(loc) && File.Exists(loc))
            return MetadataReference.CreateFromFile(loc);

        const string fileName = EncounterSdkSimpleName + ".dll";
        if (TryFindAssemblyFile(fileName, coreAssemblyDirectory) is { } found)
            return MetadataReference.CreateFromImage(File.ReadAllBytes(found));

        return null;
    }

    private static string? TryFindAssemblyFile(string fileName, string? coreAssemblyDirectory)
    {
        if (!string.IsNullOrWhiteSpace(coreAssemblyDirectory))
        {
            var direct = Path.Combine(coreAssemblyDirectory, fileName);
            if (File.Exists(direct))
                return direct;

            var inCore = Path.Combine(coreAssemblyDirectory, "Core", fileName);
            if (File.Exists(inCore))
                return inCore;
        }

        var baseDir = AppContext.BaseDirectory;
        if (!string.IsNullOrWhiteSpace(baseDir))
        {
            var inBase = Path.Combine(baseDir, fileName);
            if (File.Exists(inBase))
                return inBase;

            var inCoreBase = Path.Combine(baseDir, "Core", fileName);
            if (File.Exists(inCoreBase))
                return inCoreBase;
        }

        return null;
    }

    private static void ScanTreeSafety(
        SyntaxTree tree,
        string filePath,
        ref List<TrustScriptDiagnostic>? violations)
    {
        var root = tree.GetRoot();

        // 1. 禁止 unsafe 关键字与不安全指针语法。
        foreach (var token in root.DescendantTokens())
        {
            if (token.IsKind(SyntaxKind.UnsafeKeyword))
            {
                AddViolation(
                    ref violations,
                    "TRUST-SEC001",
                    "Forbidden 'unsafe' keyword detected in Trust script.",
                    filePath,
                    token.GetLocation());
            }
        }

        foreach (var node in root.DescendantNodes())
        {
            switch (node)
            {
                case PointerTypeSyntax:
                case FixedStatementSyntax:
                    AddViolation(
                        ref violations,
                        "TRUST-SEC001",
                        "Forbidden unsafe pointer syntax detected in Trust script.",
                        filePath,
                        node.GetLocation());
                    break;

                case UsingDirectiveSyntax usingDir:
                {
                    var targetName = NormalizeSyntaxName(usingDir.NamespaceOrType?.ToString() ?? usingDir.Name?.ToString());
                    if (IsForbiddenNamespaceOrType(targetName, out var forbiddenPrefix))
                    {
                        AddViolation(
                            ref violations,
                            "TRUST-SEC003",
                            $"Forbidden namespace import '{forbiddenPrefix}' detected in Trust script.",
                            filePath,
                            usingDir.GetLocation());
                    }
                    break;
                }

                case QualifiedNameSyntax qualifiedName when node.Parent is not QualifiedNameSyntax and not UsingDirectiveSyntax:
                {
                    var text = NormalizeSyntaxName(qualifiedName.ToString());
                    if (IsForbiddenNamespaceOrType(text, out var forbiddenPrefix))
                    {
                        AddViolation(
                            ref violations,
                            "TRUST-SEC003",
                            $"Forbidden namespace reference '{forbiddenPrefix}' detected in Trust script.",
                            filePath,
                            qualifiedName.GetLocation());
                    }
                    break;
                }

                case MemberAccessExpressionSyntax memberAccess when node.Parent is not MemberAccessExpressionSyntax:
                {
                    var text = NormalizeSyntaxName(memberAccess.ToString());
                    if (IsForbiddenNamespaceOrType(text, out var forbiddenPrefix))
                    {
                        AddViolation(
                            ref violations,
                            "TRUST-SEC003",
                            $"Forbidden namespace access '{forbiddenPrefix}' detected in Trust script.",
                            filePath,
                            memberAccess.GetLocation());
                    }
                    break;
                }

                case IdentifierNameSyntax idName:
                {
                    var idText = idName.Identifier.ValueText;
                    if (IsForbiddenTeleportIdentifier(idText))
                    {
                        AddViolation(
                            ref violations,
                            "TRUST-SEC002",
                            $"Forbidden teleport identifier '{idText}' detected in Trust script.",
                            filePath,
                            idName.GetLocation());
                    }
                    break;
                }

                case MethodDeclarationSyntax methodDecl:
                {
                    var idText = methodDecl.Identifier.ValueText;
                    if (IsForbiddenTeleportIdentifier(idText))
                    {
                        AddViolation(
                            ref violations,
                            "TRUST-SEC002",
                            $"Forbidden teleport method '{idText}' detected in Trust script.",
                            filePath,
                            methodDecl.Identifier.GetLocation());
                    }
                    break;
                }
            }
        }
    }

    private static bool IsForbiddenTeleportIdentifier(string identifier) =>
        string.Equals(identifier, "SetPos", StringComparison.OrdinalIgnoreCase)
        || string.Equals(identifier, "SetPosition", StringComparison.OrdinalIgnoreCase);

    private static bool IsForbiddenNamespaceOrType(string normalizedName, out string forbiddenPrefix)
    {
        if (MatchesNamespacePrefix(normalizedName, "System.IO"))
        {
            forbiddenPrefix = "System.IO";
            return true;
        }

        if (MatchesNamespacePrefix(normalizedName, "System.Net"))
        {
            forbiddenPrefix = "System.Net";
            return true;
        }

        if (MatchesNamespacePrefix(normalizedName, "System.Threading"))
        {
            forbiddenPrefix = "System.Threading";
            return true;
        }

        forbiddenPrefix = string.Empty;
        return false;
    }

    private static bool MatchesNamespacePrefix(string candidate, string prefix)
    {
        if (string.IsNullOrEmpty(candidate))
            return false;
        if (string.Equals(candidate, prefix, StringComparison.Ordinal))
            return true;
        return candidate.Length > prefix.Length
            && candidate.StartsWith(prefix, StringComparison.Ordinal)
            && candidate[prefix.Length] == '.';
    }

    private static string NormalizeSyntaxName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var trimmed = raw.Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("\t", string.Empty, StringComparison.Ordinal)
            .Replace("\r", string.Empty, StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal);

        if (trimmed.StartsWith("global::", StringComparison.Ordinal))
            trimmed = trimmed["global::".Length..];

        return trimmed;
    }

    private static void AddViolation(
        ref List<TrustScriptDiagnostic>? violations,
        string id,
        string message,
        string filePath,
        Location location)
    {
        violations ??= [];
        var span = location.GetLineSpan();
        var line = span.StartLinePosition.Line + 1;
        var col = span.StartLinePosition.Character + 1;
        violations.Add(new TrustScriptDiagnostic(
            TrustScriptDiagnosticSeverity.Error,
            id,
            message,
            filePath,
            line,
            col));
    }

    private static TrustScriptDiagnostic ToDiagnostic(Diagnostic d)
    {
        var span = d.Location.GetLineSpan();
        var path = string.IsNullOrEmpty(span.Path) ? "<script>" : span.Path;
        var line = span.StartLinePosition.Line + 1;
        var col = span.StartLinePosition.Character + 1;
        var sev = d.Severity == DiagnosticSeverity.Error
            ? TrustScriptDiagnosticSeverity.Error
            : TrustScriptDiagnosticSeverity.Warning;
        return new TrustScriptDiagnostic(sev, d.Id, d.GetMessage(), path, line, col);
    }

    private static string FormatDiagnosticSummary(TrustScriptDiagnostic diag) =>
        $"{diag.Id} ({Path.GetFileName(diag.FilePath)}:{diag.Line},{diag.Column}): {diag.Message}";

    private static TrustScriptSource[] SortSourcesDeterministic(IReadOnlyList<TrustScriptSource> sources)
    {
        var copy = new TrustScriptSource[sources.Count];
        for (var i = 0; i < sources.Count; i++)
            copy[i] = sources[i];

        Array.Sort(copy, static (a, b) =>
        {
            var normA = NormalizeRelativePath(a.RelativePath);
            var normB = NormalizeRelativePath(b.RelativePath);
            var cmp = StringComparer.OrdinalIgnoreCase.Compare(normA, normB);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(normA, normB);
        });
        return copy;
    }

    private static string NormalizeRelativePath(string path) =>
        string.IsNullOrEmpty(path) ? string.Empty : path.Replace('\\', '/');

    private static void TryWriteCacheAtomic(
        string cacheDirectory,
        string cacheDllPath,
        string cachePdbPath,
        string cacheShaPath,
        byte[] dllBytes,
        byte[] pdbBytes)
    {
        string? tmpDll = null;
        string? tmpPdb = null;
        string? tmpSha = null;
        try
        {
            Directory.CreateDirectory(cacheDirectory);
            var suffix = "." + Guid.NewGuid().ToString("N") + ".tmp";
            tmpDll = cacheDllPath + suffix;
            tmpPdb = cachePdbPath + suffix;
            tmpSha = cacheShaPath + suffix;

            var shaHex = Convert.ToHexStringLower(SHA256.HashData(dllBytes));
            File.WriteAllBytes(tmpDll, dllBytes);
            File.WriteAllBytes(tmpPdb, pdbBytes);
            File.WriteAllText(tmpSha, shaHex, Encoding.ASCII);

            // .sha256 作为最终提交标记，确保 .dll 与 .pdb 完整落盘后才允许缓存命中。
            File.Move(tmpDll, cacheDllPath, overwrite: true);
            tmpDll = null;
            File.Move(tmpPdb, cachePdbPath, overwrite: true);
            tmpPdb = null;
            File.Move(tmpSha, cacheShaPath, overwrite: true);
            tmpSha = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 磁盘缓存写盘失败不影响本次内存编译产物的正常运行。
        }
        finally
        {
            TryDeleteTempFile(tmpDll);
            TryDeleteTempFile(tmpPdb);
            TryDeleteTempFile(tmpSha);
        }
    }

    private static void TryDeleteTempFile(string? path)
    {
        if (path is null)
            return;
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void AppendAssemblyMvid(IncrementalHash sha, Assembly assembly)
    {
        try
        {
            var mvid = assembly.ManifestModule.ModuleVersionId;
            AppendLengthPrefixedUtf8(sha, mvid.ToString("N"));
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException)
        {
            AppendLengthPrefixedUtf8(sha, Guid.Empty.ToString("N"));
        }
    }

    private static void AppendLengthPrefixedUtf8(IncrementalHash hash, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        Span<byte> lenBytes = stackalloc byte[4];
        BitConverter.TryWriteBytes(lenBytes, bytes.Length);
        hash.AppendData(lenBytes);
        hash.AppendData(bytes);
    }
}
