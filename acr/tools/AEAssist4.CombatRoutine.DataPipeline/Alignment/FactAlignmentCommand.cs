using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using AEAssist4.CombatRoutine.DataPipeline.Facts;

namespace AEAssist4.CombatRoutine.DataPipeline.Alignment;

/// <summary>
/// `data align`：对参考集的 parse 读数 GCD 间隔、倍率、DoT 宽限与 3 s 全局相位，写 `facts-readings.json`。
/// 只读 v2 缓存与参考序列；零网络、零凭据；`--generated-on` 必填（不读墙钟）。
/// </summary>
public static class FactAlignmentCommand
{
    private const string SchemaName = "brd-facts-alignment-v1";
    private const string DefaultCorpus = "artifacts/fflogs";
    private const string DefaultReport = "artifacts/reports/facts-alignment/facts-readings.json";
    private const string DefaultSets = "reference,reference-101,reference-102";
    private const long DefaultGraceMs = 1_900;

    /// <summary>参数在 `align` 之后。返回 0 写出报告；1 无可读 parse；2 参数或输入错误。</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var corpus = DefaultCorpus;
        var reportPath = DefaultReport;
        var setsText = DefaultSets;
        var grace = DefaultGraceMs;
        string? generatedOn = null;

        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            if (DataCli.TryValue(argument, "--corpus", args, ref index, out var value))
            {
                corpus = value;
            }
            else if (DataCli.TryValue(argument, "--report", args, ref index, out value))
            {
                reportPath = value;
            }
            else if (DataCli.TryValue(argument, "--sets", args, ref index, out value))
            {
                setsText = value;
            }
            else if (DataCli.TryValue(argument, "--generated-on", args, ref index, out value))
            {
                generatedOn = value;
            }
            else if (DataCli.TryValue(argument, "--grace-ms", args, ref index, out value))
            {
                if (!long.TryParse(value, out grace) || grace <= 0)
                    return DataCli.Fail("--grace-ms needs a positive integer (ms).");
            }
            else
            {
                return DataCli.Fail($"unknown 'data align' option '{argument}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(generatedOn))
            return DataCli.Fail("data align needs --generated-on=YYYY-MM-DD (the wall clock is never read).");
        if (!Directory.Exists(corpus))
            return DataCli.Fail($"corpus directory not found: {corpus}");

        var sets = setsText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (sets.Length == 0)
            return DataCli.Fail("--sets needs at least one reference set name.");

        // 单遍扫描并解析全部 meta.json（同时取得起止时间与目录），消除原先 3 遍重复解析。
        Dictionary<(string Report, int Fight), FactsDotClockCommand.MetaEntry> metaByKey;
        try
        {
            metaByKey = IndexMeta(corpus);
        }
        catch (Exception exception) when (exception is InvalidDataException or JsonException or IOException)
        {
            return DataCli.Fail(exception.Message);
        }

        var jobs = new List<ParseLoadJob>();
        var missing = new List<MissingParse>();
        var gcdIds = new HashSet<uint>();
        var seen = new HashSet<(string Report, int Fight, int Actor)>();
        var duplicates = 0;
        foreach (var set in sets)
        {
            var sequencePath = Path.Combine(corpus, set, "reference-sequences.jsonl");
            if (!File.Exists(sequencePath))
                return DataCli.Fail($"reference sequence file not found: {sequencePath}");

            foreach (var line in File.ReadLines(sequencePath))
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                try
                {
                    using var document = JsonDocument.Parse(line);
                    var root = document.RootElement;
                    var reportCode = root.GetProperty("reportId").GetString() ?? string.Empty;
                    var fight = root.GetProperty("fightId").GetInt32();
                    var actor = root.GetProperty("bardActorId").GetInt32();
                    CollectGcdIds(root, gcdIds);

                    if (!seen.Add((reportCode, fight, actor)))
                    {
                        duplicates++;
                        continue;
                    }

                    if (!metaByKey.TryGetValue((reportCode, fight), out var meta))
                    {
                        missing.Add(new MissingParse(set, reportCode, fight, "no v2 cache with meta.json + events.jsonl + actors.json"));
                        continue;
                    }

                    jobs.Add(new ParseLoadJob(
                        sequencePath,
                        reportCode,
                        fight,
                        meta.StartTime,
                        meta.EndTime,
                        actor,
                        Path.Combine(meta.Directory, "events.jsonl")));
                }
                catch (Exception exception) when (exception is JsonException or InvalidDataException or KeyNotFoundException or InvalidOperationException or IOException)
                {
                    return DataCli.Fail($"could not read {sequencePath}: {exception.Message}");
                }
            }
        }

        // 预分配结果数组 + 按 parse 索引流式 Parallel.For 读取 events.jsonl + 主线程按序检查错误并合并。
        var loaded = new (AlignmentParse? Parse, string? Error)[jobs.Count];
        if (jobs.Count > 0)
        {
            Parallel.For(
                0,
                jobs.Count,
                new ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, jobs.Count) },
                i =>
                {
                    var job = jobs[i];
                    try
                    {
                        var events = AlignmentEventReader.Read(File.ReadLines(job.EventsPath));
                        loaded[i] = (new AlignmentParse(job.ReportCode, job.FightId, job.StartTime, job.EndTime, job.ActorId, events), null);
                    }
                    catch (Exception exception) when (exception is JsonException or InvalidDataException or KeyNotFoundException or InvalidOperationException or IOException)
                    {
                        loaded[i] = (null, $"could not read {job.SequencePath}: {exception.Message}");
                    }
                });
        }

        var parses = new List<AlignmentParse>(jobs.Count);
        for (var i = 0; i < loaded.Length; i++)
        {
            if (loaded[i].Error is { } error)
                return DataCli.Fail(error);
            parses.Add(loaded[i].Parse!);
        }

        if (parses.Count == 0)
        {
            Console.Error.WriteLine("data align: no readable parse in the reference sets.");
            return 1;
        }

        var readings = new List<FactReading>
        {
            GcdIntervalReading.Read(parses, gcdIds),
        };
        readings.AddRange(MultiplierReading.ToReadings(MultiplierReading.Probe(parses)));
        readings.Add(DotGraceReading.ToReading(DotGraceReading.Probe(parses), grace));
        readings.AddRange(TickPhaseReading.ToReadings(TickPhaseReading.Probe(parses)));

        var report = new FactAlignmentReport(
            SchemaName,
            generatedOn,
            corpus,
            sets,
            parses.Count,
            duplicates,
            missing,
            grace,
            readings,
            $"参考集 {string.Join('|', sets)}；去重后 parse {parses.Count}（重复行 {duplicates}，缺缓存 {missing.Count}）；" +
            $"GCD 集 = 参考序列 kind=gcd 的动作 id 并集（{gcdIds.Count} 个）；DoT 宽限设定 {grace} ms（由调用方传入，" +
            "是对 FFLogs 参考序列 DoT 续期相位的读数设定（外部语料口径），与模拟世界的状态落地时序无关；该设定值自身的判定由 LearnedFactAlignmentTests 覆盖）。");

        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        var fullPath = Path.GetFullPath(reportPath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(fullPath, JsonSerializer.Serialize(report, options), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        foreach (var reading in readings)
        {
            Console.WriteLine(
                $"{reading.Id} verdict={reading.Verdict} samples={reading.Samples} "
                + $"set={AlignmentStats.Format(reading.SetValue)} deviation={AlignmentStats.Format(reading.Deviation)}");
        }

        Console.WriteLine($"report: {fullPath}");
        return 0;
    }

    private static void CollectGcdIds(JsonElement root, HashSet<uint> gcdIds)
    {
        if (!root.TryGetProperty("actions", out var actions) || actions.ValueKind != JsonValueKind.Array)
            return;
        foreach (var action in actions.EnumerateArray())
        {
            if (action.TryGetProperty("kind", out var kind)
                && kind.ValueKind == JsonValueKind.String
                && kind.GetString() == "gcd"
                && action.TryGetProperty("id", out var id)
                && id.TryGetUInt32(out var actionId))
            {
                gcdIds.Add(actionId);
            }
        }
    }

    private static Dictionary<(string Report, int Fight), FactsDotClockCommand.MetaEntry> IndexMeta(string corpus)
    {
        var entries = FactsDotClockCommand.DiscoverMetaEntries(corpus, null);
        var index = new Dictionary<(string Report, int Fight), FactsDotClockCommand.MetaEntry>(entries.Count);
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            index[(entry.ReportCode, entry.FightId)] = entry;
        }

        return index;
    }

    private readonly record struct ParseLoadJob(
        string SequencePath,
        string ReportCode,
        int FightId,
        long StartTime,
        long EndTime,
        int ActorId,
        string EventsPath);
}
