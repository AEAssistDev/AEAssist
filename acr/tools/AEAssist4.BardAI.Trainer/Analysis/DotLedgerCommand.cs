using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze dot-ledger`：逐跳账本 + 账平验证。三场一遍跑完，只读——不改生产决策、不改世界、不改
/// <see cref="AEAssist.ACR.BardAI.Decision.BardExpectedGain"/>。
/// </summary>
internal static class DotLedgerCommand
{
    /// <summary>入口：`analyze dot-ledger --allow-research [--scenario=...] [--horizon-ms=...] [--max-beats=...]`。</summary>
    internal static int Run(string[] args)
    {
        DotLedgerOptions options;
        try
        {
            options = DotLedgerOptions.Parse(args);
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        if (!options.AllowResearch)
        {
            Console.Error.WriteLine(
                "analyze dot-ledger replays the selection scenarios; it is research-only; pass --allow-research.");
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

        DotLedgerReport report;
        try
        {
            report = new DotLedgerExperiment(options, Console.WriteLine).Run();
        }
        catch (Exception exception) when (exception is ArgumentException
                                              or InvalidDataException
                                              or InvalidOperationException
                                              or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        DotLedgerReportWriter.Print(report, options.MaxBeats);
        return 0;
    }
}
