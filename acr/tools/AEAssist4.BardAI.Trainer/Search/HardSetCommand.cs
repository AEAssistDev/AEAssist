using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

using AEAssist4.BardAI.Trainer.Analysis;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// `search hard-set`：把一份 `analyze deviation` 报告收成 critic 的 hard set。
///
/// <para>
/// 用法：<c>search hard-set --report=path --generated-on=&lt;date&gt; [--out=path] [--tag=default]
/// [--max-points=8]</c>。默认写到 <c>artifacts/self-play/&lt;tag&gt;/hard-set.json</c>。
/// 它只读报告、不重放，所以秒级完成；G4 的重放发生在 <c>search match --hard-set=…</c>。
/// </para>
/// <para>退出码：0 写出；2 参数错误 / 报告读不动 / schema 不对。</para>
/// </summary>
internal static class HardSetCommand
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>入口（args[0] = "search"，args[1] = "hard-set"）。</summary>
    /// <param name="args">完整命令行。</param>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        try
        {
            var request = Request.Parse(args[2..]);
            var reportPath = RepositoryPath.Resolve(request.ReportPath);
            if (!File.Exists(reportPath))
                throw new InvalidDataException($"deviation report not found: '{request.ReportPath}'.");

            DeviationReport report;
            try
            {
                report = JsonSerializer.Deserialize<DeviationReport>(File.ReadAllText(reportPath), JsonOptions)
                    ?? throw new InvalidDataException($"deviation report '{request.ReportPath}' is empty.");
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException($"deviation report '{request.ReportPath}' is not valid JSON: {exception.Message}");
            }

            // v2 与 v3 的 Points 形状相同，差别只在前缀威力的取值口径；挑硬点只用到
            // "换掉这一格值多少"的排序，所以两版都收，但把版本差异打出来。
            if (!report.Schema.StartsWith("m4-deviation-v", StringComparison.Ordinal))
                throw new InvalidDataException(
                    $"deviation report '{request.ReportPath}' has schema '{report.Schema}', expected m4-deviation-v2 or v3.");

            if (!string.Equals(report.Schema, "m4-deviation-v3", StringComparison.Ordinal))
                Console.WriteLine($"hard-set note: source schema is {report.Schema} (v3 才按 PolicyWindowPotency 读前缀威力).");

            var hardSet = HardSetBuilder.Build(
                report,
                request.ReportPath,
                request.Tag,
                request.GeneratedOn,
                request.MaxPoints);

            var outPath = request.OutPath
                ?? $"artifacts/self-play/{request.Tag}/hard-set.json";
            HardSetStore.Write(outPath, hardSet);

            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"hard-set tag={hardSet.Tag} points={hardSet.Entries.Count} out={RepositoryPath.Display(outPath)}"));
            foreach (var entry in hardSet.Entries)
                Console.WriteLine($"hard-set entry {entry.Describe()}");

            if (hardSet.Entries.Count == 0)
                Console.WriteLine("hard-set note: no deviation above the noise line; G4 will reject every candidate until a harder report is produced.");

            return 0;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }
    }

    private sealed record Request(
        string ReportPath,
        string GeneratedOn,
        string? OutPath,
        string Tag,
        int MaxPoints)
    {
        public static Request Parse(string[] args)
        {
            string? report = null;
            string? generatedOn = null;
            string? output = null;
            var tag = "default";
            var maxPoints = HardSetBuilder.DefaultMaxPoints;

            foreach (var arg in args)
            {
                if (TryValue(arg, "--report", out var reportValue))
                    report = reportValue;
                else if (TryValue(arg, "--generated-on", out var generatedValue))
                    generatedOn = generatedValue;
                else if (TryValue(arg, "--out", out var outValue))
                    output = outValue;
                else if (TryValue(arg, "--tag", out var tagValue))
                    tag = tagValue;
                else if (TryValue(arg, "--max-points", out var pointsValue))
                    maxPoints = int.TryParse(pointsValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                        ? parsed
                        : throw new ArgumentException($"--max-points expects an integer (got '{pointsValue}').");
                else
                    throw new ArgumentException($"unknown option '{arg}' for 'search hard-set'.");
            }

            if (string.IsNullOrWhiteSpace(report))
                throw new ArgumentException("--report=<deviation json> is required.");
            if (string.IsNullOrWhiteSpace(generatedOn))
                throw new ArgumentException("--generated-on=yyyy-MM-dd is required (the tool never reads the wall clock).");

            return new Request(report, generatedOn, output, tag, maxPoints);
        }

        private static bool TryValue(string arg, string name, out string value)
        {
            var prefix = name + "=";
            if (!arg.StartsWith(prefix, StringComparison.Ordinal))
            {
                value = string.Empty;
                return false;
            }

            value = arg[prefix.Length..].Trim();
            if (value.Length == 0)
                throw new ArgumentException($"{name} expects a value.");
            return true;
        }
    }
}
