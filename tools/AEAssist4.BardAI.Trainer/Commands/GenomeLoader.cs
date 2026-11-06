using System.Text.Json;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 输入文件装载：基因组（`LoadWeights` / `LoadWeightsOrPrior`，只认 10 维现行基因组）
/// 与 `--proc-script` 运气脚本（`LoadProcScript` / `WithProcScript` / `DescribeProcScript` /
/// `ReportProcScript`）。谁都要读同一份权重、同一份运气，否则两侧读数不可比。
/// </summary>
internal static class GenomeLoader
{
    // 基因组加载：只认当前 10 维基因组。旧 388 维布局的解码已随 X1 删除，388 与其它长度没有区别，
    // 一律抛——静默落先验会掩盖"发的是别的基因组"。
    // 坏输入全部走 `InvalidDataException`（`Program.Main` 的统一出口 → 退出码 2 + 一行原因）：
    // 文件不存在 / 不是 JSON / 没有 `w` 以前分别是 `FileNotFound` / `JsonException` / `InvalidOperation`，
    // 都会以未处理异常结束，脚本只能看到 `-1`。
    internal static float[] LoadWeights(string path)
    {
        if (!File.Exists(path))
            throw new InvalidDataException($"weights file not found: {path}");

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(File.ReadAllText(path));
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"weights file '{path}' is not valid JSON: {exception.Message}", exception);
        }

        using (document)
        {
            if (!document.RootElement.TryGetProperty("w", out var array) || array.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException($"'{path}' does not contain a 'w' array.");

            var length = array.GetArrayLength();
            if (length == BardTuning.Count)
                return ReadWeights(array, length);

            throw new ArgumentException(
                $"'{path}' contains a {length}-element 'w' array; expected {BardTuning.Count} "
                + "(current genome). Unsupported lengths are rejected, not decoded.");
        }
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

