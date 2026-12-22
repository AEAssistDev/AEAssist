using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AEAssist4.Trust.EncounterSdk.Packs;
using AEAssist4.TrustScriptGen.Extract;
using AEAssist4.TrustScriptGen.Models;

namespace AEAssist4.TrustScriptGen.Generate;

/// <summary>
/// 离线 14 分区剧本包编译器：由结构化 <see cref="ExtractionCatalogIr"/> 生成
/// <c>trust-packs/AEAssist4.TrustPacks.sln</c>、14 个剧本包工程、全量 Boss <c>EncounterModule</c>、
/// 103 个强类型流式 C# <c>DungeonFlowModule</c> 及确定性 <c>pack-index.json</c>。
/// </summary>
public sealed class PackCompiler
{
    private static readonly HashSet<string> CSharpKeywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
        "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else",
        "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for",
        "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
        "long", "namespace", "new", "null", "object", "operator", "out", "override", "params",
        "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
        "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true",
        "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual",
        "void", "volatile", "while", "Unknown", "None"
    };

    private static readonly HashSet<string> ReservedMemberNames = new(StringComparer.Ordinal)
    {
        "ToString", "Equals", "GetHashCode", "GetType", "MemberwiseClone", "Finalize",
        "Blackboard", "StateMachine", "DefaultBounds", "CurrentBounds", "CurrentPhaseId",
        "ActiveComponentCount", "BuildStateMachine", "OnInitializeComponents", "OnPhaseChanged",
        "SetCurrentBounds", "ActivateComponent", "DeactivateComponent", "FindComponent",
        "ResetRun", "Update", "Emit", "Oid", "Aid", "Sid", "IconId", "TetherId",
        "SourceGroupId", "SourceNameId", "SourcePlanLevel"
    };

    /// <summary>编译结果摘要。</summary>
    public sealed class CompileSummary
    {
        /// <summary>生成的分区剧本包数量。</summary>
        public int PackCount { get; set; }

        /// <summary>生成的 Boss 机制模块数量。</summary>
        public int EncounterCount { get; set; }

        /// <summary>生成的 4 人本流式 C# 流程数量。</summary>
        public int DungeonFlowCount { get; set; }

        /// <summary>成功直编的标准组件实例数。</summary>
        public int StandardComponentInstances { get; set; }

        /// <summary>生成的自定义 AI 精修组件骨架数。</summary>
        public int CustomComponentInstances { get; set; }

        /// <summary>含跨阶段持久状态的模块数。</summary>
        public int CrossPhaseModuleCount { get; set; }
    }

    /// <summary>执行全量 14 分区剧本包编译输出（支持 <paramref name="skipPacks"/> 保留指定包不被覆盖）。</summary>
    public CompileSummary CompileAll(
        ExtractionCatalogIr catalog,
        string trustPacksRoot,
        string repoRoot,
        IReadOnlySet<string>? skipPacks = null)
    {
        Directory.CreateDirectory(trustPacksRoot);

        var skipped = skipPacks ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        catalog.SkippedPacks = skipped.OrderBy(s => s, StringComparer.Ordinal).ToList();

        // 读取已有 pack-index.json，确保被 --skip-pack 跳过的包原样保留索引条目
        var existingPackEntries = new Dictionary<string, TrustPackEntry>(StringComparer.OrdinalIgnoreCase);
        var existingIndexPath = Path.Combine(trustPacksRoot, "pack-index.json");
        if (File.Exists(existingIndexPath))
        {
            var prevIndex = TrustPackIndex.FromJson(File.ReadAllText(existingIndexPath));
            if (prevIndex is not null)
            {
                foreach (var pe in prevIndex.Packs)
                {
                    var packNameKey = Path.GetFileNameWithoutExtension(pe.AssemblyName);
                    existingPackEntries[packNameKey] = pe;
                }
            }
        }

        // 1. 生成共享 trust-packs/Directory.Build.props
        WriteDirectoryBuildProps(trustPacksRoot);

        // 2. 索引辅助表
        var legacyByTerritory = catalog.LegacyDungeons.ToDictionary(l => l.TerritoryId);
        var zoneByDir = catalog.ZoneModules
            .GroupBy(z => z.RelativeDir, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var modulesByPack = catalog.Modules
            .GroupBy(m => m.PackName, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var dungeonsByPack = catalog.Dungeons
            .GroupBy(d => d.PackName, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var moduleByKey = catalog.Modules.ToDictionary(m => m.ModuleKey, StringComparer.Ordinal);

        var summary = new CompileSummary { PackCount = PackRouter.AllPacks.Count };
        var packEntries = new List<TrustPackEntry>(PackRouter.AllPacks.Count);

        // 3. 逐包生成 .csproj 与 .cs（被 --skip-pack 跳过的包严格保持磁盘文件原样不动）
        foreach (var packSpec in PackRouter.AllPacks)
        {
            var packDir = Path.Combine(trustPacksRoot, packSpec.PackName);
            var generatedEncDir = Path.Combine(packDir, "Encounters");
            var generatedFlowDir = Path.Combine(packDir, "Flows");

            var packModules = modulesByPack.TryGetValue(packSpec.PackName, out var ml) ? ml : [];
            var packDungeons = dungeonsByPack.TryGetValue(packSpec.PackName, out var dl) ? dl : [];
            var packNamespace = $"AEAssist4.TrustPacks.{packSpec.NamespaceSuffix}";

            if (skipped.Contains(packSpec.PackName))
            {
                // 保持磁盘文件零修改，仅回填 catalog 中的确定性生成名/路径供 audit 校验
                var usedSkippedNames = new HashSet<string>(StringComparer.Ordinal);
                var skippedEncEntries = new List<TrustEncounterIndexEntry>(packModules.Count);
                foreach (var mod in packModules)
                {
                    var safeBaseName = SanitizeTypeName(mod.ClassName);
                    var clsName = safeBaseName.EndsWith("Module", StringComparison.Ordinal)
                        ? safeBaseName
                        : $"{safeBaseName}Module";
                    clsName = EnsureUniqueName(clsName, usedSkippedNames);
                    var subFolder = BuildSafeSubFolder(mod.RelativeDir);
                    var modDir = string.IsNullOrEmpty(subFolder) ? generatedEncDir : Path.Combine(generatedEncDir, subFolder);
                    var modFilePath = Path.Combine(modDir, $"{clsName}.cs");
                    mod.GeneratedClassName = clsName;
                    mod.GeneratedTypeFullName = $"{packNamespace}.{clsName}";
                    mod.GeneratedRelativePath = Path.GetRelativePath(trustPacksRoot, modFilePath).Replace('\\', '/');

                    skippedEncEntries.Add(new TrustEncounterIndexEntry
                    {
                        ModuleKey = mod.ModuleKey,
                        TypeFullName = mod.GeneratedTypeFullName,
                        TerritoryId = mod.TerritoryId,
                        PrimaryDataId = mod.PrimaryActorOid,
                        EncounterId = mod.GroupId,
                        Category = PackRouter.MapSdkCategory(mod.Category)
                    });
                    summary.EncounterCount++;
                    if (mod.HasCrossPhaseState)
                        summary.CrossPhaseModuleCount++;
                }

                if (existingPackEntries.TryGetValue(packSpec.PackName, out var preserved))
                {
                    packEntries.Add(preserved);
                }
                else
                {
                    packEntries.Add(new TrustPackEntry
                    {
                        PackId = packSpec.PackId,
                        AssemblyName = $"{packSpec.PackName}.dll",
                        Version = "1.0.0",
                        ContentCategory = packSpec.ContentCategory,
                        Sha256 = string.Empty,
                        Encounters = skippedEncEntries.ToArray(),
                        Flows = []
                    });
                }
                continue;
            }

            if (Directory.Exists(generatedEncDir))
                Directory.Delete(generatedEncDir, recursive: true);
            if (Directory.Exists(generatedFlowDir))
                Directory.Delete(generatedFlowDir, recursive: true);

            Directory.CreateDirectory(packDir);
            Directory.CreateDirectory(generatedEncDir);

            WritePackCsproj(packDir, packSpec);

            var usedClassNames = new HashSet<string>(StringComparer.Ordinal);
            var encounterIndexEntries = new List<TrustEncounterIndexEntry>(packModules.Count);

            // 3a. 生成本包全部 Boss EncounterModule
            foreach (var mod in packModules)
            {
                var safeBaseName = SanitizeTypeName(mod.ClassName);
                var clsName = safeBaseName.EndsWith("Module", StringComparison.Ordinal)
                    ? safeBaseName
                    : $"{safeBaseName}Module";
                clsName = EnsureUniqueName(clsName, usedClassNames);

                var subFolder = BuildSafeSubFolder(mod.RelativeDir);
                var modDir = string.IsNullOrEmpty(subFolder)
                    ? generatedEncDir
                    : Path.Combine(generatedEncDir, subFolder);
                Directory.CreateDirectory(modDir);

                var modFilePath = Path.Combine(modDir, $"{clsName}.cs");
                var relFilePath = Path.GetRelativePath(trustPacksRoot, modFilePath).Replace('\\', '/');

                mod.GeneratedClassName = clsName;
                mod.GeneratedTypeFullName = $"{packNamespace}.{clsName}";
                mod.GeneratedRelativePath = relFilePath;

                var code = GenerateEncounterModuleCode(mod, packNamespace, clsName, summary);
                File.WriteAllText(modFilePath, code, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

                encounterIndexEntries.Add(new TrustEncounterIndexEntry
                {
                    ModuleKey = mod.ModuleKey,
                    TypeFullName = mod.GeneratedTypeFullName,
                    TerritoryId = mod.TerritoryId,
                    PrimaryDataId = mod.PrimaryActorOid,
                    EncounterId = mod.GroupId,
                    Category = PackRouter.MapSdkCategory(mod.Category)
                });
                summary.EncounterCount++;
                if (mod.HasCrossPhaseState)
                    summary.CrossPhaseModuleCount++;
            }

            // 3b. 生成本包全部 4 人本流式 C# DungeonFlowModule（如有）
            var flowIndexEntries = new List<TrustFlowIndexEntry>(packDungeons.Count);
            if (packDungeons.Count > 0)
            {
                Directory.CreateDirectory(generatedFlowDir);
                foreach (var dungeon in packDungeons)
                {
                    var flowClassName = EnsureUniqueName(SanitizeTypeName($"{dungeon.FolderName}Flow"), usedClassNames);
                    dungeon.GeneratedFlowClassName = flowClassName;
                    dungeon.GeneratedFlowTypeFullName = $"{packNamespace}.{flowClassName}";

                    var bosses = dungeon.BossModuleKeys
                        .Where(k => moduleByKey.ContainsKey(k))
                        .Select(k => moduleByKey[k])
                        .ToList();

                    legacyByTerritory.TryGetValue(dungeon.TerritoryId, out var legacy);
                    zoneByDir.TryGetValue(dungeon.FolderKey, out var zone);

                    var flowCode = GenerateDungeonFlowCode(dungeon, bosses, legacy, zone, packNamespace, flowClassName);
                    var flowFilePath = Path.Combine(generatedFlowDir, $"{flowClassName}.cs");
                    File.WriteAllText(flowFilePath, flowCode, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

                    flowIndexEntries.Add(new TrustFlowIndexEntry
                    {
                        DutyKey = dungeon.DutyKey,
                        TypeFullName = dungeon.GeneratedFlowTypeFullName,
                        TerritoryId = dungeon.TerritoryId,
                        ContentFinderConditionId = dungeon.ContentFinderConditionId,
                        MinLevel = dungeon.MinLevel,
                        MaxLevel = dungeon.MaxLevel,
                        SupportsTrust = dungeon.SupportsTrust,
                        SupportsDutySupport = dungeon.SupportsDutySupport,
                        SupportsDutyFinder = true
                    });
                    summary.DungeonFlowCount++;
                }
            }

            packEntries.Add(new TrustPackEntry
            {
                PackId = packSpec.PackId,
                AssemblyName = $"{packSpec.PackName}.dll",
                Version = "1.0.0",
                ContentCategory = packSpec.ContentCategory,
                Sha256 = string.Empty,
                Encounters = encounterIndexEntries.ToArray(),
                Flows = flowIndexEntries.ToArray()
            });
        }

        // 4. 生成独立解决方案 trust-packs/AEAssist4.TrustPacks.sln
        WriteSolutionFile(trustPacksRoot);

        // 5. 生成确定性 pack-index.json（trust-packs/ 模板与 Output/<Config>/TrustPacks/）
        var index = new TrustPackIndex
        {
            SchemaVersion = 1,
            GeneratedAtUtc = catalog.GeneratedAtUtc,
            Packs = packEntries.ToArray()
        };

        WritePackIndices(index, trustPacksRoot, repoRoot);

        return summary;
    }

    /// <summary>在不写盘的前提下，为离线提取的 <paramref name="catalog"/> 回填确定性生成类名与相对路径（供独立 <c>audit</c> 使用）。</summary>
    public static void PopulateGeneratedMetadata(ExtractionCatalogIr catalog, string trustPacksRoot)
    {
        var modulesByPack = catalog.Modules
            .GroupBy(m => m.PackName, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var dungeonsByPack = catalog.Dungeons
            .GroupBy(d => d.PackName, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        foreach (var packSpec in PackRouter.AllPacks)
        {
            var packDir = Path.Combine(trustPacksRoot, packSpec.PackName);
            var generatedEncDir = Path.Combine(packDir, "Encounters");
            var packNamespace = $"AEAssist4.TrustPacks.{packSpec.NamespaceSuffix}";
            var usedClassNames = new HashSet<string>(StringComparer.Ordinal);

            if (modulesByPack.TryGetValue(packSpec.PackName, out var packModules))
            {
                foreach (var mod in packModules)
                {
                    var safeBaseName = SanitizeTypeName(mod.ClassName);
                    var clsName = safeBaseName.EndsWith("Module", StringComparison.Ordinal)
                        ? safeBaseName
                        : $"{safeBaseName}Module";
                    clsName = EnsureUniqueName(clsName, usedClassNames);

                    var subFolder = BuildSafeSubFolder(mod.RelativeDir);
                    var modDir = string.IsNullOrEmpty(subFolder)
                        ? generatedEncDir
                        : Path.Combine(generatedEncDir, subFolder);
                    var modFilePath = Path.Combine(modDir, $"{clsName}.cs");

                    if (string.IsNullOrEmpty(mod.GeneratedClassName))
                        mod.GeneratedClassName = clsName;
                    if (string.IsNullOrEmpty(mod.GeneratedTypeFullName))
                        mod.GeneratedTypeFullName = $"{packNamespace}.{clsName}";
                    if (string.IsNullOrEmpty(mod.GeneratedRelativePath))
                        mod.GeneratedRelativePath = Path.GetRelativePath(trustPacksRoot, modFilePath).Replace('\\', '/');
                }
            }

            if (dungeonsByPack.TryGetValue(packSpec.PackName, out var packDungeons))
            {
                foreach (var dungeon in packDungeons)
                {
                    var flowClassName = EnsureUniqueName(SanitizeTypeName($"{dungeon.FolderName}Flow"), usedClassNames);
                    if (string.IsNullOrEmpty(dungeon.GeneratedFlowClassName))
                        dungeon.GeneratedFlowClassName = flowClassName;
                    if (string.IsNullOrEmpty(dungeon.GeneratedFlowTypeFullName))
                        dungeon.GeneratedFlowTypeFullName = $"{packNamespace}.{flowClassName}";
                }
            }
        }
    }

    /// <summary>刷新 pack-index.json 中已编译程序集的 SHA-256 哈希（同时将 Release 基线哈希回写至模板索引）。</summary>
    public static void RefreshPackIndexHashes(string trustPacksRoot, string repoRoot)
    {
        var templatePath = Path.Combine(trustPacksRoot, "pack-index.json");
        if (!File.Exists(templatePath))
            return;

        var index = TrustPackIndex.FromJson(File.ReadAllText(templatePath));
        if (index is null)
            return;

        TrustPackIndex? releaseUpdated = null;
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        foreach (var config in new[] { "Debug", "Release" })
        {
            var outDir = Path.Combine(repoRoot, "Output", config, "TrustPacks");
            if (!Directory.Exists(outDir))
                continue;

            var updatedPacks = new TrustPackEntry[index.Packs.Length];
            var hashedCount = 0;
            for (var i = 0; i < index.Packs.Length; i++)
            {
                var p = index.Packs[i];
                var dllPath = Path.Combine(outDir, p.AssemblyName);
                string sha;
                if (File.Exists(dllPath))
                {
                    sha = ComputeSha256Hex(dllPath);
                    hashedCount++;
                }
                else
                {
                    sha = p.Sha256;
                }

                updatedPacks[i] = new TrustPackEntry
                {
                    PackId = p.PackId,
                    AssemblyName = p.AssemblyName,
                    Version = p.Version,
                    ContentCategory = p.ContentCategory,
                    Sha256 = sha,
                    Encounters = p.Encounters,
                    Flows = p.Flows
                };
            }

            var updated = new TrustPackIndex
            {
                SchemaVersion = index.SchemaVersion,
                GeneratedAtUtc = index.GeneratedAtUtc,
                Packs = updatedPacks
            };

            File.WriteAllText(
                Path.Combine(outDir, "pack-index.json"),
                updated.ToDeterministicJson(indented: true),
                utf8);

            if (string.Equals(config, "Release", StringComparison.Ordinal) && hashedCount == index.Packs.Length)
                releaseUpdated = updated;
        }

        if (releaseUpdated is not null)
        {
            File.WriteAllText(
                templatePath,
                releaseUpdated.ToDeterministicJson(indented: true),
                utf8);
        }
    }

    private static void WritePackIndices(TrustPackIndex index, string trustPacksRoot, string repoRoot)
    {
        var json = index.ToDeterministicJson(indented: true);
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        File.WriteAllText(Path.Combine(trustPacksRoot, "pack-index.json"), json, utf8);

        foreach (var config in new[] { "Debug", "Release" })
        {
            var outDir = Path.Combine(repoRoot, "Output", config, "TrustPacks");
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "pack-index.json"), json, utf8);
        }
    }

    private static void WriteDirectoryBuildProps(string trustPacksRoot)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<Project>");
        sb.AppendLine("  <Import Project=\"$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)..'))\" />");
        sb.AppendLine();
        sb.AppendLine("  <PropertyGroup>");
        sb.AppendLine("    <TargetFramework>net10.0</TargetFramework>");
        sb.AppendLine("    <Platforms>x64</Platforms>");
        sb.AppendLine("    <ImplicitUsings>enable</ImplicitUsings>");
        sb.AppendLine("    <Nullable>enable</Nullable>");
        sb.AppendLine("    <IsPackable>false</IsPackable>");
        sb.AppendLine("    <OutputPath>$(OutputRoot)$(Configuration)\\TrustPacks\\</OutputPath>");
        sb.AppendLine("    <ProduceReferenceAssembly>false</ProduceReferenceAssembly>");
        sb.AppendLine("  </PropertyGroup>");
        sb.AppendLine();
        sb.AppendLine("  <ItemGroup>");
        sb.AppendLine("    <ProjectReference Include=\"$(RepoRoot)src\\AEAssist4.Trust.EncounterSdk\\AEAssist4.Trust.EncounterSdk.csproj\">");
        sb.AppendLine("      <Private>false</Private>");
        sb.AppendLine("    </ProjectReference>");
        sb.AppendLine("    <ProjectReference Include=\"$(RepoRoot)src\\AEAssist4.CombatRoutine.Contracts\\AEAssist4.CombatRoutine.Contracts.csproj\">");
        sb.AppendLine("      <Private>false</Private>");
        sb.AppendLine("    </ProjectReference>");
        sb.AppendLine("    <ProjectReference Include=\"$(RepoRoot)src\\AEAssist4.Analyzers\\AEAssist4.Analyzers.csproj\"");
        sb.AppendLine("                      OutputItemType=\"Analyzer\" ReferenceOutputAssembly=\"false\" />");
        sb.AppendLine("  </ItemGroup>");
        sb.AppendLine("</Project>");

        File.WriteAllText(
            Path.Combine(trustPacksRoot, "Directory.Build.props"),
            sb.ToString(),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static void WritePackCsproj(string packDir, PackRouter.PackSpec spec)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<Project Sdk=\"Microsoft.NET.Sdk\">");
        sb.AppendLine("  <PropertyGroup>");
        sb.AppendLine($"    <AssemblyName>{spec.PackName}</AssemblyName>");
        sb.AppendLine($"    <RootNamespace>AEAssist4.TrustPacks.{spec.NamespaceSuffix}</RootNamespace>");
        sb.AppendLine("    <Version>1.0.0</Version>");
        sb.AppendLine("  </PropertyGroup>");
        sb.AppendLine("</Project>");

        File.WriteAllText(
            Path.Combine(packDir, $"{spec.PackName}.csproj"),
            sb.ToString(),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static void WriteSolutionFile(string trustPacksRoot)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Microsoft Visual Studio Solution File, Format Version 12.00");
        sb.AppendLine("# Visual Studio Version 17");
        sb.AppendLine("VisualStudioVersion = 17.0.31903.59");
        sb.AppendLine("MinimumVisualStudioVersion = 10.0.40219.1");

        const string csprojTypeGuid = "{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}";
        var guids = new List<(string Name, string GuidStr)>();

        foreach (var spec in PackRouter.AllPacks)
        {
            var g = DeterministicGuid(spec.PackName);
            guids.Add((spec.PackName, g));
            sb.AppendLine($"Project(\"{csprojTypeGuid}\") = \"{spec.PackName}\", \"{spec.PackName}\\{spec.PackName}.csproj\", \"{g}\"");
            sb.AppendLine("EndProject");
        }

        sb.AppendLine("Global");
        sb.AppendLine("\tGlobalSection(SolutionConfigurationPlatforms) = preSolution");
        sb.AppendLine("\t\tDebug|x64 = Debug|x64");
        sb.AppendLine("\t\tRelease|x64 = Release|x64");
        sb.AppendLine("\tEndGlobalSection");
        sb.AppendLine("\tGlobalSection(ProjectConfigurationPlatforms) = postSolution");
        foreach (var (_, g) in guids)
        {
            sb.AppendLine($"\t\t{g}.Debug|x64.ActiveCfg = Debug|x64");
            sb.AppendLine($"\t\t{g}.Debug|x64.Build.0 = Debug|x64");
            sb.AppendLine($"\t\t{g}.Release|x64.ActiveCfg = Release|x64");
            sb.AppendLine($"\t\t{g}.Release|x64.Build.0 = Release|x64");
        }
        sb.AppendLine("\tEndGlobalSection");
        sb.AppendLine("\tGlobalSection(SolutionProperties) = preSolution");
        sb.AppendLine("\t\tHideSolutionNode = FALSE");
        sb.AppendLine("\tEndGlobalSection");
        sb.AppendLine("EndGlobal");

        File.WriteAllText(
            Path.Combine(trustPacksRoot, "AEAssist4.TrustPacks.sln"),
            sb.ToString(),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static string GenerateEncounterModuleCode(
        EncounterModuleIr mod,
        string packNamespace,
        string clsName,
        CompileSummary summary)
    {
        var sb = new StringBuilder(2048);
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("using System.Numerics;");
        sb.AppendLine("using AEAssist4.Trust.EncounterSdk;");
        sb.AppendLine("using AEAssist4.Trust.EncounterSdk.Components;");
        sb.AppendLine("using AEAssist4.Trust.EncounterSdk.Packs;");
        sb.AppendLine();
        sb.AppendLine($"namespace {packNamespace};");
        sb.AppendLine();
        sb.AppendLine($"/// <summary>副本 Boss 机制模块：{mod.ClassName}（分区 {mod.PackName}，离线 Roslyn 转译生成）。</summary>");
        sb.AppendLine($"[EncounterModule(\"{mod.ModuleKey}\", {mod.TerritoryId}u, {mod.PrimaryActorOid}u, EncounterId = {mod.GroupId}u, Category = TrustEncounterCategory.{PackRouter.MapSdkCategory(mod.Category)})]");
        sb.AppendLine($"public sealed class {clsName} : EncounterModule");
        sb.AppendLine("{");

        // 元数据常量（保真保留 GroupId / NameId / PlanLevel）
        sb.AppendLine($"    /// <summary>原始 ContentFinderCondition / GroupID。</summary>");
        sb.AppendLine($"    public const uint SourceGroupId = {mod.GroupId}u;");
        sb.AppendLine($"    /// <summary>原始 BNpcName / DynamicEvent NameID。</summary>");
        sb.AppendLine($"    public const uint SourceNameId = {mod.NameId}u;");
        sb.AppendLine($"    /// <summary>时间轴同步等级（PlanLevel）。</summary>");
        sb.AppendLine($"    public const int SourcePlanLevel = {mod.PlanLevel};");
        sb.AppendLine();

        // 枚举常量（OID / AID / SID / IconID / TetherID）
        EmitEnumIfNotEmpty(sb, "Oid", "实体 DataId 常量。", mod.Oids);
        EmitEnumIfNotEmpty(sb, "Aid", "技能 ActionId 常量。", mod.Aids);
        EmitEnumIfNotEmpty(sb, "Sid", "状态 StatusId 常量。", mod.Sids);
        EmitEnumIfNotEmpty(sb, "IconId", "头标 IconId 常量。", mod.IconIds);
        EmitEnumIfNotEmpty(sb, "TetherId", "连线 TetherId 常量。", mod.TetherIds);

        // 构造器与精确场地边界
        var boundsExpr = FormatArenaBounds(mod.Arena);
        sb.AppendLine($"    /// <summary>构造 {mod.ClassName} 副本机制模块并初始化场地边界与初始组件。</summary>");
        sb.AppendLine($"    public {clsName}()");
        sb.AppendLine($"        : base({boundsExpr})");
        sb.AppendLine("    {");
        sb.AppendLine("        OnInitializeComponents();");
        sb.AppendLine("    }");
        sb.AppendLine();

        // 分配每个组件的模块内唯一安全名
        var usedNestedNames = new HashSet<string>(ReservedMemberNames, StringComparer.Ordinal) { clsName };
        var compByOrigName = new Dictionary<string, ComponentIr>(StringComparer.Ordinal);
        foreach (var c in mod.Components)
        {
            var baseSafe = SanitizeTypeName(c.ClassName);
            c.GeneratedName = EnsureUniqueName($"{baseSafe}Comp", usedNestedNames);
            compByOrigName.TryAdd(c.ClassName, c);
        }

        // OnInitializeComponents：注册跨阶段组件 + 首阶段或常驻标准组件
        sb.AppendLine("    /// <inheritdoc />");
        sb.AppendLine("    protected override void OnInitializeComponents()");
        sb.AppendLine("    {");

        var emittedPersistentOids = new HashSet<uint>();
        var emittedInitComponents = new HashSet<string>(StringComparer.Ordinal);

        // 1. 先激活跨阶段组件与 PersistentObjectTracker
        foreach (var comp in mod.Components.Where(c => c.KeepOnPhaseChange))
        {
            if (comp.Oids.Count > 0)
            {
                var oid = comp.Oids[0];
                if (emittedPersistentOids.Add(oid))
                {
                    var tag = $"xphase_{BossModExtractor.ToSnakeAscii(comp.ClassName)}";
                    sb.AppendLine($"        ActivateComponent(new PersistentObjectTracker(this, {oid}u, \"{tag}\", exposeToRadar: true, removeOnDestroy: false));");
                }
            }

            EmitComponentActivation(sb, "        ", "this", comp, summary, useCustomWrapperIfCrossPhase: true);
            emittedInitComponents.Add(comp.ClassName);
        }

        // 2. 激活所有未单独绑定在子状态里的标准/自定义组件（或者首阶段常驻组件）
        var stateScopedSet = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ph in mod.Phases)
        {
            foreach (var st in ph.States)
            {
                foreach (var a in st.ActivatedComponents)
                    stateScopedSet.Add(a);
            }
        }

        foreach (var comp in mod.Components)
        {
            if (emittedInitComponents.Contains(comp.ClassName))
                continue;
            if (stateScopedSet.Contains(comp.ClassName) && mod.Phases.Count > 1)
                continue;

            EmitComponentActivation(sb, "        ", "this", comp, summary, useCustomWrapperIfCrossPhase: false);
            emittedInitComponents.Add(comp.ClassName);
        }

        sb.AppendLine("    }");
        sb.AppendLine();

        // BuildStateMachine：真实阶段与状态节点框架
        sb.AppendLine("    /// <inheritdoc />");
        sb.AppendLine("    protected override EncounterStateMachine BuildStateMachine()");
        sb.AppendLine("    {");
        sb.AppendLine("        var builder = new EncounterStateMachineBuilder();");

        uint autoStateId = 0x100u;
        for (var pIdx = 0; pIdx < mod.Phases.Count; pIdx++)
        {
            var ph = mod.Phases[pIdx];
            var phaseId = string.IsNullOrWhiteSpace(ph.PhaseId) ? $"P{pIdx + 1}" : BossModExtractor.SanitizeAsciiLabel(ph.PhaseId, $"P{pIdx + 1}");
            sb.AppendLine($"        builder.Phase(\"{phaseId}\", p =>");
            sb.AppendLine("        {");

            if (ph.States.Count == 0)
            {
                var stId = autoStateId++;
                var stName = BossModExtractor.SanitizeAsciiLabel(ph.Name, $"phase_{pIdx + 1}");
                var chainSb = new StringBuilder();
                chainSb.Append($"            p.Timeout({stId}u, 60f, \"{EscapeString(stName)}\")");

                // 若本阶段激活了尚未在 OnInitializeComponents 激活的组件，挂入本阶段首节点
                foreach (var actName in ph.ActivatedComponents)
                {
                    if (!emittedInitComponents.Contains(actName) && compByOrigName.TryGetValue(actName, out var c))
                    {
                        var factoryExpr = BuildSingleFactoryExpression("m", c, summary);
                        if (!string.IsNullOrEmpty(factoryExpr))
                        {
                            chainSb.Append($".ActivateOnEnter(m => {factoryExpr})");
                            emittedInitComponents.Add(actName);
                        }
                    }
                }

                if (pIdx == mod.Phases.Count - 1)
                    chainSb.Append(".Terminal()");
                chainSb.Append(';');
                sb.AppendLine(chainSb.ToString());
            }
            else
            {
                for (var sIdx = 0; sIdx < ph.States.Count; sIdx++)
                {
                    var st = ph.States[sIdx];
                    var stId = st.Id != 0u ? st.Id : autoStateId++;
                    // 确保状态 ID 在整场状态机内递增唯一
                    if (stId < autoStateId)
                        stId = autoStateId++;
                    else
                        autoStateId = stId + 1u;

                    var stName = EscapeString(BossModExtractor.SanitizeAsciiLabel(st.Name, $"state_{sIdx + 1}"));
                    var dur = FormatFloat(Math.Clamp(st.DurationSec, 0.5f, 300f));

                    var line = new StringBuilder();
                    if (st.TriggerKind == "CastStart" && st.ActionId != 0u)
                        line.Append($"            p.CastStart({stId}u, {st.ActionId}u, {dur}, \"{stName}\")");
                    else if (st.TriggerKind == "CastEnd" && st.ActionId != 0u)
                        line.Append($"            p.CastEnd({stId}u, {st.ActionId}u, {dur}, \"{stName}\")");
                    else
                        line.Append($"            p.Timeout({stId}u, {dur}, \"{stName}\")");

                    foreach (var actName in st.ActivatedComponents)
                    {
                        if (compByOrigName.TryGetValue(actName, out var c))
                        {
                            var factoryExpr = BuildSingleFactoryExpression("m", c, summary);
                            if (!string.IsNullOrEmpty(factoryExpr))
                                line.Append($".ActivateOnEnter(m => {factoryExpr})");
                        }
                    }

                    if (pIdx == mod.Phases.Count - 1 && sIdx == ph.States.Count - 1)
                        line.Append(".Terminal()");
                    line.Append(';');
                    sb.AppendLine(line.ToString());
                }
            }

            sb.AppendLine("        });");
        }

        sb.AppendLine("        return builder.Build();");
        sb.AppendLine("    }");

        // 发出嵌套自定义组件类（凡是 CustomRefinement 或跨阶段自定义组件）
        var emittedNested = new HashSet<string>(StringComparer.Ordinal);
        foreach (var comp in mod.Components)
        {
            if (comp.IsStandardMapped && !comp.KeepOnPhaseChange)
                continue;
            if (!emittedNested.Add(comp.GeneratedName))
                continue;

            sb.AppendLine();
            EmitCustomNestedComponent(sb, comp);
        }

        sb.AppendLine("}");
        return sb.ToString();
    }

    private static void EmitComponentActivation(
        StringBuilder sb,
        string indent,
        string moduleExpr,
        ComponentIr comp,
        CompileSummary summary,
        bool useCustomWrapperIfCrossPhase)
    {
        if (useCustomWrapperIfCrossPhase && comp.KeepOnPhaseChange)
        {
            sb.AppendLine($"{indent}ActivateComponent(new {comp.GeneratedName}({moduleExpr}));");
            if (comp.IsStandardMapped)
                summary.StandardComponentInstances++;
            else
                summary.CustomComponentInstances++;
            return;
        }

        if (!comp.IsStandardMapped)
        {
            sb.AppendLine($"{indent}ActivateComponent(new {comp.GeneratedName}({moduleExpr}));");
            summary.CustomComponentInstances++;
            return;
        }

        var exprs = BuildStandardComponentExpressions(moduleExpr, comp);
        foreach (var expr in exprs)
        {
            sb.AppendLine($"{indent}ActivateComponent({expr});");
            summary.StandardComponentInstances++;
        }
    }

    private static string BuildSingleFactoryExpression(string moduleExpr, ComponentIr comp, CompileSummary summary)
    {
        if (!comp.IsStandardMapped || comp.KeepOnPhaseChange)
        {
            if (comp.IsStandardMapped) summary.StandardComponentInstances++;
            else summary.CustomComponentInstances++;
            return $"new {comp.GeneratedName}({moduleExpr})";
        }

        var exprs = BuildStandardComponentExpressions(moduleExpr, comp);
        if (exprs.Count == 0)
            return string.Empty;

        summary.StandardComponentInstances++;
        return exprs[0];
    }

    private static List<string> BuildStandardComponentExpressions(string m, ComponentIr c)
    {
        var list = new List<string>();
        var primaryAid = c.ActionIds.Count > 0 ? c.ActionIds[0] : 0u;
        var primarySid = c.StatusIds.Count > 0 ? c.StatusIds[0] : 0u;
        var primaryOid = c.Oids.Count > 0 ? c.Oids[0] : 0u;
        var sdkShape = MapSdkHazardShape(c.ShapeKind);
        var p1 = FormatFloat(c.Param1 > 0f ? c.Param1 : 6f);
        var p2 = FormatFloat(c.Param2);
        var p3 = FormatFloat(c.Param3);

        switch (c.MappedSdkKind)
        {
            case "SelfTargetedAoe":
                if (c.ActionIds.Count > 1)
                {
                    foreach (var aid in c.ActionIds.Take(8))
                        list.Add($"new SelfTargetedAoe({m}, {aid}u, {sdkShape}, {p1}, {p2}, {p3}, {Math.Clamp(c.MaxCasts, 1, 32)})");
                }
                else
                {
                    list.Add($"new SelfTargetedAoe({m}, {primaryAid}u, {sdkShape}, {p1}, {p2}, {p3}, {Math.Clamp(c.MaxCasts, 1, 32)})");
                }
                break;

            case "LocationTargetedAoe":
                if (c.ActionIds.Count > 1)
                {
                    foreach (var aid in c.ActionIds.Take(8))
                        list.Add($"new LocationTargetedAoe({m}, {aid}u, {p1}, {Math.Clamp(c.MaxCasts, 1, 32)})");
                }
                else
                {
                    list.Add($"new LocationTargetedAoe({m}, {primaryAid}u, {p1}, {Math.Clamp(c.MaxCasts, 1, 32)})");
                }
                break;

            case "Voidzone":
                list.Add($"new Voidzone({m}, {p1}, {primaryOid}u, {primaryAid}u)");
                break;

            case "CastCounter":
                if (c.ActionIds.Count > 1)
                {
                    foreach (var aid in c.ActionIds.Take(6))
                        list.Add($"new CastCounter({m}, {aid}u)");
                }
                else
                {
                    list.Add($"new CastCounter({m}, {primaryAid}u)");
                }
                break;

            case "CastHint":
                {
                    var kind = c.CanInterrupt
                        ? "SdkCombatHintKind.Interrupt"
                        : (c.HintCode == "tankbuster" ? "SdkCombatHintKind.Mitigation" : "SdkCombatHintKind.Raidwide");
                    var code = string.IsNullOrEmpty(c.HintCode) ? "cast_hint" : c.HintCode;
                    var subInt = c.CanInterrupt ? "true" : "false";
                    if (c.ActionIds.Count > 1)
                    {
                        foreach (var aid in c.ActionIds.Take(6))
                            list.Add($"new CastHint({m}, {aid}u, {kind}, \"{code}\", 4, {subInt})");
                    }
                    else
                    {
                        list.Add($"new CastHint({m}, {primaryAid}u, {kind}, \"{code}\", 4, {subInt})");
                    }
                    break;
                }

            case "UnavoidableDamage":
                if (c.ActionIds.Count > 1)
                {
                    foreach (var aid in c.ActionIds.Take(6))
                        list.Add($"new UnavoidableDamage({m}, {aid}u, 4, \"raidwide\")");
                }
                else
                {
                    list.Add($"new UnavoidableDamage({m}, {primaryAid}u, 4, \"raidwide\")");
                }
                break;

            case "ConcentricAoes":
                {
                    var steps = c.ConcentricSteps.Count > 0
                        ? c.ConcentricSteps
                        : [new ConcentricStepIr { Shape = "Circle", OuterRadius = 6f, DelaySec = 2f }];
                    var stepArgs = string.Join(", ", steps.Take(8).Select(s =>
                        $"new ConcentricRingStep {{ Shape = {(s.Shape == "Donut" ? "SdkHazardShape.Donut" : "SdkHazardShape.Circle")}, OuterRadiusYalms = {FormatFloat(s.OuterRadius)}, InnerRadiusYalms = {FormatFloat(s.InnerRadius)}, DelaySec = {FormatFloat(s.DelaySec)}, ActionId = {s.ActionId}u }}"));
                    list.Add($"new ConcentricAoes({m}, [{stepArgs}], {primaryAid}u)");
                    break;
                }

            case "Exaflare":
                list.Add($"new Exaflare({m}, {p1}, {primaryAid}u, {c.SecondaryActionId}u, {FormatFloat(c.Distance > 0f ? c.Distance : 6f)}, {FormatFloat(c.IntervalSec > 0f ? c.IntervalSec : 1.1f)}, {Math.Clamp(c.MaxCasts, 1, 16)})");
                break;

            case "RotatingAoe":
                list.Add($"new RotatingAoe({m}, {sdkShape}, {p1}, {FormatFloat(c.Param2 > 0f ? c.Param2 : MathF.PI / 6f)}, {primaryAid}u)");
                break;

            case "ChasingAoes":
                list.Add($"new ChasingAoes({m}, {p1}, {FormatFloat(c.Distance > 0f ? c.Distance : 5f)}, {FormatFloat(c.IntervalSec > 0f ? c.IntervalSec : 1.0f)}, {primaryAid}u, {c.IconId}u, {Math.Clamp(c.MaxCasts, 1, 12)})");
                break;

            case "LineOfSightAoe":
                list.Add($"new LineOfSightAoe({m}, {primaryAid}u, {FormatFloat(c.Param1 > 0f ? c.Param1 : 60f)}, {primaryOid}u)");
                break;

            case "Twister":
                list.Add($"new Twister({m}, {primaryAid}u, {FormatFloat(c.Param1 > 0f ? c.Param1 : 2.0f)})");
                break;

            case "BaitAway":
                list.Add($"new BaitAway({m}, {sdkShape}, {p1}, {p2}, {(c.CenterAtTarget ? "true" : "false")}, {c.IconId}u, {primaryAid}u, {FormatFloat(c.DelaySec > 0f ? c.DelaySec : 5.1f)})");
                break;

            case "Cleave":
                list.Add($"new Cleave({m}, {primaryAid}u, {sdkShape}, {p1}, {FormatFloat(c.Param2 > 0f ? c.Param2 : MathF.PI / 3f)})");
                break;

            case "Protean":
                list.Add($"new Protean({m}, {primaryAid}u, {FormatFloat(c.Param1 > 0f ? c.Param1 : 20f)}, {FormatFloat(c.Param2 > 0f ? c.Param2 : MathF.PI / 8f)})");
                break;

            case "StackWithCastTargets":
                list.Add($"new StackWithCastTargets({m}, {primaryAid}u, {p1}, {Math.Max(2, c.MinStacks)}, {Math.Clamp(c.MaxStacks, 2, 24)})");
                break;

            case "SpreadFromCastTargets":
                list.Add($"new SpreadFromCastTargets({m}, {primaryAid}u, {p1})");
                break;

            case "CastStackSpread":
                if (primaryAid != 0u)
                    list.Add($"new StackWithCastTargets({m}, {primaryAid}u, {p1}, {Math.Max(2, c.MinStacks)}, {Math.Clamp(c.MaxStacks, 2, 24)})");
                if (c.SecondaryActionId != 0u)
                    list.Add($"new SpreadFromCastTargets({m}, {c.SecondaryActionId}u, {FormatFloat(c.Param2 > 0f ? c.Param2 : 5f)})");
                if (list.Count == 0)
                    list.Add($"new StackSpreadGeneric({m})");
                break;

            case "StackWithIcon":
                list.Add($"new StackWithIcon({m}, {c.IconId}u, {primaryAid}u, {p1}, {FormatFloat(c.DelaySec > 0f ? c.DelaySec : 5.1f)}, {Math.Max(2, c.MinStacks)}, {Math.Clamp(c.MaxStacks, 2, 24)})");
                break;

            case "SpreadFromIcon":
                list.Add($"new SpreadFromIcon({m}, {c.IconId}u, {primaryAid}u, {p1}, {FormatFloat(c.DelaySec > 0f ? c.DelaySec : 5.1f)})");
                break;

            case "IconStackSpread":
                if (c.IconId != 0u || primaryAid != 0u)
                    list.Add($"new StackWithIcon({m}, {c.IconId}u, {primaryAid}u, {p1}, {FormatFloat(c.DelaySec > 0f ? c.DelaySec : 5.1f)})");
                if (c.SecondaryIconId != 0u || c.SecondaryActionId != 0u)
                    list.Add($"new SpreadFromIcon({m}, {c.SecondaryIconId}u, {c.SecondaryActionId}u, {FormatFloat(c.Param2 > 0f ? c.Param2 : 5f)}, {FormatFloat(c.DelaySec > 0f ? c.DelaySec : 5.1f)})");
                if (list.Count == 0)
                    list.Add($"new StackSpreadGeneric({m})");
                break;

            case "StackSpreadGeneric":
                list.Add($"new StackSpreadGeneric({m})");
                break;

            case "StrictStackSpread":
                list.Add($"new StrictStackSpread({m})");
                break;

            case "StackTogether":
                list.Add($"new StackTogether({m}, {c.IconId}u, {FormatFloat(c.Param1 > 0f ? c.Param1 : 3.5f)}, {FormatFloat(c.DelaySec > 0f ? c.DelaySec : 5f)})");
                break;

            case "SharedTankbuster":
                list.Add($"new SharedTankbuster({m}, {primaryAid}u, {FormatFloat(c.Param1 > 0f ? c.Param1 : 5f)})");
                break;

            case "WildCharge":
                list.Add($"new WildCharge({m}, {primaryAid}u, {FormatFloat(c.Param1 > 0f ? c.Param1 : 3f)}, {FormatFloat(c.Param2)})");
                break;

            case "Towers":
                list.Add($"new Towers({m}, {primaryAid}u, {FormatFloat(c.Param1 > 0f ? c.Param1 : 3f)}, {Math.Max(1, c.MinStacks)}, {Math.Clamp(c.MaxStacks, 1, 8)})");
                break;

            case "Tethers":
                list.Add($"new Tethers({m}, {c.TetherId}u, {FormatFloat(c.Distance)}, 0f, {FormatFloat(c.DurationSec > 0f ? c.DurationSec : 10f)})");
                break;

            case "Chains":
                list.Add($"new Chains({m}, {c.TetherId}u, {FormatFloat(c.Distance > 0f ? c.Distance : 20f)})");
                break;

            case "TankSwap":
                list.Add($"new TankSwap({m}, {primaryAid}u, {primarySid}u)");
                break;

            case "Knockback":
                if (c.ActionIds.Count > 1)
                {
                    foreach (var aid in c.ActionIds.Take(6))
                        list.Add($"new Knockback({m}, {aid}u, {FormatFloat(c.Distance > 0f ? c.Distance : 15f)}, true, {(c.IgnoreImmunity ? "true" : "false")}, {(c.IsDrawIn ? "true" : "false")})");
                }
                else
                {
                    list.Add($"new Knockback({m}, {primaryAid}u, {FormatFloat(c.Distance > 0f ? c.Distance : 15f)}, true, {(c.IgnoreImmunity ? "true" : "false")}, {(c.IsDrawIn ? "true" : "false")})");
                }
                break;

            case "ForcedMarch":
                {
                    var s0 = c.StatusIds.Count > 0 ? c.StatusIds[0] : 0u;
                    var s1 = c.StatusIds.Count > 1 ? c.StatusIds[1] : 0u;
                    var s2 = c.StatusIds.Count > 2 ? c.StatusIds[2] : 0u;
                    var s3 = c.StatusIds.Count > 3 ? c.StatusIds[3] : 0u;
                    list.Add($"new ForcedMarch({m}, {s0}u, {s1}u, {s2}u, {s3}u, {FormatFloat(c.Distance > 0f ? c.Distance : 12f)})");
                    break;
                }

            case "Gaze":
                if (c.ActionIds.Count > 1)
                {
                    foreach (var aid in c.ActionIds.Take(6))
                        list.Add($"new Gaze({m}, {aid}u, {(c.Invert ? "true" : "false")})");
                }
                else
                {
                    list.Add($"new Gaze({m}, {primaryAid}u, {(c.Invert ? "true" : "false")})");
                }
                break;

            case "StayMove":
                {
                    var s0 = c.StatusIds.Count > 0 ? c.StatusIds[0] : 0u;
                    var s1 = c.StatusIds.Count > 1 ? c.StatusIds[1] : 0u;
                    var s2 = c.StatusIds.Count > 2 ? c.StatusIds[2] : 0u;
                    list.Add($"new StayMove({m}, {s0}u, {s1}u, {s2}u)");
                    break;
                }

            case "ThinIce":
                list.Add($"new ThinIce({m}, {(primarySid != 0u ? primarySid : 911u)}u, {FormatFloat(c.Distance > 0f ? c.Distance : 10f)})");
                break;

            case "TemporaryMisdirection":
                list.Add($"new TemporaryMisdirection({m}, {(primarySid != 0u ? primarySid : 1422u)}u)");
                break;

            case "DirectionalParry":
                list.Add($"new DirectionalParry({m}, {primarySid}u)");
                break;

            case "AddsPriority":
                list.Add($"new AddsPriority({m}, {primaryOid}u, {c.Priority})");
                break;

            case "CleansableDebuff":
                list.Add($"new CleansableDebuff({m}, {primarySid}u)");
                break;

            case "DispelHint":
                list.Add($"new DispelHint({m}, {primarySid}u)");
                break;
        }

        return list;
    }

    private static void EmitCustomNestedComponent(StringBuilder sb, ComponentIr comp)
    {
        var primaryAid = comp.ActionIds.Count > 0 ? comp.ActionIds[0] : 0u;
        var primarySid = comp.StatusIds.Count > 0 ? comp.StatusIds[0] : 0u;
        var primaryOid = comp.Oids.Count > 0 ? comp.Oids[0] : 0u;
        var radius = comp.Param1 > 0f ? comp.Param1 : 6f;
        var bbKey = comp.BlackboardWriteKeys.Count > 0
            ? comp.BlackboardWriteKeys[0]
            : (comp.BlackboardReadKeys.Count > 0 ? comp.BlackboardReadKeys[0] : string.Empty);

        sb.AppendLine($"    private sealed class {comp.GeneratedName} : EncounterComponent");
        sb.AppendLine("    {");
        if (comp.ActionIds.Count > 0)
            sb.AppendLine($"        private static readonly uint[] WatchedActions = [{string.Join(", ", comp.ActionIds.Take(12).Select(a => $"{a}u"))}];");
        if (comp.StatusIds.Count > 0)
            sb.AppendLine($"        private static readonly uint[] WatchedStatuses = [{string.Join(", ", comp.StatusIds.Take(8).Select(s => $"{s}u"))}];");
        if (comp.Oids.Count > 0)
            sb.AppendLine($"        private static readonly uint[] WatchedOids = [{string.Join(", ", comp.Oids.Take(8).Select(o => $"{o}u"))}];");
        if (!string.IsNullOrEmpty(bbKey))
            sb.AppendLine($"        private const string StateKey = \"{bbKey}\";");

        var usesFacing = comp.ShapeKind is "Cone" or "Rect" or "Cross";
        sb.AppendLine("        private bool _active;");
        sb.AppendLine("        private Vector2 _originXZ;");
        if (usesFacing)
            sb.AppendLine("        private float _facingRad;");
        sb.AppendLine("        private float _startSec;");
        sb.AppendLine("        private float _endSec;");
        sb.AppendLine();
        sb.AppendLine($"        public {comp.GeneratedName}(EncounterModule module)");
        sb.AppendLine("            : base(module)");
        sb.AppendLine("        {");
        sb.AppendLine("        }");

        if (comp.KeepOnPhaseChange)
        {
            sb.AppendLine();
            sb.AppendLine("        public override bool KeepOnPhaseChange => true;");
        }

        sb.AppendLine();
        sb.AppendLine("        public override void Reset()");
        sb.AppendLine("        {");
        sb.AppendLine("            _active = false;");
        sb.AppendLine("            _originXZ = Vector2.Zero;");
        if (usesFacing)
            sb.AppendLine("            _facingRad = 0f;");
        sb.AppendLine("            _startSec = 0f;");
        sb.AppendLine("            _endSec = 0f;");
        sb.AppendLine("        }");

        if (comp.ActionIds.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("        public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)");
            sb.AppendLine("        {");
            sb.AppendLine("            for (var i = 0; i < WatchedActions.Length; i++)");
            sb.AppendLine("            {");
            sb.AppendLine("                if (cast.ActionId != WatchedActions[i])");
            sb.AppendLine("                    continue;");
            sb.AppendLine("                _active = true;");
            sb.AppendLine("                _originXZ = cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : caster.PosXZ;");
            if (usesFacing)
                sb.AppendLine("                _facingRad = cast.RotationRad;");
            sb.AppendLine("                _startSec = nowSec;");
            sb.AppendLine("                _endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4f;");
            if (!string.IsNullOrEmpty(bbKey))
                sb.AppendLine("                Blackboard.SetInt64(StateKey, cast.ActionId);");
            sb.AppendLine("                return;");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine("        public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)");
            sb.AppendLine("        {");
            sb.AppendLine("            for (var i = 0; i < WatchedActions.Length; i++)");
            sb.AppendLine("            {");
            sb.AppendLine("                if (cast.ActionId == WatchedActions[i])");
            sb.AppendLine("                {");
            sb.AppendLine("                    _active = false;");
            sb.AppendLine("                    return;");
            sb.AppendLine("                }");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
        }

        if (comp.StatusIds.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("        public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)");
            sb.AppendLine("        {");
            sb.AppendLine("            for (var i = 0; i < WatchedStatuses.Length; i++)");
            sb.AppendLine("            {");
            sb.AppendLine("                if (status.StatusId != WatchedStatuses[i])");
            sb.AppendLine("                    continue;");
            sb.AppendLine("                _active = true;");
            sb.AppendLine("                _originXZ = actor.PosXZ;");
            sb.AppendLine("                _startSec = nowSec;");
            sb.AppendLine("                _endSec = nowSec + MathF.Max(1f, status.RemainingSec);");
            if (!string.IsNullOrEmpty(bbKey))
                sb.AppendLine("                Blackboard.SetInt64(StateKey, status.StatusId);");
            sb.AppendLine("                return;");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
        }

        if (comp.Oids.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("        public override void OnActorCreated(in EncounterActor actor, float nowSec)");
            sb.AppendLine("        {");
            sb.AppendLine("            for (var i = 0; i < WatchedOids.Length; i++)");
            sb.AppendLine("            {");
            sb.AppendLine("                if (actor.DataId != WatchedOids[i])");
            sb.AppendLine("                    continue;");
            sb.AppendLine("                _originXZ = actor.PosXZ;");
            if (!string.IsNullOrEmpty(bbKey))
                sb.AppendLine("                Blackboard.SetInt64(StateKey, actor.DataId);");
            sb.AppendLine("                return;");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
        }

        if (!string.IsNullOrEmpty(bbKey) && comp.ActionIds.Count == 0 && comp.StatusIds.Count == 0 && comp.Oids.Count == 0)
        {
            sb.AppendLine();
            sb.AppendLine("        public override void OnActivated()");
            sb.AppendLine("        {");
            sb.AppendLine("            Blackboard.SetInt64(StateKey, 1L);");
            sb.AppendLine("        }");
        }

        sb.AppendLine();
        sb.AppendLine("        public override void Update(in EncounterWorldView world)");
        sb.AppendLine("        {");
        sb.AppendLine("            if (_active && world.NowSec > _endSec + 0.15f)");
        sb.AppendLine("                _active = false;");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)");
        sb.AppendLine("        {");
        if (!string.IsNullOrEmpty(bbKey))
        {
            sb.AppendLine("            var persisted = Blackboard.GetInt64(StateKey);");
            sb.AppendLine("            if (!_active && persisted == 0L)");
            sb.AppendLine("                return;");
            sb.AppendLine("            if (!_active)");
            sb.AppendLine("                return;");
        }
        else
        {
            sb.AppendLine("            if (!_active)");
            sb.AppendLine("                return;");
        }

        var emitShape = comp.ShapeKind switch
        {
            "Donut" => $"SdkHazardSpec.Donut(_originXZ, {FormatFloat(comp.Param2 > 0f ? comp.Param2 : 4f)}, {FormatFloat(radius)}, _startSec, _endSec, id: {(primaryAid != 0u ? primaryAid : (primarySid != 0u ? primarySid : primaryOid))}u)",
            "Cone" => $"SdkHazardSpec.Cone(_originXZ, _facingRad, {FormatFloat(radius)}, {FormatFloat(comp.Param2 > 0f ? comp.Param2 : MathF.PI / 4f)}, _startSec, _endSec, id: {(primaryAid != 0u ? primaryAid : 9001u)}u)",
            "Rect" => $"SdkHazardSpec.Rect(_originXZ, _facingRad, {FormatFloat(radius)}, {FormatFloat(comp.Param2 > 0f ? comp.Param2 : 3f)}, _startSec, _endSec, {FormatFloat(comp.Param3)}, id: {(primaryAid != 0u ? primaryAid : 9002u)}u)",
            "Cross" => $"SdkHazardSpec.Cross(_originXZ, _facingRad, {FormatFloat(radius)}, {FormatFloat(comp.Param2 > 0f ? comp.Param2 : 3f)}, _startSec, _endSec, id: {(primaryAid != 0u ? primaryAid : 9003u)}u)",
            _ => $"SdkHazardSpec.Circle(_originXZ, {FormatFloat(radius)}, _startSec, _endSec, id: {(primaryAid != 0u ? primaryAid : (primarySid != 0u ? primarySid : 9000u))}u)"
        };
        sb.AppendLine($"            sink.SubmitHazard({emitShape});");
        sb.AppendLine("        }");
        sb.AppendLine("    }");
    }

    private static string GenerateDungeonFlowCode(
        DungeonDirectoryIr dungeon,
        List<EncounterModuleIr> bosses,
        LegacyDungeonIr? legacy,
        ZoneModuleIr? zone,
        string packNamespace,
        string flowClassName)
    {
        var sb = new StringBuilder(3072);
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("using System.Numerics;");
        sb.AppendLine("using AEAssist4.Trust.EncounterSdk;");
        sb.AppendLine("using AEAssist4.Trust.EncounterSdk.Flow;");
        sb.AppendLine();
        sb.AppendLine($"namespace {packNamespace};");
        sb.AppendLine();
        sb.AppendLine($"/// <summary>四人副本流式 NPC 流程模块：{dungeon.FolderName}（离线融合 Boss 机制边界、空间拓扑单调分段与职能矩阵生成）。</summary>");
        sb.AppendLine($"[DungeonFlow({dungeon.TerritoryId}u, \"{dungeon.DutyKey}\", ContentFinderConditionId = {dungeon.ContentFinderConditionId}u, MinLevel = {dungeon.MinLevel}, MaxLevel = {dungeon.MaxLevel}, SupportsTrust = {(dungeon.SupportsTrust ? "true" : "false")}, SupportsDutySupport = {(dungeon.SupportsDutySupport ? "true" : "false")}, SupportsDutyFinder = true)]");
        sb.AppendLine($"public sealed class {flowClassName} : DungeonFlowModule");
        sb.AppendLine("{");

        var fk = dungeon.FolderKey;
        var isSastasha = string.Equals(fk, "RealmReborn/Dungeon/D01Sastasha", StringComparison.OrdinalIgnoreCase);
        var isCopperbell = string.Equals(fk, "RealmReborn/Dungeon/D03Copperbell", StringComparison.OrdinalIgnoreCase);
        var isHaukke = string.Equals(fk, "RealmReborn/Dungeon/D06Haukke", StringComparison.OrdinalIgnoreCase);
        var isCuttersCry = string.Equals(fk, "RealmReborn/Dungeon/D09CuttersCry", StringComparison.OrdinalIgnoreCase);
        var isAurumVale = string.Equals(fk, "RealmReborn/Dungeon/D12AurumVale", StringComparison.OrdinalIgnoreCase);
        var isKeeperOfTheLake = string.Equals(fk, "RealmReborn/Dungeon/D29KeeperOfTheLake", StringComparison.OrdinalIgnoreCase);

        if (isSastasha)
        {
            // 沙斯塔夏溶洞专属：血字备忘录 -> 对应颜色珊瑚开关动态解析（源自 D01Sastasha ZoneModule）
            sb.AppendLine("    /// <summary>蓝色血字备忘录 DataId。</summary>");
            sb.AppendLine("    public const uint BloodyMemoBlueOid = 0x1E8554u;");
            sb.AppendLine("    /// <summary>红色血字备忘录 DataId。</summary>");
            sb.AppendLine("    public const uint BloodyMemoRedOid = 0x1E8A8Cu;");
            sb.AppendLine("    /// <summary>绿色血字备忘录 DataId。</summary>");
            sb.AppendLine("    public const uint BloodyMemoGreenOid = 0x1E8A8Du;");
            sb.AppendLine("    /// <summary>蓝色珊瑚机关 DataId。</summary>");
            sb.AppendLine("    public const uint CoralBlueOid = 0x1E8555u;");
            sb.AppendLine("    /// <summary>红色珊瑚机关 DataId。</summary>");
            sb.AppendLine("    public const uint CoralRedOid = 0x1E8556u;");
            sb.AppendLine("    /// <summary>绿色珊瑚机关 DataId。</summary>");
            sb.AppendLine("    public const uint CoralGreenOid = 0x1E8557u;");
            sb.AppendLine("    /// <summary>隐藏开关 DataId。</summary>");
            sb.AppendLine("    public const uint InconspicuousSwitchOid = 0x1E8558u;");
            sb.AppendLine("    /// <summary>动态珊瑚目标黑板键名。</summary>");
            sb.AppendLine("    public const string CoralBlackboardKey = \"sastasha_coral_data_id\";");
            sb.AppendLine();
        }
        else if (isHaukke)
        {
            // 静语庄园专属：庄园钥匙与老二后 Return 返回大厅
            sb.AppendLine("    /// <summary>静语庄园小钥匙 DataId。</summary>");
            sb.AppendLine("    public const uint TinyKeyOid = 0x1E855Bu;");
            sb.AppendLine("    /// <summary>静语庄园黄石竹钥匙 DataId。</summary>");
            sb.AppendLine("    public const uint YellowKeyOid = 0x1E855Cu;");
            sb.AppendLine("    /// <summary>静语庄园血书纸片 DataId。</summary>");
            sb.AppendLine("    public const uint BloodyParchmentOid = 0x1E855Eu;");
            sb.AppendLine("    /// <summary>静语庄园封印结界门 DataId。</summary>");
            sb.AppendLine("    public const uint SealedBarrierOid = 0x1E8562u;");
            sb.AppendLine("    /// <summary>已返回大厅标记黑板键名。</summary>");
            sb.AppendLine("    public const string LobbyReturnedKey = \"haukke_returned_lobby\";");
            sb.AppendLine();
        }
        else if (isCopperbell)
        {
            // 铜铃铜山专属：火药与爆破装置 + 升降梯
            sb.AppendLine("    /// <summary>铜铃铜山爆破火药 DataId。</summary>");
            sb.AppendLine("    public const uint FiresandOid = 0x1E8570u;");
            sb.AppendLine("    /// <summary>铜铃铜山爆破装置 DataId。</summary>");
            sb.AppendLine("    public const uint BlastingDeviceOid = 0x1E8571u;");
            sb.AppendLine("    /// <summary>铜铃铜山升降梯机关 DataId。</summary>");
            sb.AppendLine("    public const uint LiftLeverOid = 0x1E8572u;");
            sb.AppendLine();
        }
        else if (isCuttersCry)
        {
            // 樵鸣洞专属：流沙传送门
            sb.AppendLine("    /// <summary>樵鸣洞流沙传送漩涡 DataId。</summary>");
            sb.AppendLine("    public const uint QuicksandOid = 0x1E85A3u;");
            sb.AppendLine();
        }
        else if (isAurumVale)
        {
            // 黄金谷专属：魔界花果实净化黄毒/毛刺层数
            sb.AppendLine("    /// <summary>黄金谷魔界花果实 DataId。</summary>");
            sb.AppendLine("    public const uint MorbolFruitOid = 0x1E8621u;");
            sb.AppendLine("    /// <summary>黄金肺异常状态 StatusId。</summary>");
            sb.AppendLine("    public const uint GoldLungStatusId = 302u;");
            sb.AppendLine("    /// <summary>毛刺异常状态 StatusId。</summary>");
            sb.AppendLine("    public const uint BurrsStatusId = 303u;");
            sb.AppendLine("    /// <summary>果实净化就绪黑板键名。</summary>");
            sb.AppendLine("    public const string FruitReadyKey = \"aurum_vale_fruit_ready\";");
            sb.AppendLine();
        }
        else if (zone is not null && zone.Oids.Count > 0)
        {
            sb.AppendLine("    /// <summary>区域谜题关联物件 DataId 集合。</summary>");
            sb.AppendLine($"    public static readonly uint[] ZonePuzzleOids = [{string.Join(", ", zone.Oids.Values.Take(12).Select(o => $"0x{o:X}u"))}];");
            sb.AppendLine();
        }

        if (legacy is not null)
        {
            if (legacy.WhitelistActionIds.Count > 0)
            {
                sb.AppendLine("    /// <summary>旧版配置净化抽取的强制规避技能白名单。</summary>");
                sb.AppendLine($"    public static readonly uint[] LegacyWhitelistActionIds = [{string.Join(", ", legacy.WhitelistActionIds.Select(a => $"{a}u"))}];");
            }
            if (legacy.BlacklistActionIds.Count > 0)
            {
                sb.AppendLine("    /// <summary>旧版配置净化抽取的忽略危险区技能黑名单。</summary>");
                sb.AppendLine($"    public static readonly uint[] LegacyBlacklistActionIds = [{string.Join(", ", legacy.BlacklistActionIds.Select(a => $"{a}u"))}];");
            }
            if (legacy.AvoidSpellActionIds.Count > 0)
            {
                sb.AppendLine("    /// <summary>旧版配置净化抽取的怪物需规避技能列表。</summary>");
                sb.AppendLine($"    public static readonly uint[] LegacyAvoidSpellActionIds = [{string.Join(", ", legacy.AvoidSpellActionIds.Select(a => $"{a}u"))}];");
            }
            if (legacy.WhitelistActionIds.Count > 0 || legacy.BlacklistActionIds.Count > 0 || legacy.AvoidSpellActionIds.Count > 0)
                sb.AppendLine();
        }

        sb.AppendLine("    /// <inheritdoc />");
        sb.AppendLine("    public override void Configure(IDungeonFlowBuilder flow)");
        sb.AppendLine("    {");

        // 区分低级本保守 SinglePack 与满级/7.x 高容错本 WallToWall；非 T 一律严格 NpcTankLead + DragAggroToNpcTank=true
        var isDawntrailTrust = string.Equals(dungeon.Expansion, "Dawntrail", StringComparison.OrdinalIgnoreCase) && dungeon.SupportsTrust;
        var isHighToleranceCapstone = !isAurumVale && (
            isDawntrailTrust ||
            dungeon.MinLevel >= 90 ||
            (dungeon.MaxLevel >= 90 && dungeon.SupportsTrust) ||
            (dungeon.MinLevel >= 71 && legacy?.PrefersWallToWall == true));
        var isLowLevelArr = dungeon.MaxLevel <= 50 || isAurumVale;

        var tankPolicy = isHighToleranceCapstone ? "PullPolicy.WallToWall" : "PullPolicy.SinglePack";
        var tankHealerDist = isLowLevelArr ? "20f" : "24f";
        var tankWaitMp = isLowLevelArr ? "0.3f" : (isHighToleranceCapstone ? "0.22f" : "0.25f");
        var nonTankHealerDist = isLowLevelArr ? "22f" : "25f";

        sb.AppendLine("        flow");
        sb.AppendLine("            .ConfigureRole(NpcRoleCategory.Tank, new NpcRoleBehaviorProfile");
        sb.AppendLine("            {");
        sb.AppendLine("                Role = NpcRoleCategory.Tank,");
        sb.AppendLine($"                PreferredPullPolicy = {tankPolicy},");
        sb.AppendLine($"                MaxNpcHealerDistanceYalms = {tankHealerDist},");
        sb.AppendLine("                FollowOffsetFromNpcTankYalms = 4.0f,");
        sb.AppendLine("                DragAggroToNpcTank = false,");
        sb.AppendLine("                FollowNpcOracleWeight = 0.35f,");
        sb.AppendLine("                EngageDistanceYalms = 18f,");
        sb.AppendLine($"                WaitForHealerMpRatio = {tankWaitMp},");
        sb.AppendLine("                UseSprintBetweenPulls = true");
        sb.AppendLine("            })");
        sb.AppendLine("            .ConfigureRole(NpcRoleCategory.Healer, new NpcRoleBehaviorProfile");
        sb.AppendLine("            {");
        sb.AppendLine("                Role = NpcRoleCategory.Healer,");
        sb.AppendLine("                PreferredPullPolicy = PullPolicy.NpcTankLead,");
        sb.AppendLine("                MaxNpcHealerDistanceYalms = 30f,");
        sb.AppendLine("                FollowOffsetFromNpcTankYalms = -6.0f,");
        sb.AppendLine("                DragAggroToNpcTank = true,");
        sb.AppendLine("                FollowNpcOracleWeight = 0.65f,");
        sb.AppendLine("                EngageDistanceYalms = 22f,");
        sb.AppendLine("                WaitForHealerMpRatio = 0.2f,");
        sb.AppendLine("                UseSprintBetweenPulls = true");
        sb.AppendLine("            })");
        sb.AppendLine("            .ConfigureRole(NpcRoleCategory.Melee, new NpcRoleBehaviorProfile");
        sb.AppendLine("            {");
        sb.AppendLine("                Role = NpcRoleCategory.Melee,");
        sb.AppendLine("                PreferredPullPolicy = PullPolicy.NpcTankLead,");
        sb.AppendLine($"                MaxNpcHealerDistanceYalms = {nonTankHealerDist},");
        sb.AppendLine("                FollowOffsetFromNpcTankYalms = -2.5f,");
        sb.AppendLine("                DragAggroToNpcTank = true,");
        sb.AppendLine("                FollowNpcOracleWeight = 0.55f,");
        sb.AppendLine("                EngageDistanceYalms = 15f,");
        sb.AppendLine("                WaitForHealerMpRatio = 0.2f,");
        sb.AppendLine("                UseSprintBetweenPulls = true");
        sb.AppendLine("            })");
        sb.AppendLine("            .ConfigureRole(NpcRoleCategory.Ranged, new NpcRoleBehaviorProfile");
        sb.AppendLine("            {");
        sb.AppendLine("                Role = NpcRoleCategory.Ranged,");
        sb.AppendLine("                PreferredPullPolicy = PullPolicy.NpcTankLead,");
        sb.AppendLine($"                MaxNpcHealerDistanceYalms = {nonTankHealerDist},");
        sb.AppendLine("                FollowOffsetFromNpcTankYalms = -7.0f,");
        sb.AppendLine("                DragAggroToNpcTank = true,");
        sb.AppendLine("                FollowNpcOracleWeight = 0.65f,");
        sb.AppendLine("                EngageDistanceYalms = 24f,");
        sb.AppendLine("                WaitForHealerMpRatio = 0.2f,");
        sb.AppendLine("                UseSprintBetweenPulls = true");
        sb.AppendLine("            })");
        sb.AppendLine("            .ConfigureRole(NpcRoleCategory.Caster, new NpcRoleBehaviorProfile");
        sb.AppendLine("            {");
        sb.AppendLine("                Role = NpcRoleCategory.Caster,");
        sb.AppendLine("                PreferredPullPolicy = PullPolicy.NpcTankLead,");
        sb.AppendLine($"                MaxNpcHealerDistanceYalms = {nonTankHealerDist},");
        sb.AppendLine("                FollowOffsetFromNpcTankYalms = -8.0f,");
        sb.AppendLine("                DragAggroToNpcTank = true,");
        sb.AppendLine("                FollowNpcOracleWeight = 0.65f,");
        sb.AppendLine("                EngageDistanceYalms = 24f,");
        sb.AppendLine("                WaitForHealerMpRatio = 0.2f,");
        sb.AppendLine("                UseSprintBetweenPulls = false");
        sb.AppendLine("            })");

        // 计算每个 Boss 的有效场地中心（优先 BossModReborn 静态求值结果，其次旧配置 BossArea 或精选真坐标）
        var resolvedArenas = ResolveDungeonBossArenas(dungeon, bosses, legacy);
        var segmentedPulls = BuildMonotonicPullSegments(bosses.Count, resolvedArenas, legacy);
        var validInteracts = (legacy?.InteractIntents ?? []).Where(i => i.DataId != 0u).ToList();
        var bossCount = bosses.Count;

        if (bossCount == 0)
        {
            var firstPull = segmentedPulls.SelectMany(s => s).FirstOrDefault();
            var pos = firstPull is not null
                ? $"new Vector3({FormatFloat(firstPull.X)}, {FormatFloat(firstPull.Y)}, {FormatFloat(firstPull.Z)})"
                : "Vector3.Zero";
            sb.AppendLine($"            .AddPull(\"pull_1\", {pos}, PullPolicy.NpcTankLead);");
        }
        else
        {
            var pullCounter = 0;
            var interactCursor = 0;

            for (var bIdx = 0; bIdx < bossCount; bIdx++)
            {
                var boss = bosses[bIdx];
                var arena = resolvedArenas[bIdx];
                var segPulls = bIdx < segmentedPulls.Count ? segmentedPulls[bIdx] : [];
                var bossNodeId = $"boss_{bIdx + 1}_{boss.ModuleKey}";

                // 静语庄园老二后插入 Return 回大厅分支门与过场节点（直达老三前）
                if (isHaukke && bIdx == 2)
                {
                    var nextAfterReturn = segPulls.Count > 0 ? $"pull_{pullCounter + 1}" : $"pull_before_boss_{bIdx + 1}";
                    sb.AppendLine($"            .AddBranchGate(\"haukke_return_gate\", LobbyReturnedKey, static (in _, bb) => bb.GetFlag(LobbyReturnedKey), \"{nextAfterReturn}\", \"haukke_return_lobby\")");
                    sb.AppendLine("            .AddTransition(\"haukke_return_lobby\", TransitionKind.ReturnSpell, new Vector3(16.29f, -18.8f, 0.57f), interactDataId: 0u, expectedTargetPos: new Vector3(73.3f, 0f, 0f), timeoutSec: 15f)");
                    sb.AppendLine("            .AddInteract(\"haukke_sealed_barrier\", SealedBarrierOid, new Vector3(47.61f, 9.3f, -0.44f), inCombatAllowed: false, requiresYesNo: false)");
                }

                // 铜铃铜山老一前插入升降梯与爆破装置交互
                if (isCopperbell && bIdx == 0)
                {
                    sb.AppendLine("            .AddTransition(\"copperbell_lift\", TransitionKind.Lift, new Vector3(-22f, 0f, 12f), interactDataId: LiftLeverOid, expectedTargetPos: new Vector3(-22f, -18f, 12f), timeoutSec: 20f)");
                }
                else if (isCopperbell && bIdx == 1)
                {
                    sb.AppendLine("            .AddInteract(\"copperbell_blasting_device\", BlastingDeviceOid, new Vector3(48f, -18f, -14f), inCombatAllowed: false, requiresYesNo: true)");
                }

                // 樵鸣洞老一后与老二后插入流沙传送过场节点
                if (isCuttersCry && bIdx == 1)
                {
                    sb.AppendLine("            .AddTransition(\"cutters_quicksand_1\", TransitionKind.ZoneChange, new Vector3(115f, -3f, -155f), interactDataId: QuicksandOid, expectedTargetPos: new Vector3(-135f, -3f, 130f), timeoutSec: 15f)");
                }
                else if (isCuttersCry && bIdx == 2)
                {
                    sb.AppendLine("            .AddTransition(\"cutters_quicksand_2\", TransitionKind.ZoneChange, new Vector3(-135f, -3f, -185f), interactDataId: QuicksandOid, expectedTargetPos: new Vector3(-185f, -3f, -210f), timeoutSec: 15f)");
                }

                // 幻龙残骸老二后插入捷径传送点
                if (isKeeperOfTheLake && bIdx == 2)
                {
                    sb.AppendLine("            .AddTransition(\"keeper_airship_shortcut\", TransitionKind.Shortcut, new Vector3(0f, 0f, -95f), interactDataId: 0u, expectedTargetPos: new Vector3(0f, 15f, -140f), timeoutSec: 15f)");
                }

                // 在每个 Boss 前插入拓扑单调的小怪拉怪节点（已剔除 Boss 场地内部及 <8y 冗余点）
                if (segPulls.Count > 0)
                {
                    foreach (var p in segPulls)
                    {
                        pullCounter++;
                        sb.AppendLine($"            .AddPull(\"pull_{pullCounter}\", new Vector3({FormatFloat(p.X)}, {FormatFloat(p.Y)}, {FormatFloat(p.Z)}), PullPolicy.NpcTankLead)");
                    }
                }
                else
                {
                    var offsetZ = arena.HalfWidthOrRadius + 6f;
                    var approachX = arena.CenterX;
                    var approachZ = arena.CenterZ + MathF.Min(26f, offsetZ);
                    sb.AppendLine($"            .AddPull(\"pull_before_boss_{bIdx + 1}\", new Vector3({FormatFloat(approachX)}, 0f, {FormatFloat(approachZ)}), PullPolicy.NpcTankLead)");
                }

                // 沙斯塔夏老一前插入血字备忘录 -> 动态珊瑚交互 -> 隐藏开关
                if (isSastasha && bIdx == 0)
                {
                    sb.AppendLine("            .AddDynamicInteract(\"sastasha_touch_coral\", CoralBlackboardKey, inCombatAllowed: false, requiresYesNo: true)");
                    sb.AppendLine("            .AddInteract(\"sastasha_hidden_switch\", InconspicuousSwitchOid, new Vector3(64.485f, 32.716f, -32.406f), inCombatAllowed: false, requiresYesNo: false)");
                }
                else if (isHaukke && bIdx == 0)
                {
                    sb.AppendLine("            .AddInteract(\"haukke_tiny_key\", TinyKeyOid, new Vector3(70.927f, 0f, 29.603f), inCombatAllowed: false, requiresYesNo: false)");
                }
                else if (isHaukke && bIdx == 1)
                {
                    sb.AppendLine("            .AddInteract(\"haukke_yellow_key\", YellowKeyOid, new Vector3(-11.668f, -18.8f, 51.226f), inCombatAllowed: false, requiresYesNo: false)");
                }
                else if (interactCursor < validInteracts.Count)
                {
                    var inter = validInteracts[interactCursor++];
                    sb.AppendLine($"            .AddInteract(\"interact_{interactCursor}\", {inter.DataId}u, new Vector3({FormatFloat(inter.Position.X)}, {FormatFloat(inter.Position.Y)}, {FormatFloat(inter.Position.Z)}), inCombatAllowed: false, requiresYesNo: {(inter.RequiresYesNo ? "true" : "false")})");
                }

                var boundsExpr = FormatArenaBounds(arena);
                var engagePos = $"new Vector3({FormatFloat(arena.CenterX)}, 0f, {FormatFloat(arena.CenterZ)})";
                var suffix = bIdx == bossCount - 1 ? ";" : string.Empty;
                sb.AppendLine($"            .AddBoss<{boss.GeneratedClassName}>(\"{bossNodeId}\", {boss.PrimaryActorOid}u, {boundsExpr}, {engagePos}, waitForNpcParty: true, followNpcOracleWeight: 0.6f, bossModuleKey: \"{boss.ModuleKey}\"){suffix}");
            }
        }

        sb.AppendLine("    }");

        if (isSastasha)
        {
            sb.AppendLine();
            sb.AppendLine("    /// <inheritdoc />");
            sb.AppendLine("    public override void OnFrame(");
            sb.AppendLine("        in DungeonFlowWorldView world,");
            sb.AppendLine("        DungeonFlowBlackboard blackboard,");
            sb.AppendLine("        IDungeonFlowCommandSink commands)");
            sb.AppendLine("    {");
            sb.AppendLine("        if (blackboard.GetInt64(CoralBlackboardKey) == 0L)");
            sb.AppendLine("        {");
            sb.AppendLine("            for (var i = 0; i < world.NearbyActors.Length; i++)");
            sb.AppendLine("            {");
            sb.AppendLine("                var actor = world.NearbyActors[i];");
            sb.AppendLine("                if (!actor.IsTargetable)");
            sb.AppendLine("                    continue;");
            sb.AppendLine("                var coralOid = actor.DataId switch");
            sb.AppendLine("                {");
            sb.AppendLine("                    BloodyMemoBlueOid => CoralBlueOid,");
            sb.AppendLine("                    BloodyMemoRedOid => CoralRedOid,");
            sb.AppendLine("                    BloodyMemoGreenOid => CoralGreenOid,");
            sb.AppendLine("                    _ => 0u");
            sb.AppendLine("                };");
            sb.AppendLine("                if (coralOid != 0u)");
            sb.AppendLine("                {");
            sb.AppendLine("                    blackboard.SetInt64(CoralBlackboardKey, coralOid);");
            sb.AppendLine("                    break;");
            sb.AppendLine("                }");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
        }
        else if (isHaukke)
        {
            sb.AppendLine();
            sb.AppendLine("    /// <inheritdoc />");
            sb.AppendLine("    public override void OnFrame(");
            sb.AppendLine("        in DungeonFlowWorldView world,");
            sb.AppendLine("        DungeonFlowBlackboard blackboard,");
            sb.AppendLine("        IDungeonFlowCommandSink commands)");
            sb.AppendLine("    {");
            sb.AppendLine("        // 检测到玩家已返回一楼大厅入口附近（Y >= -2 且 X > 45）时置位黑板标记，跳过重复 Return");
            sb.AppendLine("        if (world.Player.PositionYalms.Y >= -2f && world.Player.PositionYalms.X > 45f &&");
            sb.AppendLine("            string.Equals(world.CurrentNodeId, \"haukke_return_lobby\", StringComparison.Ordinal))");
            sb.AppendLine("        {");
            sb.AppendLine("            blackboard.SetFlag(LobbyReturnedKey, true);");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
        }
        else if (isAurumVale)
        {
            sb.AppendLine();
            sb.AppendLine("    /// <inheritdoc />");
            sb.AppendLine("    public override void OnFrame(");
            sb.AppendLine("        in DungeonFlowWorldView world,");
            sb.AppendLine("        DungeonFlowBlackboard blackboard,");
            sb.AppendLine("        IDungeonFlowCommandSink commands)");
            sb.AppendLine("    {");
            sb.AppendLine("        for (var i = 0; i < world.NearbyActors.Length; i++)");
            sb.AppendLine("        {");
            sb.AppendLine("            var actor = world.NearbyActors[i];");
            sb.AppendLine("            if (actor.IsTargetable && actor.DataId == MorbolFruitOid)");
            sb.AppendLine("            {");
            sb.AppendLine("                blackboard.SetFlag(FruitReadyKey, true);");
            sb.AppendLine("                return;");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
        }

        sb.AppendLine("}");
        return sb.ToString();
    }

    private static List<ArenaBoundsIr> ResolveDungeonBossArenas(
        DungeonDirectoryIr dungeon,
        List<EncounterModuleIr> bosses,
        LegacyDungeonIr? legacy)
    {
        var result = new List<ArenaBoundsIr>(bosses.Count);
        for (var i = 0; i < bosses.Count; i++)
        {
            var boss = bosses[i];
            var arena = new ArenaBoundsIr
            {
                Shape = boss.Arena.Shape,
                CenterX = boss.Arena.CenterX,
                CenterZ = boss.Arena.CenterZ,
                HalfWidthOrRadius = boss.Arena.HalfWidthOrRadius,
                HalfLength = boss.Arena.HalfLength,
                RotationRad = boss.Arena.RotationRad,
                PolygonVertices = boss.Arena.PolygonVertices,
                CutoutCenterX = boss.Arena.CutoutCenterX,
                CutoutCenterZ = boss.Arena.CutoutCenterZ,
                CutoutRadiusOrHalfWidth = boss.Arena.CutoutRadiusOrHalfWidth,
                CutoutHalfLength = boss.Arena.CutoutHalfLength,
                IsDynamicCenter = boss.Arena.IsDynamicCenter
            };

            // 若 BossModReborn 使用动态中心 primary.Position（如溶洞麦迪逊船长），优先使用净化旧配置 BossArea 或精选准确坐标
            if (arena.CenterX == 0f && arena.CenterZ == 0f && arena.IsDynamicCenter)
            {
                if (legacy is not null && i < legacy.BossAreas.Count &&
                    (legacy.BossAreas[i].Center.X != 0f || legacy.BossAreas[i].Center.Z != 0f))
                {
                    arena.CenterX = legacy.BossAreas[i].Center.X;
                    arena.CenterZ = legacy.BossAreas[i].Center.Z;
                    if (legacy.BossAreas[i].Radius >= 8f)
                        arena.HalfWidthOrRadius = legacy.BossAreas[i].Radius;
                }
                else if (string.Equals(boss.ClassName, "D012CaptainMadison", StringComparison.Ordinal))
                {
                    arena.CenterX = -121.5f;
                    arena.CenterZ = 165.0f;
                    arena.HalfWidthOrRadius = 20f;
                }
                else if (string.Equals(boss.ClassName, "D012CaptainMadisonSecond", StringComparison.Ordinal))
                {
                    arena.CenterX = -189.0f;
                    arena.CenterZ = 260.0f;
                    arena.HalfWidthOrRadius = 20f;
                }
            }

            result.Add(arena);
        }
        return result;
    }

    private static List<List<Vec3Ir>> BuildMonotonicPullSegments(
        int bossCount,
        List<ArenaBoundsIr> arenas,
        LegacyDungeonIr? legacy)
    {
        var segments = new List<List<Vec3Ir>>(Math.Max(1, bossCount));
        for (var i = 0; i < Math.Max(1, bossCount); i++)
            segments.Add([]);

        if (legacy is null)
            return segments;

        bool IsInsideBossArena(Vec3Ir p)
        {
            for (var i = 0; i < arenas.Count; i++)
            {
                var a = arenas[i];
                if (a.CenterX == 0f && a.CenterZ == 0f)
                    continue;
                var r = MathF.Max(a.HalfWidthOrRadius, a.HalfLength) + 2f;
                var dx = p.X - a.CenterX;
                var dz = p.Z - a.CenterZ;
                if ((dx * dx) + (dz * dz) <= r * r)
                    return true;
            }
            return false;
        }

        static bool IsTooClose(Vec3Ir a, Vec3Ir b)
        {
            var dx = a.X - b.X;
            var dz = a.Z - b.Z;
            return (dx * dx) + (dz * dz) < 64f; // < 8y
        }

        // 优先使用单条最佳净路径已按 AgainstBoss 切分好的分段拉怪序列
        var hasNonEmptySegments = legacy.PullSegments.Any(s => s.Count > 0);
        if (hasNonEmptySegments && bossCount > 0)
        {
            var srcCount = legacy.PullSegments.Count;
            Vec3Ir? lastKept = null;
            for (var sIdx = 0; sIdx < srcCount; sIdx++)
            {
                var targetBossIdx = Math.Clamp(sIdx, 0, bossCount - 1);
                foreach (var p in legacy.PullSegments[sIdx])
                {
                    if (IsInsideBossArena(p))
                        continue;
                    if (lastKept is not null && IsTooClose(lastKept, p))
                        continue;
                    segments[targetBossIdx].Add(p);
                    lastKept = p;
                }
            }
        }
        else if (legacy.PullPositions.Count > 0 && bossCount > 0)
        {
            // 按入口 -> Boss 1 -> Boss 2 -> ... -> Boss N 单调投影分配，严禁向后回跳
            var prevBossIdx = 0;
            Vec3Ir? lastKept = null;
            foreach (var p in legacy.PullPositions)
            {
                if (IsInsideBossArena(p))
                    continue;
                if (lastKept is not null && IsTooClose(lastKept, p))
                    continue;

                var bestIdx = prevBossIdx;
                var bestDistSq = float.MaxValue;
                for (var b = prevBossIdx; b < bossCount; b++)
                {
                    var a = arenas[b];
                    if (a.CenterX == 0f && a.CenterZ == 0f)
                        continue;
                    var dx = p.X - a.CenterX;
                    var dz = p.Z - a.CenterZ;
                    var dSq = (dx * dx) + (dz * dz);
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestIdx = b;
                    }
                }

                prevBossIdx = bestIdx;
                segments[bestIdx].Add(p);
                lastKept = p;
            }
        }

        // 每段最多保留 3 个代表性聚怪锚点，保持拓扑简洁且不丢失走廊推进
        for (var i = 0; i < segments.Count; i++)
        {
            if (segments[i].Count > 3)
            {
                var src = segments[i];
                segments[i] = [src[0], src[src.Count / 2], src[^1]];
            }
        }

        return segments;
    }

    private static void EmitEnumIfNotEmpty(StringBuilder sb, string enumName, string docZh, Dictionary<string, uint> map)
    {
        if (map.Count == 0)
            return;

        sb.AppendLine($"    /// <summary>{docZh}</summary>");
        sb.AppendLine($"    public enum {enumName} : uint");
        sb.AppendLine("    {");
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var kv in map)
        {
            var id = SanitizeEnumMember(kv.Key, used);
            sb.AppendLine($"        {id} = 0x{kv.Value:X}u,");
        }
        sb.AppendLine("    }");
        sb.AppendLine();
    }

    private static string FormatArenaBounds(ArenaBoundsIr arena)
    {
        var cx = FormatFloat(arena.CenterX);
        var cz = FormatFloat(arena.CenterZ);
        var r = FormatFloat(arena.HalfWidthOrRadius > 0.5f ? arena.HalfWidthOrRadius : 20f);
        var hl = FormatFloat(arena.HalfLength > 0.5f ? arena.HalfLength : (arena.HalfWidthOrRadius > 0.5f ? arena.HalfWidthOrRadius : 20f));
        var rot = FormatFloat(arena.RotationRad);

        return arena.Shape switch
        {
            "Unbounded" => "SdkArenaBounds.Unbounded()",
            "Rect" or "Square" => $"SdkArenaBounds.Rect(new Vector2({cx}, {cz}), {r}, {hl}, {rot})",
            "ConvexPolygon" when arena.PolygonVertices.Count is >= 3 and <= 8 =>
                $"SdkArenaBounds.ConvexPolygon([{string.Join(", ", arena.PolygonVertices.Select(v => $"new Vector2({FormatFloat(v.X)}, {FormatFloat(v.Z)})"))}])",
            "CustomDiff" =>
                $"SdkArenaBounds.CustomDiff(new Vector2({cx}, {cz}), {r}, {hl}, new Vector2({FormatFloat(arena.CutoutCenterX)}, {FormatFloat(arena.CutoutCenterZ)}), {FormatFloat(arena.CutoutRadiusOrHalfWidth > 0.5f ? arena.CutoutRadiusOrHalfWidth : 4f)}, {FormatFloat(arena.CutoutHalfLength)})",
            _ => $"SdkArenaBounds.Circle(new Vector2({cx}, {cz}), {r})"
        };
    }

    private static string MapSdkHazardShape(string shapeKind) => shapeKind switch
    {
        "Donut" => "SdkHazardShape.Donut",
        "Cone" => "SdkHazardShape.Cone",
        "DonutSector" => "SdkHazardShape.DonutSector",
        "Rect" => "SdkHazardShape.Rect",
        "Cross" => "SdkHazardShape.Cross",
        "Capsule" => "SdkHazardShape.Capsule",
        _ => "SdkHazardShape.Circle"
    };

    private static string FormatFloat(float v)
    {
        if (!float.IsFinite(v))
            return "0f";
        var rounded = MathF.Round(v, 3);
        if (MathF.Abs(rounded) < 1e-4f)
            return "0f";
        return rounded.ToString("0.###", CultureInfo.InvariantCulture) + "f";
    }

    private static string EscapeString(string s) =>
        s.Replace("\\", string.Empty).Replace("\"", string.Empty);

    private static string SanitizeTypeName(string raw)
    {
        var s = BossModExtractor.SanitizeIdentifier(raw);
        if (CSharpKeywords.Contains(s))
            s = $"M{s}";
        return s;
    }

    private static string SanitizeEnumMember(string raw, HashSet<string> used)
    {
        var s = BossModExtractor.SanitizeIdentifier(raw);
        if (CSharpKeywords.Contains(s) || ReservedMemberNames.Contains(s))
            s = $"E_{s}";
        return EnsureUniqueName(s, used);
    }

    private static string EnsureUniqueName(string baseName, HashSet<string> used)
    {
        if (used.Add(baseName))
            return baseName;
        for (var i = 2; ; i++)
        {
            var candidate = $"{baseName}_{i}";
            if (used.Add(candidate))
                return candidate;
        }
    }

    private static string BuildSafeSubFolder(string relativeDir)
    {
        if (string.IsNullOrWhiteSpace(relativeDir))
            return string.Empty;

        var parts = relativeDir.Split('/', StringSplitOptions.RemoveEmptyEntries);
        // 丢弃前两层（Expansion/Category 已体现在包名里），保留具体副本/模块子目录
        var start = parts.Length > 2 ? 2 : 0;
        var clean = new List<string>();
        for (var i = start; i < parts.Length; i++)
            clean.Add(BossModExtractor.SanitizeIdentifier(parts[i]));
        return Path.Combine(clean.ToArray());
    }

    private static string DeterministicGuid(string seed)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"AEAssist4.TrustPacks::{seed}"));
        var bytes = new byte[16];
        Array.Copy(hash, bytes, 16);
        return $"{{{new Guid(bytes).ToString().ToUpperInvariant()}}}";
    }

    private static string ComputeSha256Hex(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        var hash = SHA256.HashData(stream);
        return Convert.ToHexStringLower(hash);
    }
}
