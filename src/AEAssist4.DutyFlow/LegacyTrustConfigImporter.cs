using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AEAssist4.DutyFlow;

/// <summary>旧版 AE3 TrustConfig 迁移选项：覆盖旧配置无法确定的副本元数据。</summary>
public sealed class LegacyTrustImportOptions
{
    /// <summary>目标 TerritoryType 行 ID；未设置时从旧配置读取。</summary>
    public uint? TerritoryId { get; set; }

    /// <summary>任务搜索器 ContentFinderCondition 行 ID；未设置时从旧配置读取。</summary>
    public uint? ContentFinderConditionId { get; set; }

    /// <summary>覆盖生成流程的 dutyKey。</summary>
    public string? DutyKey { get; set; }

    /// <summary>覆盖生成流程的显示名称。</summary>
    public string? DisplayName { get; set; }

    /// <summary>最低进入等级；未设置时使用 1。</summary>
    public int? MinLevel { get; set; }

    /// <summary>小队人数；未设置时使用 4。</summary>
    public int? PartySize { get; set; }

    /// <summary>是否允许全图 Y≈0；未设置时仅在全部节点 Y≈0 时自动置 true。</summary>
    public bool? AllowZeroElevation { get; set; }

    /// <summary>旧传送坐标的绝对高度上限；未设置时使用 400 雅尔姆。</summary>
    public float? MaxLegacyElevationYalms { get; set; }

    /// <summary>可选 EventObject 名称/落点索引；用于把旧 UnitName 正则解析为静态 DataId。</summary>
    public LegacyTrustEobjIndex? EobjIndex { get; set; }
}

/// <summary>旧版 TrustConfig 迁移报告：节点统计、丢弃项、告警与最终校验结果。</summary>
public sealed class LegacyTrustImportReport
{
    /// <summary>旧配置中的步骤总数。</summary>
    public int SourceSteps { get; internal set; }

    /// <summary>生成的 DutyFlow 节点数。</summary>
    public int EmittedNodes { get; internal set; }

    /// <summary>生成的拉怪/移动锚点数。</summary>
    public int PullAnchors { get; internal set; }

    /// <summary>生成的首领场地节点数。</summary>
    public int BossArenas { get; internal set; }

    /// <summary>生成的交互节点数。</summary>
    public int Interactables { get; internal set; }

    /// <summary>生成的等待节点数。</summary>
    public int WaitNodes { get; internal set; }

    /// <summary>丢弃的旧版纯移动步骤（SetPos 传送路点）数。</summary>
    public int DiscardedWaypointSteps { get; internal set; }

    /// <summary>因绝对高度超过阈值而未采用为锚点的旧坐标数。</summary>
    public int SuspiciousElevationSteps { get; internal set; }

    /// <summary>显式丢弃的旧版内联脚本步骤数。</summary>
    public int DiscardedInlineScripts { get; internal set; }

    /// <summary>显式丢弃的旧版 BossTriggerLines 条目数。</summary>
    public int DiscardedBossTriggerLines { get; internal set; }

    /// <summary>旧版技能黑白名单与规避技能列表的条目总数（不进入流程 JSON）。</summary>
    public int LegacySkillListEntries { get; internal set; }

    /// <summary>因旧目标只是名称/最近交互而需要人工补 DataId 的交互节点数。</summary>
    public int UnresolvedInteractTargets { get; internal set; }

    /// <summary>通过 EObj 索引成功解析出静态 DataId 的交互节点数。</summary>
    public int ResolvedInteractTargets { get; internal set; }

    /// <summary>名称正则命中多个候选且无法用区域落点消歧的交互节点数。</summary>
    public int AmbiguousInteractTargets { get; internal set; }

    /// <summary>旧 Boss 场地按近似语义（Donut/SafeRect 等）转换的数量。</summary>
    public int ApproximatedArenaBounds { get; internal set; }

    /// <summary>因缺少可用位置而跳过的步骤数。</summary>
    public int StepsWithoutFinitePosition { get; internal set; }

    /// <summary>按固定 3 秒等待近似的旧过场步骤数。</summary>
    public int ApproximatedCutsceneWaits { get; internal set; }

    /// <summary>按超时等待近似的旧等小怪生成步骤数。</summary>
    public int ApproximatedSpawnWaits { get; internal set; }

    /// <summary>按超时等待近似的旧等小怪进战步骤数。</summary>
    public int ApproximatedCombatWaits { get; internal set; }

    /// <summary>迁移过程中产生的 ASCII 告警摘要。</summary>
    public List<string> Warnings { get; } = [];

    /// <summary>对生成文档执行的 DutyFlowValidator 校验结果。</summary>
    public DutyFlowValidationResult Validation { get; internal set; } = new([]);
}

/// <summary>旧版 TrustConfig 迁移输出：生成的 DutyFlow 流程文档与迁移报告。</summary>
public readonly record struct LegacyTrustImportResult(DutyFlowDocument Document, LegacyTrustImportReport Report);

/// <summary>
/// 旧版 AE3 TrustConfig JSON 到 DutyFlow 流程文档的基准迁移器：
/// 按语义近似映射 AllSteps/Steps 中的动作节点（等待、小怪战斗、过场、交互、首领、队友等待、结束），
/// 丢弃旧版 SetPos 传送路点与明显越界高度，支持动作对象单独排列的旧格式，但不在运行时执行任何传送；
/// BossTriggerLines、技能黑白名单与内联脚本只统计并告警，交互 DataId、部分等待条件与场地形状需在 Studio 中人工复核。
/// </summary>
public sealed class LegacyTrustConfigImporter
{
    private const float DefaultMaxLegacyElevationYalms = 400f;
    private const float DefaultPullClearRadiusYalms = 20f;
    private const float DefaultBossToleranceYalms = 3f;
    private const float DefaultInteractDistanceYalms = 3.5f;
    private const float DefaultInteractSearchRadiusYalms = 30f;
    private const float DefaultNpcGatherDistanceYalms = 4f;
    private const float DefaultCutsceneWaitSeconds = 3f;

    /// <summary>解析旧版 TrustConfig JSON 并生成 DutyFlow 流程文档草稿与迁移报告。</summary>
    public LegacyTrustImportResult Import(string legacyJson, LegacyTrustImportOptions? options = null)
    {
        if (string.IsNullOrWhiteSpace(legacyJson))
            throw new ArgumentException("Legacy TrustConfig JSON cannot be empty.", nameof(legacyJson));

        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(
                legacyJson,
                new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Legacy TrustConfig is not valid JSON: {ex.Message}", ex);
        }

        if (parsed is not JsonObject root)
            throw new InvalidDataException("Legacy TrustConfig root node must be a JSON object.");

        var report = new LegacyTrustImportReport();
        var maxElevation = options?.MaxLegacyElevationYalms is > 0f and var configured
            ? configured
            : DefaultMaxLegacyElevationYalms;
        var territoryId = options?.TerritoryId
            ?? ReadFirstUInt(root, "TerritoryTypeId", "TerritoryId", "MapId", "ZoneId")
            ?? 0u;
        if (territoryId == 0u)
            throw new InvalidDataException("Legacy TrustConfig has no TerritoryTypeId; provide one explicitly.");

        // AE3 的 DutyId 在亲信/剧情辅助器路径中可能是 DawnContent 行号，不能安全地当作 CFC 使用。
        var contentFinderConditionId = options?.ContentFinderConditionId
            ?? ReadFirstUInt(root, "ContentFinderConditionId")
            ?? 0u;
        if (contentFinderConditionId == 0u)
        {
            throw new InvalidDataException(
                "Legacy TrustConfig has no explicit ContentFinderConditionId; DutyId is not used because it may be a DawnContent row ID. Provide one explicitly; DutyFlow cannot queue without it.");
        }

        var legacyDutyId = ReadFirstUInt(root, "DutyId");
        if (legacyDutyId is > 0u && legacyDutyId != contentFinderConditionId)
        {
            report.Warnings.Add(
                $"Legacy DutyId {legacyDutyId} was not used as ContentFinderConditionId; using {contentFinderConditionId}. DutyId may be a DawnContent row ID.");
        }

        var dutyKey = SanitizeDutyKey(
            options?.DutyKey ?? ReadFirstString(root, "DutyKey", "MapBaseName", "FileName"),
            territoryId);
        var displayName = options?.DisplayName
            ?? ReadFirstString(root, "FileName", "Remark", "MapBaseName")
            ?? dutyKey;

        var document = new DutyFlowDocument
        {
            TerritoryId = territoryId,
            ContentFinderConditionId = contentFinderConditionId,
            DutyKey = dutyKey,
            DisplayName = displayName,
            MinLevel = Math.Clamp(options?.MinLevel ?? 1, 1, 100),
            PartySize = Math.Clamp(options?.PartySize ?? 4, 1, 24),
            SupportsDutyFinder = true,
        };

        if (options?.MinLevel is null)
            report.Warnings.Add("MinLevel defaults to 1; provide the real level before using auto-by-level selection.");
        if (options?.PartySize is null)
            report.Warnings.Add("PartySize defaults to 4; provide the real party size before use.");

        var entryType = ReadFirstInt(root, "EntryType");
        if (entryType is >= 0 and <= 2)
        {
            document.SupportsTrust = entryType == 0;
            document.SupportsDutySupport = entryType == 1;
        }
        else
        {
            report.Warnings.Add(
                "EntryType is missing or unknown; SupportsTrust/SupportsDutySupport keep DutyFlow defaults while SupportsDutyFinder stays enabled.");
        }

        report.DiscardedBossTriggerLines = CountNamedEntries(root, "BossTriggerLines");
        if (report.DiscardedBossTriggerLines > 0)
        {
            report.Warnings.Add(
                $"Discarded {report.DiscardedBossTriggerLines} legacy BossTriggerLines entries; DutyFlow does not execute legacy triggers.");
        }

        report.LegacySkillListEntries =
            CountNamedEntries(root, "NeedAddDangerAreaList")
            + CountNamedEntries(root, "NeedIgnoreWhenAutoAddDangerArea")
            + CountNamedEntries(root, "MonsterSpellNeedAvoidList");
        if (report.LegacySkillListEntries > 0)
        {
            report.Warnings.Add(
                $"Legacy skill lists contain {report.LegacySkillListEntries} entries; DutyFlow flow JSON has no skill rules and they were not migrated.");
        }

        if (!TryGetProperty(root, "AllSteps", out var stepsNode))
            TryGetProperty(root, "Steps", out stepsNode);
        if (stepsNode is not JsonArray steps || steps.Count == 0)
            throw new InvalidDataException("Legacy TrustConfig contains no AllSteps/Steps entries.");

        report.SourceSteps = steps.Count;
        var nodes = new List<DutyFlowNode>();
        var bossOrdinal = 0;
        var approximations = new bool[3];
        var hasLastLegacyPosition = false;
        var lastX = 0f;
        var lastY = 0f;
        var lastZ = 0f;

        for (var i = 0; i < steps.Count; i++)
        {
            if (steps[i] is not JsonObject step)
            {
                report.Warnings.Add($"Step {i + 1} is not a JSON object and was skipped.");
                continue;
            }

            // 新格式把动作放在 ArriveActionData；旧格式把动作对象本身作为一个 Steps 元素。
            var actionData = TryGetProperty(step, "ArriveActionData", out var actionNode)
                && actionNode is JsonObject nestedAction
                ? nestedAction
                : step;
            var actionType = ResolveActionType(step, actionData);
            var remark = ReadFirstString(step, "Remark") ?? string.Empty;

            var hasTargetPos = TryReadVector(step, "TargetPos", out var tx, out var ty, out var tz)
                || TryReadVector(step, "Position", out tx, out ty, out tz);
            if (hasTargetPos && !IsUsableElevation(ty, maxElevation))
            {
                report.SuspiciousElevationSteps++;
                hasTargetPos = false;
            }

            if (actionType == 0)
            {
                // 旧版的纯移动元素是 SetPos 传送点，不是可行走路点；只保留作后续动作对象的位置提示。
                if (hasTargetPos)
                {
                    report.DiscardedWaypointSteps++;
                    lastX = tx;
                    lastY = ty;
                    lastZ = tz;
                    hasLastLegacyPosition = true;
                }
                else
                {
                    report.StepsWithoutFinitePosition++;
                    report.Warnings.Add($"Step {i + 1} has no usable position or recognized action and was skipped.");
                }

                continue;
            }

            if (actionType == 7)
            {
                report.Warnings.Add($"Step {i + 1} is FinishDungeon; the flow ends here and any remaining steps are ignored.");
                break;
            }

            if (actionType == 9)
            {
                report.DiscardedInlineScripts++;
                if (hasTargetPos)
                {
                    lastX = tx;
                    lastY = ty;
                    lastZ = tz;
                    hasLastLegacyPosition = true;
                }

                continue;
            }

            DutyFlowArenaBounds? bossBounds = null;
            if (actionType == 5)
            {
                var validAreas = 0;
                var invalidAreas = 0;
                var approximatedAreas = 0;
                var hasBossArea = TryReadFirstBossArea(
                    actionData,
                    maxElevation,
                    out bossBounds,
                    out validAreas,
                    out invalidAreas,
                    out approximatedAreas);
                if (!hasBossArea && !ReferenceEquals(actionData, step))
                {
                    hasBossArea = TryReadFirstBossArea(
                        step,
                        maxElevation,
                        out bossBounds,
                        out validAreas,
                        out invalidAreas,
                        out approximatedAreas);
                }

                if (hasBossArea)
                {
                    report.ApproximatedArenaBounds += approximatedAreas;
                    if (validAreas > 1)
                        report.Warnings.Add($"Step {i + 1} has {validAreas} usable legacy boss areas; only the first was used.");
                    if (invalidAreas > 0)
                        report.Warnings.Add($"Step {i + 1} has {invalidAreas} legacy boss areas with no usable bounds or height.");
                }
                else
                {
                    report.Warnings.Add($"Step {i + 1} has no usable legacy boss area; ArenaBounds left empty.");
                }
            }

            float nx;
            float ny;
            float nz;
            if (hasTargetPos)
            {
                nx = tx;
                ny = ty;
                nz = tz;
            }
            else if (actionType == 5
                && bossBounds is not null
                && IsUsableElevation(bossBounds.Center.Y, maxElevation))
            {
                nx = bossBounds.Center.X;
                ny = bossBounds.Center.Y;
                nz = bossBounds.Center.Z;
            }
            else if (hasLastLegacyPosition)
            {
                nx = lastX;
                ny = lastY;
                nz = lastZ;
            }
            else
            {
                report.StepsWithoutFinitePosition++;
                report.Warnings.Add($"Step {i + 1} has no usable position and was skipped.");
                continue;
            }

            if (actionType == 5)
                bossOrdinal++;

            DutyFlowNode? node = actionType switch
            {
                1 => CreateWaitNode(ReadFirstFloat(actionData, "TimeInSec") ?? DefaultCutsceneWaitSeconds),
                2 => new DutyFlowNode
                {
                    Kind = DutyFlowNodeKind.PullAnchor,
                    ClearRadiusYalms = DefaultPullClearRadiusYalms,
                },
                3 => CreateCutsceneWaitNode(report, approximations),
                4 => CreateInteractableNode(
                    actionData,
                    report,
                    options?.EobjIndex,
                    document.TerritoryId,
                    nx,
                    ny,
                    nz,
                    ref remark),
                5 => new DutyFlowNode
                {
                    Kind = DutyFlowNodeKind.BossArena,
                    BossKey = $"boss-{bossOrdinal}",
                    ArenaBounds = bossBounds,
                    WaitForParty = true,
                    PartyGatherDistanceYalms = 18f,
                    ToleranceYalms = DefaultBossToleranceYalms,
                },
                6 => new DutyFlowNode
                {
                    Kind = DutyFlowNodeKind.Wait,
                    WaitCondition = DutyFlowWaitCondition.PartyGathered,
                    WaitThreshold = DefaultNpcGatherDistanceYalms,
                    WaitTimeoutSec = ClampPositive(ReadFirstFloat(actionData, "TimeOut") ?? 15f, 1f, 600f),
                },
                8 => CreateApproximatedWaitNode(
                    report,
                    approximations,
                    slot: 1,
                    timeout: ReadFirstFloat(actionData, "TimeOut") ?? 15f),
                10 => CreateApproximatedWaitNode(
                    report,
                    approximations,
                    slot: 2,
                    timeout: ReadFirstFloat(actionData, "TimeOut") ?? 15f),
                _ => null,
            };

            if (node is null)
                continue;

            node.Id = $"step-{nodes.Count + 1:000}";
            node.Position = new DutyFlowVector3(nx, ny, nz);
            if (remark.Length > 0)
                node.Label = remark;
            nodes.Add(node);
            lastX = nx;
            lastY = ny;
            lastZ = nz;
            hasLastLegacyPosition = true;

            switch (node.Kind)
            {
                case DutyFlowNodeKind.PullAnchor:
                    report.PullAnchors++;
                    break;
                case DutyFlowNodeKind.Interactable:
                    report.Interactables++;
                    break;
                case DutyFlowNodeKind.BossArena:
                    report.BossArenas++;
                    break;
                case DutyFlowNodeKind.Wait:
                    report.WaitNodes++;
                    break;
            }
        }

        if (nodes.Count == 0)
            throw new InvalidDataException("Legacy TrustConfig has no importable action step with a usable position.");

        if (report.DiscardedWaypointSteps > 0)
        {
            report.Warnings.Add(
                $"Discarded {report.DiscardedWaypointSteps} legacy waypoint step(s); DutyFlow walks with Navex, so routes must be recorded or verified in Studio.");
        }

        if (report.ApproximatedArenaBounds > 0)
        {
            report.Warnings.Add(
                $"{report.ApproximatedArenaBounds} legacy boss area(s) used approximate Donut/SafeRect semantics; verify arena bounds and polarity in Studio.");
        }

        if (report.SuspiciousElevationSteps > 0)
        {
            report.Warnings.Add(
                $"Ignored {report.SuspiciousElevationSteps} legacy coordinate(s) whose |Y| exceeded {maxElevation:0.#} yalms.");
        }

        if (report.ResolvedInteractTargets > 0)
        {
            report.Warnings.Add(
                $"{report.ResolvedInteractTargets} Interactable node(s) resolved to static DataId from the EObj index.");
        }

        if (report.AmbiguousInteractTargets > 0)
        {
            report.Warnings.Add(
                $"{report.AmbiguousInteractTargets} Interactable node(s) matched multiple EObj names; add territory placements or fill DataId in Studio.");
        }

        if (report.UnresolvedInteractTargets > 0)
        {
            report.Warnings.Add(
                $"{report.UnresolvedInteractTargets} Interactable node(s) have DataId=0; provide an EObj name/placement index or fill DataId in Studio.");
        }

        if (report.DiscardedInlineScripts > 0)
        {
            report.Warnings.Add(
                $"Discarded {report.DiscardedInlineScripts} inline legacy script step(s); they were not translated into flow nodes.");
        }

        if (approximations[0] || approximations[1] || approximations[2])
        {
            report.Warnings.Add(
                $"Legacy waits were approximated: CutScene x{report.ApproximatedCutsceneWaits} (fixed {DefaultCutsceneWaitSeconds:0}s wait), WaitBattleCreate x{report.ApproximatedSpawnWaits} (timeout wait), WaitMonsterInCombat x{report.ApproximatedCombatWaits} (timeout wait).");
        }

        if (report.StepsWithoutFinitePosition > 0)
        {
            report.Warnings.Add(
                $"Skipped {report.StepsWithoutFinitePosition} legacy step(s) without a usable position or recognized action.");
        }

        var allZeroElevation = true;
        for (var i = 0; i < nodes.Count; i++)
        {
            if (MathF.Abs(nodes[i].Position.Y) > 0.01f)
            {
                allZeroElevation = false;
                break;
            }
        }

        document.AllowZeroElevation = options?.AllowZeroElevation ?? allZeroElevation;
        if (allZeroElevation)
        {
            report.Warnings.Add(
                $"All imported node positions have Y≈0; AllowZeroElevation={document.AllowZeroElevation}. Verify heights in Studio before use.");
        }

        document.Nodes = nodes;
        report.EmittedNodes = nodes.Count;
        report.Validation = DutyFlowValidator.Validate(document);
        if (!report.Validation.IsValid)
        {
            var errors = 0;
            foreach (var issue in report.Validation.Issues)
            {
                if (issue.Severity == DutyFlowValidationSeverity.Error)
                    errors++;
            }

            report.Warnings.Add(
                $"DutyFlowValidator reported {errors} error(s); fix the draft in Studio before DutyFlow can load it.");
        }

        return new LegacyTrustImportResult(document, report);
    }

    private static DutyFlowNode CreateWaitNode(float seconds) => new()
    {
        Kind = DutyFlowNodeKind.Wait,
        WaitCondition = DutyFlowWaitCondition.None,
        WaitTimeoutSec = ClampPositive(seconds, 0.5f, 600f),
    };

    private static DutyFlowNode CreateCutsceneWaitNode(LegacyTrustImportReport report, bool[] approximations)
    {
        report.ApproximatedCutsceneWaits++;
        approximations[0] = true;
        return new DutyFlowNode
        {
            Kind = DutyFlowNodeKind.Wait,
            WaitCondition = DutyFlowWaitCondition.None,
            WaitTimeoutSec = DefaultCutsceneWaitSeconds,
        };
    }

    private static DutyFlowNode CreateApproximatedWaitNode(
        LegacyTrustImportReport report,
        bool[] approximations,
        int slot,
        float timeout)
    {
        if (slot == 1)
        {
            report.ApproximatedSpawnWaits++;
            approximations[1] = true;
        }
        else
        {
            report.ApproximatedCombatWaits++;
            approximations[2] = true;
        }

        return CreateWaitNode(timeout < 1f ? 15f : timeout);
    }

    private static DutyFlowNode CreateInteractableNode(
        JsonObject actionData,
        LegacyTrustImportReport report,
        LegacyTrustEobjIndex? eobjIndex,
        uint territoryId,
        float px,
        float py,
        float pz,
        ref string remark)
    {
        var dataId = ReadFirstUInt(actionData, "DataId", "TargetDataId") ?? 0u;
        var unitName = ReadFirstString(actionData, "UnitName") ?? string.Empty;
        var findNearest = ReadBool(actionData, "FindNearestObject");
        var duration = ReadFirstFloat(actionData, "DurationInSec") ?? 15f;
        var interactableKind = DutyInteractableKind.Generic;
        if (dataId == 0u
            && eobjIndex is not null
            && TryResolveEobjDataId(
                eobjIndex,
                unitName,
                territoryId,
                px,
                py,
                pz,
                report,
                out var resolvedId,
                out var resolvedKind))
        {
            dataId = resolvedId;
            interactableKind = ParseInteractableKind(resolvedKind);
            report.ResolvedInteractTargets++;
        }
        else if (dataId == 0u)
        {
            report.UnresolvedInteractTargets++;
            if (findNearest && unitName.Length == 0)
                report.Warnings.Add("InteractWithUnit has FindNearestObject without a UnitName; add a name index or fill DataId in Studio.");
        }
        if (remark.Length == 0 && unitName.Length > 0)
            remark = unitName;
        return new DutyFlowNode
        {
            Kind = DutyFlowNodeKind.Interactable,
            DataId = dataId,
            InteractableKind = interactableKind,
            RequiresYesNo = ReadBool(actionData, "NeedYes"),
            AllowInCombat = false,
            MaxInteractDistanceYalms = DefaultInteractDistanceYalms,
            SearchRadiusYalms = DefaultInteractSearchRadiusYalms,
            InteractTimeoutSec = ClampPositive(MathF.Max(duration, 15f), 1f, 600f),
        };
    }

    private static bool TryResolveEobjDataId(
        LegacyTrustEobjIndex index,
        string unitName,
        uint territoryId,
        float px,
        float py,
        float pz,
        LegacyTrustImportReport report,
        out uint dataId,
        out string? kind)
    {
        dataId = 0u;
        kind = null;
        var pattern = unitName.Trim();
        if (pattern.Length == 0)
            return false;

        Regex regex;
        try
        {
            regex = new Regex(
                pattern,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(250));
        }
        catch (ArgumentException)
        {
            return false;
        }

        var matchedDataIds = new HashSet<uint>();
        for (var i = 0; i < index.Names.Count; i++)
        {
            var entry = index.Names[i];
            if (entry.DataId == 0u)
                continue;
            if (RegexMatches(entry.Name, regex) || RegexMatches(entry.Plural, regex))
                matchedDataIds.Add(entry.DataId);
        }

        var placements = new List<(LegacyTrustEobjPlacement Placement, float DistanceSq)>();
        for (var i = 0; i < index.Placements.Count; i++)
        {
            var placement = index.Placements[i];
            if (placement.DataId == 0u)
                continue;
            if (placement.TerritoryId != 0u && territoryId != 0u && placement.TerritoryId != territoryId)
                continue;
            if (!matchedDataIds.Contains(placement.DataId)
                && !RegexMatches(placement.Name, regex))
            {
                continue;
            }

            matchedDataIds.Add(placement.DataId);
            var dx = px - placement.X;
            var dy = py - placement.Y;
            var dz = pz - placement.Z;
            placements.Add((placement, dx * dx + dy * dy + dz * dz));
        }

        if (placements.Count > 0)
        {
            placements.Sort(static (a, b) => a.DistanceSq.CompareTo(b.DistanceSq));
            var nearest = placements[0];
            if (nearest.DistanceSq <= 60f * 60f)
            {
                dataId = nearest.Placement.DataId;
                kind = string.IsNullOrWhiteSpace(nearest.Placement.Kind)
                    ? FindEobjKind(index, dataId)
                    : nearest.Placement.Kind;
                return true;
            }
        }

        if (matchedDataIds.Count == 1)
        {
            dataId = matchedDataIds.First();
            kind = FindEobjKind(index, dataId);
            return true;
        }

        if (matchedDataIds.Count > 1)
            report.AmbiguousInteractTargets++;
        return false;
    }

    private static bool RegexMatches(string? text, Regex regex)
    {
        if (string.IsNullOrEmpty(text))
            return false;
        try
        {
            return regex.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static string? FindEobjKind(LegacyTrustEobjIndex index, uint dataId)
    {
        for (var i = 0; i < index.Names.Count; i++)
        {
            if (index.Names[i].DataId == dataId && !string.IsNullOrWhiteSpace(index.Names[i].Kind))
                return index.Names[i].Kind;
        }

        for (var i = 0; i < index.Placements.Count; i++)
        {
            if (index.Placements[i].DataId == dataId && !string.IsNullOrWhiteSpace(index.Placements[i].Kind))
                return index.Placements[i].Kind;
        }

        return null;
    }

    private static DutyInteractableKind ParseInteractableKind(string? kind) => kind?.Trim().ToLowerInvariant() switch
    {
        "door" => DutyInteractableKind.Door,
        "lever" => DutyInteractableKind.Lever,
        "chest" => DutyInteractableKind.Chest,
        "npc" => DutyInteractableKind.Npc,
        "shortcut" => DutyInteractableKind.Shortcut,
        "lift" => DutyInteractableKind.Lift,
        "portal" => DutyInteractableKind.Portal,
        _ => DutyInteractableKind.Generic,
    };

    private static int ResolveActionType(JsonObject step, JsonObject actionData)
    {
        var declared = ReadFirstInt(step, "ArriveActionType");
        if (declared is >= 0 and <= 10)
            return declared.Value;

        var typeTag = ReadFirstString(actionData, "$type") ?? ReadFirstString(step, "$type");
        if (!string.IsNullOrEmpty(typeTag))
        {
            if (typeTag.Contains("WaitMonsterInCombat", StringComparison.OrdinalIgnoreCase))
                return 10;
            if (typeTag.Contains("WaitBattleCreate", StringComparison.OrdinalIgnoreCase))
                return 8;
            if (typeTag.Contains("FinishDungeon", StringComparison.OrdinalIgnoreCase))
                return 7;
            if (typeTag.Contains("WaitForNpc", StringComparison.OrdinalIgnoreCase)
                || typeTag.Contains("Wait4Npc", StringComparison.OrdinalIgnoreCase))
                return 6;
            if (typeTag.Contains("AgainstBoss", StringComparison.OrdinalIgnoreCase))
                return 5;
            if (typeTag.Contains("InteractWithUnit", StringComparison.OrdinalIgnoreCase))
                return 4;
            if (typeTag.Contains("CutScene", StringComparison.OrdinalIgnoreCase))
                return 3;
            if (typeTag.Contains("BattleWithMonster", StringComparison.OrdinalIgnoreCase))
                return 2;
            if (typeTag.Contains("Script", StringComparison.OrdinalIgnoreCase))
                return 9;
            if (typeTag.Contains("Wait", StringComparison.OrdinalIgnoreCase))
                return 1;
        }

        if (HasProperty(actionData, "BossAreas") || HasProperty(actionData, "BossIndex"))
            return 5;
        if (HasProperty(actionData, "UnitName") || HasProperty(actionData, "FindNearestObject")
            || HasProperty(actionData, "NeedYes") || HasProperty(actionData, "DurationInSec"))
            return 4;
        if (HasProperty(actionData, "ScriptOrigin") || HasProperty(actionData, "Code"))
            return 9;
        if (HasProperty(actionData, "TimeInSec"))
            return 1;
        if (HasProperty(actionData, "WaitTimeInSec"))
            return 2;
        if (HasProperty(actionData, "TimeOut"))
            return 6;
        return 0;
    }

    private static bool TryReadFirstBossArea(
        JsonObject actionData,
        float maxElevation,
        out DutyFlowArenaBounds? bounds,
        out int validCount,
        out int invalidCount,
        out int approximatedCount)
    {
        bounds = null;
        validCount = 0;
        invalidCount = 0;
        approximatedCount = 0;
        if (!TryGetProperty(actionData, "BossAreas", out var areasNode) || areasNode is not JsonArray areas)
            return false;

        for (var i = 0; i < areas.Count; i++)
        {
            if (areas[i] is not JsonObject area)
            {
                invalidCount++;
                continue;
            }

            if (TryConvertBossArea(area, maxElevation, out var converted, out var approximated) && converted is not null)
            {
                validCount++;
                if (approximated)
                    approximatedCount++;
                bounds ??= converted;
            }
            else
            {
                invalidCount++;
            }
        }

        return validCount > 0;
    }

    private static bool TryConvertBossArea(
        JsonObject area,
        float maxElevation,
        out DutyFlowArenaBounds? bounds,
        out bool approximated)
    {
        bounds = null;
        approximated = false;
        JsonObject shape = area;
        if (TryGetProperty(area, "AreaShape", out var shapeNode) && shapeNode is JsonObject nestedShape)
            shape = nestedShape;

        JsonObject? nestedRect = null;
        if (TryGetProperty(shape, "RectShape", out var nestedRectNode) && nestedRectNode is JsonObject rectObject)
            nestedRect = rectObject;

        var typeTag = ReadFirstString(shape, "$type") ?? ReadFirstString(area, "$type") ?? string.Empty;
        var isSafeRect = typeTag.Contains("SafeRect", StringComparison.OrdinalIgnoreCase) || nestedRect is not null;
        var isRect = typeTag.Contains("Rect", StringComparison.OrdinalIgnoreCase);
        var isDonut = typeTag.Contains("Donut", StringComparison.OrdinalIgnoreCase) || HasProperty(shape, "SafeRadius");

        List<DutyFlowVector3> shapeVertices = [];
        var shapeCenter = default(DutyFlowVector3);
        var hasShapeCorners = TryReadRectVertices(shape, out shapeVertices, out shapeCenter);
        List<DutyFlowVector3> nestedVertices = [];
        var nestedCenter = default(DutyFlowVector3);
        var hasNestedCorners = nestedRect is not null
            && TryReadRectVertices(nestedRect, out nestedVertices, out nestedCenter);
        var hasCorners = hasShapeCorners || hasNestedCorners;
        if (hasCorners)
        {
            var cornerCenterValue = hasShapeCorners ? shapeCenter : nestedCenter;
            var vertices = hasShapeCorners ? shapeVertices : nestedVertices;
            if (!IsUsableElevation(cornerCenterValue.Y, maxElevation))
                return false;
            for (var i = 0; i < vertices.Count; i++)
            {
                if (!IsUsableElevation(vertices[i].Y, maxElevation))
                    return false;
            }

            bounds = new DutyFlowArenaBounds
            {
                Shape = DutyArenaShape.ConvexPolygon,
                Center = cornerCenterValue,
                Vertices = vertices,
            };
            return true;
        }

        var hasCenter = false;
        var center = default(DutyFlowVector3);
        if (nestedRect is not null && TryReadShapeCenter(nestedRect, out var nestedRectCenter))
        {
            center = nestedRectCenter;
            hasCenter = true;
        }

        if (!hasCenter && TryReadShapeCenter(shape, out var shapeCenterPoint))
        {
            center = shapeCenterPoint;
            hasCenter = true;
        }

        if (!hasCenter && !ReferenceEquals(shape, area) && TryReadShapeCenter(area, out var areaCenter))
        {
            center = areaCenter;
            hasCenter = true;
        }

        if (!hasCenter || !IsUsableElevation(center.Y, maxElevation))
            return false;

        var halfWidth = ReadFirstFloat(shape, "HalfWidth", "HalfWidthOrRadius");
        if (halfWidth is null && nestedRect is not null)
            halfWidth = ReadFirstFloat(nestedRect, "HalfWidth", "HalfWidthOrRadius");
        var halfDepth = ReadFirstFloat(shape, "HalfLength", "HalfDepth");
        if (halfDepth is null && nestedRect is not null)
            halfDepth = ReadFirstFloat(nestedRect, "HalfLength", "HalfDepth");
        if ((isRect || halfWidth is > 0f) && halfWidth is > 0f && halfDepth is > 0f)
        {
            var rotation = ReadFirstFloat(shape, "Rotation", "RotationRad", "RotationRadians", "Angle");
            if (rotation is null && nestedRect is not null)
                rotation = ReadFirstFloat(nestedRect, "Rotation", "RotationRad", "RotationRadians", "Angle");
            bounds = new DutyFlowArenaBounds
            {
                Shape = DutyArenaShape.Rect,
                Center = center,
                HalfWidth = MathF.Max(1f, halfWidth.Value),
                HalfDepth = MathF.Max(1f, halfDepth.Value),
                RotationRad = rotation ?? 0f,
            };
            approximated = false;
            return true;
        }

        var safeRadiusOut = ReadFirstFloat(shape, "SafeRadiusOut");
        var hadDirectRadius = isDonut
            ? ReadFirstFloat(shape, "InnerRadius", "SafeRadius", "Radius") is > 0f
            : ReadFirstFloat(shape, "Radius", "SafeRadius", "InnerRadius") is > 0f;
        var radius = isDonut
            ? ReadFirstFloat(shape, "InnerRadius", "SafeRadius", "Radius", "MaxRadius", "MaxArea")
            : ReadFirstFloat(shape, "Radius", "SafeRadius", "InnerRadius", "MaxRadius", "MaxArea");
        if (radius is null && isSafeRect)
            radius = ReadFirstFloat(shape, "MaxRadius", "Radius");
        if (radius is null && nestedRect is not null)
            radius = ReadFirstFloat(nestedRect, "Radius", "SafeRadius", "InnerRadius", "MaxRadius");
        if (radius is not > 0f)
            return false;

        bounds = new DutyFlowArenaBounds
        {
            Shape = DutyArenaShape.Circle,
            Center = center,
            Radius = MathF.Max(1f, radius.Value),
        };
        approximated = isSafeRect || (isDonut && (!hadDirectRadius || safeRadiusOut is > 0f));
        return true;
    }

    private static bool TryReadRectVertices(
        JsonObject shape,
        out List<DutyFlowVector3> vertices,
        out DutyFlowVector3 center)
    {
        vertices = [];
        center = default;
        if (!TryReadVector(shape, "First", out var fx, out var fy, out var fz)
            || !TryReadVector(shape, "Second", out var sx, out var sy, out var sz)
            || !TryReadVector(shape, "Third", out var tx, out var ty, out var tz)
            || !TryReadVector(shape, "Fourth", out var qx, out var qy, out var qz))
            return false;

        vertices.Add(new DutyFlowVector3(fx, fy, fz));
        vertices.Add(new DutyFlowVector3(sx, sy, sz));
        vertices.Add(new DutyFlowVector3(tx, ty, tz));
        vertices.Add(new DutyFlowVector3(qx, qy, qz));
        center = new DutyFlowVector3(
            (fx + sx + tx + qx) * 0.25f,
            (fy + sy + ty + qy) * 0.25f,
            (fz + sz + tz + qz) * 0.25f);
        return true;
    }

    private static bool TryReadShapeCenter(JsonObject obj, out DutyFlowVector3 center)
    {
        if (TryReadVector(obj, "Center", out var x, out var y, out var z)
            || TryReadVector(obj, "Origin", out x, out y, out z)
            || TryReadVector(obj, "Position", out x, out y, out z))
        {
            center = new DutyFlowVector3(x, y, z);
            return true;
        }

        center = default;
        return false;
    }

    private static bool IsUsableElevation(float y, float maxElevation) =>
        float.IsFinite(y) && y >= -maxElevation && y <= maxElevation;

    private static bool TryGetProperty(JsonObject obj, string name, out JsonNode? node)
    {
        if (obj.TryGetPropertyValue(name, out node))
            return true;
        foreach (var pair in obj)
        {
            if (!string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
                continue;
            node = pair.Value;
            return true;
        }

        node = null;
        return false;
    }

    private static bool HasProperty(JsonObject obj, string name) => TryGetProperty(obj, name, out _);

    private static string? ReadFirstString(JsonObject obj, params string[] names)
    {
        for (var i = 0; i < names.Length; i++)
        {
            if (!TryGetProperty(obj, names[i], out var node) || node is not JsonValue value)
                continue;
            if (value.TryGetValue<string>(out var text))
                return text;
        }

        return null;
    }

    private static uint? ReadFirstUInt(JsonObject obj, params string[] names)
    {
        for (var i = 0; i < names.Length; i++)
        {
            if (!TryGetProperty(obj, names[i], out var node) || node is not JsonValue value)
                continue;
            if (!TryReadDouble(value, out var number) || !double.IsFinite(number) || number < 0 || number > uint.MaxValue)
                continue;
            return (uint)number;
        }

        return null;
    }

    private static int? ReadFirstInt(JsonObject obj, params string[] names)
    {
        for (var i = 0; i < names.Length; i++)
        {
            if (!TryGetProperty(obj, names[i], out var node) || node is not JsonValue value)
                continue;
            if (!TryReadDouble(value, out var number) || !double.IsFinite(number)
                || number < int.MinValue || number > int.MaxValue)
                continue;
            return (int)number;
        }

        return null;
    }

    private static float? ReadFirstFloat(JsonObject obj, params string[] names)
    {
        for (var i = 0; i < names.Length; i++)
        {
            if (!TryGetProperty(obj, names[i], out var node) || node is not JsonValue value)
                continue;
            if (TryReadDouble(value, out var number) && float.IsFinite((float)number))
                return (float)number;
        }

        return null;
    }

    private static bool ReadBool(JsonObject obj, string name)
    {
        if (!TryGetProperty(obj, name, out var node) || node is not JsonValue value)
            return false;
        if (value.TryGetValue<bool>(out var flag))
            return flag;
        if (TryReadDouble(value, out var number))
            return number != 0;
        return false;
    }

    private static bool TryReadDouble(JsonValue value, out double number)
    {
        if (value.TryGetValue<double>(out number))
            return true;
        if (value.TryGetValue<float>(out var single))
        {
            number = single;
            return true;
        }
        if (value.TryGetValue<int>(out var i32))
        {
            number = i32;
            return true;
        }
        if (value.TryGetValue<long>(out var i64))
        {
            number = i64;
            return true;
        }
        if (value.TryGetValue<uint>(out var u32))
        {
            number = u32;
            return true;
        }
        if (value.TryGetValue<string>(out var text)
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number))
            return true;

        number = 0;
        return false;
    }

    private static bool TryReadVector(JsonObject obj, string name, out float x, out float y, out float z)
    {
        x = y = z = 0f;
        if (!TryGetProperty(obj, name, out var node))
            return false;

        if (node is JsonObject vector)
        {
            if (!TryReadDoubleProperty(vector, "X", out var dx)
                || !TryReadDoubleProperty(vector, "Y", out var dy)
                || !TryReadDoubleProperty(vector, "Z", out var dz))
                return false;
            if (!float.IsFinite((float)dx) || !float.IsFinite((float)dy) || !float.IsFinite((float)dz))
                return false;
            x = (float)dx;
            y = (float)dy;
            z = (float)dz;
            return true;
        }

        if (node is JsonArray array && array.Count >= 3
            && TryReadArrayDouble(array[0], out var ax)
            && TryReadArrayDouble(array[1], out var ay)
            && TryReadArrayDouble(array[2], out var az))
        {
            if (!float.IsFinite((float)ax) || !float.IsFinite((float)ay) || !float.IsFinite((float)az))
                return false;
            x = (float)ax;
            y = (float)ay;
            z = (float)az;
            return true;
        }

        return false;
    }

    private static bool TryReadDoubleProperty(JsonObject obj, string name, out double value)
    {
        value = 0;
        return TryGetProperty(obj, name, out var node)
            && node is JsonValue json
            && TryReadDouble(json, out value);
    }

    private static bool TryReadArrayDouble(JsonNode? node, out double value)
    {
        value = 0;
        return node is JsonValue json && TryReadDouble(json, out value);
    }

    private static int CountNamedEntries(JsonNode? node, string name)
    {
        if (node is JsonObject obj)
        {
            var count = 0;
            foreach (var pair in obj)
            {
                if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
                    count += CountEntries(pair.Value);
                else if (pair.Value is JsonObject or JsonArray)
                    count += CountNamedEntries(pair.Value, name);
            }

            return count;
        }

        if (node is JsonArray array)
        {
            var count = 0;
            for (var i = 0; i < array.Count; i++)
                count += CountNamedEntries(array[i], name);
            return count;
        }

        return 0;
    }

    private static int CountEntries(JsonNode? node) => node switch
    {
        JsonArray array => array.Count,
        JsonObject obj => obj.Count,
        null => 0,
        _ => 1,
    };

    private static float ClampPositive(float value, float min, float max) =>
        float.IsFinite(value) ? Math.Clamp(value, min, max) : min;

    private static string SanitizeDutyKey(string? candidate, uint territoryId)
    {
        var builder = new StringBuilder(64);
        if (!string.IsNullOrWhiteSpace(candidate))
        {
            foreach (var ch in candidate.Trim())
            {
                if (builder.Length >= 64)
                    break;
                if (char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')
                    builder.Append(char.ToLowerInvariant(ch));
                else if (ch == ' ' && builder.Length > 0 && builder[^1] != '-')
                    builder.Append('-');
            }
        }

        if (builder.Length == 0)
            builder.Append("legacy-trust-").Append(territoryId.ToString(CultureInfo.InvariantCulture));
        return builder.ToString();
    }
}
