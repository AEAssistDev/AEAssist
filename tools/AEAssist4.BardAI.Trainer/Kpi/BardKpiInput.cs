using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// KPI 计算器的**唯一输入**：一场 episode 的场景 / 时间轴 / 世界记账 / 逐发轨迹 / A2 采样集。
/// 计算器不读世界、不读时钟、不读文件，所以同一份输入重复算出的报告逐位相同。
/// 正常路径走 <see cref="From"/>；测试可以直接用对象初始化器铺合成输入（每个属性都是 required init）。
/// </summary>
public sealed class BardKpiInput
{
    /// <summary>这一场的场景名（free / burst-locked / dot-locked / banned / …）。</summary>
    public required string Scenario { get; init; }

    /// <summary>这一场的时间轴摘要（与 <see cref="EpisodeResult.Schedule"/> 同源）。</summary>
    public required string Schedule { get; init; }

    /// <summary>推演时长（毫秒，含被迫空转）。</summary>
    public required long DurationMs { get; init; }

    /// <summary>有效时长（毫秒，扣掉被迫空转）。</summary>
    public required long ActiveMs { get; init; }

    /// <summary>世界累计的被迫空转（毫秒）。</summary>
    public required long ForcedIdleMs { get; init; }

    /// <summary>世界累计的伤害作废（毫秒）。</summary>
    public required long InvulnerableMs { get; init; }

    /// <summary>GCD 成功提交数（abc-uptime 的分子）。</summary>
    public required int GcdSubmissions { get; init; }

    /// <summary>世界 DoT ledger 的覆盖率（0..1，按理论满跳数折算）。</summary>
    public required double DotUptime { get; init; }

    /// <summary>爆发 buff 落在免疫窗里的毫秒数。</summary>
    public required long WastedBurstMs { get; init; }

    /// <summary>违反本场限制的提交次数。</summary>
    public required int ControlViolations { get; init; }

    /// <summary>逐发轨迹（成功提交的时刻 / 动作 id / 是否 GCD）；空场次合法。</summary>
    public required IReadOnlyList<EpisodeTrace> Trace { get; init; }

    /// <summary>A2 的只读采样集：每帧一条帧行 + 全部动作行。</summary>
    public required BardKpiSamples Samples { get; init; }

    /// <summary>
    /// 本场被外部控制关掉的动作（位序号 = <see cref="BardAction"/>，与场景的禁用名单同一套判据）。
    /// 空转类指标必须跳过它们：玩家按不出来的技能不算"本来可以按"。
    /// </summary>
    public ulong BlockedActions { get; init; }

    /// <summary>
    /// 从一场 episode 结果装配输入。没有 KPI 采样（手写 / 重放臂，或没开 <c>CollectKpi</c>）时
    /// 当场抛 <see cref="ArgumentException"/>：KPI 算不了，不能静默产出一份全 0 的报告。
    /// </summary>
    /// <param name="scenario">这一场的场景（名字 + 禁用/关闭设置；KPI 用它排除被控住的动作）。</param>
    /// <param name="result">这一场的 episode 结果；<see cref="EpisodeResult.KpiSamples"/> 必须非 null。</param>
    public static BardKpiInput From(EpisodeScenario scenario, EpisodeResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var samples = result.KpiSamples
            ?? throw new ArgumentException(
                "The episode result carries no KPI samples; enable CollectKpi on the AI rotation first.",
                nameof(result));
        var blocked = 0UL;
        for (var index = 0; index < BardActions.Count; index++)
        {
            if (scenario.IsBlocked((BardAction)index))
                blocked |= 1UL << index;
        }

        return new BardKpiInput
        {
            Scenario = scenario.Name,
            BlockedActions = blocked,
            Schedule = result.Schedule,
            DurationMs = result.DurationMs,
            ActiveMs = result.ActiveMs,
            ForcedIdleMs = result.ForcedIdleMs,
            InvulnerableMs = result.InvulnerableMs,
            GcdSubmissions = result.GcdSubmissions,
            DotUptime = result.DotUptime,
            WastedBurstMs = result.WastedBurstMs,
            ControlViolations = result.ControlViolations,
            Trace = result.Trace,
            Samples = samples,
        };
    }
}
