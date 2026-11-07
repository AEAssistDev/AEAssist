using System.Globalization;
using System.Text;
using System.Text.Json;
using AEAssist4.CombatRoutine.DataPipeline.Facts;

namespace AEAssist4.CombatRoutine.DataPipeline.Reference;

/// <summary>
/// `data reference`：把一份 `reference-sequences.jsonl` 冻结成 `manifest.json`（参见
/// <see cref="ReferenceManifest"/> 说明为什么要它）。
///
/// <para>
/// 零网络、零凭据、只读序列文件与 facts.json。它不替 Trainer 的 `eval kpi-reference` 算 KPI：
/// 那份读的是 v2 事件缓存（要 skill 表口径的 buff / DoT 段），这边只有归一后的动作序列。
/// 两者是不同的问题，产出也不同文件。
/// </para>
/// <para>
/// 退出码：0 = 写出了清单；1 = 序列集为空或低于 `--min-parses`；2 = 参数 / 数据形状错误。
/// </para>
/// </summary>
public static class ReferenceManifestCommand
{
    /// <summary>`--corpus` 的默认值：与 `data ingest` 同一个数据根。</summary>
    public const string DefaultCorpus = "artifacts/fflogs";

    /// <summary>`--set` 的默认值：主参考集。</summary>
    public const string DefaultSet = "reference";

    /// <summary>`--facts` 的默认值：分类所用的动作表源文件。</summary>
    public const string DefaultFactsPath = FactsActionTable.DefaultPath;

    /// <summary>`--min-parses` 的默认值：少于它就当参考集不完整（默认 1 = 不设下限）。</summary>
    public const int DefaultMinParses = 1;

    /// <summary>`Program.Main` 只剥掉 `data reference` 两个词。</summary>
    public static int Run(string[] args)
    {
        var corpus = DefaultCorpus;
        var set = DefaultSet;
        var factsPath = DefaultFactsPath;
        var minParses = DefaultMinParses;
        string? sequencePathOverride = null;
        string? manifestPathOverride = null;

        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            if (DataCli.TryValue(argument, "--corpus", args, ref index, out var corpusValue))
            {
                corpus = corpusValue;
                continue;
            }

            if (DataCli.TryValue(argument, "--set", args, ref index, out var setValue))
            {
                set = setValue;
                continue;
            }

            if (DataCli.TryValue(argument, "--facts", args, ref index, out var factsValue))
            {
                factsPath = factsValue;
                continue;
            }

            if (DataCli.TryValue(argument, "--sequences", args, ref index, out var sequencesValue))
            {
                sequencePathOverride = sequencesValue;
                continue;
            }

            if (DataCli.TryValue(argument, "--out", args, ref index, out var outValue))
            {
                manifestPathOverride = outValue;
                continue;
            }

            if (DataCli.TryValue(argument, "--min-parses", args, ref index, out var minValue))
            {
                if (!int.TryParse(minValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out minParses)
                    || minParses < 1)
                {
                    return DataCli.Fail("--min-parses needs a positive integer.");
                }

                continue;
            }

            return DataCli.Fail($"unknown 'data reference' option '{argument}'.");
        }

        if (string.IsNullOrWhiteSpace(set))
            return DataCli.Fail("--set needs a name.");

        var sequencePath = sequencePathOverride ?? Path.Combine(corpus, set, "reference-sequences.jsonl");
        var manifestPath = manifestPathOverride ?? Path.Combine(corpus, set, "manifest.json");

        FactsActionTable table;
        try
        {
            table = FactsActionTable.Load(factsPath);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            return DataCli.Fail($"could not read facts table: {exception.Message}");
        }

        IReadOnlyList<ReferenceSequenceRow> rows;
        try
        {
            rows = ReferenceSequenceReader.Read(sequencePath);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            return DataCli.Fail(exception.Message);
        }

        if (rows.Count == 0)
        {
            Console.Error.WriteLine($"{sequencePath}: no parse rows, nothing to freeze.");
            return 1;
        }

        if (rows.Count < minParses)
        {
            Console.Error.WriteLine(
                $"{sequencePath}: parses={rows.Count} is below --min-parses={minParses}.");
            return 1;
        }

        ReferenceManifest manifest;
        try
        {
            manifest = ReferenceManifestBuilder.Build(set, factsPath, table, rows);
        }
        catch (InvalidDataException exception)
        {
            return DataCli.Fail(exception.Message);
        }

        try
        {
            Write(manifestPath, manifest);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return DataCli.Fail($"could not write {manifestPath}: {exception.Message}");
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"reference: set={set} parses={manifest.Parses} actions={manifest.Actions} "
            + $"gcd={manifest.GcdActions} ogcd={manifest.OgcdActions} item={manifest.ItemActions} "
            + $"unknown={manifest.UnknownActions} mapped={manifest.MappedActions} deaths={manifest.Deaths}"));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"actionTableHash={ShortHash(manifest.ActionTableHash)} factsHash={ShortHash(manifest.FactsHash)}"));
        Console.WriteLine($"manifest: {manifestPath}");
        return 0;
    }

    /// <summary>写清单：缩进 JSON、UTF-8 无 BOM（与 `data facts` 的报告同口径）。</summary>
    public static void Write(string path, ReferenceManifest manifest)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(manifest);

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var json = JsonSerializer.Serialize(manifest, ManifestJsonOptions);
        File.WriteAllText(fullPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private static string ShortHash(string hash) =>
        hash.Length <= 12 ? hash : hash[..12];
}
