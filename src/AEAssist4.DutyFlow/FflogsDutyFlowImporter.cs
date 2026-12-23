using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AEAssist4.DutyFlow;

/// <summary>FFLogs 缓存战斗样本到 DutyFlow 流程草稿的迁移选项。</summary>
public sealed class FflogsDutyFlowImportOptions
{
    /// <summary>目标 TerritoryType；未设置时读取缓存根节点。</summary>
    public uint? TerritoryId { get; set; }

    /// <summary>显式 ContentFinderConditionId；FFLogs 的 encounterId 不是 CFC。</summary>
    public uint? ContentFinderConditionId { get; set; }

    /// <summary>覆盖生成流程的 dutyKey。</summary>
    public string? DutyKey { get; set; }

    /// <summary>覆盖生成流程的显示名称。</summary>
    public string? DisplayName { get; set; }

    /// <summary>最低进入等级；未设置时使用 1。</summary>
    public int? MinLevel { get; set; }

    /// <summary>小队人数；未设置时使用 4。</summary>
    public int? PartySize { get; set; }

    /// <summary>目标入口方式；未设置时草稿启用全部三种入口能力。</summary>
    public DutyEntryMode? EntryMode { get; set; }

    /// <summary>玩家 ActorId 或名称；缓存中存在多个玩家时必须指定。</summary>
    public string? PlayerSelector { get; set; }

    /// <summary>FFLogs 坐标缩放因子；未设置时自动识别 1 或 0.01。</summary>
    public float? CoordinateScale { get; set; }

    /// <summary>是否允许全图 Y≈0；FFLogs 通常不提供 3D 高度。</summary>
    public bool? AllowZeroElevation { get; set; }

    /// <summary>路线采样最小间距（雅尔姆）。</summary>
    public float RouteStepYalms { get; set; } = 8f;

    /// <summary>首领场地近似半径上限（雅尔姆）。</summary>
    public float MaxBossRadiusYalms { get; set; } = 40f;

    /// <summary>可选既有 DutyFlow 文档，用其节点/路点高度重建 FFLogs 缺失的 Y。</summary>
    public DutyFlowDocument? HeightReference { get; set; }

    /// <summary>可选客户端 LGB 路点高度索引，用于没有既有流程时的 Y 重建。</summary>
    public FflogsHeightIndex? HeightIndex { get; set; }

    /// <summary>高度参考点的水平匹配半径（雅尔姆）。</summary>
    public float HeightMatchRadiusYalms { get; set; } = 25f;

    /// <summary>可选 EventObject 索引；用于按玩家路线邻近度推断交互节点。</summary>
    public LegacyTrustEobjIndex? EobjIndex { get; set; }

    /// <summary>是否根据 EObj 索引推断交互节点（启发式，默认开启）。</summary>
    public bool InferInteractables { get; set; } = true;

    /// <summary>EObj 落点与玩家采样匹配的水平半径（雅尔姆）。</summary>
    public float InteractableMatchRadiusYalms { get; set; } = 8f;
}

/// <summary>FFLogs 迁移报告：事件、采样、节点计数与校验结果。</summary>
public sealed class FflogsDutyFlowImportReport
{
    /// <summary>解析的事件总数。</summary>
    public int EventCount { get; internal set; }

    /// <summary>玩家有效位置采样数。</summary>
    public int PlayerSamples { get; internal set; }

    /// <summary>生成的节点总数。</summary>
    public int EmittedNodes { get; internal set; }

    /// <summary>生成的路线拉怪锚点数。</summary>
    public int RouteNodes { get; internal set; }

    /// <summary>生成的首领场地节点数。</summary>
    public int BossNodes { get; internal set; }

    /// <summary>生成的路线 waypoint 总数。</summary>
    public int RouteWaypoints { get; internal set; }

    /// <summary>解析首尾事件得到的首领战窗口数。</summary>
    public int BossWindows { get; internal set; }

    /// <summary>最终选中的玩家 ActorId。</summary>
    public long PlayerActorId { get; internal set; }

    /// <summary>最终选中的玩家名称。</summary>
    public string PlayerName { get; internal set; } = string.Empty;

    /// <summary>实际使用的 FFLogs 坐标缩放因子。</summary>
    public float CoordinateScale { get; internal set; } = 1f;

    /// <summary>是否提供了高度参考流程。</summary>
    public bool HeightReferenceUsed { get; internal set; }

    /// <summary>成功从参考流程重建高度的采样数。</summary>
    public int HeightResolvedSamples { get; internal set; }

    /// <summary>参考流程中找不到邻近高度的采样数。</summary>
    public int HeightUnresolvedSamples { get; internal set; }

    /// <summary>按相邻已解析采样补齐的未解析高度采样数。</summary>
    public int HeightFilledSamples { get; internal set; }

    /// <summary>根据 EObj 落点推断出的交互节点数。</summary>
    public int InferredInteractables { get; internal set; }

    /// <summary>根据大跨度位移推断出的转场节点数。</summary>
    public int InferredTransitions { get; internal set; }

    /// <summary>迁移过程中产生的 ASCII 告警摘要。</summary>
    public List<string> Warnings { get; } = [];

    /// <summary>对生成文档执行的 DutyFlowValidator 校验结果。</summary>
    public DutyFlowValidationResult Validation { get; internal set; } = new([]);
}

/// <summary>FFLogs 迁移输出：生成的 DutyFlow 文档与迁移报告。</summary>
public readonly record struct FflogsDutyFlowImportResult(DutyFlowDocument Document, FflogsDutyFlowImportReport Report);

/// <summary>
/// FFLogs 缓存战斗样本到 DutyFlow 流程草稿的基准迁移器：
/// 从玩家事件坐标生成路线锚点，从首领 Actor 的事件区间生成 BossArena 与近似场地边界。
/// FFLogs 不提供可靠 3D 高度与 EventObject 交互记录，生成结果必须在 Studio 中复核并补齐高度、交互与机制。
/// </summary>
public sealed class FflogsDutyFlowImporter
{
    private const float DefaultBossRadiusYalms = 20f;

    /// <summary>解析标准 FFLogs 缓存战斗样本 JSON 并生成 DutyFlow 流程草稿。</summary>
    public FflogsDutyFlowImportResult Import(string bundleJson, FflogsDutyFlowImportOptions? options = null)
    {
        if (string.IsNullOrWhiteSpace(bundleJson))
            throw new ArgumentException("FFLogs bundle JSON cannot be empty.", nameof(bundleJson));

        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(
                bundleJson,
                new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"FFLogs bundle is not valid JSON: {ex.Message}", ex);
        }

        if (parsed is not JsonObject root)
            throw new InvalidDataException("FFLogs bundle root node must be a JSON object.");

        var report = new FflogsDutyFlowImportReport();
        var territoryId = options?.TerritoryId ?? ReadFirstUInt(root, "territoryId") ?? 0u;
        if (territoryId == 0u)
            throw new InvalidDataException("FFLogs bundle has no territoryId; provide one explicitly.");
        var contentFinderConditionId = options?.ContentFinderConditionId
            ?? ReadFirstUInt(root, "contentFinderConditionId")
            ?? 0u;
        if (contentFinderConditionId == 0u)
        {
            throw new InvalidDataException(
                "FFLogs bundle has no explicit ContentFinderConditionId; encounterId is not a ContentFinderCondition row ID. Provide one explicitly.");
        }

        var encounterName = ReadFirstString(root, "encounterName", "name") ?? string.Empty;
        var dutyKey = SanitizeId(
            options?.DutyKey ?? ReadFirstString(root, "dutyKey") ?? encounterName,
            $"fflogs-{territoryId}");
        var displayName = options?.DisplayName
            ?? (string.IsNullOrWhiteSpace(encounterName) ? dutyKey : encounterName);

        var document = new DutyFlowDocument
        {
            TerritoryId = territoryId,
            ContentFinderConditionId = contentFinderConditionId,
            DutyKey = dutyKey,
            DisplayName = displayName,
            MinLevel = Math.Clamp(options?.MinLevel ?? 1, 1, 100),
            PartySize = Math.Clamp(options?.PartySize ?? 4, 1, 24),
        };

        if (options?.MinLevel is null)
            report.Warnings.Add("MinLevel defaults to 1; provide the real level before using auto-by-level selection.");
        if (options?.PartySize is null)
            report.Warnings.Add("PartySize defaults to 4; provide the real party size before use.");

        if (options?.EntryMode is { } entryMode)
        {
            document.SupportsTrust = entryMode == DutyEntryMode.Trust;
            document.SupportsDutySupport = entryMode == DutyEntryMode.DutySupport;
            document.SupportsDutyFinder = true;
        }
        else
        {
            document.SupportsTrust = true;
            document.SupportsDutySupport = true;
            document.SupportsDutyFinder = true;
            report.Warnings.Add("EntryMode was not specified; SupportsTrust/SupportsDutySupport/SupportsDutyFinder are all enabled for the draft.");
        }

        var (players, bosses) = ParseActors(root);
        if (players.Count == 0)
            throw new InvalidDataException("FFLogs bundle contains no Player actors.");
        var player = ResolvePlayer(root, players, options?.PlayerSelector);
        report.PlayerActorId = player.Id;
        report.PlayerName = player.Name;

        var coordinateScale = options?.CoordinateScale is > 0f and var configuredScale
            ? configuredScale
            : DetectCoordinateScale(root);
        report.CoordinateScale = coordinateScale;
        if (MathF.Abs(coordinateScale - 1f) > 0.0001f)
            report.Warnings.Add($"FFLogs coordinates use scale {coordinateScale.ToString("0.####", CultureInfo.InvariantCulture)}.");

        var events = ParseEvents(root, player.Id, coordinateScale);
        report.EventCount = events.Count;
        if (events.Count == 0)
            throw new InvalidDataException("FFLogs bundle contains no events.");

        var samples = new List<Sample>();
        for (var i = 0; i < events.Count; i++)
        {
            var ev = events[i];
            if (!ev.HasPlayerPosition)
                continue;
            samples.Add(new Sample(ev.Time, ev.PlayerX, 0f, ev.PlayerZ));
        }

        if (samples.Count == 0)
        {
            throw new InvalidDataException(
                $"FFLogs bundle contains no position samples for player '{player.Name}' (id {player.Id}).");
        }
        report.PlayerSamples = samples.Count;

        var heightReferencePoints = new List<DutyFlowVector3>();
        var heightResolved = new bool[samples.Count];
        if (options?.HeightReference is { } heightReference)
        {
            report.HeightReferenceUsed = true;
            heightReferencePoints.AddRange(CollectReferencePoints(heightReference));
        }
        if (options?.HeightIndex is { } heightIndex)
        {
            var indexPoints = CollectHeightIndexPoints(heightIndex, territoryId);
            if (indexPoints.Count > 0)
            {
                report.HeightReferenceUsed = true;
                heightReferencePoints.AddRange(indexPoints);
            }
            else
            {
                report.Warnings.Add($"Height index has no points for territory {territoryId}; FFLogs samples keep Y=0.");
            }
        }

        if (report.HeightReferenceUsed)
        {
            var referencePoints = heightReferencePoints;
            var matchRadius = options?.HeightMatchRadiusYalms is > 0f and var configuredHeightRadius
                ? configuredHeightRadius
                : 25f;
            if (referencePoints.Count == 0)
            {
                report.Warnings.Add("Height reference flow/index contains no finite position points; FFLogs samples keep Y=0.");
            }
            else
            {
                float? preferredHeight = null;
                var lastResolvedTime = long.MinValue;
                for (var i = 0; i < samples.Count; i++)
                {
                    var heightHint = preferredHeight is { } hint
                        && samples[i].Time - lastResolvedTime <= 3000
                        ? hint
                        : (float?)null;
                    if (TryResolveHeight(referencePoints, samples[i].X, samples[i].Z, matchRadius, heightHint, out var height))
                    {
                        samples[i] = samples[i] with { Y = height };
                        heightResolved[i] = true;
                        report.HeightResolvedSamples++;
                        preferredHeight = height;
                        lastResolvedTime = samples[i].Time;
                    }
                    else
                    {
                        report.HeightUnresolvedSamples++;
                    }
                }

                if (report.HeightResolvedSamples > 0)
                {
                    report.Warnings.Add(
                        $"Resolved {report.HeightResolvedSamples} FFLogs sample height(s) from the reference flow/height index within {matchRadius:0.#} yalms horizontally.");
                }
                if (report.HeightUnresolvedSamples > 0)
                {
                    report.Warnings.Add(
                        $"{report.HeightUnresolvedSamples} FFLogs sample(s) had no height-reference point within {matchRadius:0.#} yalms; local height fill may recover nearby ones, the rest keep Y=0.");
                }
            }
        }
        FillUnresolvedHeights(samples, heightResolved, report);

        var bossWindows = BuildBossWindows(bosses, events);
        var mergedBossWindows = MergeOverlappingBossWindows(bossWindows);
        if (mergedBossWindows.Count < bossWindows.Count)
        {
            report.Warnings.Add(
                $"Merged {bossWindows.Count - mergedBossWindows.Count} overlapping boss actor window(s) into shared encounters.");
        }
        bossWindows = mergedBossWindows;
        report.BossWindows = bossWindows.Count;
        if (bossWindows.Count == 0)
            report.Warnings.Add("No Boss actor events were found; the draft contains route nodes only.");
        for (var i = 1; i < bossWindows.Count; i++)
        {
            if (bossWindows[i].Start < bossWindows[i - 1].End)
                report.Warnings.Add("Boss actor event windows overlap; verify boss order and arena ownership in Studio.");
        }

        var bossSamples = new List<List<Sample>>(bossWindows.Count);
        for (var i = 0; i < bossWindows.Count; i++)
            bossSamples.Add(new List<Sample>());

        var routeSamples = new List<List<Sample>>(bossWindows.Count + 1);
        for (var i = 0; i <= bossWindows.Count; i++)
            routeSamples.Add(new List<Sample>());
        var windowIndex = 0;
        for (var i = 0; i < samples.Count; i++)
        {
            var sample = samples[i];
            while (windowIndex < bossWindows.Count && sample.Time > bossWindows[windowIndex].End)
                windowIndex++;

            if (windowIndex < bossWindows.Count && sample.Time >= bossWindows[windowIndex].Start)
                bossSamples[windowIndex].Add(sample);
            else
                routeSamples[windowIndex].Add(sample);
        }

        var routeStep = options?.RouteStepYalms is > 0f and var configuredStep
            ? configuredStep
            : 8f;
        var maxBossRadius = options?.MaxBossRadiusYalms is > 0f and var configuredRadius
            ? configuredRadius
            : 40f;

        var nodes = new List<DutyFlowNode>();
        var routeOrdinal = 0;
        var interactOrdinal = 0;
        var bossOrdinal = 0;
        var inferredPlacementKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasLastPosition = false;
        var lastX = 0f;
        var lastY = 0f;
        var lastZ = 0f;

        for (var i = 0; i <= bossWindows.Count; i++)
        {
            var segmentNodes = BuildRouteNodes(
                routeSamples[i],
                routeStep,
                ref routeOrdinal,
                ref interactOrdinal,
                report,
                ref hasLastPosition,
                ref lastX,
                ref lastY,
                ref lastZ,
                options?.EobjIndex,
                options?.InferInteractables ?? false,
                options?.InteractableMatchRadiusYalms ?? 8f,
                territoryId,
                inferredPlacementKeys);
            for (var n = 0; n < segmentNodes.Count; n++)
            {
                var segmentNode = segmentNodes[n];
                nodes.Add(segmentNode);
                if (segmentNode.Kind == DutyFlowNodeKind.PullAnchor)
                    report.RouteNodes++;
                else if (segmentNode.Kind == DutyFlowNodeKind.Interactable)
                    report.InferredInteractables++;
            }

            if (i >= bossWindows.Count)
                continue;

            var window = bossWindows[i];
            var windowSamples = bossSamples[i];
            float bx;
            float by;
            float bz;
            if (windowSamples.Count > 0)
            {
                bx = windowSamples[0].X;
                by = windowSamples[0].Y;
                bz = windowSamples[0].Z;
            }
            else if (hasLastPosition)
            {
                bx = lastX;
                by = lastY;
                bz = lastZ;
                report.Warnings.Add($"Boss window '{window.Actor.Name}' has no player position sample; used the previous route position.");
            }
            else
            {
                report.Warnings.Add($"Boss window '{window.Actor.Name}' has no usable player position sample and was skipped.");
                continue;
            }

            var bounds = BuildArenaBounds(windowSamples, bx, by, bz, maxBossRadius, out var approximatedRadius);
            if (approximatedRadius)
                report.Warnings.Add($"Boss window '{window.Actor.Name}' arena bounds are approximate; verify center, radius and floor in Studio.");

            bossOrdinal++;
            nodes.Add(new DutyFlowNode
            {
                Id = $"fflogs-boss-{bossOrdinal}",
                Kind = DutyFlowNodeKind.BossArena,
                Label = window.Actor.Name,
                Position = new DutyFlowVector3(bx, by, bz),
                ToleranceYalms = 3f,
                BossKey = $"fflogs_{bossOrdinal}_{SanitizeId(window.Actor.Name, "boss")}",
                PrimaryBossDataId = window.Actor.GameId,
                ArenaBounds = bounds,
                WaitForParty = true,
                PartyGatherDistanceYalms = 18f,
            });
            report.BossNodes++;
            lastX = bx;
            lastY = by;
            lastZ = bz;
            hasLastPosition = true;
        }

        if (nodes.Count == 0)
            throw new InvalidDataException("FFLogs bundle produced no route or boss nodes.");

        SplitRouteNodeJumps(nodes, report);
        InsertInferredTransitions(nodes, report);
        RecountNodes(nodes, report);

        var allZeroElevation = true;
        for (var i = 0; i < nodes.Count && allZeroElevation; i++)
        {
            if (MathF.Abs(nodes[i].Position.Y) > 0.01f)
            {
                allZeroElevation = false;
                break;
            }

            for (var w = 0; w < nodes[i].Waypoints.Count; w++)
            {
                if (MathF.Abs(nodes[i].Waypoints[w].Y) > 0.01f)
                {
                    allZeroElevation = false;
                    break;
                }
            }
        }

        document.AllowZeroElevation = options?.AllowZeroElevation ?? allZeroElevation;
        if (allZeroElevation)
        {
            report.Warnings.Add(
                $"FFLogs has no 3D height samples; all nodes use Y≈0 and AllowZeroElevation={document.AllowZeroElevation}. Verify floor heights in Studio before use.");
        }

        if (report.InferredInteractables > 0)
        {
            report.Warnings.Add(
                $"{report.InferredInteractables} Interactable node(s) were inferred from EObj placement proximity; verify each object was actually interacted with.");
        }
        else
        {
            report.Warnings.Add("FFLogs does not reliably record EventObject interactions; add Interactable nodes from the legacy EObj index or in Studio.");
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

        return new FflogsDutyFlowImportResult(document, report);
    }

    private static List<DutyFlowNode> BuildRouteNodes(
        List<Sample> segment,
        float stepYalms,
        ref int routeOrdinal,
        ref int interactOrdinal,
        FflogsDutyFlowImportReport report,
        ref bool hasLastPosition,
        ref float lastX,
        ref float lastY,
        ref float lastZ,
        LegacyTrustEobjIndex? eobjIndex,
        bool inferInteractables,
        float matchRadiusYalms,
        uint territoryId,
        HashSet<string> matchedPlacementKeys)
    {
        var result = new List<DutyFlowNode>();
        if (segment.Count == 0)
            return result;

        var matches = new List<PlacementMatch>();
        if (inferInteractables && eobjIndex is not null && eobjIndex.Placements.Count > 0)
        {
            var radius = matchRadiusYalms > 0f ? matchRadiusYalms : 8f;
            var radiusSq = radius * radius;
            for (var p = 0; p < eobjIndex.Placements.Count; p++)
            {
                var placement = eobjIndex.Placements[p];
                if (placement.DataId == 0u
                    || string.IsNullOrWhiteSpace(placement.Kind)
                    || (string.Equals(placement.Kind, "Generic", StringComparison.OrdinalIgnoreCase)
                        && string.IsNullOrWhiteSpace(placement.Name)))
                {
                    continue;
                }
                if (placement.TerritoryId != 0u && territoryId != 0u && placement.TerritoryId != territoryId)
                    continue;
                if (placement.TerritoryId != 0u && territoryId == 0u)
                    continue;

                var key = $"{placement.DataId}:{placement.X:F1}:{placement.Z:F1}";
                if (!matchedPlacementKeys.Add(key))
                    continue;

                var bestIndex = -1;
                var bestDist = float.MaxValue;
                for (var i = 0; i < segment.Count; i++)
                {
                    var sample = segment[i];
                    var dx = sample.X - placement.X;
                    var dz = sample.Z - placement.Z;
                    var distSq = dx * dx + dz * dz;
                    if (distSq > radiusSq)
                        continue;
                    if (sample.Y != 0f && placement.Y != 0f
                        && MathF.Abs(sample.Y - placement.Y) > 8f)
                        continue;
                    if (distSq < bestDist)
                    {
                        bestDist = distSq;
                        bestIndex = i;
                    }
                }

                if (bestIndex < 0)
                {
                    matchedPlacementKeys.Remove(key);
                    continue;
                }

                matches.Add(new PlacementMatch(bestIndex, placement, bestDist));
            }

            matches.Sort(static (a, b) => a.SampleIndex != b.SampleIndex
                ? a.SampleIndex.CompareTo(b.SampleIndex)
                : a.DistanceSq.CompareTo(b.DistanceSq));
        }

        var routeStart = 0;
        for (var m = 0; m < matches.Count; m++)
        {
            var match = matches[m];
            if (match.SampleIndex >= routeStart)
            {
                var count = match.SampleIndex - routeStart + 1;
                var sub = segment.GetRange(routeStart, count);
                var route = BuildRouteNode(
                    sub,
                    stepYalms,
                    ref routeOrdinal,
                    report,
                    ref hasLastPosition,
                    ref lastX,
                    ref lastY,
                    ref lastZ);
                if (route is not null)
                    result.Add(route);
                routeStart = match.SampleIndex + 1;
            }

            var sample = segment[match.SampleIndex];
            var y = sample.Y != 0f ? sample.Y : match.Placement.Y;
            interactOrdinal++;
            result.Add(new DutyFlowNode
            {
                Id = $"fflogs-interact-{interactOrdinal}",
                Kind = DutyFlowNodeKind.Interactable,
                Label = match.Placement.Name,
                Position = new DutyFlowVector3(sample.X, y, sample.Z),
                ToleranceYalms = 2.5f,
                DataId = match.Placement.DataId,
                InteractableKind = ParseInteractableKind(match.Placement.Kind),
                RequiresYesNo = false,
                AllowInCombat = false,
                MaxInteractDistanceYalms = 3.5f,
                SearchRadiusYalms = 15f,
                InteractTimeoutSec = 15f,
            });
            lastX = sample.X;
            lastY = y;
            lastZ = sample.Z;
            hasLastPosition = true;
        }

        if (routeStart < segment.Count)
        {
            var rest = segment.GetRange(routeStart, segment.Count - routeStart);
            var route = BuildRouteNode(
                rest,
                stepYalms,
                ref routeOrdinal,
                report,
                ref hasLastPosition,
                ref lastX,
                ref lastY,
                ref lastZ);
            if (route is not null)
                result.Add(route);
        }

        return result;
    }

    private static DutyFlowNode? BuildRouteNode(
        List<Sample> segment,
        float stepYalms,
        ref int routeOrdinal,
        FflogsDutyFlowImportReport report,
        ref bool hasLastPosition,
        ref float lastX,
        ref float lastY,
        ref float lastZ)
    {
        if (segment.Count == 0)
            return null;

        var points = new List<Sample>();
        var stepSq = stepYalms * stepYalms;
        for (var i = 0; i < segment.Count; i++)
        {
            var sample = segment[i];
            if (points.Count == 0)
            {
                points.Add(sample);
                continue;
            }

            var prev = points[^1];
            var dx = sample.X - prev.X;
            var dz = sample.Z - prev.Z;
            if (dx * dx + dz * dz >= stepSq)
                points.Add(sample);
        }

        if (points.Count == 0)
            return null;

        var finalSample = segment[^1];
        var finalDx = finalSample.X - points[^1].X;
        var finalDy = finalSample.Y - points[^1].Y;
        var finalDz = finalSample.Z - points[^1].Z;
        if (finalDx * finalDx + finalDy * finalDy + finalDz * finalDz > 0.0001f)
            points.Add(finalSample);

        var last = points[^1];
        if (points.Count == 1 && hasLastPosition
            && (last.X - lastX) * (last.X - lastX) + (last.Z - lastZ) * (last.Z - lastZ) < 0.25f)
        {
            return null;
        }

        routeOrdinal++;
        var node = new DutyFlowNode
        {
            Id = $"fflogs-route-{routeOrdinal}",
            Kind = DutyFlowNodeKind.PullAnchor,
            Label = $"fflogs_route_{routeOrdinal}",
            Position = new DutyFlowVector3(last.X, last.Y, last.Z),
            ToleranceYalms = 2.5f,
            ClearRadiusYalms = 1f,
        };
        for (var i = 0; i < points.Count - 1; i++)
            node.Waypoints.Add(new DutyFlowVector3(points[i].X, points[i].Y, points[i].Z));
        report.RouteWaypoints += node.Waypoints.Count;
        lastX = last.X;
        lastY = last.Y;
        lastZ = last.Z;
        hasLastPosition = true;
        return node;
    }

    private static DutyFlowArenaBounds BuildArenaBounds(
        List<Sample> samples,
        float fallbackX,
        float fallbackY,
        float fallbackZ,
        float maxRadius,
        out bool approximated)
    {
        approximated = false;
        if (samples.Count == 0)
        {
            approximated = true;
            return new DutyFlowArenaBounds
            {
                Shape = DutyArenaShape.Circle,
                Center = new DutyFlowVector3(fallbackX, fallbackY, fallbackZ),
                Radius = Math.Clamp(DefaultBossRadiusYalms, 1f, maxRadius),
            };
        }

        var cx = 0f;
        var cy = 0f;
        var cz = 0f;
        for (var i = 0; i < samples.Count; i++)
        {
            cx += samples[i].X;
            cy += samples[i].Y;
            cz += samples[i].Z;
        }
        cx /= samples.Count;
        cy /= samples.Count;
        cz /= samples.Count;

        var maxDistSq = 0f;
        for (var i = 0; i < samples.Count; i++)
        {
            var dx = samples[i].X - cx;
            var dz = samples[i].Z - cz;
            var distSq = dx * dx + dz * dz;
            if (distSq > maxDistSq)
                maxDistSq = distSq;
        }

        var rawRadius = MathF.Sqrt(maxDistSq) + 3f;
        var radius = Math.Clamp(rawRadius, 8f, maxRadius);
        if (rawRadius > maxRadius)
            approximated = true;
        return new DutyFlowArenaBounds
        {
            Shape = DutyArenaShape.Circle,
            Center = new DutyFlowVector3(cx, cy, cz),
            Radius = radius,
        };
    }

    private static (List<ActorInfo> Players, List<ActorInfo> Bosses) ParseActors(JsonObject root)
    {
        var players = new List<ActorInfo>();
        var bosses = new List<ActorInfo>();
        if (!TryGetProperty(root, "actors", out var actorsNode) || actorsNode is not JsonArray actors)
            return (players, bosses);

        for (var i = 0; i < actors.Count; i++)
        {
            if (actors[i] is not JsonObject actor)
                continue;
            var id = ReadFirstLong(actor, "id") ?? 0L;
            if (id == 0L)
                continue;
            var gameId = ReadFirstUInt(actor, "gameID", "gameId") ?? 0u;
            var name = ReadFirstString(actor, "name") ?? $"Actor_{id}";
            var type = ReadFirstString(actor, "type") ?? string.Empty;
            var subType = ReadFirstString(actor, "subType") ?? string.Empty;
            var info = new ActorInfo(id, gameId, name, type, subType);
            if (string.Equals(type, "Player", StringComparison.OrdinalIgnoreCase))
                players.Add(info);
            if (string.Equals(type, "Boss", StringComparison.OrdinalIgnoreCase)
                || string.Equals(subType, "Boss", StringComparison.OrdinalIgnoreCase))
                bosses.Add(info);
        }

        return (players, bosses);
    }

    private static ActorInfo ResolvePlayer(JsonObject root, List<ActorInfo> players, string? selector)
    {
        if (!string.IsNullOrWhiteSpace(selector))
        {
            var trimmed = selector.Trim();
            if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var actorId))
            {
                for (var i = 0; i < players.Count; i++)
                {
                    if (players[i].Id == actorId)
                        return players[i];
                }

                throw new InvalidDataException($"Player actor id {actorId} was not found in FFLogs actors.");
            }

            ActorInfo? matched = null;
            for (var i = 0; i < players.Count; i++)
            {
                if (!string.Equals(players[i].Name, trimmed, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (matched is not null)
                    throw new InvalidDataException($"Player selector '{trimmed}' matched multiple FFLogs Player actors.");
                matched = players[i];
            }

            return matched ?? throw new InvalidDataException($"Player '{trimmed}' was not found in FFLogs actors.");
        }

        if (players.Count == 1)
            return players[0];

        var activePlayerIds = new HashSet<long>();
        if (TryGetProperty(root, "events", out var eventsNode) && eventsNode is JsonArray events)
        {
            for (var i = 0; i < events.Count; i++)
            {
                if (events[i] is not JsonObject ev)
                    continue;
                var sourceId = ReadFirstLong(ev, "sourceID", "sourceId");
                var targetId = ReadFirstLong(ev, "targetID", "targetId");
                if (sourceId is { } s)
                    activePlayerIds.Add(s);
                if (targetId is { } t)
                    activePlayerIds.Add(t);
            }
        }

        ActorInfo? activePlayer = null;
        for (var i = 0; i < players.Count; i++)
        {
            if (!activePlayerIds.Contains(players[i].Id))
                continue;
            if (activePlayer is not null)
            {
                activePlayer = null;
                break;
            }

            activePlayer = players[i];
        }

        if (activePlayer is not null)
            return activePlayer;

        throw new InvalidDataException(
            "FFLogs bundle contains multiple Player actors; provide PlayerSelector (--player) to select one.");
    }

    private static List<ParsedEvent> ParseEvents(JsonObject root, long playerId, float coordinateScale)
    {
        var events = new List<ParsedEvent>();
        if (!TryGetProperty(root, "events", out var eventsNode) || eventsNode is not JsonArray eventArray)
            return events;

        for (var i = 0; i < eventArray.Count; i++)
        {
            if (eventArray[i] is not JsonObject ev)
                continue;
            var timestamp = ReadFirstLong(ev, "timestamp") ?? 0L;
            var sourceId = ReadFirstLong(ev, "sourceID", "sourceId");
            var targetId = ReadFirstLong(ev, "targetID", "targetId");
            var hasPlayerPosition = false;
            var x = 0f;
            var z = 0f;
            if (sourceId == playerId && TryReadSourcePosition(ev, out var sx, out var sz))
            {
                hasPlayerPosition = true;
                x = sx * coordinateScale;
                z = sz * coordinateScale;
            }
            else if (targetId == playerId && TryReadTargetPosition(ev, out var tx, out var tz))
            {
                hasPlayerPosition = true;
                x = tx * coordinateScale;
                z = tz * coordinateScale;
            }

            events.Add(new ParsedEvent(timestamp, sourceId, targetId, hasPlayerPosition, x, z));
        }

        events.Sort(static (a, b) => a.Time.CompareTo(b.Time));
        return events;
    }

    private static void FillUnresolvedHeights(
        List<Sample> samples,
        bool[] resolved,
        FflogsDutyFlowImportReport report)
    {
        if (samples.Count < 2)
            return;

        const long maxTimeGapMs = 3000;
        var maxHorizontalSq = 60f * 60f;
        var filled = new bool[samples.Count];
        var lastResolved = -1;
        for (var i = 0; i < samples.Count; i++)
        {
            if (resolved[i])
            {
                lastResolved = i;
                continue;
            }
            if (lastResolved < 0)
                continue;
            if (samples[i].Time - samples[lastResolved].Time > maxTimeGapMs)
                continue;
            if (DutyFlowVector3.HorizontalDistanceSquared(
                    new DutyFlowVector3(samples[i].X, samples[i].Y, samples[i].Z),
                    new DutyFlowVector3(samples[lastResolved].X, samples[lastResolved].Y, samples[lastResolved].Z)) > maxHorizontalSq)
                continue;

            samples[i] = samples[i] with { Y = samples[lastResolved].Y };
            filled[i] = true;
        }

        var nextResolved = -1;
        for (var i = samples.Count - 1; i >= 0; i--)
        {
            if (resolved[i])
            {
                nextResolved = i;
                continue;
            }
            if (filled[i] || nextResolved < 0)
                continue;
            if (samples[nextResolved].Time - samples[i].Time > maxTimeGapMs)
                continue;
            if (DutyFlowVector3.HorizontalDistanceSquared(
                    new DutyFlowVector3(samples[i].X, samples[i].Y, samples[i].Z),
                    new DutyFlowVector3(samples[nextResolved].X, samples[nextResolved].Y, samples[nextResolved].Z)) > maxHorizontalSq)
                continue;

            samples[i] = samples[i] with { Y = samples[nextResolved].Y };
            filled[i] = true;
        }

        for (var i = 0; i < filled.Length; i++)
        {
            if (filled[i])
                report.HeightFilledSamples++;
        }
        if (report.HeightFilledSamples > 0)
        {
            report.Warnings.Add(
                $"{report.HeightFilledSamples} unresolved FFLogs sample height(s) were filled from adjacent resolved samples.");
        }
    }

    private static void SplitRouteNodeJumps(List<DutyFlowNode> nodes, FflogsDutyFlowImportReport report)
    {
        var splitNodes = new List<DutyFlowNode>(nodes.Count);
        for (var n = 0; n < nodes.Count; n++)
        {
            var node = nodes[n];
            if (node.Kind != DutyFlowNodeKind.PullAnchor || node.Waypoints.Count == 0)
            {
                splitNodes.Add(node);
                continue;
            }

            var points = new List<DutyFlowVector3>(node.Waypoints.Count + 1);
            points.AddRange(node.Waypoints);
            points.Add(node.Position);
            var chunks = new List<List<DutyFlowVector3>>();
            var chunkStart = 0;
            for (var i = 0; i < points.Count - 1; i++)
            {
                if (!IsLargeJump(points[i], points[i + 1]))
                    continue;
                chunks.Add(points.GetRange(chunkStart, i - chunkStart + 1));
                chunkStart = i + 1;
            }
            chunks.Add(points.GetRange(chunkStart, points.Count - chunkStart));
            if (chunks.Count == 1)
            {
                splitNodes.Add(node);
                continue;
            }

            for (var c = 0; c < chunks.Count; c++)
            {
                var chunk = chunks[c];
                var id = c == 0 ? node.Id : $"{node.Id}-part-{c + 1}";
                var clone = new DutyFlowNode
                {
                    Id = id,
                    Kind = DutyFlowNodeKind.PullAnchor,
                    Label = node.Label,
                    Position = chunk[^1],
                    ToleranceYalms = node.ToleranceYalms,
                    NextNodeId = node.NextNodeId,
                    ClearRadiusYalms = node.ClearRadiusYalms,
                    PullPolicy = node.PullPolicy,
                };
                for (var i = 0; i < chunk.Count - 1; i++)
                    clone.Waypoints.Add(chunk[i]);
                splitNodes.Add(clone);

                if (c >= chunks.Count - 1)
                    continue;
                report.InferredTransitions++;
                splitNodes.Add(new DutyFlowNode
                {
                    Id = $"fflogs-transition-{report.InferredTransitions}",
                    Kind = DutyFlowNodeKind.Transition,
                    Label = "fflogs_inferred_transition",
                    Position = chunk[^1],
                    ToleranceYalms = 2f,
                    ExpectedDestination = chunks[c + 1][^1],
                    TransitionMinDisplacementYalms = 12f,
                    TransitionTimeoutSec = 30f,
                });
            }
        }

        nodes.Clear();
        nodes.AddRange(splitNodes);
    }

    private static bool IsLargeJump(DutyFlowVector3 a, DutyFlowVector3 b)
    {
        var horizontal = MathF.Sqrt(DutyFlowVector3.HorizontalDistanceSquared(a, b));
        var vertical = MathF.Abs(b.Y - a.Y);
        return horizontal > 119f || vertical > 100f;
    }

    private static void RecountNodes(List<DutyFlowNode> nodes, FflogsDutyFlowImportReport report)
    {
        report.EmittedNodes = nodes.Count;
        report.RouteNodes = 0;
        report.BossNodes = 0;
        report.RouteWaypoints = 0;
        report.InferredInteractables = 0;
        report.InferredTransitions = 0;
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            switch (node.Kind)
            {
                case DutyFlowNodeKind.PullAnchor:
                    report.RouteNodes++;
                    report.RouteWaypoints += node.Waypoints.Count;
                    break;
                case DutyFlowNodeKind.BossArena:
                    report.BossNodes++;
                    break;
                case DutyFlowNodeKind.Interactable:
                    report.InferredInteractables++;
                    break;
                case DutyFlowNodeKind.Transition:
                    report.InferredTransitions++;
                    break;
            }
        }
    }

    private static void InsertInferredTransitions(List<DutyFlowNode> nodes, FflogsDutyFlowImportReport report)
    {
        for (var i = 0; i < nodes.Count - 1; i++)
        {
            var previous = nodes[i];
            var next = nodes[i + 1];
            if (IsWarpNode(previous) || IsWarpNode(next))
                continue;

            var horizontal = MathF.Sqrt(DutyFlowVector3.HorizontalDistanceSquared(previous.Position, next.Position));
            var vertical = MathF.Abs(next.Position.Y - previous.Position.Y);
            if (horizontal <= 119f && vertical <= 100f)
                continue;

            report.InferredTransitions++;
            nodes.Insert(i + 1, new DutyFlowNode
            {
                Id = $"fflogs-transition-{report.InferredTransitions}",
                Kind = DutyFlowNodeKind.Transition,
                Label = "fflogs_inferred_transition",
                Position = previous.Position,
                ToleranceYalms = 2f,
                ExpectedDestination = next.Position,
                TransitionMinDisplacementYalms = 12f,
                TransitionTimeoutSec = 30f,
            });
            i++;
        }

        if (report.InferredTransitions > 0)
        {
            report.Warnings.Add(
                $"{report.InferredTransitions} Transition node(s) were inferred at large jumps; verify floor transitions and ExpectedDestination in Studio.");
        }
    }

    private static bool IsWarpNode(DutyFlowNode node) =>
        node.Kind is DutyFlowNodeKind.Shortcut or DutyFlowNodeKind.Transition
        || (node.Kind == DutyFlowNodeKind.Interactable
            && node.InteractableKind is DutyInteractableKind.Portal or DutyInteractableKind.Lift);

    private static List<BossWindow> MergeOverlappingBossWindows(List<BossWindow> windows)
    {
        var merged = new List<BossWindow>();
        for (var i = 0; i < windows.Count; i++)
        {
            var window = windows[i];
            if (merged.Count > 0 && window.Start <= merged[^1].End)
            {
                var last = merged[^1];
                var keepActor = window.EventCount > last.EventCount ? window.Actor : last.Actor;
                merged[^1] = last with
                {
                    Actor = keepActor,
                    End = Math.Max(last.End, window.End),
                    EventCount = last.EventCount + window.EventCount,
                };
            }
            else
            {
                merged.Add(window);
            }
        }

        return merged;
    }

    private static List<BossWindow> BuildBossWindows(List<ActorInfo> bosses, List<ParsedEvent> events)
    {
        var ranges = new Dictionary<long, (long Start, long End, int EventCount)>();
        for (var i = 0; i < events.Count; i++)
        {
            var ev = events[i];
            UpdateBossRange(ev.SourceId, ev.Time, ranges);
            UpdateBossRange(ev.TargetId, ev.Time, ranges);
        }

        var windows = new List<BossWindow>();
        for (var i = 0; i < bosses.Count; i++)
        {
            if (!ranges.TryGetValue(bosses[i].Id, out var range))
                continue;
            windows.Add(new BossWindow(bosses[i], range.Start, range.End, range.EventCount));
        }

        windows.Sort(static (a, b) => a.Start.CompareTo(b.Start));
        return windows;
    }

    private static void UpdateBossRange(
        long? actorId,
        long time,
        Dictionary<long, (long Start, long End, int EventCount)> ranges)
    {
        if (actorId is not { } id)
            return;
        if (ranges.TryGetValue(id, out var range))
        {
            if (time < range.Start)
                range.Start = time;
            if (time > range.End)
                range.End = time;
            range.EventCount++;
            ranges[id] = range;
        }
        else
        {
            ranges[id] = (time, time, 1);
        }
    }

    private static float DetectCoordinateScale(JsonObject root)
    {
        if (!TryGetProperty(root, "events", out var eventsNode) || eventsNode is not JsonArray events)
            return 1f;

        for (var i = 0; i < events.Count; i++)
        {
            if (events[i] is not JsonObject ev)
                continue;
            if ((TryReadSourcePosition(ev, out var sx, out var sz)
                 && (MathF.Abs(sx) > 500f || MathF.Abs(sz) > 500f))
                || (TryReadTargetPosition(ev, out var tx, out var tz)
                    && (MathF.Abs(tx) > 500f || MathF.Abs(tz) > 500f)))
            {
                return 0.01f;
            }
        }

        return 1f;
    }

    private static bool TryReadSourcePosition(JsonObject ev, out float x, out float z)
    {
        x = 0f;
        z = 0f;
        if (TryReadNumber(ev, "x", out var eventX)
            && (TryReadNumber(ev, "z", out var eventZ) || TryReadNumber(ev, "y", out eventZ)))
        {
            x = (float)eventX;
            z = (float)eventZ;
            return true;
        }

        if (TryGetProperty(ev, "sourceResources", out var resourcesNode)
            && resourcesNode is JsonObject resources
            && TryReadNumber(resources, "x", out var resourceX)
            && TryReadNumber(resources, "y", out var resourceY))
        {
            x = (float)resourceX;
            z = (float)resourceY;
            return true;
        }

        return false;
    }

    private static bool TryReadTargetPosition(JsonObject ev, out float x, out float z)
    {
        x = 0f;
        z = 0f;
        if (TryGetProperty(ev, "targetResources", out var resourcesNode)
            && resourcesNode is JsonObject resources
            && TryReadNumber(resources, "x", out var resourceX)
            && TryReadNumber(resources, "y", out var resourceY))
        {
            x = (float)resourceX;
            z = (float)resourceY;
            return true;
        }

        return false;
    }

    private static List<DutyFlowVector3> CollectReferencePoints(DutyFlowDocument document)
    {
        var points = new List<DutyFlowVector3>();
        for (var i = 0; i < document.Nodes.Count; i++)
        {
            var node = document.Nodes[i];
            AddReferencePoint(points, node.Position);
            for (var w = 0; w < node.Waypoints.Count; w++)
                AddReferencePoint(points, node.Waypoints[w]);
            if (node.ArenaBounds is { } bounds)
            {
                AddReferencePoint(points, bounds.Center);
                for (var v = 0; v < bounds.Vertices.Count; v++)
                    AddReferencePoint(points, bounds.Vertices[v]);
            }
        }

        return points;
    }

    private static List<DutyFlowVector3> CollectHeightIndexPoints(FflogsHeightIndex index, uint territoryId)
    {
        var points = new List<DutyFlowVector3>();
        for (var i = 0; i < index.Points.Count; i++)
        {
            var point = index.Points[i];
            if (point.TerritoryId != 0u && territoryId != 0u && point.TerritoryId != territoryId)
                continue;
            AddReferencePoint(points, new DutyFlowVector3(point.X, point.Y, point.Z));
        }

        return points;
    }

    private static void AddReferencePoint(List<DutyFlowVector3> points, DutyFlowVector3 point)
    {
        if (float.IsFinite(point.X) && float.IsFinite(point.Y) && float.IsFinite(point.Z))
            points.Add(point);
    }

    private static bool TryResolveHeight(
        List<DutyFlowVector3> referencePoints,
        float x,
        float z,
        float matchRadius,
        float? preferredHeight,
        out float height)
    {
        height = 0f;
        var bestScore = float.MaxValue;
        var found = false;
        for (var i = 0; i < referencePoints.Count; i++)
        {
            var point = referencePoints[i];
            var dx = x - point.X;
            var dz = z - point.Z;
            var distSq = dx * dx + dz * dz;
            if (distSq > matchRadius * matchRadius)
                continue;
            var score = distSq;
            if (preferredHeight is { } preferred)
            {
                var dy = point.Y - preferred;
                score += dy * dy * 0.25f;
            }
            if (score >= bestScore)
                continue;
            bestScore = score;
            height = point.Y;
            found = true;
        }

        return found;
    }

    private static bool TryReadNumber(JsonObject obj, string name, out double value)
    {
        value = 0;
        return TryGetProperty(obj, name, out var node)
            && node is JsonValue json
            && TryReadDouble(json, out value);
    }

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

    private static long? ReadFirstLong(JsonObject obj, params string[] names)
    {
        for (var i = 0; i < names.Length; i++)
        {
            if (!TryGetProperty(obj, names[i], out var node) || node is not JsonValue value)
                continue;
            if (!TryReadDouble(value, out var number) || !double.IsFinite(number)
                || number < long.MinValue || number > long.MaxValue)
                continue;
            return (long)number;
        }

        return null;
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

    private static string SanitizeId(string? candidate, string fallback)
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
            builder.Append(fallback);
        return builder.ToString();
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

    private sealed record ActorInfo(long Id, uint GameId, string Name, string Type, string SubType);

    private sealed record ParsedEvent(
        long Time,
        long? SourceId,
        long? TargetId,
        bool HasPlayerPosition,
        float PlayerX,
        float PlayerZ);

    private sealed record BossWindow(ActorInfo Actor, long Start, long End, int EventCount);

    private readonly record struct PlacementMatch(int SampleIndex, LegacyTrustEobjPlacement Placement, float DistanceSq);

    private readonly record struct Sample(long Time, float X, float Y, float Z);
}
