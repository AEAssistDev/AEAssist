using System.Globalization;
using System.Text.Json;
using AEAssist4.CombatRoutine.DataPipeline.Top20;

namespace AEAssist4.CombatRoutine.DataPipeline.Scoring;

/// <summary>
/// `data score`：读冻结清单 + 两侧逐份结果，算等权 ratio of means 与聚类配对 bootstrap，
/// 判 damage 下界、KPI 方向界与优效多重校正，落 `brd-top20-score-v1`。
/// 只读本地文件：不联网、不读凭据、不读模型权重、不重算伤害。
/// </summary>
public static class Top20ScoreCommand
{
    private const string DefaultManifest = "artifacts/reports/data/top20-audit.json";
    private const string DefaultOut = "artifacts/reports/data/top20-score.json";

    /// <summary>参数在 `score` 之后。</summary>
    public static int Run(string[] args)
    {
        var manifestPath = DefaultManifest;
        var resultsPath = (string?)null;
        var outPath = DefaultOut;
        string? generatedOn = null;
        string? modelErrorPath = null;
        string? kpisPath = null;
        var partyWeight = 0d;
        var settings = new Top20ScoreSettings();

        for (var argumentIndex = 0; argumentIndex < args.Length; argumentIndex++)
        {
            var argument = args[argumentIndex];
            if (TryValue(argument, "--manifest", args, ref argumentIndex, out var manifestValue))
            {
                manifestPath = manifestValue;
                continue;
            }

            if (TryValue(argument, "--results", args, ref argumentIndex, out var resultsValue))
            {
                resultsPath = resultsValue;
                continue;
            }

            if (TryValue(argument, "--out", args, ref argumentIndex, out var outValue))
            {
                outPath = outValue;
                continue;
            }

            if (TryValue(argument, "--generated-on", args, ref argumentIndex, out var generatedValue))
            {
                generatedOn = generatedValue;
                continue;
            }

            if (TryValue(argument, "--model-error", args, ref argumentIndex, out var modelErrorValue))
            {
                modelErrorPath = modelErrorValue;
                continue;
            }

            if (TryValue(argument, "--kpis", args, ref argumentIndex, out var kpisValue))
            {
                kpisPath = kpisValue;
                continue;
            }

            if (TryValue(argument, "--party-weight", args, ref argumentIndex, out var weightValue))
            {
                if (!double.TryParse(weightValue, NumberStyles.Float, CultureInfo.InvariantCulture, out partyWeight) || !double.IsFinite(partyWeight))
                {
                    Console.Error.WriteLine("--party-weight must be a finite number.");
                    return 2;
                }

                continue;
            }

            if (TryValue(argument, "--repetitions", args, ref argumentIndex, out var repetitionsValue))
            {
                if (!int.TryParse(repetitionsValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var repetitions) || repetitions < 100)
                {
                    Console.Error.WriteLine("--repetitions must be an integer >= 100.");
                    return 2;
                }

                settings = settings with { Repetitions = repetitions };
                continue;
            }

            if (TryValue(argument, "--seed", args, ref argumentIndex, out var seedValue))
            {
                if (!int.TryParse(seedValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seed))
                {
                    Console.Error.WriteLine("--seed must be an integer.");
                    return 2;
                }

                settings = settings with { BootstrapSeed = seed };
                continue;
            }

            if (TryValue(argument, "--gate", args, ref argumentIndex, out var gateValue))
            {
                if (!double.TryParse(gateValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var gate) || !(gate > 0))
                {
                    Console.Error.WriteLine("--gate must be a positive number.");
                    return 2;
                }

                settings = settings with { DamageGate = gate };
                continue;
            }

            if (TryValue(argument, "--exceed", args, ref argumentIndex, out var exceedValue))
            {
                if (!double.TryParse(exceedValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var exceed))
                {
                    Console.Error.WriteLine("--exceed must be a number.");
                    return 2;
                }

                settings = settings with { ExceedThreshold = exceed };
                continue;
            }

            if (TryValue(argument, "--primary-fight", args, ref argumentIndex, out var primaryValue))
            {
                settings = settings with { PrimarySuperiorityFight = primaryValue };
                continue;
            }

            Console.Error.WriteLine($"unknown 'data score' option '{argument}'.");
            return 2;
        }

        if (resultsPath is null)
        {
            Console.Error.WriteLine("--results=<path> is required (one JSONL row per parse per side).");
            return 2;
        }

        if (generatedOn is null)
        {
            Console.Error.WriteLine("--generated-on=YYYY-MM-DD is required (this command never reads the wall clock).");
            return 2;
        }

        if (!DateOnly.TryParseExact(generatedOn, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            Console.Error.WriteLine("--generated-on must be exactly YYYY-MM-DD.");
            return 2;
        }

        Top20ScoreReport report;
        try
        {
            report = Top20ScoreCalculator.Run(new Top20ScoreRequest(
                ManifestPath: manifestPath,
                ResultsPath: resultsPath,
                GeneratedOn: generatedOn,
                OutPath: outPath,
                ModelErrorCertificatePath: modelErrorPath,
                KpiDeclarationsPath: kpisPath,
                PartyWeight: partyWeight,
                Settings: settings,
                ModelErrorCertificate: modelErrorPath is null ? null : Top20ScoreJson.ReadModelErrorCertificate(modelErrorPath),
                KpiDeclarations: kpisPath is null ? null : Top20ScoreJson.ReadKpiDeclarations(kpisPath)));
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or JsonException
            or UnauthorizedAccessException or ArgumentException or FormatException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        try
        {
            Top20ScoreJson.Publish(report, outPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"could not write score report: {exception.Message}");
            return 2;
        }

        foreach (var gate in report.Gates)
            Console.WriteLine($"score gate {gate.Id}: {gate.Status}{(gate.Required ? " (required)" : " (optional)")} - {gate.Detail}");
        foreach (var fight in report.Fights)
        {
            Console.WriteLine(FormattableString.Invariant(
                $"score fight {fight.Fight}: R={fight.Ratio.Point:0.000000} lower95={fight.Ratio.LowerOneSided:0.000000} clusters={fight.Ratio.Clusters} p={fight.SuperiorityPValue:0.000000} holm={fight.SuperiorityAdjustedPValue:0.000000} significant={fight.SuperioritySignificant}"));
        }

        var failed = report.Gates.FirstOrDefault(gate => gate.Required && gate.Status != Top20GateStatus.Pass);
        var exitCode = failed is null ? 0 : 1;
        Console.WriteLine(FormattableString.Invariant(
            $"score: parsers={report.Inputs.ParsesJoined} reports={report.Inputs.Reports} R={report.Damage.Point:0.000000} lower95={report.Damage.LowerOneSided:0.000000} claims={report.Claims.DamageGateClaim}/{report.Claims.SuperiorityClaim} dataset={report.SettingsHash[..16]} out={outPath.Replace('\\', '/')} exit={exitCode}"));
        return exitCode;
    }

    private static bool TryValue(string argument, string name, string[] args, ref int index, out string value)
    {
        value = string.Empty;
        if (argument.StartsWith(name + "=", StringComparison.Ordinal))
        {
            value = argument[(name.Length + 1)..];
            return true;
        }

        if (!string.Equals(argument, name, StringComparison.Ordinal))
            return false;

        if (index + 1 >= args.Length)
            return false;

        index++;
        value = args[index];
        return true;
    }
}
