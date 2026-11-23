using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.Simulation;

using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `facts-export`：构建期从世界的动作表导出 `brd-facts-v1` JSON。只读，不建世界、不进评估路径。
/// 表还没换：`BardDefaults` 仍是手写源，导出物只用于 `Facts.g.cs` 与逐字段对账。
/// </summary>
public static class FactsExportCommand
{
    private const string DefaultOutput = "artifacts/codegen/facts.json";
    private const string Schema = "brd-facts-v1";
    private const int Version = 1;
    private const string GameVersion = "7.5";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static string FieldOf(SimulatedGaugeFieldId field) => field switch
    {
        SimulatedGaugeFieldId.None => "none",
        SimulatedGaugeFieldId.ActiveSong => "active-song",
        SimulatedGaugeFieldId.SoulVoice => "soul-voice",
        SimulatedGaugeFieldId.Repertoire => "repertoire",
        SimulatedGaugeFieldId.SongRemainingMs => "song-remaining-ms",
        SimulatedGaugeFieldId.CodaCount => "coda-count",
        _ => "none",
    };

    private static string ProcOf(SimulatedProcKind proc) => proc switch
    {
        SimulatedProcKind.HawksEye => "hawks-eye",
        _ => "none",
    };

    public static int Run(string[] args)
    {
        var output = RepositoryPath.Resolve(DefaultOutput);
        var verify = false;
        for (var index = 0; index < args.Length; index++)
        {
            if (args[index] == "--verify")
            {
                verify = true;
                continue;
            }

            if (args[index].StartsWith("--out=", StringComparison.Ordinal))
            {
                output = RepositoryPath.Resolve(args[index]["--out=".Length..]);
                continue;
            }

            Console.Error.WriteLine($"unknown 'facts-export' option '{args[index]}'.");
            return 2;
        }

        var document = Build();
        var json = JsonSerializer.Serialize(document, JsonOptions);
        if (verify)
        {
            if (!File.Exists(output))
            {
                Console.Error.WriteLine($"facts file not found: {output}");
                return 1;
            }

            var existing = File.ReadAllText(output);
            if (!string.Equals(existing, json, StringComparison.Ordinal))
            {
                Console.Error.WriteLine($"facts file differs from the exported table: {output}");
                return 1;
            }

            Console.WriteLine($"facts-export verify: {output} matches ({document.FactsHash})");
            return 0;
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(output));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(output, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        Console.WriteLine($"facts-export: {output} actions={document.Actions.Length} statuses={document.Statuses.Length} hash={document.FactsHash}");
        return 0;
    }

    private static FactsDocument Build()
    {
        var actions = BardActionTable.BardDefaults.Select(ToAction).ToArray();
        var statuses = BuildStatuses(actions);
        // gauge 的每个数都读 `BardGaugeFacts`——那是量谱模型自己也在读的那一份。
        // 这里若自己抄一串字面量、模型里另有一串，就会出现"改 gauge 会改 DoT 窗口，却不会改 factsHash"
        // 这条缺口：导出器根本不知道世界用的是哪个数。所以两处同源，并且下面进哈希。
        var gauge = new FactsGauge(
            BardGaugeFacts.SongDurationMs,
            BardGaugeFacts.SongCycleMs,
            BardGaugeFacts.DotTickMs,
            BardGaugeFacts.DotDurationMs,
            BardGaugeFacts.MaxSoulVoice,
            new SortedDictionary<string, int>(StringComparer.Ordinal)
            {
                ["magesBallad"] = BardGaugeFacts.MaxRepertoireFor(BardSong.MagesBallad),
                ["armysPaeon"] = BardGaugeFacts.MaxRepertoireFor(BardSong.ArmysPaeon),
                ["wanderersMinuet"] = BardGaugeFacts.MaxRepertoireFor(BardSong.WanderersMinuet),
            },
            // 长期频率就是成功率本身：世界按独立伯努利裁决，不走 4/5 网格。
            // 仍从 `ProcPermille` 折回比例，不另写一遍 0.8——两个数必须同源。
            BardGaugeFacts.ProcPermille / 1_000d)
        {
            SongProcIntervalMs = BardGaugeFacts.SongProcIntervalMs,
            ProcCycleLength = BardGaugeFacts.ProcCycleLength,
            ProcSuccessesPerCycle = BardGaugeFacts.ProcSuccessesPerCycle,
            SoulVoicePerRepertoire = BardGaugeFacts.SoulVoicePerRepertoire,
            MuseDurationMs = BardGaugeFacts.MuseDurationMs,
            MuseMaxStacks = BardGaugeFacts.MuseMaxStacks,
            MuseSpeedPercentByStack = [.. BardGaugeFacts.MuseSpeedPercentByStack],
            EthosDurationMs = BardGaugeFacts.EthosDurationMs,
            BalladRecastGroup = BardGaugeFacts.HeartbreakRecastGroup,
            BalladRecastReductionMs = BardGaugeFacts.BalladRecastReductionMs,
        };
        // gauge 进哈希：这几个数直接决定世界的量谱演化，哈希里看不见它们时，
        // 一份"gauge 改了但 actions/statuses 没改"的 facts 会带着旧哈希发布出去，
        // 装载方据此认为产物没变。
        var payload = new FactsPayload(actions, statuses, gauge);
        var canonical = JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonOptions) { WriteIndented = false });
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
        return new FactsDocument(
            Schema,
            Version,
            GameVersion,
            hash,
            actions,
            statuses,
            gauge,
            [
                new FactsEvidence("actions", "code", "BardActionTable.BardDefaults", actions.Length),
                new FactsEvidence("gauge", "code", "BardGaugeFacts", 1),
            ]);
    }

    private static FactsAction ToAction(SimulatedActionSpec spec) => new(
        spec.ActionId,
        spec.CanonicalId,
        KeyOf(spec.ActionId),
        KindOf(spec.Kind),
        spec.Potency,
        spec.RecastMs,
        spec.Charges,
        spec.RangeYalms,
        spec.ResourceCost,
        spec.ReplacementInto,
        spec.ReplacementMinLevel,
        spec.CastMs,
        spec.AnimationLockMs,
        spec.RecastGroup ?? -1,
        spec.Level,
        spec.Preconditions?.Select(ToCondition).ToArray() ?? [],
        spec.AppliedStatuses?.Select(ToAppliedStatus).ToArray() ?? [],
        spec.GaugeEffects?.Select(ToGaugeEffect).ToArray() ?? [],
        spec.ConsumedStatuses?.ToArray() ?? [],
        spec.ConsumeOnlyFirstAvailableStatus);

    private static string KeyOf(uint actionId) =>
        BardActionTable.TryGetBardActionKey(actionId, out var key) ? key : $"action-{actionId}";

    private static string KindOf(SimulatedActionKind kind) => kind switch
    {
        SimulatedActionKind.Gcd => "gcd",
        SimulatedActionKind.Ogcd => "ogcd",
        SimulatedActionKind.Item => "item",
        SimulatedActionKind.Potion => "potion",
        _ => "gcd",
    };

    private static FactsCondition ToCondition(SimulatedActionCondition condition) => new(
        condition.Kind switch
        {
            SimulatedConditionKind.OwnsStatus => "owns-status",
            SimulatedConditionKind.OwnsAnyStatus => "owns-any-status",
            SimulatedConditionKind.OwnsStatusWithStacks => "owns-status-with-stacks",
            SimulatedConditionKind.GaugeAtLeast => "gauge-at-least",
            SimulatedConditionKind.GaugeEquals => "gauge-equals",
            SimulatedConditionKind.GaugeNotEquals => "gauge-not-equals",
            _ => "owns-status",
        },
        condition.StatusId,
        FieldOf(condition.Field.Id),
        condition.Value);

    private static FactsAppliedStatus ToAppliedStatus(SimulatedAppliedStatus status) => new(
        status.StatusId,
        status.DurationMs,
        status.Stacks,
        status.CanDispel,
        status.Potency,
        status.TickIntervalMs,
        status.ProcPermille,
        status.Side == SimulatedStatusSide.Self ? "self" : "target",
        FieldOf(status.StacksFromGauge.Id),
        status.RefreshOnly,
        ProcOf(status.Proc),
        status.Condition is { } condition ? ToCondition(condition) : null);

    private static FactsGaugeEffect ToGaugeEffect(SimulatedGaugeEffect effect) => new(
        effect.Kind switch
        {
            SimulatedGaugeEffectKind.Set => "set",
            SimulatedGaugeEffectKind.Add => "add",
            SimulatedGaugeEffectKind.ClearCodas => "clear-codas",
            _ => "set",
        },
        effect.Field.Id == SimulatedGaugeFieldId.None ? "none" : FieldOf(effect.Field.Id),
        effect.Value,
        effect.Delta,
        effect.DurationMs,
        effect.Condition is { } condition ? ToCondition(condition) : null);

    private static FactsStatus[] BuildStatuses(IReadOnlyList<FactsAction> actions)
    {
        var byId = new SortedDictionary<uint, FactsStatus>();
        foreach (var action in actions)
        {
            foreach (var applied in action.AppliedStatuses)
            {
                if (byId.ContainsKey(applied.StatusId))
                    continue;
                var key = applied.StatusId switch
                {
                    1200 => "caustic-bite",
                    1201 => "stormbite",
                    124 => "venomous-bite",
                    129 => "windbite",
                    3861 => "hawks-eye",
                    128 => "barrage",
                    2692 => "blast-ready",
                    3862 => "resonant-ready",
                    3863 => "radiant-encore-ready",
                    _ => $"status-{applied.StatusId}",
                };
                byId[applied.StatusId] = new FactsStatus(
                    applied.StatusId,
                    key,
                    applied.DurationMs,
                    applied.PotencyPerTick,
                    applied.TickIntervalMs);
            }
        }

        return byId.Values.ToArray();
    }
}
/// <summary>导出的 facts 整份文档：头信息 + 动作 / 状态 / gauge / 证据四段。</summary>
public sealed record FactsDocument(
    string Schema,
    int Version,
    string GameVersion,
    string FactsHash,
    FactsAction[] Actions,
    FactsStatus[] Statuses,
    FactsGauge Gauge,
    FactsEvidence[] Evidence);
/// <summary>被哈希的那一段（动作 + 状态 + gauge），不含头信息与证据。</summary>
public sealed record FactsPayload(FactsAction[] Actions, FactsStatus[] Statuses, FactsGauge Gauge);
/// <summary>一个动作的 facts：威力、复唱、使用条件、施加的状态与量谱效果。</summary>
public sealed record FactsAction(
    uint Id,
    uint CanonicalId,
    string Key,
    string Kind,
    float Potency,
    float RecastMs,
    int Charges,
    float RangeYalms,
    uint ResourceCost,
    uint ReplacementInto,
    int ReplacementMinLevel,
    long CastMs,
    float AnimationLockMs,
    int RecastGroup,
    int Level,
    FactsCondition[] Preconditions,
    FactsAppliedStatus[] AppliedStatuses,
    FactsGaugeEffect[] GaugeEffects,
    uint[] ConsumedStatuses,
    bool ConsumeOnlyFirstAvailableStatus = false);
/// <summary>一个状态的 facts：时长、每跳威力、跳间隔。</summary>
public sealed record FactsStatus(uint Id, string Key, long DurationMs, float PotencyPerTick, long TickIntervalMs);
/// <summary>一条使用条件：动作能否打取决于哪个状态或字段、与阈值怎么比。</summary>
public sealed record FactsCondition(string Kind, uint StatusId, string Field, int Value);
/// <summary>动作施加的一个状态：时长、层数、proc 率，以及它自己的附加条件。</summary>
public sealed record FactsAppliedStatus(
    uint StatusId,
    long DurationMs,
    int Stacks,
    bool CanDispel,
    float PotencyPerTick,
    long TickIntervalMs,
    int ProcPermille,
    string Side,
    string StacksFromGauge,
    bool RefreshOnly,
    string Proc,
    FactsCondition? Condition);
/// <summary>动作对量谱的一次改动：哪个字段、加多少、持续多久。</summary>
public sealed record FactsGaugeEffect(
    string Kind,
    string Field,
    int Value,
    int Delta,
    long DurationMs,
    FactsCondition? Condition);
/// <summary>诗人量谱的 facts：歌长与周期、DoT 节拍、灵魂之声与诗心上限。</summary>
public sealed record FactsGauge(
    long SongDurationMs,
    long SongCycleMs,
    long DotTickMs,
    long DotDurationMs,
    int SoulVoiceMax,
    SortedDictionary<string, int> RepertoireMax,
    double SongProcPerTick)
{
    /// <summary>
    /// 战歌自身的判定节拍（诗心多久判一次）。具名 init、默认 -1 = "这份 facts 没写"。
    ///
    /// <para>
    /// 为什么用 <c>-1</c> 而不是 <c>0</c> 当"没写"：0 是一个能被消费方当成"每个瞬间都判"的值，
    /// 那会让一份缺字段的 facts 静默变成一台疯狂给诗心的机器。负值在物理上不可能，只能表示缺。
    /// </para>
    /// </summary>
    public long SongProcIntervalMs { get; init; } = -1;

    /// <summary>
    /// 诗心判定的确定性节拍长度（每几拍一轮）。默认 -1 = 没写。
    ///
    /// <para>
    /// <b>这是网格，不是概率。</b> 世界从不掷骰：每 <see cref="ProcCycleLength"/> 拍里前
    /// <see cref="ProcSuccessesPerCycle"/> 拍给诗心。把这两个数与 <c>SongProcPerTick</c>（0.8）
    /// 一起发布，是因为那个 0.8 只是这条网格的长期频率——消费方选哪个取决于它要"这一次给不给"
    /// 还是"平均给多少"。两者必须同源，否则两边读数永远对不上。
    /// </para>
    /// </summary>
    public int ProcCycleLength { get; init; } = -1;

    /// <summary>上面那轮网格里给诗心的拍数。默认 -1 = 没写。</summary>
    public int ProcSuccessesPerCycle { get; init; } = -1;

    /// <summary>灵魂之声：每获得一次诗心加多少。默认 -1 = 没写。</summary>
    public int SoulVoicePerRepertoire { get; init; } = -1;

    /// <summary>军神的加护（Army's Muse）持续时长。默认 -1 = 没写。</summary>
    public long MuseDurationMs { get; init; } = -1;

    /// <summary>军神的加护层数上限。默认 -1 = 没写。</summary>
    public int MuseMaxStacks { get; init; } = -1;

    /// <summary>
    /// 军神的加护速度曲线：层数 → 加速百分数（1/2/4/12），下标 0 = 1 层。
    /// 空 = 没写。出处是官方 Job Guide 7.5。
    ///
    /// <para>
    /// 用整数百分数而不是比例，是因为 <c>0.01f</c> 序列化成 JSON 会是 <c>0.009999999776482582</c>：
    /// 一份"1%"的事实读出来是噪声，审计的人分不清它有没有被改过。百分数精确、逐位可比。
    /// </para>
    /// </summary>
    public int[] MuseSpeedPercentByStack { get; init; } = [];

    /// <summary>军神的遗志（Army's Ethos）持续时长：只存层数、不给速度。默认 -1 = 没写。</summary>
    public long EthosDurationMs { get; init; } = -1;

    /// <summary>贤者歌的诗心把哪个复唱组提前（碎心箭组）。默认 -1 = 没写。</summary>
    public int BalladRecastGroup { get; init; } = -1;

    /// <summary>上面那条提前多少毫秒。默认 -1 = 没写。</summary>
    public long BalladRecastReductionMs { get; init; } = -1;
}
/// <summary>一条证据：facts 里的某个数从哪来、由多少样本得到。</summary>
public sealed record FactsEvidence(string Area, string Kind, string Reference, int Samples);

