using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `facts-export`：构建期从世界的动作表导出 `brd-facts-v1` JSON。只读，不建世界、不进评估路径。
/// 这一轮不换表：`BardDefaults` 仍是手写源，导出物只用于 `Facts.g.cs` 与逐字段对账。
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
        var output = DefaultOutput;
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
                output = args[index]["--out=".Length..];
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
        var actions = SimulatedActionSpecs.BardDefaults.Select(ToAction).ToArray();
        var statuses = BuildStatuses(actions);
        var gauge = new FactsGauge(
            45_000,
            120_000,
            3_000,
            45_000,
            100,
            new SortedDictionary<string, int>(StringComparer.Ordinal)
            {
                ["magesBallad"] = 0,
                ["armysPaeon"] = 4,
                ["wanderersMinuet"] = 3,
            },
            0.8);
        // B5b：gauge **有**消费方——世界经 `BardJobFacts.DotDurationMs = GeneratedFacts.DotDurationMs`
        // 读它（E1 演练：改 gauge 会改 DoT 窗口，但不会改 factsHash）。本版契约仍明确 gauge 不参与哈希/
        // 校验；这条是已知缺口（哈希覆盖 statuses 却看不见真正改世界的字段），不是「没有消费方」。
        var payload = new FactsPayload(actions, statuses);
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
            [new FactsEvidence("actions", "code", "SimulatedActionSpecs.BardDefaults", actions.Length)]);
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
        spec.ConsumedStatuses?.ToArray() ?? []);

    private static string KeyOf(uint actionId) =>
        SimulatedActionSpecs.TryGetBardActionKey(actionId, out var key) ? key : $"action-{actionId}";

    private static string KindOf(SimulatedActionKind kind) => kind switch
    {
        SimulatedActionKind.Gcd => "gcd",
        SimulatedActionKind.Ogcd => "ogcd",
        SimulatedActionKind.Item => "item",
        SimulatedActionKind.Potion => "potion",
        _ => "gcd",
    };

    private static FactsCondition ToCondition(SimulatedSkillCondition condition) => new(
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
        status.EveryNthUse,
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

public sealed record FactsDocument(
    string Schema,
    int Version,
    string GameVersion,
    string FactsHash,
    FactsAction[] Actions,
    FactsStatus[] Statuses,
    FactsGauge Gauge,
    FactsEvidence[] Evidence);

public sealed record FactsPayload(FactsAction[] Actions, FactsStatus[] Statuses);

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
    uint[] ConsumedStatuses);

public sealed record FactsStatus(uint Id, string Key, long DurationMs, float PotencyPerTick, long TickIntervalMs);

public sealed record FactsCondition(string Kind, uint StatusId, string Field, int Value);

public sealed record FactsAppliedStatus(
    uint StatusId,
    long DurationMs,
    int Stacks,
    bool CanDispel,
    float PotencyPerTick,
    long TickIntervalMs,
    int EveryNthUse,
    string Side,
    string StacksFromGauge,
    bool RefreshOnly,
    string Proc,
    FactsCondition? Condition);

public sealed record FactsGaugeEffect(
    string Kind,
    string Field,
    int Value,
    int Delta,
    long DurationMs,
    FactsCondition? Condition);

public sealed record FactsGauge(
    long SongDurationMs,
    long SongCycleMs,
    long DotTickMs,
    long DotDurationMs,
    int SoulVoiceMax,
    SortedDictionary<string, int> RepertoireMax,
    double SongProcPerTick);

public sealed record FactsEvidence(string Area, string Kind, string Reference, int Samples);
