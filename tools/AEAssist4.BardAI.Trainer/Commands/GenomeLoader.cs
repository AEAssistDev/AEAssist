using System.Text.Json;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 输入文件装载：基因组（`LoadWeights` / `LoadWeightsOrPrior`，只认 10 维现行与 388 维旧格式）
/// 与 `--proc-script` 运气脚本（`LoadProcScript` / `WithProcScript` / `DescribeProcScript` /
/// `ReportProcScript`）。谁都要读同一份权重、同一份运气，否则两侧读数不可比。
/// </summary>
internal static class GenomeLoader
{
    // 基因组加载：只认两种长度——当前 10 维基因组、旧 388 维扁平权重。
    // 388 维走 `BardTuning.FromWeights` 解码（只读末尾估值段的 DoT 刷新窗，其余维取先验），
    // 产物统一成 10 维；其它长度没有可验证的映射，一律抛，静默落先验会掩盖"发的是别的基因组"。
    internal static float[] LoadWeights(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        if (!document.RootElement.TryGetProperty("w", out var array))
            throw new InvalidOperationException($"'{path}' does not contain a 'w' array.");
        var length = array.GetArrayLength();
        if (length == BardTuning.Count)
            return ReadWeights(array, length);

        if (length == BardTuning.LegacyCount)
        {
            // 旧产物还能评估，但必须让人看见"这一轮只解码了估值段"。
            Console.Error.WriteLine(
                $"warning: '{path}' has {length} legacy weights; decoding only the valuation slots into "
                + $"BardTuning's {BardTuning.Count} values (old intent/action dims are ignored).");
            return BardTuning.FromWeights(ReadWeights(array, length)).ToWeights();
        }

        throw new ArgumentException(
            $"'{path}' contains a {length}-element 'w' array; expected {BardTuning.Count} (current genome) "
            + $"or {BardTuning.LegacyCount} (legacy 388-dim weights).");
    }

    // 把 `w` 数组读成 float[]（长度已由调用方核过）。
    private static float[] ReadWeights(JsonElement array, int length)
    {
        var weights = new float[length];
        var index = 0;
        foreach (var element in array.EnumerateArray())
            weights[index++] = element.GetSingle();
        return weights;
    }

    // 手写对照组不读权重；AI 路径没给文件时也允许跑（用先验），报告里会写 "(prior)"。
    internal static float[] LoadWeightsOrPrior(CliOptions options) =>
        options.WeightsPath is { } path ? LoadWeights(path) : BardTuning.Prior.ToWeights();

    // `--proc-script`：整场只加载一次，整族共用同一份脚本——"同一组运气"是拿结果比较的前提。
    // `off` = 不声明脚本（世界内置节拍）；`derived` 需要一条记录序列，只有 `fflogs-benchmark` 能推，
    // 所以在 `eval` 上当场拒绝，而不是把 "derived" 当成文件路径去读、报一个 FileNotFound。
    internal static SimulatedProcScript? LoadProcScript(CliOptions options)
    {
        if (options.ProcScriptPath is not { } value || value == "off")
            return null;
        if (value == "derived")
            throw new ArgumentException(
                "--proc-script=derived derives from a recorded sequence; it is only supported by fflogs-benchmark.");

        return ProcScriptFile.Load(value);
    }

    internal static BenchmarkProcScriptMode ResolveBenchmarkProcScriptMode(string? value, out string? path)
    {
        path = null;
        switch (value)
        {
            case null:
            case "derived":
                return BenchmarkProcScriptMode.Derived;
            case "off":
                return BenchmarkProcScriptMode.Off;
            default:
                path = value;
                return BenchmarkProcScriptMode.File;
        }
    }

    // 脚本只改推演输入，不改场景；null 时原样返回（连 `with` 都不做，避免无意义的拷贝）。
    internal static EpisodeOptions WithProcScript(EpisodeOptions episode, SimulatedProcScript? script) =>
        script is null ? episode : episode with { ProcScript = script };

    // 报告里点明"这份运气来自哪个文件、脚本声明了多少次发放"，否则同一份 potency 没法归因。
    internal static string DescribeProcScript(CliOptions options, SimulatedProcScript? script) =>
        options.ProcScriptPath is { } path
            ? $" proc-script={Path.GetFileName(path)} grants={script?.ScriptedGrantCount ?? 0}"
            : string.Empty;

    internal static void ReportProcScript(CliOptions options, SimulatedProcScript? script)
    {
        if (options.ProcScriptPath is { } path)
            Console.WriteLine($"proc-script={Path.GetFileName(path)} grants={script?.ScriptedGrantCount ?? 0}");
    }
}

// `fflogs-benchmark` 的三种取值：derived（默认，逐 parse 从记录推）/ off（世界内置节拍，P1 之前的行为）/
// 显式 JSON 路径。**默认是 derived**——这条命令的读数就是"记录能不能在这个世界里复现"，
// 内置 proc 相位不是记录的一部分，不推就等于让世界替记录掷运气。
internal enum BenchmarkProcScriptMode
{
    Derived,
    Off,
    File,
}
