using AEAssist4.JobPack;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>装载 <c>--proc-script</c> 运气脚本，保证比较两侧读的是同一份发放序列。</summary>
internal static class ProcScriptLoader
{
    // 整场只加载一次，整族共用同一份脚本；"同一组运气"是拿结果比较的前提。
    // `off` 不声明脚本（世界内置节拍）；`derived` 需要一条记录序列，只有 `fflogs-benchmark` 能推，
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
                return Directory.Exists(value)
                    ? BenchmarkProcScriptMode.Directory
                    : BenchmarkProcScriptMode.File;
        }
    }

    // 目录模式：每条 parse 按自己的 report/fight 取一份脚本，缺哪份就当场抛且点名，
    // 不静默退回内置节拍——否则"同一套运气"又被换成另一套。
    internal static SimulatedProcScript LoadForParse(string directory, FflogsReferenceSequence parse)
    {
        var fileName = ProcScriptFile.FileNameFor(parse.ReportId, parse.FightId);
        var path = Path.Combine(directory, fileName);
        if (!File.Exists(path))
            throw new FileNotFoundException(
                $"No proc script for report '{parse.ReportId}' fight {parse.FightId}; expected '{path}'.");
        return ProcScriptFile.Load(path);
    }

    // 脚本只改推演输入，不改场景；null 时原样返回，避免无意义的拷贝。
    internal static EpisodeOptions WithProcScript(EpisodeOptions episode, SimulatedProcScript? script) =>
        script is null ? episode : episode with { ProcScript = script };

    // 报告里点明这份运气来自哪个文件、脚本声明了多少次发放，否则同一份 potency 没法归因。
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
