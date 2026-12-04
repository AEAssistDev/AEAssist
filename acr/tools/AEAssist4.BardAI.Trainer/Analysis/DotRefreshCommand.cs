using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze dot-refresh`：把「GCD 车道上 Iron Jaws 是可选项」的每个决策点折成 owner 那张账（① 覆盖段 / ② 延长段 /
/// ③ 机会成本），三场一遍跑完。命令只读——不改生产决策、不改世界、不改 <see cref="AEAssist.ACR.BardAI.Decision.BardExpectedGain"/>。
/// </summary>
internal static class DotRefreshCommand
{
    /// <summary>入口：`analyze dot-refresh --allow-research [--scenario=...] [--out=...]`。</summary>
    internal static int Run(string[] args)
    {
        DotRefreshOptions options;
        try
        {
            options = DotRefreshOptions.Parse(args);
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        if (!options.AllowResearch)
        {
            Console.Error.WriteLine(
                "analyze dot-refresh replays the selection scenarios; it is research-only; pass --allow-research.");
            return 2;
        }

        try
        {
            TrainingWorld.Configure(options.AllowResearch);
            FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);
        }
        catch (Exception exception) when (exception is ProfileNotCalibratedException or IOException
                                              or ArgumentException or DirectoryNotFoundException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        DotRefreshReport report;
        try
        {
            report = new DotRefreshExperiment(options, Console.WriteLine).Run();
        }
        catch (Exception exception) when (exception is ArgumentException
                                              or InvalidDataException
                                              or InvalidOperationException
                                              or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        try
        {
            DotRefreshReportWriter.WriteFiles(report, options);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        DotRefreshReportWriter.Print(report, options.MaxRows);
        // 不打墙钟：同一条命令两次运行的控制台输出要逐位相同。
        Console.WriteLine($"json={RepositoryPath.Display(options.OutputPath)}");
        Console.WriteLine($"csv={RepositoryPath.Display(options.CsvPath)}");
        Console.WriteLine($"md={RepositoryPath.Display(options.MarkdownPath)}");
        return 0;
    }
}
