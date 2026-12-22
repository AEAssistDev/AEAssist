using System.Globalization;
using System.Text;
using AEAssist4.Trust.EncounterSdk.Packs;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AEAssist4.TrustScriptGen.Generate;

/// <summary>
/// Trust v4 源码优先索引生成与纯 <c>.cs</c> 导出器：
/// 以 <c>trust-packs/</c> 为唯一源码真源，静态解析全部 <c>[EncounterModule]</c> 与 <c>[DungeonFlow]</c> 类及其配套组件文件，
/// 生成确定性 <c>trust-packs/trust-index.json</c> 并将纯 <c>.cs</c> 与索引同步导出至
/// <c>Output/Debug/TrustScripts/</c> 与 <c>Output/Release/TrustScripts/</c>。
/// </summary>
public sealed class SourceExporter
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private sealed record ParsedEncounter(
        string ModuleKey,
        string TypeName,
        string Namespace,
        string SimpleTypeName,
        uint TerritoryId,
        uint PrimaryDataId,
        uint EncounterId,
        TrustEncounterCategory Category,
        string RelativePath,
        string DirectoryKey,
        string[] StrategyPresetIds);

    private sealed record ParsedFlow(
        string DutyKey,
        string TypeName,
        string Namespace,
        uint TerritoryId,
        uint ContentFinderConditionId,
        string RelativePath,
        string[] ReferencedBossTypeNames);

    /// <summary>源码导出执行结果摘要。</summary>
    public sealed class ExportSummary
    {
        /// <summary>扫描到的源码文件总数。</summary>
        public int ScannedSourceFiles { get; set; }

        /// <summary>生成的副本聚合条目总数。</summary>
        public int DutyCount { get; set; }

        /// <summary>覆盖的流式 C# 四人本流程总数。</summary>
        public int FlowCount { get; set; }

        /// <summary>覆盖的 Boss 机制模块总数。</summary>
        public int EncounterCount { get; set; }

        /// <summary>导出至运行目录的纯 <c>.cs</c> 文件总数。</summary>
        public int ExportedSourceFiles { get; set; }

        /// <summary>生成的目标输出目录列表。</summary>
        public List<string> OutputDirectories { get; } = [];
    }

    /// <summary>
    /// 扫描 <paramref name="trustPacksRoot"/>，写入 <c>trust-packs/trust-index.json</c> 并导出源码至指定目标目录。
    /// </summary>
    public ExportSummary ExportSources(
        string trustPacksRoot,
        string repoRoot,
        IReadOnlyList<string>? explicitOutputDirs = null)
    {
        if (!Directory.Exists(trustPacksRoot))
            throw new DirectoryNotFoundException($"Trust packs directory not found: '{trustPacksRoot}'.");

        var csFiles = CollectPackSourceFiles(trustPacksRoot);
        var encounters = new List<ParsedEncounter>(1400);
        var flows = new List<ParsedFlow>(128);
        var companionsByDir = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var fullPath in csFiles)
        {
            var relPath = Path.GetRelativePath(trustPacksRoot, fullPath).Replace('\\', '/');
            var dirKey = Path.GetDirectoryName(relPath)?.Replace('\\', '/') ?? string.Empty;
            var text = File.ReadAllText(fullPath, Encoding.UTF8);
            var tree = CSharpSyntaxTree.ParseText(text, path: fullPath, encoding: Encoding.UTF8);
            var root = tree.GetCompilationUnitRoot();

            var fileNamespace = ExtractNamespace(root);
            var foundPrimaryType = false;

            foreach (var cls in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                if (TryParseEncounterAttribute(cls, fileNamespace, relPath, dirKey, out var parsedEnc))
                {
                    encounters.Add(parsedEnc);
                    foundPrimaryType = true;
                }

                if (TryParseFlowAttribute(cls, fileNamespace, relPath, out var parsedFlow))
                {
                    flows.Add(parsedFlow);
                    foundPrimaryType = true;
                }
            }

            if (!foundPrimaryType)
            {
                if (!companionsByDir.TryGetValue(dirKey, out var list))
                {
                    list = [];
                    companionsByDir[dirKey] = list;
                }
                list.Add(relPath);
            }
        }

        // 将同目录配套组件文件关联到各 EncounterModule，并稳定排序路径。
        var encEntriesByKey = new Dictionary<string, (ParsedEncounter Parsed, TrustSourceEncounterEntry Entry)>(StringComparer.Ordinal);
        var encByTypeName = new Dictionary<string, ParsedEncounter>(StringComparer.Ordinal);
        var encByNsAndSimple = new Dictionary<string, ParsedEncounter>(StringComparer.Ordinal);

        foreach (var enc in encounters)
        {
            var paths = new List<string> { enc.RelativePath };
            if (companionsByDir.TryGetValue(enc.DirectoryKey, out var comps))
            {
                for (var i = 0; i < comps.Count; i++)
                {
                    if (!paths.Contains(comps[i], StringComparer.OrdinalIgnoreCase))
                        paths.Add(comps[i]);
                }
            }
            paths.Sort(StringComparer.Ordinal);

            var entry = new TrustSourceEncounterEntry
            {
                ModuleKey = enc.ModuleKey,
                TypeName = enc.TypeName,
                PrimaryDataId = enc.PrimaryDataId,
                EncounterId = enc.EncounterId,
                Category = enc.Category,
                SourcePaths = paths.ToArray(),
                StrategyPresetIds = enc.StrategyPresetIds
            };

            encEntriesByKey[enc.ModuleKey] = (enc, entry);
            encByTypeName[enc.TypeName] = enc;
            encByNsAndSimple[$"{enc.Namespace}.{enc.SimpleTypeName}"] = enc;
        }

        var duties = BuildDutyEntries(flows, encounters, encEntriesByKey, encByTypeName, encByNsAndSimple);
        var sourceIndex = new TrustSourceIndex
        {
            SchemaVersion = 1,
            GeneratedAtUtc = DateTimeOffset.UtcNow.ToString("O"),
            Duties = duties
        };

        var indexJson = sourceIndex.ToDeterministicJson(indented: true);
        File.WriteAllText(Path.Combine(trustPacksRoot, "trust-index.json"), indexJson, Utf8NoBom);

        // 收集所有索引引用的 .cs 相对路径集合，用于导出至 Output/<Config>/TrustScripts/。
        var exportedRelPaths = new SortedSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < duties.Length; i++)
        {
            var d = duties[i];
            if (!string.IsNullOrEmpty(d.FlowSourcePath))
                exportedRelPaths.Add(d.FlowSourcePath);
            for (var j = 0; j < d.EncounterEntries.Length; j++)
            {
                var paths = d.EncounterEntries[j].SourcePaths;
                for (var k = 0; k < paths.Length; k++)
                    exportedRelPaths.Add(paths[k]);
            }
        }

        var targetDirs = explicitOutputDirs is { Count: > 0 }
            ? explicitOutputDirs
            : new[]
            {
                Path.Combine(repoRoot, "Output", "Debug", "TrustScripts"),
                Path.Combine(repoRoot, "Output", "Release", "TrustScripts")
            };

        var summary = new ExportSummary
        {
            ScannedSourceFiles = csFiles.Count,
            DutyCount = duties.Length,
            FlowCount = duties.Count(d => !string.IsNullOrEmpty(d.FlowTypeName)),
            EncounterCount = duties.Sum(d => d.EncounterEntries.Length),
            ExportedSourceFiles = exportedRelPaths.Count
        };

        foreach (var outDir in targetDirs)
        {
            Directory.CreateDirectory(outDir);
            WriteIfChanged(Path.Combine(outDir, "trust-index.json"), Utf8NoBom.GetBytes(indexJson));

            foreach (var relPath in exportedRelPaths)
            {
                var srcFull = Path.Combine(trustPacksRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
                var dstFull = Path.Combine(outDir, relPath.Replace('/', Path.DirectorySeparatorChar));
                var dstParent = Path.GetDirectoryName(dstFull);
                if (!string.IsNullOrEmpty(dstParent))
                    Directory.CreateDirectory(dstParent);

                var bytes = File.ReadAllBytes(srcFull);
                WriteIfChanged(dstFull, bytes);
            }

            summary.OutputDirectories.Add(outDir);
        }

        return summary;
    }

    private static TrustSourceDutyEntry[] BuildDutyEntries(
        List<ParsedFlow> flows,
        List<ParsedEncounter> encounters,
        Dictionary<string, (ParsedEncounter Parsed, TrustSourceEncounterEntry Entry)> encEntriesByKey,
        Dictionary<string, ParsedEncounter> encByTypeName,
        Dictionary<string, ParsedEncounter> encByNsAndSimple)
    {
        var claimedModuleKeys = new HashSet<string>(StringComparer.Ordinal);
        var duties = new List<TrustSourceDutyEntry>(flows.Count + encounters.Count);
        var usedDutyKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. 优先构建全部流式 C# 副本流程（103 个四人本），关联同 TerritoryId 及 .AddBoss<T> 引用的全部 Boss 模块。
        var sortedFlows = flows
            .OrderBy(f => f.TerritoryId)
            .ThenBy(f => f.DutyKey, StringComparer.Ordinal)
            .ToList();

        foreach (var flow in sortedFlows)
        {
            var matchedEntries = new Dictionary<string, TrustSourceEncounterEntry>(StringComparer.Ordinal);

            if (flow.TerritoryId != 0u)
            {
                foreach (var enc in encounters)
                {
                    if (enc.TerritoryId == flow.TerritoryId && encEntriesByKey.TryGetValue(enc.ModuleKey, out var pair))
                    {
                        matchedEntries[enc.ModuleKey] = pair.Entry;
                        claimedModuleKeys.Add(enc.ModuleKey);
                    }
                }
            }

            // 同时纳入 Flow.Configure 中 AddBoss<T> 显式引用的 Boss 模块类，确保单副本编译自包含。
            foreach (var refBoss in flow.ReferencedBossTypeNames)
            {
                ParsedEncounter? resolved = null;
                if (!encByTypeName.TryGetValue(refBoss, out resolved))
                    encByNsAndSimple.TryGetValue($"{flow.Namespace}.{refBoss}", out resolved);

                if (resolved is not null && encEntriesByKey.TryGetValue(resolved.ModuleKey, out var pair))
                {
                    matchedEntries[resolved.ModuleKey] = pair.Entry;
                    claimedModuleKeys.Add(resolved.ModuleKey);
                }
            }

            var orderedEncs = matchedEntries.Values
                .OrderBy(e => e.ModuleKey, StringComparer.Ordinal)
                .ToArray();

            var dutyKey = EnsureUniqueDutyKey(flow.DutyKey, flow.TerritoryId, usedDutyKeys);
            duties.Add(new TrustSourceDutyEntry
            {
                TerritoryId = flow.TerritoryId,
                ContentFinderConditionId = flow.ContentFinderConditionId,
                DutyKey = dutyKey,
                FlowTypeName = flow.TypeName,
                FlowSourcePath = flow.RelativePath,
                EncounterEntries = orderedEncs
            });
        }

        // 2. 聚合剩余全部未归入四人本流程的 Boss 模块（绝境战 / 零式 / 讨伐 / 团本 / 深层迷宫 / 特殊副本）。
        var unclaimedWithTerritory = encounters
            .Where(e => !claimedModuleKeys.Contains(e.ModuleKey) && e.TerritoryId != 0u)
            .GroupBy(e => e.TerritoryId)
            .OrderBy(g => g.Key);

        foreach (var grp in unclaimedWithTerritory)
        {
            var orderedParsed = grp
                .OrderBy(e => e.ModuleKey, StringComparer.Ordinal)
                .ToList();

            var entries = orderedParsed
                .Select(e => encEntriesByKey[e.ModuleKey].Entry)
                .ToArray();

            var firstCfc = orderedParsed.Select(e => e.EncounterId).FirstOrDefault(id => id != 0u);
            var rawDutyKey = orderedParsed.Count == 1
                ? orderedParsed[0].ModuleKey
                : DeriveMultiBossDutyKey(orderedParsed);
            var dutyKey = EnsureUniqueDutyKey(rawDutyKey, grp.Key, usedDutyKeys);

            duties.Add(new TrustSourceDutyEntry
            {
                TerritoryId = grp.Key,
                ContentFinderConditionId = firstCfc,
                DutyKey = dutyKey,
                FlowTypeName = string.Empty,
                FlowSourcePath = string.Empty,
                EncounterEntries = entries
            });
        }

        // 3. TerritoryId == 0 的全局或特殊模块逐条独立建项，避免相互耦合编译。
        var unclaimedZeroTerritory = encounters
            .Where(e => !claimedModuleKeys.Contains(e.ModuleKey) && e.TerritoryId == 0u)
            .OrderBy(e => e.ModuleKey, StringComparer.Ordinal);

        foreach (var enc in unclaimedZeroTerritory)
        {
            var dutyKey = EnsureUniqueDutyKey(enc.ModuleKey, 0u, usedDutyKeys);
            duties.Add(new TrustSourceDutyEntry
            {
                TerritoryId = 0u,
                ContentFinderConditionId = enc.EncounterId,
                DutyKey = dutyKey,
                FlowTypeName = string.Empty,
                FlowSourcePath = string.Empty,
                EncounterEntries = [encEntriesByKey[enc.ModuleKey].Entry]
            });
        }

        duties.Sort(static (a, b) =>
        {
            var tCmp = a.TerritoryId.CompareTo(b.TerritoryId);
            return tCmp != 0 ? tCmp : StringComparer.Ordinal.Compare(a.DutyKey, b.DutyKey);
        });

        return duties.ToArray();
    }

    private static string DeriveMultiBossDutyKey(List<ParsedEncounter> ordered)
    {
        var dirName = Path.GetFileName(ordered[0].DirectoryKey);
        if (!string.IsNullOrWhiteSpace(dirName))
        {
            var sb = new StringBuilder(dirName.Length);
            for (var i = 0; i < dirName.Length; i++)
            {
                var ch = dirName[i];
                if (char.IsLetterOrDigit(ch))
                    sb.Append(char.ToLowerInvariant(ch));
                else if (ch is '_' or '-')
                    sb.Append('_');
            }
            if (sb.Length > 0)
                return sb.ToString();
        }

        return ordered[0].ModuleKey;
    }

    private static string EnsureUniqueDutyKey(string rawKey, uint territoryId, HashSet<string> usedKeys)
    {
        var baseKey = string.IsNullOrWhiteSpace(rawKey)
            ? string.Create(CultureInfo.InvariantCulture, $"duty_{territoryId}")
            : rawKey.Trim();

        if (usedKeys.Add(baseKey))
            return baseKey;

        var withTerritory = string.Create(CultureInfo.InvariantCulture, $"{baseKey}_t{territoryId}");
        if (usedKeys.Add(withTerritory))
            return withTerritory;

        for (var n = 2; ; n++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"{baseKey}_{n}");
            if (usedKeys.Add(candidate))
                return candidate;
        }
    }

    private static List<string> CollectPackSourceFiles(string trustPacksRoot)
    {
        var result = new List<string>(1500);
        foreach (var packDir in Directory.EnumerateDirectories(trustPacksRoot, "TrustPack.*", SearchOption.TopDirectoryOnly))
        {
            foreach (var file in Directory.EnumerateFiles(packDir, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(packDir, file).Replace('\\', '/');
                if (rel.StartsWith("bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.StartsWith("obj/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                result.Add(file);
            }
        }

        result.Sort(StringComparer.Ordinal);
        return result;
    }

    private static string ExtractNamespace(CompilationUnitSyntax root)
    {
        var fileScoped = root.Members.OfType<FileScopedNamespaceDeclarationSyntax>().FirstOrDefault();
        if (fileScoped is not null)
            return fileScoped.Name.ToString();

        var blockScoped = root.Members.OfType<NamespaceDeclarationSyntax>().FirstOrDefault();
        return blockScoped?.Name.ToString() ?? string.Empty;
    }

    private static bool TryParseEncounterAttribute(
        ClassDeclarationSyntax cls,
        string fileNamespace,
        string relPath,
        string dirKey,
        out ParsedEncounter parsed)
    {
        parsed = null!;
        var attr = FindAttribute(cls, "EncounterModule");
        if (attr?.ArgumentList is null)
            return false;

        var positional = new List<AttributeArgumentSyntax>();
        var named = new Dictionary<string, ExpressionSyntax>(StringComparer.Ordinal);
        foreach (var arg in attr.ArgumentList.Arguments)
        {
            if (arg.NameEquals is not null)
                named[arg.NameEquals.Name.Identifier.ValueText] = arg.Expression;
            else
                positional.Add(arg);
        }

        if (positional.Count < 3)
            return false;

        var moduleKey = TryParseStringLiteral(positional[0].Expression);
        if (string.IsNullOrWhiteSpace(moduleKey))
            return false;

        var territoryId = TryParseUInt32(positional[1].Expression);
        var primaryDataId = TryParseUInt32(positional[2].Expression);
        var encounterId = named.TryGetValue("EncounterId", out var encExpr) ? TryParseUInt32(encExpr) : 0u;
        var category = named.TryGetValue("Category", out var catExpr)
            ? TryParseCategory(catExpr)
            : TrustEncounterCategory.DungeonBoss;

        var className = cls.Identifier.ValueText;
        var typeName = string.IsNullOrEmpty(fileNamespace) ? className : $"{fileNamespace}.{className}";
        var presetIds = ExtractDeclaredStrategyPresetIds(cls);

        parsed = new ParsedEncounter(
            ModuleKey: moduleKey,
            TypeName: typeName,
            Namespace: fileNamespace,
            SimpleTypeName: className,
            TerritoryId: territoryId,
            PrimaryDataId: primaryDataId,
            EncounterId: encounterId,
            Category: category,
            RelativePath: relPath,
            DirectoryKey: dirKey,
            StrategyPresetIds: presetIds);
        return true;
    }

    private static bool TryParseFlowAttribute(
        ClassDeclarationSyntax cls,
        string fileNamespace,
        string relPath,
        out ParsedFlow parsed)
    {
        parsed = null!;
        var attr = FindAttribute(cls, "DungeonFlow");
        if (attr?.ArgumentList is null)
            return false;

        var positional = new List<AttributeArgumentSyntax>();
        var named = new Dictionary<string, ExpressionSyntax>(StringComparer.Ordinal);
        foreach (var arg in attr.ArgumentList.Arguments)
        {
            if (arg.NameEquals is not null)
                named[arg.NameEquals.Name.Identifier.ValueText] = arg.Expression;
            else
                positional.Add(arg);
        }

        if (positional.Count < 2)
            return false;

        var territoryId = TryParseUInt32(positional[0].Expression);
        var dutyKey = TryParseStringLiteral(positional[1].Expression);
        if (string.IsNullOrWhiteSpace(dutyKey))
            return false;

        var cfcId = named.TryGetValue("ContentFinderConditionId", out var cfcExpr) ? TryParseUInt32(cfcExpr) : 0u;
        var className = cls.Identifier.ValueText;
        var typeName = string.IsNullOrEmpty(fileNamespace) ? className : $"{fileNamespace}.{className}";
        var bossRefs = ExtractAddBossTypeReferences(cls);

        parsed = new ParsedFlow(
            DutyKey: dutyKey,
            TypeName: typeName,
            Namespace: fileNamespace,
            TerritoryId: territoryId,
            ContentFinderConditionId: cfcId,
            RelativePath: relPath,
            ReferencedBossTypeNames: bossRefs);
        return true;
    }

    private static AttributeSyntax? FindAttribute(ClassDeclarationSyntax cls, string shortName)
    {
        var fullName = shortName + "Attribute";
        foreach (var list in cls.AttributeLists)
        {
            foreach (var attr in list.Attributes)
            {
                var name = attr.Name.ToString();
                var dot = name.LastIndexOf('.');
                var simple = dot >= 0 ? name[(dot + 1)..] : name;
                if (string.Equals(simple, shortName, StringComparison.Ordinal)
                    || string.Equals(simple, fullName, StringComparison.Ordinal))
                {
                    return attr;
                }
            }
        }
        return null;
    }

    private static string[] ExtractDeclaredStrategyPresetIds(ClassDeclarationSyntax cls)
    {
        var constStrings = CollectClassConstStrings(cls);
        var ids = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var inv in cls.DescendantNodes().OfType<InvocationExpressionSyntax>().OrderBy(static n => n.ArgumentList.SpanStart))
        {
            var methodName = inv.Expression switch
            {
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                IdentifierNameSyntax id => id.Identifier.ValueText,
                _ => string.Empty
            };

            if (!string.Equals(methodName, "AddPreset", StringComparison.Ordinal))
                continue;

            var args = inv.ArgumentList.Arguments;
            if (args.Count == 0)
                continue;

            var presetId = TryResolveStringExpression(args[0].Expression, constStrings);
            if (!string.IsNullOrWhiteSpace(presetId) && seen.Add(presetId))
                ids.Add(presetId);
        }

        foreach (var creation in cls.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
        {
            var typeText = creation.Type.ToString();
            if (!typeText.EndsWith("EncounterStrategyPreset", StringComparison.Ordinal))
                continue;

            var args = creation.ArgumentList?.Arguments;
            if (args is null || args.Value.Count == 0)
                continue;

            var presetId = TryResolveStringExpression(args.Value[0].Expression, constStrings);
            if (!string.IsNullOrWhiteSpace(presetId) && seen.Add(presetId))
                ids.Add(presetId);
        }

        return ids.ToArray();
    }

    private static Dictionary<string, string> CollectClassConstStrings(ClassDeclarationSyntax cls)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in cls.Members.OfType<FieldDeclarationSyntax>())
        {
            if (!field.Modifiers.Any(SyntaxKind.ConstKeyword))
                continue;

            foreach (var variable in field.Declaration.Variables)
            {
                if (variable.Initializer?.Value is not { } initExpr)
                    continue;

                var lit = TryParseStringLiteral(initExpr);
                if (!string.IsNullOrWhiteSpace(lit))
                    map[variable.Identifier.ValueText] = lit;
            }
        }

        return map;
    }

    private static string? TryResolveStringExpression(ExpressionSyntax expr, Dictionary<string, string> constStrings)
    {
        var lit = TryParseStringLiteral(expr);
        if (lit is not null)
            return lit;

        if (expr is IdentifierNameSyntax id && constStrings.TryGetValue(id.Identifier.ValueText, out var byId))
            return byId;

        if (expr is MemberAccessExpressionSyntax ma && constStrings.TryGetValue(ma.Name.Identifier.ValueText, out var byMember))
            return byMember;

        return null;
    }

    private static string[] ExtractAddBossTypeReferences(ClassDeclarationSyntax cls)
    {
        var types = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var generic in cls.DescendantNodes().OfType<GenericNameSyntax>())
        {
            if (!string.Equals(generic.Identifier.ValueText, "AddBoss", StringComparison.Ordinal))
                continue;

            if (generic.TypeArgumentList.Arguments.Count == 0)
                continue;

            var typeName = generic.TypeArgumentList.Arguments[0].ToString().Trim();
            if (!string.IsNullOrWhiteSpace(typeName) && seen.Add(typeName))
                types.Add(typeName);
        }

        return types.ToArray();
    }

    private static string? TryParseStringLiteral(ExpressionSyntax expr)
    {
        if (expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
            return lit.Token.ValueText;
        return null;
    }

    private static uint TryParseUInt32(ExpressionSyntax expr)
    {
        if (expr is LiteralExpressionSyntax lit && lit.Token.Value is { } val)
        {
            return val switch
            {
                uint u => u,
                int i when i >= 0 => (uint)i,
                ulong ul when ul <= uint.MaxValue => (uint)ul,
                long l when l >= 0 && l <= uint.MaxValue => (uint)l,
                _ => 0u
            };
        }

        var text = expr.ToString().Trim().TrimEnd('u', 'U');
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && uint.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex))
        {
            return hex;
        }

        return uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var dec) ? dec : 0u;
    }

    private static TrustEncounterCategory TryParseCategory(ExpressionSyntax expr)
    {
        var text = expr.ToString();
        var dot = text.LastIndexOf('.');
        var member = dot >= 0 ? text[(dot + 1)..] : text;
        return Enum.TryParse<TrustEncounterCategory>(member, ignoreCase: true, out var cat)
            ? cat
            : TrustEncounterCategory.DungeonBoss;
    }

    private static void WriteIfChanged(string path, byte[] bytes)
    {
        if (File.Exists(path))
        {
            var existing = File.ReadAllBytes(path);
            if (existing.AsSpan().SequenceEqual(bytes))
                return;
        }

        File.WriteAllBytes(path, bytes);
    }
}
