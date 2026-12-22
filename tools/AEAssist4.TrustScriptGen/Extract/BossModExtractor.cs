using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using AEAssist4.TrustScriptGen.Generate;
using AEAssist4.TrustScriptGen.Models;

namespace AEAssist4.TrustScriptGen.Extract;

/// <summary>
/// 离线 Roslyn 批量抽取器：解析 BossModReborn 全部模块目录（592+ 目录 / 3,200+ .cs 文件），
/// 提取 [ModuleInfo] / [ZoneModuleInfo]、OID/AID/SID/IconID/TetherID、ArenaBounds、
/// StateMachine 阶段与状态拓扑、33+ 类标准组件真实构造参数以及跨阶段依赖边。
/// </summary>
public sealed class BossModExtractor
{
    private readonly string _bossModModulesRoot;
    private readonly DutyMetadataCatalog _metadata;

    private static readonly Regex LeadingDigitsRegex = new(@"(\d+)", RegexOptions.Compiled);

    /// <summary>构造 BossModReborn 离线抽取器。</summary>
    public BossModExtractor(string bossModModulesRoot, DutyMetadataCatalog metadata)
    {
        _bossModModulesRoot = bossModModulesRoot;
        _metadata = metadata;
    }

    /// <summary>执行全量目录扫描与 Roslyn 语法抽取。</summary>
    public void ExtractInto(ExtractionCatalogIr catalog)
    {
        if (!Directory.Exists(_bossModModulesRoot))
            throw new DirectoryNotFoundException($"BossModReborn modules directory not found: {_bossModModulesRoot}");

        var allCsFiles = Directory.GetFiles(_bossModModulesRoot, "*.cs", SearchOption.AllDirectories);
        Array.Sort(allCsFiles, StringComparer.OrdinalIgnoreCase);
        catalog.ScannedCsFiles = allCsFiles.Length;

        // 1. 按命名空间与相对目录索引全部语法树
        var parsedFiles = new List<ParsedFile>(allCsFiles.Length);
        var moduleDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in allCsFiles)
        {
            var relPath = Path.GetRelativePath(_bossModModulesRoot, file).Replace('\\', '/');
            var relDir = Path.GetDirectoryName(relPath)?.Replace('\\', '/') ?? string.Empty;
            if (!string.IsNullOrEmpty(relDir))
                moduleDirs.Add(relDir);

            try
            {
                var source = File.ReadAllText(file);
                var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview));
                var root = tree.GetCompilationUnitRoot();
                var ns = ExtractNamespace(root);
                parsedFiles.Add(new ParsedFile(file, relPath, relDir, ns, root));
            }
            catch (Exception ex)
            {
                catalog.ParseWarnings.Add($"Parse failed '{relPath}': {ex.Message}");
            }
        }

        catalog.ScannedModuleDirectories = moduleDirs.Count;

        // 2. 按命名空间分组（同一命名空间可能拆成 *Enums.cs, *States.cs, *.cs 等多文件）
        var filesByNamespace = new Dictionary<string, List<ParsedFile>>(StringComparer.Ordinal);
        var filesByDir = new Dictionary<string, List<ParsedFile>>(StringComparer.OrdinalIgnoreCase);

        foreach (var pf in parsedFiles)
        {
            if (!filesByNamespace.TryGetValue(pf.Namespace, out var nsList))
            {
                nsList = [];
                filesByNamespace[pf.Namespace] = nsList;
            }
            nsList.Add(pf);

            if (!filesByDir.TryGetValue(pf.RelativeDir, out var dirList))
            {
                dirList = [];
                filesByDir[pf.RelativeDir] = dirList;
            }
            dirList.Add(pf);
        }

        // 3. 识别全部 103 个四人本目录（<Expansion>/Dungeon/<DungeonFolder>）
        var dungeonFolders = new Dictionary<string, DungeonDirectoryIr>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in Directory.GetDirectories(_bossModModulesRoot))
        {
            var expName = Path.GetFileName(dir);
            var dungeonParent = Path.Combine(dir, "Dungeon");
            if (!Directory.Exists(dungeonParent))
                continue;

            foreach (var sub in Directory.GetDirectories(dungeonParent))
            {
                var folderName = Path.GetFileName(sub);
                var folderKey = $"{expName}/Dungeon/{folderName}";
                var packName = PackRouter.RoutePackName(expName, "Dungeon");
                var dutyKey = ToSnakeAscii(folderName);
                var dirIr = new DungeonDirectoryIr
                {
                    FolderKey = folderKey,
                    Expansion = expName,
                    FolderName = folderName,
                    PackName = packName,
                    DutyKey = dutyKey,
                    GeneratedFlowClassName = SanitizeIdentifier($"{folderName}Flow")
                };

                if (_metadata.TryGetDungeonInfo(folderKey, out var info))
                {
                    dirIr.TerritoryId = info.TerritoryId;
                    dirIr.ContentFinderConditionId = info.CfcGroupId;
                    dirIr.MinLevel = info.MinLevel;
                    dirIr.MaxLevel = info.MaxLevel;
                    dirIr.SupportsTrust = info.SupportsTrust;
                    dirIr.SupportsDutySupport = info.SupportsDutySupport;
                }

                dungeonFolders[folderKey] = dirIr;
            }
        }

        // 4. 遍历全部类声明，抽取 [ZoneModuleInfo] 与 [ModuleInfo]
        var usedModuleKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var pf in parsedFiles)
        {
            foreach (var classDecl in pf.Root.DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                if (classDecl.Modifiers.Any(m => m.IsKind(SyntaxKind.AbstractKeyword)))
                    continue;

                var zoneAttr = FindAttribute(classDecl, "ZoneModuleInfo");
                if (zoneAttr is not null)
                {
                    var zoneIr = ExtractZoneModule(pf, classDecl, zoneAttr, filesByNamespace, filesByDir);
                    catalog.ZoneModules.Add(zoneIr);
                    if (TryGetDungeonFolderKey(pf.RelativeDir, out var dKey) &&
                        dungeonFolders.TryGetValue(dKey, out var dIr))
                    {
                        dIr.HasZoneModule = true;
                    }
                    continue;
                }

                var modAttr = FindAttribute(classDecl, "ModuleInfo");
                if (modAttr is not null)
                {
                    try
                    {
                        var modIr = ExtractBossModule(
                            pf,
                            classDecl,
                            modAttr,
                            filesByNamespace,
                            filesByDir,
                            usedModuleKeys);
                        catalog.Modules.Add(modIr);

                        if (!string.IsNullOrEmpty(modIr.DungeonFolderKey) &&
                            dungeonFolders.TryGetValue(modIr.DungeonFolderKey, out var dIr))
                        {
                            if (dIr.ContentFinderConditionId == 0u && modIr.GroupId != 0u)
                                dIr.ContentFinderConditionId = modIr.GroupId;
                            if (dIr.TerritoryId == 0u && modIr.TerritoryId != 0u)
                                dIr.TerritoryId = modIr.TerritoryId;
                            dIr.BossModuleKeys.Add(modIr.ModuleKey);
                        }
                    }
                    catch (Exception ex)
                    {
                        catalog.ParseWarnings.Add(
                            $"Extract module '{classDecl.Identifier.ValueText}' in '{pf.RelativePath}' failed: {ex.Message}");
                    }
                }
            }
        }

        // 5. 对模块与四人本目录做确定性排序
        catalog.Modules.Sort(static (a, b) =>
        {
            var c = string.Compare(a.PackName, b.PackName, StringComparison.Ordinal);
            if (c != 0) return c;
            c = string.Compare(a.RelativeDir, b.RelativeDir, StringComparison.OrdinalIgnoreCase);
            if (c != 0) return c;
            c = a.SortOrder.CompareTo(b.SortOrder);
            if (c != 0) return c;
            return string.Compare(a.ModuleKey, b.ModuleKey, StringComparison.Ordinal);
        });

        // 整理每个四人本内部的 Boss 顺序（按 D011 / D012 / D013 自然顺序）
        var moduleLookup = catalog.Modules.ToDictionary(m => m.ModuleKey, StringComparer.Ordinal);
        foreach (var dIr in dungeonFolders.Values)
        {
            dIr.BossModuleKeys.Sort((ka, kb) =>
            {
                var ma = moduleLookup[ka];
                var mb = moduleLookup[kb];
                return string.Compare(ma.ClassName, mb.ClassName, StringComparison.Ordinal);
            });
            catalog.Dungeons.Add(dIr);
        }

        catalog.Dungeons.Sort(static (a, b) =>
        {
            var c = string.Compare(a.PackName, b.PackName, StringComparison.Ordinal);
            return c != 0 ? c : string.Compare(a.FolderName, b.FolderName, StringComparison.OrdinalIgnoreCase);
        });
    }

    private ZoneModuleIr ExtractZoneModule(
        ParsedFile pf,
        ClassDeclarationSyntax classDecl,
        AttributeSyntax zoneAttr,
        Dictionary<string, List<ParsedFile>> filesByNamespace,
        Dictionary<string, List<ParsedFile>> filesByDir)
    {
        var scopeFiles = CollectScopeFiles(pf, filesByNamespace, filesByDir);
        var (enums, symbols) = BuildScopeSymbols(scopeFiles);
        var eval = new ExpressionEvaluator(enums, symbols);

        uint groupId = 0u;
        if (zoneAttr.ArgumentList is { Arguments.Count: >= 2 })
            eval.TryEvalUInt(zoneAttr.ArgumentList.Arguments[1].Expression, out groupId);

        TryGetDungeonFolderKey(pf.RelativeDir, out var dKey);
        var terrId = _metadata.ResolveTerritoryId(groupId, dKey);

        var zoneIr = new ZoneModuleIr
        {
            ClassName = classDecl.Identifier.ValueText,
            RelativeDir = pf.RelativeDir,
            GroupId = groupId,
            TerritoryId = terrId
        };

        if (enums.TryGetValue("OID", out var oids))
        {
            foreach (var kv in oids)
                zoneIr.Oids[kv.Key] = kv.Value;
        }

        var text = classDecl.ToString();
        zoneIr.HasSwitchPuzzle = text.Contains("Switch", StringComparison.Ordinal) ||
                                 text.Contains("BloodyMemo", StringComparison.Ordinal) ||
                                 text.Contains("Coral", StringComparison.Ordinal);
        return zoneIr;
    }

    private EncounterModuleIr ExtractBossModule(
        ParsedFile pf,
        ClassDeclarationSyntax classDecl,
        AttributeSyntax modAttr,
        Dictionary<string, List<ParsedFile>> filesByNamespace,
        Dictionary<string, List<ParsedFile>> filesByDir,
        HashSet<string> usedModuleKeys)
    {
        var className = classDecl.Identifier.ValueText;
        var scopeFiles = CollectScopeFiles(pf, filesByNamespace, filesByDir);
        var (enums, symbols) = BuildScopeSymbols(scopeFiles, classDecl);
        var eval = new ExpressionEvaluator(enums, symbols);

        // 解析路径层级（Expansion / Category）
        var segments = pf.RelativeDir.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var expansion = segments.Length >= 1 ? segments[0] : "Global";
        var category = segments.Length >= 2 ? segments[1] : "Special";

        // 解析 [ModuleInfo(...)] 命名参数与位置参数
        string maturity = "Contributed";
        string groupType = "CFC";
        uint groupId = 0u;
        uint primaryOid = 0u;
        uint nameId = 0u;
        int planLevel = 0;
        int sortOrder = ExtractDefaultSortOrder(className);
        string? explicitStatesType = null;
        string? explicitOidType = null;
        string? explicitAidType = null;
        string? explicitSidType = null;
        string? explicitIconType = null;
        string? explicitTetherType = null;

        if (modAttr.ArgumentList is not null)
        {
            for (var i = 0; i < modAttr.ArgumentList.Arguments.Count; i++)
            {
                var arg = modAttr.ArgumentList.Arguments[i];
                if (arg.NameEquals is null)
                {
                    if (i == 0)
                        maturity = ExpressionEvaluator.ExtractShortTypeName(arg.Expression);
                    continue;
                }

                var prop = arg.NameEquals.Name.Identifier.ValueText;
                switch (prop)
                {
                    case "GroupType":
                        groupType = ExpressionEvaluator.ExtractShortTypeName(arg.Expression);
                        break;
                    case "GroupID":
                        eval.TryEvalUInt(arg.Expression, out groupId);
                        break;
                    case "PrimaryActorOID":
                        eval.TryEvalUInt(arg.Expression, out primaryOid);
                        break;
                    case "NameID":
                        eval.TryEvalUInt(arg.Expression, out nameId);
                        break;
                    case "PlanLevel":
                        if (eval.TryEvalUInt(arg.Expression, out var pl))
                            planLevel = (int)pl;
                        break;
                    case "SortOrder":
                        if (eval.TryEvalUInt(arg.Expression, out var so))
                            sortOrder = (int)so;
                        break;
                    case "Expansion":
                        expansion = ExpressionEvaluator.ExtractShortTypeName(arg.Expression);
                        break;
                    case "Category":
                        category = ExpressionEvaluator.ExtractShortTypeName(arg.Expression);
                        break;
                    case "StatesType":
                        explicitStatesType = ExtractTypeOfName(arg.Expression);
                        break;
                    case "ObjectIDType":
                        explicitOidType = ExtractTypeOfName(arg.Expression);
                        break;
                    case "ActionIDType":
                        explicitAidType = ExtractTypeOfName(arg.Expression);
                        break;
                    case "StatusIDType":
                        explicitSidType = ExtractTypeOfName(arg.Expression);
                        break;
                    case "IconIDType":
                        explicitIconType = ExtractTypeOfName(arg.Expression);
                        break;
                    case "TetherIDType":
                        explicitTetherType = ExtractTypeOfName(arg.Expression);
                        break;
                }
            }
        }

        // 如果未指定 PrimaryActorOID，默认取 OID.Boss（与 BossModuleInfo.cs 规范完全一致）
        var oidEnumName = explicitOidType ?? "OID";
        var aidEnumName = explicitAidType ?? "AID";
        var sidEnumName = explicitSidType ?? "SID";
        var iconEnumName = explicitIconType ?? "IconID";
        var tetherEnumName = explicitTetherType ?? "TetherID";

        if (primaryOid == 0u && enums.TryGetValue(oidEnumName, out var oidMap))
        {
            if (oidMap.TryGetValue("Boss", out var bossOid))
                primaryOid = bossOid;
            else if (oidMap.TryGetValue("MainBoss", out var mainBossOid))
                primaryOid = mainBossOid;
            else if (oidMap.Count > 0)
                primaryOid = oidMap.Values.First();
        }

        TryGetDungeonFolderKey(pf.RelativeDir, out var dungeonFolderKey);
        var packName = PackRouter.RoutePackName(expansion, category);
        var territoryId = _metadata.ResolveTerritoryId(groupId, dungeonFolderKey);
        var moduleKey = MakeUniqueModuleKey(expansion, category, className, usedModuleKeys);

        var ir = new EncounterModuleIr
        {
            ModuleKey = moduleKey,
            ClassName = className,
            SourceNamespace = pf.Namespace,
            RelativeDir = pf.RelativeDir,
            Expansion = expansion,
            Category = category,
            PackName = packName,
            DungeonFolderKey = dungeonFolderKey,
            GroupType = groupType,
            GroupId = groupId,
            TerritoryId = territoryId,
            PrimaryActorOid = primaryOid,
            NameId = nameId,
            PlanLevel = planLevel,
            Maturity = maturity,
            SortOrder = sortOrder
        };

        CopyEnumIfPresent(enums, oidEnumName, ir.Oids);
        CopyEnumIfPresent(enums, aidEnumName, ir.Aids);
        CopyEnumIfPresent(enums, sidEnumName, ir.Sids);
        CopyEnumIfPresent(enums, iconEnumName, ir.IconIds);
        CopyEnumIfPresent(enums, tetherEnumName, ir.TetherIds);

        // 1. 提取场地边界 ArenaBounds
        ir.Arena = ExtractArenaBounds(classDecl, eval);

        // 2. 收集作用域内全部组件类定义
        var componentClasses = CollectComponentDeclarations(scopeFiles, classDecl);

        // 3. 定位并解析 StateMachineBuilder 子类
        var statesClassName = explicitStatesType ?? $"{className}States";
        var statesDecl = FindStateMachineClass(scopeFiles, statesClassName);
        if (statesDecl is not null)
            ExtractStateMachine(statesDecl, eval, ir);

        // 4. 抽取全部组件并按映射表转为标准组件或自定义精修骨架
        var activatedOrder = new List<string>();
        foreach (var ph in ir.Phases)
        {
            activatedOrder.AddRange(ph.ActivatedComponents);
            foreach (var st in ph.States)
                activatedOrder.AddRange(st.ActivatedComponents);
        }

        var processedCompNames = new HashSet<string>(StringComparer.Ordinal);
        // 优先按状态机激活顺序处理组件，其次补充作用域内其余同命名空间组件
        foreach (var compName in activatedOrder)
        {
            if (processedCompNames.Add(compName) && componentClasses.TryGetValue(compName, out var compDecl))
            {
                var compIr = ExtractComponent(compDecl, componentClasses, eval, ir);
                if (compIr is not null)
                    ir.Components.Add(compIr);
            }
        }

        foreach (var kv in componentClasses)
        {
            if (!processedCompNames.Add(kv.Key))
                continue;
            // 跳过抽象辅助基类（仅用于被具体组件继承）
            if (kv.Value.Modifiers.Any(m => m.IsKind(SyntaxKind.AbstractKeyword)))
                continue;
            // 仅收集属于当前模块命名空间的未显式激活组件，避免串入同目录其他 Boss 文件组件
            if (!BelongsToSameModuleScope(kv.Value, pf, classDecl))
                continue;
            var compIr = ExtractComponent(kv.Value, componentClasses, eval, ir);
            if (compIr is not null)
                ir.Components.Add(compIr);
        }

        // 5. 跨阶段依赖分析与保底组件补全
        AnalyzeCrossPhaseDependencies(ir);

        // 若无显式阶段，生成标准单阶段框架绑定全部已抽取组件
        if (ir.Phases.Count == 0)
        {
            var p1 = new StatePhaseIr
            {
                PhaseId = "P1",
                Name = "MainPhase",
                ActivatedComponents = ir.Components.Select(c => c.ClassName).ToList()
            };
            ir.Phases.Add(p1);
        }

        // 统计计数
        ir.StandardMappedComponentCount = ir.Components.Count(c => c.IsStandardMapped);
        ir.CustomComponentCount = ir.Components.Count(c => !c.IsStandardMapped);
        ir.RequiresAiRefinement = ir.Components.Any(c => c.RequiresAiRefinement);
        ir.HasCrossPhaseState = ir.Components.Any(c => c.KeepOnPhaseChange) || ir.CrossPhaseDependencies.Count > 0;

        return ir;
    }

    private static ArenaBoundsIr ExtractArenaBounds(ClassDeclarationSyntax classDecl, ExpressionEvaluator eval)
    {
        var bounds = new ArenaBoundsIr
        {
            Shape = "Circle",
            HalfWidthOrRadius = 20f
        };

        // 检查基类构造参数：BossModule(ws, primary, center, bounds) / SimpleBossModule / OpenWorldFate / THTemplate
        ArgumentListSyntax? baseArgs = null;
        string baseTypeName = string.Empty;

        if (classDecl.BaseList is not null)
        {
            foreach (var bt in classDecl.BaseList.Types)
            {
                var tName = ExpressionEvaluator.ExtractShortTypeName(bt.Type);
                if (tName is "BossModule" or "SimpleBossModule" or "OpenWorldFate" or "THTemplate" ||
                    tName.EndsWith("Module", StringComparison.Ordinal))
                {
                    baseTypeName = tName;
                    if (bt is PrimaryConstructorBaseTypeSyntax pbt)
                        baseArgs = pbt.ArgumentList;
                    break;
                }
            }
        }

        if (baseArgs is null)
        {
            foreach (var ctor in classDecl.Members.OfType<ConstructorDeclarationSyntax>())
            {
                if (ctor.Initializer is { ThisOrBaseKeyword.RawKind: (int)SyntaxKind.BaseKeyword } init)
                {
                    baseArgs = init.ArgumentList;
                    break;
                }
            }
        }

        if (baseTypeName is "SimpleBossModule" or "OpenWorldFate")
        {
            bounds.Shape = "Circle";
            bounds.HalfWidthOrRadius = 30f;
            bounds.IsDynamicCenter = true;
            return bounds;
        }

        if (baseArgs is { Arguments.Count: >= 4 })
        {
            var centerExpr = baseArgs.Arguments[2].Expression;
            var boundsExpr = baseArgs.Arguments[3].Expression;

            if (eval.TryEvalArenaBounds(boundsExpr, out var parsedBounds))
                bounds = parsedBounds;

            if (eval.TryEvalVec2(centerExpr, out var cx, out var cz))
            {
                // 避免用 (0,0) 覆盖 ArenaBoundsCustom 已算出的多边形中心（除非明确为 default）
                if (!(cx == 0f && cz == 0f && (bounds.CenterX != 0f || bounds.CenterZ != 0f)))
                {
                    bounds.CenterX = cx;
                    bounds.CenterZ = cz;
                }
            }
            else if (centerExpr.ToString().Contains("primary.Position", StringComparison.Ordinal))
            {
                bounds.IsDynamicCenter = true;
            }
        }
        else if (baseArgs is { Arguments.Count: 3 })
        {
            if (eval.TryEvalVec2(baseArgs.Arguments[2].Expression, out var cx, out var cz))
            {
                bounds.CenterX = cx;
                bounds.CenterZ = cz;
            }
        }

        // 保护边界数值有效性
        if (!float.IsFinite(bounds.CenterX)) bounds.CenterX = 0f;
        if (!float.IsFinite(bounds.CenterZ)) bounds.CenterZ = 0f;
        if (!float.IsFinite(bounds.HalfWidthOrRadius) || bounds.HalfWidthOrRadius <= 0.5f)
            bounds.HalfWidthOrRadius = 20f;
        if (bounds.Shape == "Rect" && (!float.IsFinite(bounds.HalfLength) || bounds.HalfLength <= 0.5f))
            bounds.HalfLength = bounds.HalfWidthOrRadius;

        return bounds;
    }

    private static void ExtractStateMachine(
        ClassDeclarationSyntax statesDecl,
        ExpressionEvaluator eval,
        EncounterModuleIr ir)
    {
        var methodMap = new Dictionary<string, MethodDeclarationSyntax>(StringComparer.Ordinal);
        foreach (var m in statesDecl.Members.OfType<MethodDeclarationSyntax>())
            methodMap.TryAdd(m.Identifier.ValueText, m);

        var phases = new List<StatePhaseIr>();
        var phaseCounter = 0;

        // 遍历构造器内的 TrivialPhase / SimplePhase / DeathPhase / Phase 调用
        var ctorBodies = new List<SyntaxNode>();
        foreach (var ctor in statesDecl.Members.OfType<ConstructorDeclarationSyntax>())
        {
            if (ctor.Body is not null) ctorBodies.Add(ctor.Body);
            if (ctor.ExpressionBody is not null) ctorBodies.Add(ctor.ExpressionBody);
        }

        // 若使用主构造器且方法调用在类级（罕见），回退扫描整个类体
        if (ctorBodies.Count == 0)
            ctorBodies.Add(statesDecl);

        foreach (var body in ctorBodies)
        {
            foreach (var stmt in body.DescendantNodes().OfType<ExpressionStatementSyntax>())
            {
                var chain = UnwrapFluentChain(stmt.Expression);
                if (chain.Count == 0)
                    continue;

                var rootCall = chain[0];
                var rootMethod = GetInvokedMethodName(rootCall);
                if (rootMethod is not ("TrivialPhase" or "SimplePhase" or "DeathPhase" or "Phase"))
                    continue;

                phaseCounter++;
                var phaseId = $"P{phaseCounter}";
                var phaseName = phaseId;
                string? builderMethodName = null;

                var args = rootCall.ArgumentList.Arguments;
                if (rootMethod is "SimplePhase" or "Phase")
                {
                    if (args.Count >= 2)
                        builderMethodName = ExtractIdentifierName(args[1].Expression);
                    if (args.Count >= 3 && args[2].Expression is LiteralExpressionSyntax lit)
                        phaseName = SanitizeAsciiLabel(lit.Token.ValueText, phaseId);
                }
                else if (rootMethod == "DeathPhase")
                {
                    if (args.Count >= 2)
                        builderMethodName = ExtractIdentifierName(args[1].Expression);
                    phaseName = "MainPhase";
                }
                else if (rootMethod == "TrivialPhase")
                {
                    phaseName = "TrivialPhase";
                }

                var phaseIr = new StatePhaseIr
                {
                    PhaseId = phaseId,
                    Name = phaseName
                };

                CollectActivationsFromChain(chain, phaseIr.ActivatedComponents, phaseIr.DeactivatedComponents);

                // 递归展开阶段构建方法内的状态调用（最多 2 层以防无限递归）
                if (!string.IsNullOrEmpty(builderMethodName) && methodMap.TryGetValue(builderMethodName, out var builderMethod))
                {
                    uint baseId = (uint)(phaseCounter * 0x10000);
                    ExtractStatesFromMethod(builderMethod, methodMap, eval, phaseIr, ref baseId, depth: 0);
                }

                phases.Add(phaseIr);
            }
        }

        ir.Phases.AddRange(phases);
    }

    private static void ExtractStatesFromMethod(
        MethodDeclarationSyntax method,
        Dictionary<string, MethodDeclarationSyntax> methodMap,
        ExpressionEvaluator eval,
        StatePhaseIr phase,
        ref uint nextStateId,
        int depth)
    {
        if (depth > 2)
            return;

        var stmts = method.Body?.Statements.OfType<ExpressionStatementSyntax>()
                    ?? Enumerable.Empty<ExpressionStatementSyntax>();

        // 限制每阶段最大展开状态数，保持生成代码精简且高保真
        foreach (var stmt in stmts)
        {
            if (phase.States.Count >= 32)
                break;

            var chain = UnwrapFluentChain(stmt.Expression);
            if (chain.Count == 0)
                continue;

            var rootCall = chain[0];
            var callName = GetInvokedMethodName(rootCall);
            var args = rootCall.ArgumentList.Arguments;

            if (callName is "Cast" or "CastStart" or "CastEnd" or "ActorCast" or "ActorCastStart" or "ActorCastEnd" or "CastMulti" or "ActorCastMulti")
            {
                var node = new StateNodeIr
                {
                    Id = nextStateId++,
                    Name = SanitizeAsciiLabel(callName, $"state_{nextStateId}"),
                    TriggerKind = callName.Contains("End", StringComparison.Ordinal) ? "CastEnd" : "CastStart",
                    DurationSec = 5f
                };

                foreach (var a in args)
                {
                    if (node.ActionId == 0u && a.Expression.ToString().Contains("AID.", StringComparison.Ordinal) &&
                        eval.TryEvalUInt(a.Expression, out var aid) && aid != 0u)
                    {
                        node.ActionId = aid;
                    }
                    else if (a.Expression is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
                    {
                        var lbl = SanitizeAsciiLabel(lit.Token.ValueText, string.Empty);
                        if (!string.IsNullOrEmpty(lbl))
                            node.Name = lbl;
                    }
                }

                // 尝试读取延时秒数
                for (var idx = 1; idx < Math.Min(args.Count, 4); idx++)
                {
                    if (!args[idx].Expression.ToString().Contains("AID.", StringComparison.Ordinal) &&
                        eval.TryEvalFloat(args[idx].Expression, out var sec) && sec is > 0.1f and < 300f)
                    {
                        node.DurationSec = sec;
                        break;
                    }
                }

                CollectActivationsFromChain(chain, node.ActivatedComponents, node.DeactivatedComponents);
                phase.States.Add(node);
            }
            else if (callName is "ComponentCondition" or "Condition" or "SimpleState" or "Timeout" or "Targetable" or "ActorTargetable")
            {
                var node = new StateNodeIr
                {
                    Id = nextStateId++,
                    Name = SanitizeAsciiLabel(callName, $"state_{nextStateId}"),
                    TriggerKind = "Timeout",
                    DurationSec = 8f
                };

                if (args.Count >= 2 && eval.TryEvalFloat(args[1].Expression, out var sec) && sec is > 0.1f and < 300f)
                    node.DurationSec = sec;

                foreach (var a in args)
                {
                    if (a.Expression is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
                    {
                        var lbl = SanitizeAsciiLabel(lit.Token.ValueText, string.Empty);
                        if (!string.IsNullOrEmpty(lbl))
                            node.Name = lbl;
                    }
                }

                CollectActivationsFromChain(chain, node.ActivatedComponents, node.DeactivatedComponents);
                phase.States.Add(node);
            }
            else if (methodMap.TryGetValue(callName, out var helperMethod) && depth < 2)
            {
                // 展开一层子方法调用（如 Phase1Twintania1 -> P1Plummet / P1DeathSentence）
                var actsBefore = new List<string>();
                var deactsBefore = new List<string>();
                CollectActivationsFromChain(chain, actsBefore, deactsBefore);

                var countBefore = phase.States.Count;
                ExtractStatesFromMethod(helperMethod, methodMap, eval, phase, ref nextStateId, depth + 1);
                if (phase.States.Count > countBefore)
                {
                    foreach (var a in actsBefore)
                    {
                        if (!phase.States[countBefore].ActivatedComponents.Contains(a))
                            phase.States[countBefore].ActivatedComponents.Add(a);
                    }
                    foreach (var d in deactsBefore)
                    {
                        if (!phase.States[^1].DeactivatedComponents.Contains(d))
                            phase.States[^1].DeactivatedComponents.Add(d);
                    }
                }
                else
                {
                    // 如果子方法本身只用 return ComponentCondition<T>(...) 等表达式返回，抽取其中激活的组件
                    var subNode = new StateNodeIr
                    {
                        Id = nextStateId++,
                        Name = SanitizeAsciiLabel(callName, $"mech_{nextStateId}"),
                        TriggerKind = "Timeout",
                        DurationSec = 6f
                    };
                    if (args.Count >= 2 && eval.TryEvalFloat(args[1].Expression, out var delay) && delay is > 0.1f and < 300f)
                        subNode.DurationSec = delay;

                    subNode.ActivatedComponents.AddRange(actsBefore);
                    subNode.DeactivatedComponents.AddRange(deactsBefore);
                    CollectAllActivationsInSubtree(helperMethod, subNode.ActivatedComponents, subNode.DeactivatedComponents);

                    // 尝试从子方法提取主 AID
                    foreach (var ma in helperMethod.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
                    {
                        if (ExpressionEvaluator.ExtractShortTypeName(ma.Expression) == "AID" &&
                            eval.TryEvalUInt(ma, out var aid) && aid != 0u)
                        {
                            subNode.ActionId = aid;
                            subNode.TriggerKind = "CastStart";
                            break;
                        }
                    }

                    phase.States.Add(subNode);
                }
            }
        }
    }

    private static ComponentIr? ExtractComponent(
        ClassDeclarationSyntax compDecl,
        Dictionary<string, ClassDeclarationSyntax> allComponents,
        ExpressionEvaluator eval,
        EncounterModuleIr moduleIr)
    {
        var compName = compDecl.Identifier.ValueText;
        var (baseName, baseArgs) = GetBaseClassAndArgs(compDecl);

        // 若继承自模块内另一个本地组件基类，向上解析一层拿到标准基类与参数
        var effectiveBaseName = baseName;
        var effectiveArgs = baseArgs;
        if (!IsKnownStandardBase(effectiveBaseName) && allComponents.TryGetValue(effectiveBaseName, out var parentDecl))
        {
            var (parentBase, parentArgs) = GetBaseClassAndArgs(parentDecl);
            if (IsKnownStandardBase(parentBase))
            {
                effectiveBaseName = parentBase;
                if (effectiveArgs.Count <= 1 && parentArgs.Count > 1)
                    effectiveArgs = parentArgs;
            }
        }

        // 将组件内部字段/常量也纳入局部求值表
        var localSymbols = new Dictionary<string, ExpressionSyntax>(StringComparer.Ordinal);
        CollectClassFields(compDecl, localSymbols);
        var localEval = localSymbols.Count > 0
            ? BuildMergedEvaluator(moduleIr, localSymbols)
            : eval;

        var ir = new ComponentIr
        {
            ClassName = compName,
            SourceBaseClass = string.IsNullOrEmpty(baseName) ? "BossComponent" : baseName
        };

        // 扫描组件体内的跨阶段标记、事件覆写与引用的 Enum 常量
        ScanComponentBody(compDecl, localEval, ir);

        // 映射全部 33+ BossModReborn 标准组件家族
        MapStandardComponent(effectiveBaseName, effectiveArgs, compDecl, localEval, ir);

        return ir;
    }

    private static void MapStandardComponent(
        string baseName,
        IReadOnlyList<ArgumentSyntax> args,
        ClassDeclarationSyntax compDecl,
        ExpressionEvaluator eval,
        ComponentIr ir)
    {
        // 参数 0 通常是 module，实际业务参数从索引 1 开始
        ExpressionSyntax? Arg(int idx) => idx < args.Count ? args[idx].Expression : null;

        bool hasCustomOverrides = HasSubstantialCustomLogic(compDecl);

        switch (baseName)
        {
            // 1. SimpleAOEs / ProximityAOEs
            case "SimpleAOEs":
            case "ProximityAOEs":
                {
                    ir.MappedSdkKind = baseName == "ProximityAOEs" ? "LocationTargetedAoe" : "SelfTargetedAoe";
                    ir.IsStandardMapped = true;
                    if (eval.TryEvalUInt(Arg(1), out var aid) && aid != 0u)
                        AddUnique(ir.ActionIds, aid);
                    if (eval.TryEvalAoeShape(Arg(2), out var shape, out var p1, out var p2, out var p3, out var inv))
                    {
                        ir.ShapeKind = shape;
                        ir.Param1 = p1;
                        ir.Param2 = p2;
                        ir.Param3 = p3;
                        ir.Invert = inv;
                    }
                    else
                    {
                        ir.ShapeKind = "Circle";
                        ir.Param1 = 6f;
                    }
                    if (args.Count >= 4 && args[3].NameColon is null && eval.TryEvalUInt(Arg(3), out var mc) && mc is > 0 and <= 32)
                        ir.MaxCasts = (int)mc;
                    break;
                }

            // 2. ChargeAOEs
            case "ChargeAOEs":
                {
                    ir.MappedSdkKind = "SelfTargetedAoe";
                    ir.IsStandardMapped = true;
                    ir.ShapeKind = "Rect";
                    if (eval.TryEvalUInt(Arg(1), out var aid) && aid != 0u)
                        AddUnique(ir.ActionIds, aid);
                    ir.Param1 = 25f;
                    ir.Param2 = eval.TryEvalFloat(Arg(2), out var hw) && hw > 0f ? hw : 3f;
                    break;
                }

            // 3. SimpleAOEGroups / SimpleAOEGroupsByTimewindow / SimpleChargeAOEGroups
            case "SimpleAOEGroups":
            case "SimpleAOEGroupsByTimewindow":
            case "SimpleChargeAOEGroups":
                {
                    ir.MappedSdkKind = "SelfTargetedAoe";
                    ir.IsStandardMapped = true;
                    foreach (var a in eval.EvalUIntArray(Arg(1)))
                        AddUnique(ir.ActionIds, a);

                    if (baseName == "SimpleChargeAOEGroups")
                    {
                        ir.ShapeKind = "Rect";
                        ir.Param1 = 25f;
                        ir.Param2 = eval.TryEvalFloat(Arg(2), out var hw) && hw > 0f ? hw : 3f;
                    }
                    else if (eval.TryEvalAoeShape(Arg(2), out var shape, out var p1, out var p2, out var p3, out var inv))
                    {
                        ir.ShapeKind = shape;
                        ir.Param1 = p1;
                        ir.Param2 = p2;
                        ir.Param3 = p3;
                        ir.Invert = inv;
                    }
                    else
                    {
                        ir.ShapeKind = "Circle";
                        ir.Param1 = 6f;
                    }
                    break;
                }

            // 4. GenericAOEs（自定义 AOE 逻辑，尽可能抽出静态 Shape 与 AID 并标记 AI 精修）
            case "GenericAOEs":
                {
                    if (eval.TryEvalUInt(Arg(1), out var aid) && aid != 0u)
                        AddUnique(ir.ActionIds, aid);
                    ExtractFirstShapeFromBody(compDecl, eval, ir);
                    if (ir.ActionIds.Count > 0 && ir.Param1 > 0f && !hasCustomOverrides)
                    {
                        ir.MappedSdkKind = "SelfTargetedAoe";
                        ir.IsStandardMapped = true;
                    }
                    else
                    {
                        ir.MappedSdkKind = "CustomRefinement";
                        ir.IsStandardMapped = false;
                        ir.RequiresAiRefinement = true;
                    }
                    break;
                }

            // 5. Voidzone 家族
            case "Voidzone":
            case "VoidzoneAtCastTarget":
            case "VoidzoneAtCastTargetGroup":
            case "PersistentInvertibleVoidzone":
            case "PersistentInvertibleVoidzoneByCast":
                {
                    ir.MappedSdkKind = "Voidzone";
                    ir.IsStandardMapped = true;
                    ir.Param1 = eval.TryEvalFloat(Arg(1), out var r) && r > 0f ? r : 5f;
                    if (baseName == "VoidzoneAtCastTarget")
                    {
                        if (eval.TryEvalUInt(Arg(2), out var aid) && aid != 0u)
                            AddUnique(ir.ActionIds, aid);
                    }
                    else if (baseName == "VoidzoneAtCastTargetGroup")
                    {
                        foreach (var a in eval.EvalUIntArray(Arg(2)))
                            AddUnique(ir.ActionIds, a);
                    }
                    else if (baseName is "PersistentInvertibleVoidzone" or "PersistentInvertibleVoidzoneByCast")
                    {
                        if (eval.TryEvalUInt(Arg(3), out var aid) && aid != 0u)
                            AddUnique(ir.ActionIds, aid);
                    }
                    // 从 sources lambda（如 m => m.Enemies((uint)OID.Voidzone)）抽 OID
                    ExtractOidsFromExpression(compDecl, eval, ir.Oids);
                    break;
                }

            // 6. CastCounter / CastCounterMulti
            case "CastCounter":
            case "CastCounterMulti":
                {
                    ir.MappedSdkKind = "CastCounter";
                    ir.IsStandardMapped = true;
                    foreach (var a in eval.EvalUIntArray(Arg(1)))
                        AddUnique(ir.ActionIds, a);
                    break;
                }

            // 7. CastHint / CastHints / CastInterruptHint
            case "CastHint":
            case "CastHints":
            case "CastInterruptHint":
                {
                    ir.MappedSdkKind = "CastHint";
                    ir.IsStandardMapped = true;
                    foreach (var a in eval.EvalUIntArray(Arg(1)))
                        AddUnique(ir.ActionIds, a);
                    ir.CanInterrupt = baseName == "CastInterruptHint";
                    ir.HintCode = ir.CanInterrupt ? "interrupt" : "cast_hint";
                    break;
                }

            // 8. Raidwide* 全屏不可规避伤害家族
            case "RaidwideCast":
            case "RaidwideCasts":
            case "RaidwideInstant":
            case "RaidwideCastDelay":
            case "RaidwideCastsDelay":
            case "RaidwideAfterNPCYell":
                {
                    ir.MappedSdkKind = "UnavoidableDamage";
                    ir.IsStandardMapped = true;
                    foreach (var a in eval.EvalUIntArray(Arg(1)))
                        AddUnique(ir.ActionIds, a);
                    if (baseName is "RaidwideCastDelay" or "RaidwideCastsDelay")
                    {
                        foreach (var a in eval.EvalUIntArray(Arg(2)))
                            AddUnique(ir.ActionIds, a);
                    }
                    ir.HintCode = "raidwide";
                    break;
                }

            // 9. SingleTarget* 单体死刑家族
            case "SingleTargetCast":
            case "SingleTargetCasts":
            case "SingleTargetInstant":
            case "SingleTargetCastDelay":
            case "SingleTargetEventDelay":
            case "SingleTargetDelayableCast":
            case "SingleTargetDelayableCasts":
                {
                    ir.MappedSdkKind = "CastHint";
                    ir.IsStandardMapped = true;
                    foreach (var a in eval.EvalUIntArray(Arg(1)))
                        AddUnique(ir.ActionIds, a);
                    if (baseName is "SingleTargetCastDelay" or "SingleTargetEventDelay")
                    {
                        if (eval.TryEvalUInt(Arg(2), out var a2) && a2 != 0u)
                            AddUnique(ir.ActionIds, a2);
                    }
                    ir.HintCode = "tankbuster";
                    break;
                }

            // 10. ConcentricAOEs
            case "ConcentricAOEs":
                {
                    ir.MappedSdkKind = "ConcentricAoes";
                    ir.IsStandardMapped = true;
                    ExtractConcentricShapes(Arg(1), eval, ir);
                    if (ir.ConcentricSteps.Count == 0)
                        ExtractConcentricShapesFromBody(compDecl, eval, ir);
                    if (hasCustomOverrides)
                        ir.RequiresAiRefinement = true;
                    break;
                }

            // 11. Exaflare / SimpleExaflare
            case "Exaflare":
            case "SimpleExaflare":
                {
                    ir.MappedSdkKind = "Exaflare";
                    ir.IsStandardMapped = true;
                    if (eval.TryEvalAoeShape(Arg(1), out _, out var r, out _, out _, out _) && r > 0f)
                        ir.Param1 = r;
                    else
                        ir.Param1 = 6f;

                    if (eval.TryEvalUInt(Arg(2), out var a1) && a1 != 0u)
                        AddUnique(ir.ActionIds, a1);
                    if (baseName == "SimpleExaflare")
                    {
                        if (eval.TryEvalUInt(Arg(3), out var a2) && a2 != 0u)
                            ir.SecondaryActionId = a2;
                        if (eval.TryEvalFloat(Arg(4), out var dist) && dist > 0f)
                            ir.Distance = dist;
                        if (eval.TryEvalFloat(Arg(5), out var dt) && dt > 0f)
                            ir.IntervalSec = dt;
                        if (eval.TryEvalUInt(Arg(6), out var cnt) && cnt > 0)
                            ir.MaxCasts = (int)cnt;
                    }
                    if (ir.Distance <= 0f) ir.Distance = 6f;
                    if (ir.IntervalSec <= 0f) ir.IntervalSec = 1.1f;
                    if (ir.MaxCasts <= 0 || ir.MaxCasts > 16) ir.MaxCasts = 5;
                    if (baseName == "Exaflare" && hasCustomOverrides)
                        ir.RequiresAiRefinement = true;
                    break;
                }

            // 12. GenericRotatingAOE
            case "GenericRotatingAOE":
                {
                    ir.MappedSdkKind = "RotatingAoe";
                    ir.IsStandardMapped = true;
                    ExtractFirstShapeFromBody(compDecl, eval, ir);
                    if (ir.Param1 <= 0f)
                    {
                        ir.ShapeKind = "Cone";
                        ir.Param1 = 20f;
                        ir.Param2 = MathF.PI / 6f;
                    }
                    if (hasCustomOverrides)
                        ir.RequiresAiRefinement = true;
                    break;
                }

            // 13. GenericChasingAOEs / StandardChasingAOEs
            case "GenericChasingAOEs":
            case "StandardChasingAOEs":
                {
                    ir.MappedSdkKind = "ChasingAoes";
                    ir.IsStandardMapped = true;
                    if (baseName == "StandardChasingAOEs")
                    {
                        if (eval.TryEvalAoeShape(Arg(1), out _, out var r, out _, out _, out _) && r > 0f)
                            ir.Param1 = r;
                        if (eval.TryEvalUInt(Arg(2), out var a1) && a1 != 0u)
                            AddUnique(ir.ActionIds, a1);
                        if (eval.TryEvalUInt(Arg(3), out var a2) && a2 != 0u)
                            ir.SecondaryActionId = a2;
                        if (eval.TryEvalFloat(Arg(4), out var md) && md > 0f)
                            ir.Distance = md;
                        if (eval.TryEvalFloat(Arg(5), out var dt) && dt > 0f)
                            ir.IntervalSec = dt;
                        if (eval.TryEvalUInt(Arg(6), out var mc) && mc > 0)
                            ir.MaxCasts = (int)mc;
                        if (eval.TryEvalUInt(Arg(8), out var ic) && ic != 0u)
                            ir.IconId = ic;
                    }
                    else
                    {
                        ir.Param1 = 5f;
                        if (eval.TryEvalFloat(Arg(1), out var md) && md > 0f)
                            ir.Distance = md;
                        if (eval.TryEvalUInt(Arg(2), out var a1) && a1 != 0u)
                            AddUnique(ir.ActionIds, a1);
                    }
                    if (ir.Param1 <= 0f) ir.Param1 = 5f;
                    if (ir.Distance <= 0f) ir.Distance = 5f;
                    if (ir.IntervalSec <= 0f) ir.IntervalSec = 1.0f;
                    if (ir.MaxCasts <= 0 || ir.MaxCasts > 16) ir.MaxCasts = 4;
                    break;
                }

            // 14. LineOfSightAOE 家族
            case "GenericLineOfSightAOE":
            case "CastLineOfSightAOE":
            case "CastLineOfSightAOEComplex":
                {
                    ir.MappedSdkKind = "LineOfSightAoe";
                    ir.IsStandardMapped = true;
                    if (eval.TryEvalUInt(Arg(1), out var aid) && aid != 0u)
                        AddUnique(ir.ActionIds, aid);
                    ir.Param1 = eval.TryEvalFloat(Arg(2), out var mr) && mr > 0f ? mr : 60f;
                    break;
                }

            // 15. Twister 家族
            case "GenericTwister":
            case "CastTwister":
                {
                    ir.MappedSdkKind = "Twister";
                    ir.IsStandardMapped = true;
                    ir.Param1 = eval.TryEvalFloat(Arg(1), out var r) && r > 0f ? r : 2.0f;
                    if (eval.TryEvalUInt(Arg(2), out var oid) && oid != 0u)
                        AddUnique(ir.Oids, oid);
                    if (eval.TryEvalUInt(Arg(3), out var aid) && aid != 0u)
                        AddUnique(ir.ActionIds, aid);
                    break;
                }

            // 16. BaitAway 家族
            case "GenericBaitAway":
            case "BaitAwayEveryone":
            case "BaitAwayTethers":
            case "BaitAwayIcon":
            case "BaitAwayIconMulti":
            case "BaitAwayCast":
            case "BaitAwayChargeCast":
            case "BaitAwayChargeTether":
            case "GenericBaitProximity":
            case "GenericBaitStack":
                {
                    ir.MappedSdkKind = "BaitAway";
                    ir.IsStandardMapped = true;
                    ir.Param1 = 6f;
                    ir.DelaySec = 5.1f;

                    if (baseName == "BaitAwayCast")
                    {
                        if (eval.TryEvalUInt(Arg(1), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                        if (eval.TryEvalAoeShape(Arg(2), out var s, out var p1, out var p2, out _, out _))
                        {
                            ir.ShapeKind = s;
                            ir.Param1 = p1;
                            ir.Param2 = p2;
                            ir.CenterAtTarget = s == "Circle";
                        }
                        if (eval.TryEvalBool(Arg(3), out var cat)) ir.CenterAtTarget = cat;
                    }
                    else if (baseName is "BaitAwayIcon" or "BaitAwayIconMulti")
                    {
                        if (eval.TryEvalAoeShape(Arg(1), out var s, out var p1, out var p2, out _, out _))
                        {
                            ir.ShapeKind = s;
                            ir.Param1 = p1;
                            ir.Param2 = p2;
                            ir.CenterAtTarget = s == "Circle";
                        }
                        if (eval.TryEvalUInt(Arg(2), out var icon) && icon != 0u) ir.IconId = icon;
                        foreach (var a in eval.EvalUIntArray(Arg(3))) AddUnique(ir.ActionIds, a);
                        if (eval.TryEvalFloat(Arg(4), out var del) && del > 0f) ir.DelaySec = del;
                        if (eval.TryEvalBool(Arg(5), out var cat)) ir.CenterAtTarget = cat;
                    }
                    else if (baseName == "BaitAwayTethers")
                    {
                        if (eval.TryEvalAoeShape(Arg(1), out var s, out var p1, out var p2, out _, out _))
                        {
                            ir.ShapeKind = s;
                            ir.Param1 = p1;
                            ir.Param2 = p2;
                        }
                        if (eval.TryEvalUInt(Arg(2), out var tid) && tid != 0u) ir.TetherId = tid;
                        if (eval.TryEvalUInt(Arg(3), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                    }
                    else if (baseName is "BaitAwayChargeCast" or "BaitAwayChargeTether")
                    {
                        ir.ShapeKind = "Rect";
                        ir.Param1 = 25f;
                        if (baseName == "BaitAwayChargeCast")
                        {
                            if (eval.TryEvalUInt(Arg(1), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                            if (eval.TryEvalFloat(Arg(2), out var hw) && hw > 0f) ir.Param2 = hw;
                        }
                        else
                        {
                            if (eval.TryEvalFloat(Arg(1), out var hw) && hw > 0f) ir.Param2 = hw;
                            if (eval.TryEvalFloat(Arg(2), out var del) && del > 0f) ir.DelaySec = del;
                            if (eval.TryEvalUInt(Arg(3), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                        }
                    }
                    else if (baseName == "BaitAwayEveryone")
                    {
                        if (eval.TryEvalAoeShape(Arg(2), out var s, out var p1, out var p2, out _, out _))
                        {
                            ir.ShapeKind = s;
                            ir.Param1 = p1;
                            ir.Param2 = p2;
                        }
                        if (eval.TryEvalUInt(Arg(3), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                    }
                    else
                    {
                        if (eval.TryEvalUInt(Arg(1), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                        ExtractFirstShapeFromBody(compDecl, eval, ir);
                        if (hasCustomOverrides)
                            ir.RequiresAiRefinement = true;
                    }
                    break;
                }

            // 17. Cleave
            case "Cleave":
                {
                    ir.MappedSdkKind = "Cleave";
                    ir.IsStandardMapped = true;
                    if (eval.TryEvalUInt(Arg(1), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                    if (eval.TryEvalAoeShape(Arg(2), out var s, out var p1, out var p2, out _, out _))
                    {
                        ir.ShapeKind = s;
                        ir.Param1 = p1;
                        ir.Param2 = p2 > 0f ? p2 : MathF.PI / 3f;
                    }
                    else
                    {
                        ir.ShapeKind = "Cone";
                        ir.Param1 = 12f;
                        ir.Param2 = MathF.PI / 3f;
                    }
                    foreach (var oid in eval.EvalUIntArray(Arg(3)))
                        AddUnique(ir.Oids, oid);
                    break;
                }

            // 18. Protean
            case "GenericProtean":
            case "SimpleProtean":
                {
                    ir.MappedSdkKind = "Protean";
                    ir.IsStandardMapped = true;
                    if (eval.TryEvalUInt(Arg(1), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                    if (eval.TryEvalAoeShape(Arg(2), out _, out var p1, out var p2, out _, out _))
                    {
                        ir.Param1 = p1 > 0f ? p1 : 20f;
                        ir.Param2 = p2 > 0f ? p2 : MathF.PI / 8f;
                    }
                    else
                    {
                        ir.Param1 = 20f;
                        ir.Param2 = MathF.PI / 8f;
                    }
                    break;
                }

            // 19. StackSpread 家族
            case "StackWithCastTargets":
                {
                    ir.MappedSdkKind = "StackWithCastTargets";
                    ir.IsStandardMapped = true;
                    if (eval.TryEvalUInt(Arg(1), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                    ir.Param1 = eval.TryEvalFloat(Arg(2), out var r) && r > 0f ? r : 6f;
                    if (eval.TryEvalUInt(Arg(3), out var minS) && minS > 0) ir.MinStacks = (int)minS;
                    if (eval.TryEvalUInt(Arg(4), out var maxS) && maxS is > 0 and <= 24) ir.MaxStacks = (int)maxS;
                    break;
                }

            case "SpreadFromCastTargets":
                {
                    ir.MappedSdkKind = "SpreadFromCastTargets";
                    ir.IsStandardMapped = true;
                    if (eval.TryEvalUInt(Arg(1), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                    ir.Param1 = eval.TryEvalFloat(Arg(2), out var r) && r > 0f ? r : 5f;
                    break;
                }

            case "CastStackSpread":
                {
                    ir.MappedSdkKind = "CastStackSpread";
                    ir.IsStandardMapped = true;
                    if (eval.TryEvalUInt(Arg(1), out var stackAid) && stackAid != 0u) AddUnique(ir.ActionIds, stackAid);
                    if (eval.TryEvalUInt(Arg(2), out var spreadAid) && spreadAid != 0u) ir.SecondaryActionId = spreadAid;
                    ir.Param1 = eval.TryEvalFloat(Arg(3), out var stackR) && stackR > 0f ? stackR : 6f;
                    ir.Param2 = eval.TryEvalFloat(Arg(4), out var spreadR) && spreadR > 0f ? spreadR : 5f;
                    if (eval.TryEvalUInt(Arg(5), out var minS) && minS > 0) ir.MinStacks = (int)minS;
                    if (eval.TryEvalUInt(Arg(6), out var maxS) && maxS is > 0 and <= 24) ir.MaxStacks = (int)maxS;
                    break;
                }

            case "StackWithIcon":
            case "DonutStack":
                {
                    ir.MappedSdkKind = "StackWithIcon";
                    ir.IsStandardMapped = true;
                    if (baseName == "StackWithIcon")
                    {
                        if (eval.TryEvalUInt(Arg(1), out var icon) && icon != 0u) ir.IconId = icon;
                        if (eval.TryEvalUInt(Arg(2), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                        ir.Param1 = eval.TryEvalFloat(Arg(3), out var r) && r > 0f ? r : 6f;
                        ir.DelaySec = eval.TryEvalFloat(Arg(4), out var d) && d > 0f ? d : 5.1f;
                        if (eval.TryEvalUInt(Arg(5), out var minS) && minS > 0) ir.MinStacks = (int)minS;
                        if (eval.TryEvalUInt(Arg(6), out var maxS) && maxS is > 0 and <= 24) ir.MaxStacks = (int)maxS;
                    }
                    else
                    {
                        if (eval.TryEvalUInt(Arg(1), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                        if (eval.TryEvalUInt(Arg(2), out var icon) && icon != 0u) ir.IconId = icon;
                        ir.Param1 = eval.TryEvalFloat(Arg(4), out var r) && r > 0f ? r : 6f;
                        ir.DelaySec = eval.TryEvalFloat(Arg(5), out var d) && d > 0f ? d : 5.1f;
                    }
                    break;
                }

            case "SpreadFromIcon":
                {
                    ir.MappedSdkKind = "SpreadFromIcon";
                    ir.IsStandardMapped = true;
                    if (eval.TryEvalUInt(Arg(1), out var icon) && icon != 0u) ir.IconId = icon;
                    if (eval.TryEvalUInt(Arg(2), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                    ir.Param1 = eval.TryEvalFloat(Arg(3), out var r) && r > 0f ? r : 5f;
                    ir.DelaySec = eval.TryEvalFloat(Arg(4), out var d) && d > 0f ? d : 5.1f;
                    break;
                }

            case "IconStackSpread":
                {
                    ir.MappedSdkKind = "IconStackSpread";
                    ir.IsStandardMapped = true;
                    if (eval.TryEvalUInt(Arg(1), out var stackIcon) && stackIcon != 0u) ir.IconId = stackIcon;
                    if (eval.TryEvalUInt(Arg(2), out var spreadIcon) && spreadIcon != 0u) ir.SecondaryIconId = spreadIcon;
                    if (eval.TryEvalUInt(Arg(3), out var stackAid) && stackAid != 0u) AddUnique(ir.ActionIds, stackAid);
                    if (eval.TryEvalUInt(Arg(4), out var spreadAid) && spreadAid != 0u) ir.SecondaryActionId = spreadAid;
                    ir.Param1 = eval.TryEvalFloat(Arg(5), out var stackR) && stackR > 0f ? stackR : 6f;
                    ir.Param2 = eval.TryEvalFloat(Arg(6), out var spreadR) && spreadR > 0f ? spreadR : 5f;
                    ir.DelaySec = eval.TryEvalFloat(Arg(7), out var del) && del > 0f ? del : 5.1f;
                    break;
                }

            case "GenericStackSpread":
            case "UniformStackSpread":
            case "StatusStackSpread":
                {
                    ir.MappedSdkKind = "StackSpreadGeneric";
                    ir.IsStandardMapped = true;
                    if (baseName == "StatusStackSpread")
                    {
                        if (eval.TryEvalUInt(Arg(1), out var s1) && s1 != 0u) AddUnique(ir.StatusIds, s1);
                        if (eval.TryEvalUInt(Arg(2), out var s2) && s2 != 0u) AddUnique(ir.StatusIds, s2);
                        ir.Param1 = eval.TryEvalFloat(Arg(3), out var r1) && r1 > 0f ? r1 : 6f;
                        ir.Param2 = eval.TryEvalFloat(Arg(4), out var r2) && r2 > 0f ? r2 : 5f;
                    }
                    else if (baseName == "UniformStackSpread")
                    {
                        ir.Param1 = eval.TryEvalFloat(Arg(1), out var r1) && r1 > 0f ? r1 : 6f;
                        ir.Param2 = eval.TryEvalFloat(Arg(2), out var r2) && r2 > 0f ? r2 : 5f;
                    }
                    if (hasCustomOverrides)
                        ir.RequiresAiRefinement = true;
                    break;
                }

            case "StrictStackSpread":
            case "StrictUniformStackSpread":
                {
                    ir.MappedSdkKind = "StrictStackSpread";
                    ir.IsStandardMapped = true;
                    if (hasCustomOverrides)
                        ir.RequiresAiRefinement = true;
                    break;
                }

            case "StackTogether":
                {
                    ir.MappedSdkKind = "StackTogether";
                    ir.IsStandardMapped = true;
                    if (eval.TryEvalUInt(Arg(1), out var icon) && icon != 0u) ir.IconId = icon;
                    ir.DelaySec = eval.TryEvalFloat(Arg(2), out var del) && del > 0f ? del : 5f;
                    ir.Param1 = eval.TryEvalFloat(Arg(3), out var r) && r > 0f ? r : 3.5f;
                    break;
                }

            // 20. SharedTankbuster
            case "GenericSharedTankbuster":
            case "CastSharedTankbuster":
            case "IconSharedTankbuster":
                {
                    ir.MappedSdkKind = "SharedTankbuster";
                    ir.IsStandardMapped = true;
                    if (baseName == "IconSharedTankbuster")
                    {
                        if (eval.TryEvalUInt(Arg(1), out var ic) && ic != 0u) ir.IconId = ic;
                        if (eval.TryEvalUInt(Arg(2), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                        if (eval.TryEvalAoeShape(Arg(3), out _, out var r, out _, out _, out _) && r > 0f) ir.Param1 = r;
                    }
                    else
                    {
                        if (eval.TryEvalUInt(Arg(1), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                        if (eval.TryEvalAoeShape(Arg(2), out _, out var r, out _, out _, out _) && r > 0f) ir.Param1 = r;
                    }
                    if (ir.Param1 <= 0f) ir.Param1 = 5f;
                    break;
                }

            // 21. WildCharge / LineStack
            case "GenericWildCharge":
            case "InverseWildCharge":
            case "LineStack":
                {
                    ir.MappedSdkKind = "WildCharge";
                    ir.IsStandardMapped = true;
                    if (baseName == "LineStack")
                    {
                        if (eval.TryEvalUInt(Arg(2), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                        if (eval.TryEvalFloat(Arg(4), out var len) && len > 0f) ir.Param2 = len;
                        if (eval.TryEvalFloat(Arg(5), out var hw) && hw > 0f) ir.Param1 = hw;
                    }
                    else
                    {
                        ir.Param1 = eval.TryEvalFloat(Arg(1), out var hw) && hw > 0f ? hw : 3f;
                        var aidIdx = baseName == "InverseWildCharge" ? 3 : 2;
                        var lenIdx = baseName == "InverseWildCharge" ? 4 : 3;
                        if (eval.TryEvalUInt(Arg(aidIdx), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                        if (eval.TryEvalFloat(Arg(lenIdx), out var len) && len > 0f) ir.Param2 = len;
                    }
                    if (ir.Param1 <= 0f) ir.Param1 = 3f;
                    break;
                }

            // 22. Towers
            case "GenericTowers":
            case "CastTowers":
            case "GenericTowersOpenWorld":
            case "CastTowersOpenWorld":
                {
                    ir.MappedSdkKind = "Towers";
                    ir.IsStandardMapped = true;
                    if (eval.TryEvalUInt(Arg(1), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                    if (baseName is "CastTowers" or "CastTowersOpenWorld")
                    {
                        ir.Param1 = eval.TryEvalFloat(Arg(2), out var r) && r > 0f ? r : 3f;
                        if (eval.TryEvalUInt(Arg(3), out var minS) && minS > 0) ir.MinStacks = (int)minS;
                        if (eval.TryEvalUInt(Arg(4), out var maxS) && maxS is > 0 and <= 16) ir.MaxStacks = (int)maxS;
                    }
                    else
                    {
                        ir.Param1 = 3f;
                        if (hasCustomOverrides)
                            ir.RequiresAiRefinement = true;
                    }
                    break;
                }

            // 23. Tethers 家族
            case "TankbusterTether":
            case "InterceptTetherAOE":
            case "InterceptTether":
            case "StretchTetherDuo":
            case "StretchTetherSingle":
            case "InterceptTetherStatus":
                {
                    ir.MappedSdkKind = "Tethers";
                    ir.IsStandardMapped = true;
                    if (baseName == "StretchTetherDuo")
                    {
                        ir.Distance = eval.TryEvalFloat(Arg(1), out var dist) && dist > 0f ? dist : 15f;
                        ir.DurationSec = eval.TryEvalFloat(Arg(2), out var dur) && dur > 0f ? dur : 10f;
                        if (eval.TryEvalUInt(Arg(3), out var tid) && tid != 0u) ir.TetherId = tid;
                        if (eval.TryEvalUInt(Arg(6), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                    }
                    else if (baseName == "StretchTetherSingle")
                    {
                        if (eval.TryEvalUInt(Arg(1), out var tid) && tid != 0u) ir.TetherId = tid;
                        ir.Distance = eval.TryEvalFloat(Arg(2), out var dist) && dist > 0f ? dist : 15f;
                        if (eval.TryEvalUInt(Arg(4), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                    }
                    else
                    {
                        if (eval.TryEvalUInt(Arg(1), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                        if (eval.TryEvalUInt(Arg(2), out var tid) && tid != 0u) ir.TetherId = tid;
                    }
                    if (ir.DurationSec <= 0f) ir.DurationSec = 10f;
                    break;
                }

            // 24. Chains
            case "Chains":
                {
                    ir.MappedSdkKind = "Chains";
                    ir.IsStandardMapped = true;
                    if (eval.TryEvalUInt(Arg(1), out var tid) && tid != 0u) ir.TetherId = tid;
                    if (eval.TryEvalUInt(Arg(2), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                    ir.Distance = eval.TryEvalFloat(Arg(3), out var d) && d > 0f ? d : 20f;
                    break;
                }

            // 25. TankSwap
            case "TankSwap":
                {
                    ir.MappedSdkKind = "TankSwap";
                    ir.IsStandardMapped = true;
                    if (eval.TryEvalUInt(Arg(1), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                    break;
                }

            // 26. Knockback 家族
            case "GenericKnockback":
            case "SimpleKnockbacks":
            case "SimpleKnockbackGroups":
                {
                    ir.MappedSdkKind = "Knockback";
                    ir.IsStandardMapped = true;
                    foreach (var a in eval.EvalUIntArray(Arg(1)))
                        AddUnique(ir.ActionIds, a);
                    if (baseName is "SimpleKnockbacks" or "SimpleKnockbackGroups")
                    {
                        ir.Distance = eval.TryEvalFloat(Arg(2), out var dist) && dist > 0f ? dist : 15f;
                        if (eval.TryEvalBool(Arg(3), out var ign)) ir.IgnoreImmunity = ign;
                        var kindText = args.Select(a => a.Expression.ToString()).FirstOrDefault(t => t.Contains("Kind.", StringComparison.Ordinal));
                        if (kindText is not null && kindText.Contains("Towards", StringComparison.Ordinal))
                            ir.IsDrawIn = true;
                    }
                    else
                    {
                        ir.Distance = 15f;
                        if (hasCustomOverrides)
                            ir.RequiresAiRefinement = true;
                    }
                    break;
                }

            // 27. ForcedMarch 家族
            case "GenericForcedMarch":
            case "StatusDrivenForcedMarch":
            case "ActionDrivenForcedMarch":
                {
                    ir.MappedSdkKind = "ForcedMarch";
                    ir.IsStandardMapped = true;
                    ir.Distance = 12f;
                    if (baseName == "StatusDrivenForcedMarch")
                    {
                        if (eval.TryEvalFloat(Arg(1), out var dur) && dur > 0f) ir.Distance = dur * 6f;
                        for (var k = 2; k <= 5; k++)
                        {
                            if (eval.TryEvalUInt(Arg(k), out var sid) && sid != 0u)
                                AddUnique(ir.StatusIds, sid);
                        }
                    }
                    else if (baseName == "ActionDrivenForcedMarch")
                    {
                        if (eval.TryEvalUInt(Arg(1), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                        if (eval.TryEvalFloat(Arg(2), out var dur) && dur > 0f) ir.Distance = dur * 6f;
                    }
                    break;
                }

            // 28. Gaze 家族
            case "GenericGaze":
            case "CastGaze":
            case "CastGazes":
            case "CastWeakpoint":
                {
                    ir.MappedSdkKind = "Gaze";
                    ir.IsStandardMapped = true;
                    foreach (var a in eval.EvalUIntArray(Arg(1)))
                        AddUnique(ir.ActionIds, a);
                    if (baseName is "CastGaze" or "CastGazes" && eval.TryEvalBool(Arg(2), out var inv))
                        ir.Invert = inv;
                    break;
                }

            // 29. StayMove
            case "StayMove":
                {
                    ir.MappedSdkKind = "StayMove";
                    ir.IsStandardMapped = true;
                    if (hasCustomOverrides)
                        ir.RequiresAiRefinement = true;
                    break;
                }

            // 30. ThinIce
            case "ThinIce":
                {
                    ir.MappedSdkKind = "ThinIce";
                    ir.IsStandardMapped = true;
                    ir.Distance = eval.TryEvalFloat(Arg(1), out var d) && d > 0f ? d : 10f;
                    if (eval.TryEvalUInt(Arg(3), out var sid) && sid != 0u)
                        AddUnique(ir.StatusIds, sid);
                    else if (ir.StatusIds.Count == 0)
                        ir.StatusIds.Add(911u);
                    break;
                }

            // 31. TemporaryMisdirection / Spinning
            case "TemporaryMisdirection":
            case "Spinning":
                {
                    ir.MappedSdkKind = "TemporaryMisdirection";
                    ir.IsStandardMapped = true;
                    if (eval.TryEvalUInt(Arg(1), out var aid) && aid != 0u) AddUnique(ir.ActionIds, aid);
                    if (baseName == "Spinning" && eval.TryEvalUInt(Arg(3), out var sid) && sid != 0u)
                        AddUnique(ir.StatusIds, sid);
                    if (ir.StatusIds.Count == 0)
                        ir.StatusIds.Add(baseName == "Spinning" ? 2973u : 1422u);
                    break;
                }

            // 32. DirectionalParry
            case "DirectionalParry":
                {
                    ir.MappedSdkKind = "DirectionalParry";
                    ir.IsStandardMapped = true;
                    foreach (var oid in eval.EvalUIntArray(Arg(1)))
                        AddUnique(ir.Oids, oid);
                    break;
                }

            // 33. Adds / AddsMulti / AddsPointless / GenericInvincible
            case "Adds":
            case "AddsPointless":
            case "AddsMulti":
            case "GenericInvincible":
                {
                    ir.MappedSdkKind = "AddsPriority";
                    ir.IsStandardMapped = true;
                    foreach (var oid in eval.EvalUIntArray(Arg(1)))
                        AddUnique(ir.Oids, oid);
                    if (baseName is "Adds" or "AddsMulti" && eval.TryEvalUInt(Arg(2), out var prio))
                        ir.Priority = Math.Clamp((int)prio * 20 + 60, 10, 150);
                    break;
                }

            // 34. CleansableDebuff
            case "CleansableDebuff":
                {
                    ir.MappedSdkKind = "CleansableDebuff";
                    ir.IsStandardMapped = true;
                    if (eval.TryEvalUInt(Arg(1), out var sid) && sid != 0u)
                        AddUnique(ir.StatusIds, sid);
                    break;
                }

            // 35. Dispel
            case "Dispel":
                {
                    ir.MappedSdkKind = "DispelHint";
                    ir.IsStandardMapped = true;
                    if (eval.TryEvalUInt(Arg(1), out var sid) && sid != 0u)
                        AddUnique(ir.StatusIds, sid);
                    break;
                }

            // 36. 其他非标准自定义 BossComponent
            default:
                {
                    ir.MappedSdkKind = "CustomRefinement";
                    ir.IsStandardMapped = false;
                    ir.RequiresAiRefinement = true;
                    break;
                }
        }
    }

    private static void ScanComponentBody(ClassDeclarationSyntax compDecl, ExpressionEvaluator eval, ComponentIr ir)
    {
        var text = compDecl.ToString();

        // 检测 KeepOnPhaseChange => true
        if (text.Contains("KeepOnPhaseChange", StringComparison.Ordinal))
        {
            foreach (var prop in compDecl.Members.OfType<PropertyDeclarationSyntax>())
            {
                if (prop.Identifier.ValueText == "KeepOnPhaseChange" &&
                    prop.ToString().Contains("true", StringComparison.Ordinal))
                {
                    ir.KeepOnPhaseChange = true;
                }
            }
        }

        // 检测覆写的事件回调
        foreach (var m in compDecl.Members.OfType<MethodDeclarationSyntax>())
        {
            var name = m.Identifier.ValueText;
            if (name.StartsWith("On", StringComparison.Ordinal))
                AddUnique(ir.WatchedEvents, name);
        }

        // 扫描 FindComponent<T>() 引用
        foreach (var gn in compDecl.DescendantNodes().OfType<GenericNameSyntax>())
        {
            if (gn.Identifier.ValueText == "FindComponent" && gn.TypeArgumentList.Arguments.Count == 1)
            {
                var target = ExpressionEvaluator.ExtractShortTypeName(gn.TypeArgumentList.Arguments[0]);
                if (!string.IsNullOrEmpty(target) && target != ir.ClassName)
                    AddUnique(ir.ReferencedComponents, target);
            }
        }

        // 扫描代码体引用的 AID / SID / OID / IconID / TetherID 常量
        foreach (var ma in compDecl.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
        {
            var enumType = ExpressionEvaluator.ExtractShortTypeName(ma.Expression);
            if (!eval.TryEvalUInt(ma, out var val) || val == 0u)
                continue;

            switch (enumType)
            {
                case "AID":
                    if (ir.ActionIds.Count < 16) AddUnique(ir.ActionIds, val);
                    break;
                case "SID":
                    if (ir.StatusIds.Count < 8) AddUnique(ir.StatusIds, val);
                    break;
                case "OID":
                    if (ir.Oids.Count < 8) AddUnique(ir.Oids, val);
                    break;
                case "IconID":
                    if (ir.IconId == 0u) ir.IconId = val;
                    break;
                case "TetherID":
                    if (ir.TetherId == 0u) ir.TetherId = val;
                    break;
            }
        }
    }

    private static void AnalyzeCrossPhaseDependencies(EncounterModuleIr ir)
    {
        var compByName = ir.Components.ToDictionary(c => c.ClassName, StringComparer.Ordinal);
        var phaseIndexByComp = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);

        for (var pIdx = 0; pIdx < ir.Phases.Count; pIdx++)
        {
            var ph = ir.Phases[pIdx];
            foreach (var c in ph.ActivatedComponents)
                AddPhaseMembership(phaseIndexByComp, c, pIdx);
            foreach (var st in ph.States)
            {
                foreach (var c in st.ActivatedComponents)
                    AddPhaseMembership(phaseIndexByComp, c, pIdx);
            }
        }

        // 1. 凡在状态机早期阶段激活且跨多阶段存活、或被其他阶段组件 FindComponent<T> 引用的组件标记跨阶段
        foreach (var comp in ir.Components)
        {
            foreach (var refName in comp.ReferencedComponents)
            {
                if (!compByName.TryGetValue(refName, out var targetComp))
                    continue;

                var crossPhase = ir.Phases.Count > 1 &&
                                 phaseIndexByComp.TryGetValue(comp.ClassName, out var srcPhases) &&
                                 phaseIndexByComp.TryGetValue(refName, out var dstPhases) &&
                                 !srcPhases.Overlaps(dstPhases);

                if (crossPhase || targetComp.KeepOnPhaseChange)
                {
                    targetComp.KeepOnPhaseChange = true;
                    var key = $"xphase_{ToSnakeAscii(targetComp.ClassName)}";
                    AddUnique(targetComp.BlackboardWriteKeys, key);
                    AddUnique(comp.BlackboardReadKeys, key);

                    ir.CrossPhaseDependencies.Add(new CrossPhaseDependencyIr
                    {
                        SourceComponent = comp.ClassName,
                        Target = targetComp.ClassName,
                        Kind = "FindComponent",
                        BlackboardKey = key
                    });
                }
            }
        }

        // 2. 凡声明 KeepOnPhaseChange=true 的组件，确保均有明确的 Blackboard 读写对或空间标签
        foreach (var comp in ir.Components)
        {
            if (!comp.KeepOnPhaseChange)
                continue;

            var key = $"xphase_{ToSnakeAscii(comp.ClassName)}";
            AddUnique(comp.BlackboardWriteKeys, key);
            AddUnique(comp.BlackboardReadKeys, key);

            ir.CrossPhaseDependencies.Add(new CrossPhaseDependencyIr
            {
                SourceComponent = comp.ClassName,
                Target = comp.Oids.Count > 0 ? $"oid_{comp.Oids[0]:X}" : key,
                Kind = comp.Oids.Count > 0 ? "PersistentOid" : "KeepOnPhaseChange",
                BlackboardKey = key
            });
        }

        // 3. 特殊知名跨阶段持久实体识别（如 UCOB Neurolink / Hatch、UWU 阶段球、TOP/TEA/DSW/FRU 多阶段追踪）
        if (ir.Phases.Count > 1 && !ir.Components.Any(c => c.KeepOnPhaseChange))
        {
            // 若多阶段副本有在 P1 激活但从未在 P1 卸载且跨阶段被 DeactivateOnExit<T> 卸载的组件（如 UCOB Hatch）
            var p0Activations = new HashSet<string>(ir.Phases[0].ActivatedComponents, StringComparer.Ordinal);
            for (var pIdx = 1; pIdx < ir.Phases.Count; pIdx++)
            {
                foreach (var deact in ir.Phases[pIdx].DeactivatedComponents)
                {
                    if (p0Activations.Contains(deact) && compByName.TryGetValue(deact, out var comp))
                    {
                        comp.KeepOnPhaseChange = true;
                        var key = $"xphase_{ToSnakeAscii(comp.ClassName)}";
                        AddUnique(comp.BlackboardWriteKeys, key);
                        AddUnique(comp.BlackboardReadKeys, key);
                        ir.CrossPhaseDependencies.Add(new CrossPhaseDependencyIr
                        {
                            SourceComponent = comp.ClassName,
                            Target = ir.Phases[pIdx].PhaseId,
                            Kind = "KeepOnPhaseChange",
                            BlackboardKey = key
                        });
                    }
                }
            }
        }
    }

    private static void AddPhaseMembership(Dictionary<string, HashSet<int>> map, string comp, int phaseIndex)
    {
        if (!map.TryGetValue(comp, out var set))
        {
            set = [];
            map[comp] = set;
        }
        set.Add(phaseIndex);
    }

    private static void ExtractFirstShapeFromBody(ClassDeclarationSyntax compDecl, ExpressionEvaluator eval, ComponentIr ir)
    {
        foreach (var oc in compDecl.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
        {
            var typeName = ExpressionEvaluator.ExtractShortTypeName(oc.Type);
            if (!typeName.StartsWith("AOEShape", StringComparison.Ordinal))
                continue;
            if (eval.TryEvalAoeShape(oc, out var s, out var p1, out var p2, out var p3, out var inv))
            {
                ir.ShapeKind = s;
                ir.Param1 = p1;
                ir.Param2 = p2;
                ir.Param3 = p3;
                ir.Invert = inv;
                return;
            }
        }
    }

    private static void ExtractConcentricShapes(ExpressionSyntax? expr, ExpressionEvaluator eval, ComponentIr ir)
    {
        if (expr is null)
            return;

        var nodes = expr.DescendantNodesAndSelf().OfType<ObjectCreationExpressionSyntax>();
        var idx = 0;
        foreach (var oc in nodes)
        {
            var typeName = ExpressionEvaluator.ExtractShortTypeName(oc.Type);
            if (typeName is not ("AOEShapeCircle" or "AOEShapeDonut"))
                continue;

            if (eval.TryEvalAoeShape(oc, out var shape, out var p1, out var p2, out _, out _))
            {
                ir.ConcentricSteps.Add(new ConcentricStepIr
                {
                    Shape = shape == "Donut" ? "Donut" : "Circle",
                    OuterRadius = p1 > 0f ? p1 : 6f,
                    InnerRadius = shape == "Donut" ? p2 : 0f,
                    DelaySec = 2.0f * (idx + 1),
                    ActionId = idx < ir.ActionIds.Count ? ir.ActionIds[idx] : 0u
                });
                idx++;
                if (ir.ConcentricSteps.Count >= 8)
                    break;
            }
        }
    }

    private static void ExtractConcentricShapesFromBody(ClassDeclarationSyntax compDecl, ExpressionEvaluator eval, ComponentIr ir)
    {
        var idx = 0;
        foreach (var oc in compDecl.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
        {
            var typeName = ExpressionEvaluator.ExtractShortTypeName(oc.Type);
            if (typeName is not ("AOEShapeCircle" or "AOEShapeDonut"))
                continue;
            if (eval.TryEvalAoeShape(oc, out var shape, out var p1, out var p2, out _, out _))
            {
                ir.ConcentricSteps.Add(new ConcentricStepIr
                {
                    Shape = shape == "Donut" ? "Donut" : "Circle",
                    OuterRadius = p1 > 0f ? p1 : 6f,
                    InnerRadius = shape == "Donut" ? p2 : 0f,
                    DelaySec = 2.0f * (idx + 1),
                    ActionId = idx < ir.ActionIds.Count ? ir.ActionIds[idx] : 0u
                });
                idx++;
                if (ir.ConcentricSteps.Count >= 8)
                    break;
            }
        }
    }

    private static void ExtractOidsFromExpression(SyntaxNode node, ExpressionEvaluator eval, List<uint> oids)
    {
        foreach (var ma in node.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
        {
            if (ExpressionEvaluator.ExtractShortTypeName(ma.Expression) == "OID" &&
                eval.TryEvalUInt(ma, out var oid) && oid != 0u)
            {
                AddUnique(oids, oid);
            }
        }
    }

    private static (string BaseName, IReadOnlyList<ArgumentSyntax> BaseArgs) GetBaseClassAndArgs(ClassDeclarationSyntax decl)
    {
        if (decl.BaseList is not null)
        {
            foreach (var bt in decl.BaseList.Types)
            {
                var name = ExpressionEvaluator.ExtractShortTypeName(bt.Type);
                if (bt is PrimaryConstructorBaseTypeSyntax pbt)
                    return (name, pbt.ArgumentList.Arguments);

                // 检查显式构造器的 : base(...)
                foreach (var ctor in decl.Members.OfType<ConstructorDeclarationSyntax>())
                {
                    if (ctor.Initializer is { ThisOrBaseKeyword.RawKind: (int)SyntaxKind.BaseKeyword } init)
                        return (name, init.ArgumentList.Arguments);
                }
                return (name, Array.Empty<ArgumentSyntax>());
            }
        }
        return (string.Empty, Array.Empty<ArgumentSyntax>());
    }

    private static bool HasSubstantialCustomLogic(ClassDeclarationSyntax compDecl)
    {
        foreach (var m in compDecl.Members.OfType<MethodDeclarationSyntax>())
        {
            var n = m.Identifier.ValueText;
            if (n is "ActiveAOEs" or "Update" or "OnCastStarted" or "OnCastFinished" or "OnEventCast" or
                "OnStatusGain" or "OnStatusLose" or "OnTethered" or "OnEventIcon" or "OnMapEffect" or
                "OnActorCreated" or "OnActorNpcYell" or "OnActorEAnim" or "OnActorPlayActionTimeline")
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsKnownStandardBase(string name) => name is
        "SimpleAOEs" or "ProximityAOEs" or "ChargeAOEs" or "SimpleAOEGroups" or "SimpleAOEGroupsByTimewindow" or
        "SimpleChargeAOEGroups" or "GenericAOEs" or "Voidzone" or "VoidzoneAtCastTarget" or
        "VoidzoneAtCastTargetGroup" or "PersistentInvertibleVoidzone" or "PersistentInvertibleVoidzoneByCast" or
        "CastCounter" or "CastCounterMulti" or "CastHint" or "CastHints" or "CastInterruptHint" or
        "RaidwideCast" or "RaidwideCasts" or "RaidwideInstant" or "RaidwideCastDelay" or "RaidwideCastsDelay" or
        "RaidwideAfterNPCYell" or "SingleTargetCast" or "SingleTargetCasts" or "SingleTargetInstant" or
        "SingleTargetCastDelay" or "SingleTargetEventDelay" or "SingleTargetDelayableCast" or
        "SingleTargetDelayableCasts" or "ConcentricAOEs" or "Exaflare" or "SimpleExaflare" or
        "GenericRotatingAOE" or "GenericChasingAOEs" or "StandardChasingAOEs" or
        "GenericLineOfSightAOE" or "CastLineOfSightAOE" or "CastLineOfSightAOEComplex" or
        "GenericTwister" or "CastTwister" or "GenericBaitAway" or "BaitAwayEveryone" or
        "BaitAwayTethers" or "BaitAwayIcon" or "BaitAwayIconMulti" or "BaitAwayCast" or
        "BaitAwayChargeCast" or "BaitAwayChargeTether" or "GenericBaitProximity" or "GenericBaitStack" or
        "Cleave" or "GenericProtean" or "SimpleProtean" or "StackWithCastTargets" or "SpreadFromCastTargets" or
        "CastStackSpread" or "StackWithIcon" or "DonutStack" or "SpreadFromIcon" or "IconStackSpread" or
        "GenericStackSpread" or "UniformStackSpread" or "StatusStackSpread" or "StrictStackSpread" or
        "StrictUniformStackSpread" or "StackTogether" or "GenericSharedTankbuster" or "CastSharedTankbuster" or
        "IconSharedTankbuster" or "GenericWildCharge" or "InverseWildCharge" or "LineStack" or
        "GenericTowers" or "CastTowers" or "GenericTowersOpenWorld" or "CastTowersOpenWorld" or
        "TankbusterTether" or "InterceptTetherAOE" or "InterceptTether" or "StretchTetherDuo" or
        "StretchTetherSingle" or "InterceptTetherStatus" or "Chains" or "TankSwap" or
        "GenericKnockback" or "SimpleKnockbacks" or "SimpleKnockbackGroups" or "GenericForcedMarch" or
        "StatusDrivenForcedMarch" or "ActionDrivenForcedMarch" or "GenericGaze" or "CastGaze" or
        "CastGazes" or "CastWeakpoint" or "StayMove" or "ThinIce" or "TemporaryMisdirection" or
        "Spinning" or "DirectionalParry" or "Adds" or "AddsPointless" or "AddsMulti" or
        "GenericInvincible" or "CleansableDebuff" or "Dispel";

    private static List<ParsedFile> CollectScopeFiles(
        ParsedFile primaryFile,
        Dictionary<string, List<ParsedFile>> filesByNamespace,
        Dictionary<string, List<ParsedFile>> filesByDir)
    {
        var result = new List<ParsedFile> { primaryFile };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { primaryFile.FullPath };

        if (filesByNamespace.TryGetValue(primaryFile.Namespace, out var sameNs))
        {
            foreach (var f in sameNs)
            {
                if (seen.Add(f.FullPath))
                    result.Add(f);
            }
        }

        // 若当前文件与父命名空间共享通用枚举/基类，且同目录无冲突则补充同目录非模块共享文件（*Enums.cs / *Common.cs）
        if (filesByDir.TryGetValue(primaryFile.RelativeDir, out var sameDir))
        {
            foreach (var f in sameDir)
            {
                var fn = Path.GetFileNameWithoutExtension(f.FullPath);
                if (fn.Contains("Enum", StringComparison.OrdinalIgnoreCase) ||
                    fn.Contains("Common", StringComparison.OrdinalIgnoreCase) ||
                    fn.Contains("Shared", StringComparison.OrdinalIgnoreCase))
                {
                    if (seen.Add(f.FullPath))
                        result.Add(f);
                }
            }
        }

        return result;
    }

    private static (Dictionary<string, Dictionary<string, uint>> Enums, Dictionary<string, ExpressionSyntax> Symbols)
        BuildScopeSymbols(List<ParsedFile> scopeFiles, ClassDeclarationSyntax? primaryClass = null)
    {
        var enums = new Dictionary<string, Dictionary<string, uint>>(StringComparer.Ordinal);
        var symbols = new Dictionary<string, ExpressionSyntax>(StringComparer.Ordinal);

        // 先收枚举（两轮以支持枚举互相引用）
        for (var pass = 0; pass < 2; pass++)
        {
            foreach (var pf in scopeFiles)
            {
                foreach (var ed in pf.Root.DescendantNodes().OfType<EnumDeclarationSyntax>())
                {
                    var name = ed.Identifier.ValueText;
                    var evaluated = ExpressionEvaluator.EvaluateEnumMembers(ed, enums);
                    if (!enums.TryGetValue(name, out var existing))
                        enums[name] = evaluated;
                    else
                    {
                        foreach (var kv in evaluated)
                            existing.TryAdd(kv.Key, kv.Value);
                    }
                }
            }
        }

        // 再收类级常量与静态字段
        foreach (var pf in scopeFiles)
        {
            foreach (var cd in pf.Root.DescendantNodes().OfType<ClassDeclarationSyntax>())
                CollectClassFields(cd, symbols);
        }

        // 主模块类字段覆盖同名符号（优先级最高）
        if (primaryClass is not null)
            CollectClassFields(primaryClass, symbols, overwrite: true);

        return (enums, symbols);
    }

    private static void CollectClassFields(
        ClassDeclarationSyntax cd,
        Dictionary<string, ExpressionSyntax> symbols,
        bool overwrite = false)
    {
        var clsName = cd.Identifier.ValueText;
        foreach (var field in cd.Members.OfType<FieldDeclarationSyntax>())
        {
            foreach (var v in field.Declaration.Variables)
            {
                if (v.Initializer?.Value is null)
                    continue;
                var name = v.Identifier.ValueText;
                if (overwrite)
                {
                    symbols[name] = v.Initializer.Value;
                    symbols[$"{clsName}.{name}"] = v.Initializer.Value;
                }
                else
                {
                    symbols.TryAdd(name, v.Initializer.Value);
                    symbols.TryAdd($"{clsName}.{name}", v.Initializer.Value);
                }
            }
        }

        foreach (var prop in cd.Members.OfType<PropertyDeclarationSyntax>())
        {
            var expr = prop.Initializer?.Value ?? prop.ExpressionBody?.Expression;
            if (expr is null)
                continue;
            var name = prop.Identifier.ValueText;
            if (overwrite)
            {
                symbols[name] = expr;
                symbols[$"{clsName}.{name}"] = expr;
            }
            else
            {
                symbols.TryAdd(name, expr);
                symbols.TryAdd($"{clsName}.{name}", expr);
            }
        }
    }

    private static ExpressionEvaluator BuildMergedEvaluator(
        EncounterModuleIr moduleIr,
        Dictionary<string, ExpressionSyntax> localSymbols)
    {
        var enums = new Dictionary<string, Dictionary<string, uint>>(StringComparer.Ordinal)
        {
            ["OID"] = moduleIr.Oids,
            ["AID"] = moduleIr.Aids,
            ["SID"] = moduleIr.Sids,
            ["IconID"] = moduleIr.IconIds,
            ["TetherID"] = moduleIr.TetherIds
        };
        return new ExpressionEvaluator(enums, localSymbols);
    }

    private static Dictionary<string, ClassDeclarationSyntax> CollectComponentDeclarations(
        List<ParsedFile> scopeFiles,
        ClassDeclarationSyntax primaryModuleClass)
    {
        var map = new Dictionary<string, ClassDeclarationSyntax>(StringComparer.Ordinal);
        foreach (var pf in scopeFiles)
        {
            foreach (var cd in pf.Root.DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                if (cd == primaryModuleClass)
                    continue;
                if (cd.BaseList is null)
                    continue;

                var isStateOrModuleOrConfig = false;
                foreach (var bt in cd.BaseList.Types)
                {
                    var bn = ExpressionEvaluator.ExtractShortTypeName(bt.Type);
                    if (bn is "BossModule" or "SimpleBossModule" or "OpenWorldFate" or "THTemplate" or
                        "StateMachineBuilder" or "ZoneModule" or "ConfigNode" or "PalaceFloorModule")
                    {
                        isStateOrModuleOrConfig = true;
                        break;
                    }
                }
                if (isStateOrModuleOrConfig)
                    continue;

                map.TryAdd(cd.Identifier.ValueText, cd);
            }
        }
        return map;
    }

    private static bool BelongsToSameModuleScope(
        ClassDeclarationSyntax compDecl,
        ParsedFile moduleFile,
        ClassDeclarationSyntax moduleClass)
    {
        if (compDecl.SyntaxTree == moduleClass.SyntaxTree)
            return true;
        var root = compDecl.SyntaxTree.GetRoot() as CompilationUnitSyntax;
        return root is not null && string.Equals(ExtractNamespace(root), moduleFile.Namespace, StringComparison.Ordinal);
    }

    private static ClassDeclarationSyntax? FindStateMachineClass(List<ParsedFile> scopeFiles, string statesClassName)
    {
        ClassDeclarationSyntax? fallback = null;
        foreach (var pf in scopeFiles)
        {
            foreach (var cd in pf.Root.DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                if (string.Equals(cd.Identifier.ValueText, statesClassName, StringComparison.Ordinal))
                    return cd;
                if (fallback is null && cd.BaseList is not null &&
                    cd.BaseList.Types.Any(t => ExpressionEvaluator.ExtractShortTypeName(t.Type) == "StateMachineBuilder"))
                {
                    fallback = cd;
                }
            }
        }
        return fallback;
    }

    private static List<InvocationExpressionSyntax> UnwrapFluentChain(ExpressionSyntax expr)
    {
        var list = new List<InvocationExpressionSyntax>();
        var cur = expr;
        if (cur is AssignmentExpressionSyntax assign)
            cur = assign.Left;

        while (cur is not null)
        {
            if (cur is InvocationExpressionSyntax inv)
            {
                list.Add(inv);
                cur = inv.Expression is MemberAccessExpressionSyntax ma ? ma.Expression : null;
            }
            else if (cur is MemberAccessExpressionSyntax ma2)
            {
                cur = ma2.Expression;
            }
            else
            {
                break;
            }
        }
        list.Reverse();
        return list;
    }

    private static string GetInvokedMethodName(InvocationExpressionSyntax inv) => inv.Expression switch
    {
        MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
        IdentifierNameSyntax id => id.Identifier.ValueText,
        GenericNameSyntax gn => gn.Identifier.ValueText,
        _ => string.Empty
    };

    private static void CollectActivationsFromChain(
        List<InvocationExpressionSyntax> chain,
        List<string> activated,
        List<string> deactivated)
    {
        foreach (var call in chain)
        {
            if (call.Expression is MemberAccessExpressionSyntax { Name: GenericNameSyntax gn })
            {
                var method = gn.Identifier.ValueText;
                if (method == "ActivateOnEnter" && gn.TypeArgumentList.Arguments.Count == 1)
                {
                    AddUnique(activated, ExpressionEvaluator.ExtractShortTypeName(gn.TypeArgumentList.Arguments[0]));
                }
                else if (method == "DeactivateOnExit" && gn.TypeArgumentList.Arguments.Count == 1)
                {
                    AddUnique(deactivated, ExpressionEvaluator.ExtractShortTypeName(gn.TypeArgumentList.Arguments[0]));
                }
            }
        }
    }

    private static void CollectAllActivationsInSubtree(SyntaxNode root, List<string> activated, List<string> deactivated)
    {
        foreach (var gn in root.DescendantNodes().OfType<GenericNameSyntax>())
        {
            if (gn.TypeArgumentList.Arguments.Count != 1)
                continue;
            var arg = ExpressionEvaluator.ExtractShortTypeName(gn.TypeArgumentList.Arguments[0]);
            if (gn.Identifier.ValueText == "ActivateOnEnter")
                AddUnique(activated, arg);
            else if (gn.Identifier.ValueText == "DeactivateOnExit")
                AddUnique(deactivated, arg);
        }
    }

    private static AttributeSyntax? FindAttribute(ClassDeclarationSyntax classDecl, string name)
    {
        foreach (var list in classDecl.AttributeLists)
        {
            foreach (var attr in list.Attributes)
            {
                var n = ExpressionEvaluator.ExtractShortTypeName(attr.Name);
                if (string.Equals(n, name, StringComparison.Ordinal) ||
                    string.Equals(n, $"{name}Attribute", StringComparison.Ordinal))
                {
                    return attr;
                }
            }
        }
        return null;
    }

    private static string ExtractNamespace(CompilationUnitSyntax root)
    {
        var fns = root.Members.OfType<FileScopedNamespaceDeclarationSyntax>().FirstOrDefault();
        if (fns is not null)
            return fns.Name.ToString();
        var ns = root.Members.OfType<NamespaceDeclarationSyntax>().FirstOrDefault();
        return ns?.Name.ToString() ?? string.Empty;
    }

    private static string? ExtractTypeOfName(ExpressionSyntax expr) =>
        expr is TypeOfExpressionSyntax tof ? ExpressionEvaluator.ExtractShortTypeName(tof.Type) : null;

    private static string ExtractIdentifierName(ExpressionSyntax expr) => expr switch
    {
        IdentifierNameSyntax id => id.Identifier.ValueText,
        MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
        _ => string.Empty
    };

    private static int ExtractDefaultSortOrder(string className)
    {
        var m = LeadingDigitsRegex.Match(className);
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
            ? v
            : 0;
    }

    private static bool TryGetDungeonFolderKey(string relativeDir, out string folderKey)
    {
        var segs = relativeDir.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segs.Length >= 3 && string.Equals(segs[1], "Dungeon", StringComparison.OrdinalIgnoreCase))
        {
            folderKey = $"{segs[0]}/Dungeon/{segs[2]}";
            return true;
        }
        folderKey = string.Empty;
        return false;
    }

    private static void CopyEnumIfPresent(
        Dictionary<string, Dictionary<string, uint>> enums,
        string enumName,
        Dictionary<string, uint> target)
    {
        if (!enums.TryGetValue(enumName, out var src))
            return;
        foreach (var kv in src)
            target.TryAdd(kv.Key, kv.Value);
    }

    private static string MakeUniqueModuleKey(
        string expansion,
        string category,
        string className,
        HashSet<string> used)
    {
        var baseKey = ToSnakeAscii(className);
        if (used.Add(baseKey))
            return baseKey;

        var scopedKey = $"{ToSnakeAscii(expansion)}_{ToSnakeAscii(category)}_{baseKey}";
        if (used.Add(scopedKey))
            return scopedKey;

        for (var i = 2; ; i++)
        {
            var candidate = $"{scopedKey}_{i}";
            if (used.Add(candidate))
                return candidate;
        }
    }

    /// <summary>将 PascalCase 标识符转为纯 ASCII snake_case。</summary>
    public static string ToSnakeAscii(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return "unknown";

        var chars = new List<char>(input.Length + 8);
        for (var i = 0; i < input.Length; i++)
        {
            var ch = input[i];
            if (!char.IsAsciiLetterOrDigit(ch))
            {
                if (chars.Count > 0 && chars[^1] != '_')
                    chars.Add('_');
                continue;
            }

            if (char.IsAsciiLetterUpper(ch) && i > 0 && chars.Count > 0 && chars[^1] != '_' &&
                char.IsAsciiLetterLower(input[i - 1]))
            {
                chars.Add('_');
            }
            chars.Add(char.ToLowerInvariant(ch));
        }

        var result = new string(chars.ToArray()).Trim('_');
        return string.IsNullOrEmpty(result) ? "unknown" : result;
    }

    /// <summary>将任意字符串清洗为纯 ASCII 合法标识。</summary>
    public static string SanitizeAsciiLabel(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;

        var chars = new List<char>(raw.Length);
        foreach (var ch in raw)
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-' or ' ' or ':' or '.')
                chars.Add(ch);
        }
        var s = new string(chars.ToArray()).Trim();
        return string.IsNullOrEmpty(s) ? fallback : s;
    }

    /// <summary>清洗为合法 C# 标识符。</summary>
    public static string SanitizeIdentifier(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "Item";

        var chars = new List<char>(raw.Length);
        foreach (var ch in raw)
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch == '_')
                chars.Add(ch);
        }

        if (chars.Count == 0 || char.IsAsciiDigit(chars[0]))
            chars.Insert(0, 'M');

        return new string(chars.ToArray());
    }

    private static void AddUnique<T>(List<T> list, T item)
    {
        if (!list.Contains(item))
            list.Add(item);
    }

    private sealed record ParsedFile(
        string FullPath,
        string RelativePath,
        string RelativeDir,
        string Namespace,
        CompilationUnitSyntax Root);
}
