using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using AEAssist4.Trust;
using AEAssist4.Trust.EncounterSdk;
using AEAssist4.Trust.EncounterSdk.Flow;
using AEAssist4.Trust.EncounterSdk.Packs;

namespace AEAssist4.TrustStudio;

/// <summary>
/// Trust v4 源码按需编译、流程图干跑投影、Boss 机制/攻略元数据抽取与实时编译校验引擎。
/// 所有临时编译程序集均装入可回收 <see cref="TrustPackLoadContext"/> 并在投影结束后立即卸载，避免内存泄漏与锁盘。
/// </summary>
[SuppressMessage(
    "AEAssist4",
    "AEAS0011",
    Justification = "Reflection metadata cache fields are read-only once initialized for offline Trust Studio projection.")]
public sealed class TrustStudioProjector
{
    private static readonly FieldInfo? StateMachineStatesField =
        typeof(EncounterStateMachine).GetField("_states", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly PropertyInfo? StateTriggerKindProp =
        typeof(EncounterState).GetProperty("TriggerKind", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly PropertyInfo? StateTriggerActionIdProp =
        typeof(EncounterState).GetProperty("TriggerActionId", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly PropertyInfo? StateHasBoundsOverrideProp =
        typeof(EncounterState).GetProperty("HasBoundsOverride", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly PropertyInfo? StateBoundsOverrideProp =
        typeof(EncounterState).GetProperty("BoundsOverride", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? ModuleComponentsField =
        typeof(EncounterModule).GetField("_components", BindingFlags.Instance | BindingFlags.NonPublic);

    private readonly TrustStudioWorkspace _workspace;

    /// <summary>构造源码投影与校验引擎。</summary>
    public TrustStudioProjector(TrustStudioWorkspace workspace)
    {
        _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
    }

    /// <summary>构建 <c>GET /api/index</c> 完整索引与分组统计摘要。</summary>
    public TrustIndexResponse BuildIndexResponse()
    {
        var idx = _workspace.Index;
        var flows = new List<TrustFlowSummaryDto>(128);
        var encounters = new List<TrustEncounterSummaryDto>(1536);
        var catCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < idx.Duties.Length; i++)
        {
            var duty = idx.Duties[i];
            var dutyHasOverride = _workspace.HasAnyOverrideForDuty(duty.DutyKey);

            if (!string.IsNullOrWhiteSpace(duty.FlowTypeName))
            {
                var flowFile = Path.GetFileName(duty.FlowSourcePath ?? string.Empty);
                var flowHasOverride = !string.IsNullOrEmpty(flowFile) && _workspace.HasOverride(duty.DutyKey, flowFile, out _);
                flows.Add(new TrustFlowSummaryDto
                {
                    DutyKey = duty.DutyKey,
                    TerritoryId = duty.TerritoryId,
                    ContentFinderConditionId = duty.ContentFinderConditionId,
                    FlowTypeName = duty.FlowTypeName,
                    FlowSourcePath = duty.FlowSourcePath ?? string.Empty,
                    BossCount = duty.EncounterEntries.Length,
                    HasOverride = flowHasOverride || dutyHasOverride,
                });
            }

            for (var j = 0; j < duty.EncounterEntries.Length; j++)
            {
                var enc = duty.EncounterEntries[j];
                var catName = enc.Category.ToString();
                catCounts[catName] = catCounts.GetValueOrDefault(catName) + 1;

                var encHasOverride = false;
                if (dutyHasOverride)
                {
                    for (var k = 0; k < enc.SourcePaths.Length; k++)
                    {
                        var fn = Path.GetFileName(enc.SourcePaths[k]);
                        if (!string.IsNullOrEmpty(fn) && _workspace.HasOverride(duty.DutyKey, fn, out _))
                        {
                            encHasOverride = true;
                            break;
                        }
                    }
                }

                encounters.Add(new TrustEncounterSummaryDto
                {
                    ModuleKey = enc.ModuleKey,
                    DutyKey = duty.DutyKey,
                    TerritoryId = duty.TerritoryId,
                    PrimaryDataId = enc.PrimaryDataId,
                    EncounterId = enc.EncounterId,
                    Category = catName,
                    TypeName = enc.TypeName,
                    SourcePaths = enc.SourcePaths,
                    StrategyPresetIds = enc.StrategyPresetIds,
                    HasOverride = encHasOverride,
                });
            }
        }

        flows.Sort(static (a, b) => string.Compare(a.DutyKey, b.DutyKey, StringComparison.OrdinalIgnoreCase));
        encounters.Sort(static (a, b) => string.Compare(a.ModuleKey, b.ModuleKey, StringComparison.OrdinalIgnoreCase));

        return new TrustIndexResponse
        {
            Ok = true,
            SchemaVersion = idx.SchemaVersion,
            GeneratedAtUtc = idx.GeneratedAtUtc,
            ScriptsDirectory = _workspace.ScriptsDirectory,
            OverridesDirectory = _workspace.OverridesDirectory,
            TotalDuties = idx.Duties.Length,
            TotalFlows = flows.Count,
            TotalEncounters = encounters.Count,
            CategoryCounts = catCounts,
            Flows = flows,
            Encounters = encounters,
        };
    }

    /// <summary>按需编译并干跑目标 <see cref="DungeonFlowModule.Configure"/>，返回完整 DAG、坐标、职能矩阵与源码投影。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public (FlowProjectionResponse? Response, string? Error, string? ErrorCode) ProjectFlow(string? dutyKey, uint territoryId)
    {
        if (!_workspace.TryFindDuty(dutyKey, territoryId, out var duty))
            return (null, $"Duty '{dutyKey ?? territoryId.ToString()}' not found in trust-index.json.", "TRUST-STUDIO-DUTY-NOT-FOUND");

        if (string.IsNullOrWhiteSpace(duty.FlowTypeName))
            return (null, $"Duty '{duty.DutyKey}' does not declare a DungeonFlowModule.", "TRUST-STUDIO-FLOW-NOT-FOUND");

        var resolvedSources = _workspace.CollectDutySources(duty);
        if (resolvedSources.Count == 0)
            return (null, $"No source files found for duty '{duty.DutyKey}'.", "TRUST-STUDIO-SOURCE-MISSING");

        var compilerSources = resolvedSources.Select(static s => s.ToCompilerSource()).ToArray();
        Directory.CreateDirectory(_workspace.CacheDirectory);

        var compileResult = TrustScriptCompiler.CompileOrLoadFromCache(
            compilerSources,
            _workspace.CacheDirectory,
            _workspace.CoreAssemblyDirectory,
            bypassCache: false,
            contextNamePrefix: $"StudioFlow-{duty.DutyKey}");

        try
        {
            if (!compileResult.Success || compileResult.Assembly is null)
            {
                return (null, compileResult.ErrorSummary ?? "Failed to compile duty flow.", "TRUST-STUDIO-COMPILE-FAILED");
            }

            if (!TryInstantiateFlow(compileResult.Assembly, duty, out var flowModule, out var flowAttr) || flowModule is null)
            {
                return (null, $"Unable to instantiate DungeonFlowModule '{duty.FlowTypeName}'.", "TRUST-STUDIO-INSTANTIATE-FAILED");
            }

            var graph = flowModule.GetGraph();
            var nodes = new List<FlowNodeDto>(graph.NodeCount);
            var edges = new List<FlowEdgeDto>(graph.NodeCount + 4);

            var span = graph.Nodes;
            for (var i = 0; i < span.Length; i++)
            {
                var node = span[i];
                nodes.Add(MapFlowNode(i, node));

                if (node is BranchGateNode bg)
                {
                    if (!string.IsNullOrWhiteSpace(bg.TrueTargetNodeId))
                        edges.Add(new FlowEdgeDto(bg.NodeId, bg.TrueTargetNodeId, "true"));
                    if (!string.IsNullOrWhiteSpace(bg.FalseTargetNodeId))
                        edges.Add(new FlowEdgeDto(bg.NodeId, bg.FalseTargetNodeId, "false"));
                }
                else if (!string.IsNullOrWhiteSpace(node.NextNodeId))
                {
                    edges.Add(new FlowEdgeDto(node.NodeId, node.NextNodeId, "next"));
                }
            }

            var roleCategories = new[]
            {
                NpcRoleCategory.Tank,
                NpcRoleCategory.Healer,
                NpcRoleCategory.Melee,
                NpcRoleCategory.Ranged,
                NpcRoleCategory.Caster,
            };
            var roleProfiles = new List<RoleProfileDto>(roleCategories.Length);
            for (var i = 0; i < roleCategories.Length; i++)
            {
                var prof = graph.GetRoleProfile(roleCategories[i]);
                roleProfiles.Add(new RoleProfileDto
                {
                    Role = prof.Role.ToString(),
                    PreferredPullPolicy = prof.PreferredPullPolicy.ToString(),
                    MaxNpcHealerDistanceYalms = prof.MaxNpcHealerDistanceYalms,
                    FollowOffsetFromNpcTankYalms = prof.FollowOffsetFromNpcTankYalms,
                    DragAggroToNpcTank = prof.DragAggroToNpcTank,
                    FollowNpcOracleWeight = prof.FollowNpcOracleWeight,
                    EngageDistanceYalms = prof.EngageDistanceYalms,
                    WaitForHealerMpRatio = prof.WaitForHealerMpRatio,
                    UseSprintBetweenPulls = prof.UseSprintBetweenPulls,
                });
            }

            var flowFileName = Path.GetFileName(duty.FlowSourcePath);
            var primarySource = resolvedSources.FirstOrDefault(s =>
                string.Equals(s.FileName, flowFileName, StringComparison.OrdinalIgnoreCase)) ?? resolvedSources[0];

            var encounters = duty.EncounterEntries.Select(e => new TrustEncounterSummaryDto
            {
                ModuleKey = e.ModuleKey,
                DutyKey = duty.DutyKey,
                TerritoryId = duty.TerritoryId,
                PrimaryDataId = e.PrimaryDataId,
                EncounterId = e.EncounterId,
                Category = e.Category.ToString(),
                TypeName = e.TypeName,
                SourcePaths = e.SourcePaths,
                StrategyPresetIds = e.StrategyPresetIds,
                HasOverride = e.SourcePaths.Any(p => _workspace.HasOverride(duty.DutyKey, Path.GetFileName(p), out _)),
            }).ToArray();

            var response = new FlowProjectionResponse
            {
                Ok = true,
                DutyKey = duty.DutyKey,
                TerritoryId = duty.TerritoryId,
                ContentFinderConditionId = duty.ContentFinderConditionId,
                FlowTypeName = duty.FlowTypeName,
                FlowSourcePath = duty.FlowSourcePath,
                FileName = primarySource.FileName,
                HasOverride = primarySource.HasOverride,
                OverridePath = primarySource.OverridePath,
                CompileElapsedMs = Math.Round(compileResult.ElapsedMs, 2),
                FromCache = compileResult.FromCache,
                MinLevel = flowAttr?.MinLevel ?? 1,
                MaxLevel = flowAttr?.MaxLevel ?? 100,
                SupportsTrust = flowAttr?.SupportsTrust ?? false,
                SupportsDutySupport = flowAttr?.SupportsDutySupport ?? true,
                SupportsDutyFinder = flowAttr?.SupportsDutyFinder ?? true,
                Nodes = nodes,
                Edges = edges,
                RoleProfiles = roleProfiles,
                Encounters = encounters,
                SourceText = primarySource.SourceText,
                SourceFiles = resolvedSources.Select(static s => new SourceFileDto
                {
                    FileName = s.FileName,
                    RelativePath = s.RelativePath,
                    HasOverride = s.HasOverride,
                    OverridePath = s.OverridePath,
                    SourceText = s.SourceText,
                }).ToArray(),
            };

            return (response, null, null);
        }
        finally
        {
            compileResult.LoadContext?.Unload();
        }
    }

    /// <summary>按需编译目标 <see cref="EncounterModule"/> 并抽取阶段状态机、场地边界、多攻略目录与源码。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public (EncounterProjectionResponse? Response, string? Error, string? ErrorCode) ProjectEncounter(string? moduleKey, uint territoryId)
    {
        if (!_workspace.TryFindEncounter(moduleKey, territoryId, out var duty, out var entry))
            return (null, $"Encounter module '{moduleKey ?? territoryId.ToString()}' not found in trust-index.json.", "TRUST-STUDIO-ENCOUNTER-NOT-FOUND");

        var resolvedSources = _workspace.CollectDutySources(duty);
        if (resolvedSources.Count == 0)
            return (null, $"No source files found for module '{entry.ModuleKey}'.", "TRUST-STUDIO-SOURCE-MISSING");

        var compilerSources = resolvedSources.Select(static s => s.ToCompilerSource()).ToArray();
        Directory.CreateDirectory(_workspace.CacheDirectory);

        var compileResult = TrustScriptCompiler.CompileOrLoadFromCache(
            compilerSources,
            _workspace.CacheDirectory,
            _workspace.CoreAssemblyDirectory,
            bypassCache: false,
            contextNamePrefix: $"StudioEnc-{entry.ModuleKey}");

        try
        {
            if (!compileResult.Success || compileResult.Assembly is null)
                return (null, compileResult.ErrorSummary ?? "Failed to compile encounter module.", "TRUST-STUDIO-COMPILE-FAILED");

            if (!TryInstantiateEncounter(compileResult.Assembly, entry, out var module) || module is null)
                return (null, $"Unable to instantiate EncounterModule '{entry.TypeName}'.", "TRUST-STUDIO-INSTANTIATE-FAILED");

            module.ResetRun();

            var states = ExtractStates(module.StateMachine);
            var phases = BuildPhaseSummaries(states);
            var activeComponents = ExtractActiveComponentNames(module);
            var strategyCatalog = MapStrategyCatalog(module.StrategyCatalog);

            var primaryFileName = entry.SourcePaths.Length > 0
                ? Path.GetFileName(entry.SourcePaths[^1])
                : $"{entry.ModuleKey}.cs";

            var encFileNames = new HashSet<string>(
                entry.SourcePaths.Select(static p => Path.GetFileName(p)),
                StringComparer.OrdinalIgnoreCase);

            var encSources = resolvedSources
                .Where(s => encFileNames.Count == 0 || encFileNames.Contains(s.FileName) || s.HasOverride)
                .ToList();
            if (encSources.Count == 0)
                encSources = resolvedSources;

            var primarySource = encSources.FirstOrDefault(s =>
                string.Equals(s.FileName, primaryFileName, StringComparison.OrdinalIgnoreCase)) ?? encSources[^1];

            var response = new EncounterProjectionResponse
            {
                Ok = true,
                ModuleKey = entry.ModuleKey,
                DutyKey = duty.DutyKey,
                TerritoryId = duty.TerritoryId,
                PrimaryDataId = entry.PrimaryDataId,
                EncounterId = entry.EncounterId,
                Category = entry.Category.ToString(),
                TypeName = entry.TypeName,
                FileName = primarySource.FileName,
                HasOverride = primarySource.HasOverride,
                OverridePath = primarySource.OverridePath,
                CompileElapsedMs = Math.Round(compileResult.ElapsedMs, 2),
                FromCache = compileResult.FromCache,
                DefaultBounds = MapArenaBounds(module.DefaultBounds),
                Phases = phases,
                States = states,
                ActiveComponents = activeComponents,
                StrategyCatalog = strategyCatalog,
                SourceText = primarySource.SourceText,
                SourceFiles = encSources.Select(static s => new SourceFileDto
                {
                    FileName = s.FileName,
                    RelativePath = s.RelativePath,
                    HasOverride = s.HasOverride,
                    OverridePath = s.OverridePath,
                    SourceText = s.SourceText,
                }).ToArray(),
            };

            return (response, null, null);
        }
        finally
        {
            compileResult.LoadContext?.Unload();
        }
    }

    /// <summary>对编辑中的 <c>.cs</c> 源码执行实时安全静态扫描与 Roslyn 编译校验（不污染磁盘缓存）。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public CompileCheckResponse CompileCheck(CompileCheckRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var fileName = string.IsNullOrWhiteSpace(request.FileName) ? "DraftScript.cs" : request.FileName.Trim();
        var sourceText = request.SourceText ?? string.Empty;

        var draftMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [fileName] = sourceText,
        };

        if (request.AdditionalFiles is not null)
        {
            for (var i = 0; i < request.AdditionalFiles.Count; i++)
            {
                var extra = request.AdditionalFiles[i];
                if (!string.IsNullOrWhiteSpace(extra.FileName))
                    draftMap[extra.FileName.Trim()] = extra.SourceText ?? string.Empty;
            }
        }

        TrustSourceDutyEntry? duty = null;
        if (!string.IsNullOrWhiteSpace(request.DutyKey))
            _workspace.TryFindDuty(request.DutyKey, 0u, out duty);
        else if (!string.IsNullOrWhiteSpace(request.ModuleKey)
            && _workspace.TryFindEncounter(request.ModuleKey, 0u, out var foundDuty, out _))
            duty = foundDuty;

        TrustScriptSource[] sources;
        if (duty is not null)
        {
            var resolved = _workspace.CollectDutySources(duty, draftMap);
            sources = resolved.Select(static s => s.ToCompilerSource()).ToArray();
        }
        else
        {
            sources = draftMap
                .Select(kv => new TrustScriptSource(kv.Key, kv.Key, kv.Value))
                .ToArray();
        }

        // 先做安全扫描标记以便明确返回 safetyBlocked。
        var safetyDiagnostics = TrustScriptCompiler.ScanSafety(sources, out _);
        var safetyBlocked = safetyDiagnostics.Count > 0;

        var tempCacheDir = Path.Combine(Path.GetTempPath(), "ae4-trust-studio-chk-" + Guid.NewGuid().ToString("N"));
        try
        {
            var result = TrustScriptCompiler.CompileOrLoadFromCache(
                sources,
                tempCacheDir,
                _workspace.CoreAssemblyDirectory,
                bypassCache: true,
                contextNamePrefix: "StudioCheck");

            try
            {
                var diags = result.Diagnostics.Select(static d => new CompileDiagnosticDto
                {
                    Severity = d.Severity.ToString(),
                    Id = d.Id,
                    Message = d.Message,
                    FilePath = d.FilePath,
                    Line = d.Line,
                    Column = d.Column,
                }).ToArray();

                return new CompileCheckResponse
                {
                    Ok = true,
                    Passed = result.Success && !safetyBlocked,
                    SafetyBlocked = safetyBlocked,
                    ElapsedMs = Math.Round(result.ElapsedMs, 2),
                    ContentHash = result.ContentHash,
                    ErrorSummary = result.ErrorSummary,
                    Diagnostics = diags,
                };
            }
            finally
            {
                result.LoadContext?.Unload();
            }
        }
        finally
        {
            if (Directory.Exists(tempCacheDir))
            {
                try { Directory.Delete(tempCacheDir, recursive: true); } catch { }
            }
        }
    }

    /// <summary>按需编译并实例化指定 Boss 机制模块以供离线闭环回放使用（调用方须释放句柄以卸载 ALC）。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public (CompiledEncounterLease? Lease, string? Error) CompileEncounterForReplay(string? moduleKey, uint territoryId)
    {
        if (!_workspace.TryFindEncounter(moduleKey, territoryId, out var duty, out var entry))
            return (null, $"Encounter module '{moduleKey ?? territoryId.ToString()}' not found.");

        var resolvedSources = _workspace.CollectDutySources(duty);
        if (resolvedSources.Count == 0)
            return (null, $"No source files found for module '{entry.ModuleKey}'.");

        Directory.CreateDirectory(_workspace.CacheDirectory);
        var compileResult = TrustScriptCompiler.CompileOrLoadFromCache(
            resolvedSources.Select(static s => s.ToCompilerSource()).ToArray(),
            _workspace.CacheDirectory,
            _workspace.CoreAssemblyDirectory,
            bypassCache: false,
            contextNamePrefix: $"StudioReplay-{entry.ModuleKey}");

        if (!compileResult.Success || compileResult.Assembly is null)
        {
            compileResult.LoadContext?.Unload();
            return (null, compileResult.ErrorSummary ?? "Failed to compile encounter for replay.");
        }

        if (!TryInstantiateEncounter(compileResult.Assembly, entry, out var module) || module is null)
        {
            compileResult.LoadContext?.Unload();
            return (null, $"Unable to instantiate EncounterModule '{entry.TypeName}'.");
        }

        return (new CompiledEncounterLease(entry.ModuleKey, duty.TerritoryId, module, compileResult.LoadContext), null);
    }

    private static bool TryInstantiateFlow(
        Assembly assembly,
        TrustSourceDutyEntry duty,
        out DungeonFlowModule? flow,
        out DungeonFlowAttribute? attr)
    {
        flow = null;
        attr = null;

        var type = !string.IsNullOrWhiteSpace(duty.FlowTypeName) ? assembly.GetType(duty.FlowTypeName) : null;
        if (type is null || type.IsAbstract || !typeof(DungeonFlowModule).IsAssignableFrom(type))
        {
            var exported = assembly.GetExportedTypes();
            for (var i = 0; i < exported.Length; i++)
            {
                var candidate = exported[i];
                if (candidate.IsAbstract || !typeof(DungeonFlowModule).IsAssignableFrom(candidate))
                    continue;
                type = candidate;
                break;
            }
        }

        if (type is null)
            return false;

        attr = type.GetCustomAttribute<DungeonFlowAttribute>();
        flow = Activator.CreateInstance(type) as DungeonFlowModule;
        return flow is not null;
    }

    private static bool TryInstantiateEncounter(
        Assembly assembly,
        TrustSourceEncounterEntry entry,
        out EncounterModule? module)
    {
        module = null;
        var type = !string.IsNullOrWhiteSpace(entry.TypeName) ? assembly.GetType(entry.TypeName) : null;
        if (type is null || type.IsAbstract || !typeof(EncounterModule).IsAssignableFrom(type))
        {
            var exported = assembly.GetExportedTypes();
            for (var i = 0; i < exported.Length; i++)
            {
                var candidate = exported[i];
                if (candidate.IsAbstract || !typeof(EncounterModule).IsAssignableFrom(candidate))
                    continue;

                var attr = candidate.GetCustomAttribute<EncounterModuleAttribute>();
                if (attr is not null && string.Equals(attr.ModuleKey, entry.ModuleKey, StringComparison.OrdinalIgnoreCase))
                {
                    type = candidate;
                    break;
                }
                type ??= candidate;
            }
        }

        if (type is null)
            return false;

        module = Activator.CreateInstance(type) as EncounterModule;
        return module is not null;
    }

    private static FlowNodeDto MapFlowNode(int index, DungeonFlowNode node) => node switch
    {
        PullNode pull => new FlowNodeDto
        {
            Index = index,
            NodeId = pull.NodeId,
            Kind = pull.Kind.ToString(),
            NextNodeId = pull.NextNodeId,
            Position = ToVec3(pull.GatherPos),
            PullPolicy = pull.PullPolicy.ToString(),
            MaxNpcHealerDistanceYalms = pull.MaxNpcHealerDistanceYalms,
            DragAggroToNpcTank = pull.DragAggroToNpcTank,
            ClearRadiusYalms = pull.ClearRadiusYalms,
            Waypoints = pull.Waypoints.Select(ToVec3).ToArray(),
        },
        InteractNode interact => new FlowNodeDto
        {
            Index = index,
            NodeId = interact.NodeId,
            Kind = interact.Kind.ToString(),
            NextNodeId = interact.NextNodeId,
            Position = interact.HasStaticPos ? ToVec3(interact.InteractPos) : null,
            DataId = interact.DataId,
            BlackboardKey = interact.BlackboardKey,
            HasStaticPos = interact.HasStaticPos,
            InCombatAllowed = interact.InCombatAllowed,
            RequiresYesNo = interact.RequiresYesNo,
            MaxInteractDistanceYalms = interact.MaxInteractDistanceYalms,
        },
        BossNode boss => new FlowNodeDto
        {
            Index = index,
            NodeId = boss.NodeId,
            Kind = boss.Kind.ToString(),
            NextNodeId = boss.NextNodeId,
            Position = ToVec3(boss.EngagePos),
            BossModuleKey = boss.BossModuleKey,
            PrimaryDataId = boss.PrimaryDataId,
            ArenaBounds = MapArenaBounds(boss.ArenaBounds),
            WaitForNpcParty = boss.WaitForNpcParty,
            FollowNpcOracleWeight = boss.FollowNpcOracleWeight,
        },
        TransitionNode transition => new FlowNodeDto
        {
            Index = index,
            NodeId = transition.NodeId,
            Kind = transition.Kind.ToString(),
            NextNodeId = transition.NextNodeId,
            Position = ToVec3(transition.TargetPos),
            TransitionKind = transition.TransitionKind.ToString(),
            InteractDataId = transition.InteractDataId,
            ExpectedTargetPos = ToVec3(transition.ExpectedTargetPos),
            TimeoutSec = transition.TimeoutSec,
        },
        BranchGateNode gate => new FlowNodeDto
        {
            Index = index,
            NodeId = gate.NodeId,
            Kind = gate.Kind.ToString(),
            NextNodeId = gate.NextNodeId,
            BranchKey = gate.BranchKey,
            TrueTargetNodeId = gate.TrueTargetNodeId,
            FalseTargetNodeId = gate.FalseTargetNodeId,
        },
        _ => new FlowNodeDto
        {
            Index = index,
            NodeId = node.NodeId,
            Kind = node.Kind.ToString(),
            NextNodeId = node.NextNodeId,
        },
    };

    private static Vec3Dto ToVec3(Vector3 v) => new(MathF.Round(v.X, 3), MathF.Round(v.Y, 3), MathF.Round(v.Z, 3));

    /// <summary>将 <see cref="SdkArenaBounds"/> 映射为 JSON 投影对象。</summary>
    public static ArenaBoundsDto MapArenaBounds(SdkArenaBounds bounds)
    {
        var verts = new List<Vec2Dto>(bounds.VertexCount);
        var buf = bounds.Vertices;
        for (var i = 0; i < bounds.VertexCount && i < 8; i++)
            verts.Add(new Vec2Dto(MathF.Round(buf[i].X, 3), MathF.Round(buf[i].Y, 3)));

        return new ArenaBoundsDto
        {
            Shape = bounds.Shape.ToString(),
            CenterX = MathF.Round(bounds.CenterXZ.X, 3),
            CenterZ = MathF.Round(bounds.CenterXZ.Y, 3),
            HalfWidthOrRadius = MathF.Round(bounds.HalfWidthOrRadius, 3),
            HalfLength = MathF.Round(bounds.HalfLength, 3),
            RotationRad = MathF.Round(bounds.RotationRad, 4),
            EdgeInsetYalms = MathF.Round(bounds.PlayerEdgeInsetYalms, 3),
            Vertices = verts,
            CutoutCenterX = MathF.Round(bounds.CutoutCenterXZ.X, 3),
            CutoutCenterZ = MathF.Round(bounds.CutoutCenterXZ.Y, 3),
            CutoutRadiusOrHalfWidth = MathF.Round(bounds.CutoutRadiusOrHalfWidth, 3),
            CutoutHalfLength = MathF.Round(bounds.CutoutHalfLength, 3),
        };
    }

    private static IReadOnlyList<EncounterStateDto> ExtractStates(EncounterStateMachine sm)
    {
        if (StateMachineStatesField?.GetValue(sm) is not EncounterState[] rawStates || rawStates.Length == 0)
            return [];

        var list = new List<EncounterStateDto>(rawStates.Length);
        for (var i = 0; i < rawStates.Length; i++)
        {
            var st = rawStates[i];
            var triggerKind = StateTriggerKindProp?.GetValue(st)?.ToString() ?? "Timeout";
            var triggerActionId = StateTriggerActionIdProp?.GetValue(st) is uint aid ? aid : 0u;
            var hasBounds = StateHasBoundsOverrideProp?.GetValue(st) is true;
            ArenaBoundsDto? boundsOverride = hasBounds && StateBoundsOverrideProp?.GetValue(st) is SdkArenaBounds bo
                ? MapArenaBounds(bo)
                : null;

            list.Add(new EncounterStateDto
            {
                Id = st.Id,
                Name = st.Name,
                PhaseId = st.PhaseId,
                DurationSec = MathF.Round(st.DurationSec, 2),
                NextStateId = st.NextStateId,
                TriggerKind = triggerKind,
                TriggerActionId = triggerActionId,
                BoundsOverride = boundsOverride,
            });
        }

        return list;
    }

    private static IReadOnlyList<EncounterPhaseDto> BuildPhaseSummaries(IReadOnlyList<EncounterStateDto> states)
    {
        if (states.Count == 0)
            return [];

        var phases = new List<EncounterPhaseDto>();
        var currentPhase = states[0].PhaseId;
        var names = new List<string>();
        var totalDur = 0f;

        for (var i = 0; i < states.Count; i++)
        {
            var st = states[i];
            if (!string.Equals(st.PhaseId, currentPhase, StringComparison.Ordinal))
            {
                phases.Add(new EncounterPhaseDto(currentPhase, names.Count, MathF.Round(totalDur, 2), names.ToArray()));
                currentPhase = st.PhaseId;
                names.Clear();
                totalDur = 0f;
            }

            names.Add(st.Name);
            totalDur += st.DurationSec;
        }

        if (names.Count > 0)
            phases.Add(new EncounterPhaseDto(currentPhase, names.Count, MathF.Round(totalDur, 2), names.ToArray()));

        return phases;
    }

    private static IReadOnlyList<string> ExtractActiveComponentNames(EncounterModule module)
    {
        if (module.ActiveComponentCount <= 0)
            return [];

        if (ModuleComponentsField?.GetValue(module) is not EncounterComponent[] arr)
            return [];

        var count = Math.Min(module.ActiveComponentCount, arr.Length);
        var names = new List<string>(count);
        for (var i = 0; i < count; i++)
        {
            if (arr[i] is not null)
                names.Add(arr[i].GetType().Name);
        }
        return names;
    }

    private static StrategyCatalogDto MapStrategyCatalog(EncounterStrategyCatalog catalog)
    {
        var presets = new List<StrategyPresetDto>(catalog.Presets.Count);
        for (var i = 0; i < catalog.Presets.Count; i++)
        {
            var p = catalog.Presets[i];
            presets.Add(new StrategyPresetDto
            {
                PresetId = p.PresetId,
                DisplayCode = p.DisplayCode,
                RolePriorityOrder = p.RolePriorityOrder.Select(static r => r.ToString()).ToArray(),
                PreferClockwise = p.PreferClockwise,
                OptionValues = new Dictionary<string, string>(p.OptionValues, StringComparer.OrdinalIgnoreCase),
            });
        }

        var options = new List<StrategyOptionDto>(catalog.Options.Count);
        for (var i = 0; i < catalog.Options.Count; i++)
        {
            var opt = catalog.Options[i];
            options.Add(new StrategyOptionDto
            {
                OptionKey = opt.OptionKey,
                DisplayKey = opt.DisplayKey,
                AllowedValues = opt.AllowedValues.ToArray(),
                DefaultValue = opt.DefaultValue,
            });
        }

        return new StrategyCatalogDto
        {
            HasStrategies = catalog.HasStrategies,
            DefaultPresetId = catalog.DefaultPreset?.PresetId,
            Presets = presets,
            Options = options,
        };
    }

    /// <summary>按需编译供回放使用的机制模块租约（释放时自动卸载可回收 ALC）。</summary>
    public sealed class CompiledEncounterLease : IDisposable
    {
        private TrustPackLoadContext? _alc;

        /// <summary>构造机制模块回放租约。</summary>
        public CompiledEncounterLease(
            string moduleKey,
            uint territoryId,
            EncounterModule module,
            TrustPackLoadContext? loadContext)
        {
            ModuleKey = moduleKey;
            TerritoryId = territoryId;
            Module = module;
            _alc = loadContext;
        }

        /// <summary>模块键名。</summary>
        public string ModuleKey { get; }

        /// <summary>区域 TerritoryId。</summary>
        public uint TerritoryId { get; }

        /// <summary>已实例化的机制模块。</summary>
        public EncounterModule Module { get; }

        /// <inheritdoc />
        public void Dispose()
        {
            var alc = Interlocked.Exchange(ref _alc, null);
            alc?.Unload();
        }
    }
}
