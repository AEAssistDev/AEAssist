using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// episode 跑道上的库存采样：跑一场 <see cref="BardEpisodeRunner"/>，把它的 KPI 采样帧
/// 转写成逐帧库存快照，再交给账算。
///
/// <para>
/// <b>充能层数取"消费之前"的读数</b>：账要的 <c>c</c> 是"这一发被消费时的层数"，也就是
/// 消费<b>前</b>的层数（`cap − c` 才是可无损宽度的倍数）。所以三格充能不走 KPI 帧——那一面是
/// 调度器执行<b>之后</b>的世界读数，充能已经被这一发扣掉，拿它当 <c>c</c> 恰好小 1；走的是
/// <see cref="BardEpisodeRunner.BeforeSettlement"/>：世界推进完、调度器还没执行时读
/// <see cref="BardEpisodeRunner.Charges"/>。这条口径与 replay 跑道
/// （<see cref="ReplayInventoryProbe"/> 经 `RoutineHost.InventoryRecorder` 在决策前采样）同一个侧，
/// 两条跑道的 <c>c</c> 才谈得上可比。
/// </para>
/// <para>
/// <b>其余状态仍用 KPI 采样帧</b>：那是既有的只读诊断面（<c>EpisodeOptions.CollectKpi = true</c>），
/// 逐帧记着量谱层数与 DoT 剩余；这些量在这一帧的动作结算前后相同（本帧的 oGCD 不改量谱），
/// 而且关掉时读数逐位不变。直接借用它，这条跑道上一行采样代码都不用新写。
/// </para>
/// <para>
/// <b>为什么这条跑道才是验收锚</b>：它跑的是<b>生产策略</b>（<see cref="BardPolicy.Create()"/> 经
/// <c>PolicyRotationHost</c>），与线上同一套 L1/L2 决策；fflogs 重放跑道（<see cref="ReplayInventoryProbe"/>）
/// 用的是重放宿主的即时收益贪心出口。两者读数不同，验收锚 [3,2,1,2] 属于这一条。
/// </para>
/// </summary>
internal static class EpisodeInventoryProbe
{
    // 场景没声明时长时用的默认值。必须写字面量：`new EpisodeOptions()` 对 struct 走的是默认零值
    //（`initobj`），不会跑主构造函数里那串可选参数，拿到的 DurationMs 是 0 而不是 150 秒。
    private const int FallbackDurationMs = 150_000;

    /// <summary>跑一场 episode 并算出账。</summary>
    /// <param name="scenario">这一场的设定（时长、时间轴、手动控制）。</param>
    /// <param name="stepMs">世界演化步长（毫秒；默认与 <see cref="EpisodeOptions"/> 一致）。</param>
    public static WindowInventoryLedger Run(EpisodeScenario scenario, int stepMs = 100)
    {
        var durationMs = scenario.DurationMs ?? FallbackDurationMs;
        var runner = new BardEpisodeRunner(BardPolicy.Create());
        // 结算前读数按时刻收：一毫秒一条，与 `EpisodeTrace.AtMs` 用同一把尺。
        Dictionary<long, ChargeReading> beforeSettlement = [];
        runner.BeforeSettlement = atMs => beforeSettlement[atMs] = runner.Charges();
        var result = runner.Run(
            new EpisodeOptions(
                DurationMs: durationMs,
                StepMs: stepMs,
                Schedule: scenario.Schedule,
                CollectKpi: true),
            scenario);

        var samples = BuildSamples(result, beforeSettlement);
        List<(long AtMs, uint GameId)> casts = new(result.Trace.Count);
        for (var index = 0; index < result.Trace.Count; index++)
            casts.Add((result.Trace[index].AtMs, result.Trace[index].ActionId));

        return WindowInventoryLedger.From(samples, casts, result.DurationMs);
    }

    // KPI 帧 → 库存快照：充能层数取结算前那份（见类型注释），量谱/状态从帧本身取。
    private static List<InventorySample> BuildSamples(
        EpisodeResult result,
        IReadOnlyDictionary<long, ChargeReading> beforeSettlement)
    {
        var frames = result.KpiSamples?.Frames;
        if (frames is null || frames.Count == 0)
            return [];

        List<InventorySample> samples = new(frames.Count);
        for (var index = 0; index < frames.Count; index++)
        {
            var frame = frames[index];
            // 缺一拍就炸，不退回结算后的读数：静默回退正是这次要修的错（`c` 小 1 且看不出来）。
            if (!beforeSettlement.TryGetValue(frame.AtMs, out var charges))
            {
                throw new InvalidOperationException(
                    $"no pre-settlement charge reading at {frame.AtMs} ms: the episode probe must sample " +
                    "charges before the scheduler settles the tick");
            }

            samples.Add(new InventorySample(
                frame.AtMs,
                charges.Heartbreak,
                charges.EmpyrealArrow,
                charges.Sidewinder,
                frame.Repertoire,
                BardMechanics.MaxRepertoireFor((int)frame.Song),
                frame.CodaCount,
                frame.CausticRemainingMs,
                frame.StormRemainingMs));
        }

        return samples;
    }
}
