using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 输入文件装载：`--proc-script` 运气脚本（`LoadProcScript` / `WithProcScript` / `DescribeProcScript` /
/// `ReportProcScript`）。谁都要读同一份运气，否则两侧读数不可比。
/// </summary>
internal static class GenomeLoader
{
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
// 显式 JSON 路径。默认是 derived——这条命令的读数就是"记录能不能在这个世界里复现"，
// 内置 proc 相位不是记录的一部分，不推就等于让世界替记录掷运气。
internal enum BenchmarkProcScriptMode
{
    Derived,
    Off,
    File,
}
