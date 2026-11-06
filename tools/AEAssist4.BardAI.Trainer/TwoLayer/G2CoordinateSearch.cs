using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.TwoLayer;

/// <summary>
/// G2：单副本上对「时间分段 × 每个位」做坐标式暴力搜索，读出这套执行器能到的上限。
///
/// <para>
/// 位图按时间切成 <paramref name="segments"/> 段，每段一个 <see cref="BardDirective"/>；从放行全开起步，
/// 逐段逐位翻转（on/off），每个候选都用**同一世界种子**重跑整条闭环（CRN），R 变好就接受，否则还原。
/// 它不读参考动作——参考只在评估端做分母，所以 G2 与 G1 的区别是「有没有偷看参考」。
/// </para>
/// <para>
/// 这是 T2 的探测而不是训练：跑通、读数落盘，用来回答「L1 的精确收益是不是够强」。搜索到的位图不
/// 当作策略产物，也不进任何门禁。
/// </para>
/// </summary>
internal static class G2CoordinateSearch
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>跑一次坐标搜索并把报告写到 <paramref name="outPath"/>。</summary>
    public static int Run(
        FflogsReferenceSequence parse,
        string set,
        int segments,
        int passes,
        string outPath)
    {
        ArgumentNullException.ThrowIfNull(parse);
        var groups = Enum.GetValues<BardDirectiveGroup>().Where(static g => g is not BardDirectiveGroup.None).ToArray();
        var segmentMs = Math.Max(1, parse.DurationMs / Math.Max(1, segments));
        var bits = new BardDirective[segments];
        Array.Fill(bits, BardDirective.ReleaseEverything);

        var baseline = Evaluate(parse, set, bits, segmentMs, out var baselineReplica);
        var best = baseline;
        var trace = new List<G2Step>();

        for (var pass = 1; pass <= passes; pass++)
        {
            var improved = false;
            for (var segment = 0; segment < segments; segment++)
            {
                foreach (var group in groups)
                {
                    var candidate = (BardDirective[])bits.Clone();
                    candidate[segment] = candidate[segment].With(group, !candidate[segment].Has(group));
                    var ratio = Evaluate(parse, set, candidate, segmentMs, out _);
                    var accepted = ratio > best + 1e-9;
                    trace.Add(new G2Step(pass, segment, group.ToString(), candidate[segment].Has(group), ratio, accepted));
                    if (accepted)
                    {
                        best = ratio;
                        bits = candidate;
                        improved = true;
                    }
                }
            }

            if (!improved)
                break;
        }

        var report = new G2SearchReport(
            Schema: "two-layer-g2-v1",
            Set: set,
            Rank: parse.Rank,
            Segments: segments,
            SegmentMs: segmentMs,
            Passes: passes,
            BaselineRatio: baseline,
            BestRatio: best,
            BaselineReferencePotency: baselineReplica.ReferencePotency,
            Bits: bits.Select(static (d, index) => $"{index}:{d.Bits:x4}").ToArray(),
            Trace: trace);

        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        File.WriteAllText(outPath, JsonSerializer.Serialize(report, JsonOptions));
        Console.WriteLine($"g2 set={set} rank={parse.Rank} segments={segments} passes={passes} "
            + $"baseline={baseline:0.####} best={best:0.####} evaluations={trace.Count + 1}");
        Console.WriteLine($"out={RepositoryPath.Display(outPath)}");
        return 0;
    }

    private static double Evaluate(
        FflogsReferenceSequence parse,
        string set,
        BardDirective[] bits,
        long segmentMs,
        out TwoLayerReplicaReading reading)
    {
        var schedule = new SegmentDirectiveSchedule(bits, segmentMs);
        reading = TwoLayerReplicaRunner.Run(
            parse,
            set,
            (in PlannerState state, PlanActionKind _) => schedule.At(state.NowMs));
        return reading.Ratio;
    }

    /// <summary>按时间取段位图：越过末段后一直用最后一段。</summary>
    private sealed class SegmentDirectiveSchedule(BardDirective[] bits, long segmentMs)
    {
        public BardDirective At(long nowMs)
        {
            var index = nowMs <= 0 ? 0 : (int)Math.Min(bits.Length - 1, nowMs / segmentMs);
            return bits[index];
        }
    }
}

/// <summary>G2 的一步尝试：第几轮、第几段、翻哪位、翻成什么、R、是否接受。</summary>
public sealed record G2Step(int Pass, int Segment, string Group, bool On, double Ratio, bool Accepted);

/// <summary>G2 坐标搜索结果（`two-layer-g2-v1`）：基线、最好 R、每段位图与全部尝试。</summary>
public sealed record G2SearchReport(
    string Schema,
    string Set,
    int Rank,
    int Segments,
    long SegmentMs,
    int Passes,
    double BaselineRatio,
    double BestRatio,
    double BaselineReferencePotency,
    IReadOnlyList<string> Bits,
    IReadOnlyList<G2Step> Trace);

