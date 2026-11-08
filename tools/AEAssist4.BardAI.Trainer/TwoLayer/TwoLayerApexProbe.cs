using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Decision;

namespace AEAssist4.BardAI.Trainer.TwoLayer;

/// <summary>
/// 只读诊断：把一份参考 parse 过生产形状的两层宿主（<see cref="TwoLayerReplicaRunner"/>），
/// 打印每一发绝峰箭 / 爆破箭的决定时刻与当时的灵魂之声、诗心层数。用来对照真实量谱（绝峰前 SV 95–100）。
/// 不写模型、不进 KPI。用法：<c>eval two-layer-apex --set=reference [--rank=N]</c>。
/// </summary>
internal static class TwoLayerApexProbe
{
    private const uint ApexGameId = 16496;
    private const uint BlastGameId = 16497;

    public static int Run(string[] args)
    {
        var set = ReadArg(args, "--set=") ?? "reference";
        var rankArg = ReadArg(args, "--rank=");
        var dataRoot = RepositoryPath.Resolve(ReferenceKpiCommand.DefaultDataRoot);
        var path = Path.Combine(dataRoot, set, FflogsSequenceImporter.SequencesFileName);
        if (!File.Exists(path))
        {
            Console.Error.WriteLine($"no sequences for set '{set}' at {path}");
            return 2;
        }

        var parses = new List<FflogsReferenceSequence>(FflogsSequenceImporter.ReadSequences(path));
        parses.Sort(static (left, right) => left.Rank.CompareTo(right.Rank));
        var parse = rankArg is null
            ? parses[0]
            : parses.FirstOrDefault(p => p.Rank == int.Parse(rankArg, System.Globalization.CultureInfo.InvariantCulture))
              ?? throw new ArgumentException($"no rank {rankArg} in set '{set}'");

        // 指挥来源：--model= 给出时用该模型（与 eval kpi / two-layer 同口径）；否则放行全开（G0）。
        TwoLayerRoutineHost.DirectiveSource? provider = null;
        var modelArg = ReadArg(args, "--model=");
        if (modelArg is not null)
        {
            var modelPath = RepositoryPath.Resolve(modelArg, "artifacts/two-layer/directive-policy.txt");
            if (!DirectiveNet.TryParse(File.ReadAllText(modelPath), out var net) || net is null)
                throw new InvalidDataException($"model file is not a {DirectiveNet.FormatTag} document: {modelPath}");
            provider = new ModelDirectiveProvider(new BardPlanningKernel(long.MaxValue), net).For;
        }

        TwoLayerRoutineHost? captured = null;
        var reading = TwoLayerReplicaRunner.Run(parse, set, provider, host => captured = host);
        Console.WriteLine($"set={set} rank={parse.Rank} duration={parse.DurationMs}ms potency={reading.PolicyPotency:0} ref={reading.ReferencePotency:0}");
        if (captured is null)
        {
            Console.Error.WriteLine("replay produced no host (error)");
            return 1;
        }

        var prevAt = long.MinValue;
        foreach (var entry in captured.DecisionLog)
        {
            if (entry.GameId is ApexGameId or BlastGameId)
            {
                var name = entry.GameId == ApexGameId ? "apex" : "blast";
                Console.WriteLine($"{entry.AtMs,9}ms {name,-6} sv={entry.SoulVoice,3} rep={entry.Repertoire} gapFromPrev={(prevAt == long.MinValue ? 0 : entry.AtMs - prevAt)}ms");
                prevAt = entry.AtMs;
            }
        }
        return 0;
    }

    private static string? ReadArg(string[] args, string prefix)
    {
        foreach (var arg in args)
            if (arg.StartsWith(prefix, StringComparison.Ordinal))
                return arg[prefix.Length..].Trim();
        return null;
    }
}
