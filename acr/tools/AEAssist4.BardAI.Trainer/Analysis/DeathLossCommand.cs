using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze death-loss`：T10 的兜底损失归因命令（只读研究路径，不进生产策略、不改默认值）。
///
/// <para>
/// 用法：<c>analyze death-loss --allow-research [--top=10] [--verdict-margin=1]
/// [--out=artifacts/reports/death-loss]</c>。
/// </para>
/// <para>
/// 它跑的是 T9 的死亡网格（`DeathScenarioGrid`）：每格一遍带恢复门的 `BardPolicy`、一遍同轴
/// 无死亡孪生，按 `(决策类别 × 相位桶 × 分支)` 汇总 `lossVsTwin`，输出 markdown + JSON + top 表。
/// **这是损失归因，不是 regret**——真 rollout 的候选面里没有恢复期的三个动作，理由写在
/// <see cref="DeathLossExperiment"/> 的类注释里。
/// </para>
/// <para>
/// 退出码：参数错误 / 缺 facts / 数据缺失 / episode 跑不起来 → 2；读数写完 → 0。
/// </para>
/// </summary>
internal static class DeathLossCommand
{
    /// <summary>入口（args[0] = `analyze`，args[1] = `death-loss`）。</summary>
    internal static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        DeathLossOptions options;
        try
        {
            options = DeathLossOptions.Parse(args);
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        if (!options.AllowResearch)
        {
            Console.Error.WriteLine(
                "analyze death-loss runs the death scenario grid plus a no-death twin per cell; "
                + "it is research-only; pass --allow-research.");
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

        DeathLossResult result;        try
        {
            result = new DeathLossExperiment(options, Console.WriteLine).Run();
        }
        catch (Exception exception) when (exception is ArgumentException
                                              or InvalidDataException
                                              or InvalidOperationException
                                              or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        DeathLossReport.WriteFiles(result, options.OutputDirectory);
        Console.WriteLine();
        DeathLossReport.PrintSummary(result, Path.GetFullPath(options.OutputDirectory));
        // 不打墙钟：同一条命令两次运行的控制台输出要逐位相同（负数样本与 JSON 一起接受复现检查）。
        return 0;
    }
}
