using System.Text.Encodings.Web;
using System.Text.Json;

using AEAssist.ACR.BardAI.Policy;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// KPI 报告的确定性 JSON（契约 <c>docs/contracts/brd-kpi-v1.md</c>「JSON 形状」）：
/// <c>{ schemaVersion: 4, formulaVersion: "brd-kpi-v2", formulaHash, tag, policy, episodes: [...] }</c>，字段名 camelCase。
/// 不含墙钟、路径、随机数或 GUID；同一份报告列表重复调用逐位相同。
/// 字段以契约示例为骨架：窗口行额外带 <c>opening</c>（开场豁免的可追溯性），
/// 未测清单额外列"没有独立指标行"的变体 / 兜底原因。显示层的取整不写进 JSON。
/// <c>schemaVersion = 2</c> 起顶层带 <c>formulaHash</c>（参考侧与线上侧比对的就是它）；
/// <c>schemaVersion = 3</c> 起再带 <c>policy</c>（排班指纹与两个容差，见 <see cref="ScheduleFingerprint"/>）；
/// <c>schemaVersion = 4</c> 起 <c>policy</c> 再带 <see cref="ProfileFingerprint"/>（队伍剖面）。
/// </summary>
public static class BardKpiJson
{
    /// <summary>落盘 schema 版本；加 <c>formulaHash</c> 时从 1 升到 2，加 <c>policy</c> 时从 2 升到 3，加剖面指纹时从 3 升到 4。</summary>
    public const int SchemaVersion = 4;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// 把一组报告写成契约 JSON 文本。场景顺序 = <paramref name="reports"/> 的顺序（不排序）；
    /// <paramref name="tag"/> 只原样写进顶层 <c>tag</c> 字段。
    /// 顶层 <c>formulaHash</c> 只能有一份：同一批报告里出现两个不同的哈希 = 装配 bug，当场抛。
    /// </summary>
    public static string Build(IReadOnlyList<BardKpiReport> reports, string tag)
    {
        ArgumentNullException.ThrowIfNull(reports);
        var episodes = new EpisodeDto[reports.Count];
        var formulaHash = string.Empty;
        for (var index = 0; index < reports.Count; index++)
        {
            if (reports[index] is null)
                throw new ArgumentException("KPI report list contains a null report.", nameof(reports));
            reports[index].Validate();
            if (index == 0)
                formulaHash = reports[index].FormulaHash;
            else if (!string.Equals(formulaHash, reports[index].FormulaHash, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "KPI reports in one document carry different formula hashes (assembly bug).");
            episodes[index] = EpisodeDto.From(reports[index]);
        }

        var root = new RootDto
        {
            SchemaVersion = SchemaVersion,
            FormulaVersion = BardKpiCalculator.FormulaVersion,
            FormulaHash = formulaHash,
            Tag = tag ?? string.Empty,
            Policy = PolicyDto.Production,
            Episodes = episodes,
        };
        return JsonSerializer.Serialize(root, Options);
    }

    // 契约的状态写法：measured / untested / not-applicable（枚举名的 kebab-case）。
    internal static string StatusToken(BardKpiStatus status) => status switch
    {
        BardKpiStatus.Measured => "measured",
        BardKpiStatus.Untested => "untested",
        _ => "not-applicable",
    };

    // 没有对应指标行的未测项（变体 / 阈值兜底）用点分 id，与契约的 metrics id 区分开。
    private static string ExtraUntestedId(string reason)
    {
        if (string.Equals(reason, BardKpiCalculator.MuseGcdVariantReason, StringComparison.Ordinal))
            return "burst-overlap-gcds.muse-adjustment";
        if (string.Equals(reason, BardKpiCalculator.IdleAlignedFallbackReason, StringComparison.Ordinal))
            return "idle-aligned.threshold";
        return "note";
    }

    private sealed class RootDto
    {
        public int SchemaVersion { get; init; }

        public string FormulaVersion { get; init; } = string.Empty;

        // 公式面哈希：两侧必须相等；掩码不改变 id/direction/unit 三元组，所以它是一次真实比对。
        public string FormulaHash { get; init; } = string.Empty;

        public string Tag { get; init; } = string.Empty;

        // 排班面：本报告读数背后的那份排班与两个容差。参考侧与线上侧比读数前先比这一段。
        public PolicyDto Policy { get; init; } = new();

        public IReadOnlyList<EpisodeDto> Episodes { get; init; } = [];
    }

    /// <summary>
    /// 尺子面（<c>policy</c> 块）：排班指纹与两个容差取自 <see cref="ScheduleFingerprint"/>，
    /// 队伍剖面指纹取自 <see cref="ProfileFingerprint"/>；两个容差单列便于对差。
    /// </summary>
    private sealed class PolicyDto
    {
        public static PolicyDto Production { get; } = new()
        {
            ScheduleHash = ScheduleFingerprint.ProductionDefault,
            ProfileHash = ProfileFingerprint.Default,
            SongCutWeaveLeadMs = BardPolicyParameters.Default.SongCutWeaveLeadMs,
            BurstStepSkipGraceMs = BardPolicyParameters.Default.BurstStepSkipGraceMs,
        };

        public string ScheduleHash { get; init; } = string.Empty;

        public string ProfileHash { get; init; } = string.Empty;

        public long SongCutWeaveLeadMs { get; init; }

        public long BurstStepSkipGraceMs { get; init; }
    }

    private sealed class EpisodeDto
    {
        public string Scenario { get; init; } = string.Empty;

        public string Schedule { get; init; } = string.Empty;

        public long DurationMs { get; init; }

        public long ActiveMs { get; init; }

        public long ForcedIdleMs { get; init; }

        public long InvulnerableMs { get; init; }

        public SamplingDto Sampling { get; init; } = new();

        public IReadOnlyList<MetricDto> Metrics { get; init; } = [];

        public IReadOnlyList<ActionMetricDto> PerAction { get; init; } = [];

        public IReadOnlyList<WindowDto> Windows { get; init; } = [];

        public IReadOnlyList<UntestedDto> Untested { get; init; } = [];

        internal static EpisodeDto From(BardKpiReport report)
        {
            var metrics = new MetricDto[report.Metrics.Count];
            var metricReasons = new HashSet<string>(StringComparer.Ordinal);
            var untested = new List<UntestedDto>(6);
            for (var index = 0; index < report.Metrics.Count; index++)
            {
                var metric = report.Metrics[index];
                metrics[index] = new MetricDto
                {
                    Id = metric.Id,
                    Status = StatusToken(metric.Status),
                    Value = metric.Value,
                    Unit = metric.Unit,
                    Detail = metric.Detail,
                };
                if (metric.Status != BardKpiStatus.Untested)
                    continue;
                metricReasons.Add(metric.Detail);
                untested.Add(new UntestedDto { Id = metric.Id, Reason = metric.Detail });
            }

            // 报告里的未测清单还包含"没有独立指标行"的条目（8 GCD 变体、对齐类兜底门槛）；
            // JSON 也要完整：每条都写 id + reason，而不是只写未测的指标行。
            for (var index = 0; index < report.UntestedReasons.Count; index++)
            {
                var reason = report.UntestedReasons[index];
                if (metricReasons.Contains(reason))
                    continue;
                untested.Add(new UntestedDto { Id = ExtraUntestedId(reason), Reason = reason });
            }

            var perAction = new ActionMetricDto[report.PerAction.Count];
            for (var index = 0; index < report.PerAction.Count; index++)
            {
                var row = report.PerAction[index];
                perAction[index] = new ActionMetricDto
                {
                    Metric = row.Metric,
                    Action = row.Action,
                    Value = row.Value,
                    Unit = row.Unit,
                };
            }

            var windows = new WindowDto[report.Windows.Count];
            for (var index = 0; index < report.Windows.Count; index++)
                windows[index] = WindowDto.From(report.Windows[index]);

            return new EpisodeDto
            {
                Scenario = report.Scenario,
                Schedule = report.Schedule,
                DurationMs = report.DurationMs,
                ActiveMs = report.ActiveMs,
                ForcedIdleMs = report.ForcedIdleMs,
                InvulnerableMs = report.InvulnerableMs,
                Sampling = new SamplingDto
                {
                    ResolutionMs = 100,
                    Frames = report.FrameCount,
                    Truncated = report.Truncated,
                    GapCount = report.GapCount,
                    MaxGapMs = report.MaxGapMs,
                    Approximate = report.Approximate,
                },
                Metrics = metrics,
                PerAction = perAction,
                Windows = windows,
                Untested = untested,
            };
        }
    }

    private sealed class SamplingDto
    {
        public int ResolutionMs { get; init; } = 100;

        public int Frames { get; init; }

        public bool Truncated { get; init; }

        // 发布器整帧跳过时 > 0：间隙次数与最大间隙，用来审计帧覆盖是否连续。
        public int GapCount { get; init; }

        public long MaxGapMs { get; init; }

        public IReadOnlyList<string> Approximate { get; init; } = [];
    }

    private sealed class MetricDto
    {
        public string Id { get; init; } = string.Empty;

        public string Status { get; init; } = string.Empty;

        public double? Value { get; init; }

        public string Unit { get; init; } = string.Empty;

        // 可审计的细节：未测 / 不适用的原因、measured 的分子分母等；计算层已写好，JSON 原样带出。
        public string Detail { get; init; } = string.Empty;
    }

    private sealed class ActionMetricDto
    {
        public string Metric { get; init; } = string.Empty;

        public string Action { get; init; } = string.Empty;

        public double Value { get; init; }

        public string Unit { get; init; } = string.Empty;
    }

    private sealed class WindowDto
    {
        public string Kind { get; init; } = string.Empty;

        public long StartMs { get; init; }

        public long EndMs { get; init; }

        public bool Opening { get; init; }

        public bool Rushed { get; init; }

        public int Gcds { get; init; }

        public int ExpectedGcds { get; init; }

        // 排序字典：动作键按 ordinal 升序，保证 JSON 逐位可复现（Dictionary 的枚举顺序不是契约）。
        public IReadOnlyDictionary<string, int> Actions { get; init; } = new SortedDictionary<string, int>(StringComparer.Ordinal);

        internal static WindowDto From(in BardKpiWindow window)
        {
            var actions = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var pair in window.Actions)
                actions[pair.Key] = pair.Value;
            return new WindowDto
            {
                Kind = window.Kind,
                StartMs = window.StartMs,
                EndMs = window.EndMs,
                Opening = window.Opening,
                Rushed = window.Rushed,
                Gcds = window.Gcds,
                ExpectedGcds = window.ExpectedGcds,
                Actions = actions,
            };
        }
    }

    private sealed class UntestedDto
    {
        public string Id { get; init; } = string.Empty;

        public string Reason { get; init; } = string.Empty;
    }
}
