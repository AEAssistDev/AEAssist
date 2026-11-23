using AEAssist4.BardAI.Trainer.Scenario;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// fflogs 集跑道上的库存采样：跑一次 <see cref="ScenarioRunner.Run"/>，用
/// <see cref="InventoryRecorder"/> 在重放宿主里逐帧抓库存，跑完再交给账算。
///
/// <para>
/// <b>这条路跑的是重放宿主的策略出口</b>（<c>RoutineHost.Policy</c>，默认即时收益贪心 + 排班强制），
/// 不是生产策略（<see cref="BardPolicy"/> 在 episode 跑道上）。读数因此与 episode 那条不同口径，
/// 报告里要把两条分开看，不要拿一条的窗内发数去判另一条。
/// </para>
/// <para>
/// <b>只读接线</b>：采样器通过 <c>policyFactory</c> 挂在宿主上（那是 Run 里唯一在推演开始前
/// 拿到宿主的接缝），返回的仍是宿主原来的策略实例；推演结束后只从宿主读**成功施放**序列
/// （<c>AcceptedCasts</c>，不是 <c>DecisionLog</c>：后者含被拒的提交）。
/// </para>
/// </summary>
internal static class ReplayInventoryProbe
{
    /// <summary>重放一场并算出账。</summary>
    /// <param name="parse">这一场的参考施放序列。</param>
    /// <param name="set">集名（报告里用，同时决定数据目录）。</param>
    /// <param name="stepMs">重放步长（毫秒；null = <c>ScenarioConstants.StepMs</c>）。</param>
    public static WindowInventoryLedger Run(FflogsReferenceSequence parse, string set, int? stepMs = null)
    {
        var recorder = new InventoryRecorder();
        RoutineHost? host = null;
        var reading = ScenarioRunner.Run(
            parse,
            set,
            inspect: value => host = value,
            policyFactory: value =>
            {
                value.InventoryRecorder = recorder;
                return value.Policy;
            },
            stepMs: stepMs);

        if (host is null)
            return WindowInventoryLedger.Unreadable;

        // 读**成功施放**序列，不是决策日志：`DecisionLog` 记的是提交决策（含 weave 拒收 /
        // 未就绪 / 目标不可打），被拒的那一发也在里面，于是窗可以由一次没打出去的团辅决策
        // 凭空开出来。`AcceptedCasts` 只在世界 `RecordActionUsed` 之后追加。
        return WindowInventoryLedger.From(recorder.Samples, host.AcceptedCasts, reading.DurationMs);
    }
}
