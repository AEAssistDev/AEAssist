namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一场 episode 的五原则 KPI 报告：场景元数据 + 指标行 + 逐动作行 + 爆发窗行 + 近似清单 + 未测清单。
/// 报告只由 <see cref="BardKpiCalculator"/> 产出；容器本身不可变（全部 init），所以同一个输入
/// 重复算出的报告逐字段相同，JSON 也逐位相同。
/// </summary>
public sealed class BardKpiReport
{
    /// <summary>场景名。</summary>
    public string Scenario { get; init; } = string.Empty;

    /// <summary>时间轴摘要。</summary>
    public string Schedule { get; init; } = string.Empty;

    /// <summary>推演时长（毫秒）。</summary>
    public long DurationMs { get; init; }

    /// <summary>有效时长（毫秒，扣被迫空转）。</summary>
    public long ActiveMs { get; init; }

    /// <summary>被迫空转累计（毫秒）。</summary>
    public long ForcedIdleMs { get; init; }

    /// <summary>伤害作废累计（毫秒）。</summary>
    public long InvulnerableMs { get; init; }

    /// <summary>采样帧数（JSON 的 <c>sampling.frames</c>）。</summary>
    public int FrameCount { get; init; }

    /// <summary>采样是否在容量处截断（true = 只有截断点之前的帧）。</summary>
    public bool Truncated { get; init; }

    /// <summary>相邻采样帧间隔 &gt; 250ms 的次数（发布器整帧跳过时 &gt; 0）。</summary>
    public int GapCount { get; init; }

    /// <summary>相邻采样帧的最大间隔（毫秒）；0 = 没有两帧。</summary>
    public long MaxGapMs { get; init; }

    /// <summary>公式版本；每个数字都能追到这一版公式。</summary>
    public string FormulaVersion { get; init; } = BardKpiCalculator.FormulaVersion;

    /// <summary>
    /// 公式面哈希：<c>sha256(FormulaVersion + 每个指标的 "\n" + id + "|" + direction + "|" + unit)</c>（按报告顺序）的小写十六进制。
    /// 参考侧把某条指标掩码成 untested 不会改变这三个字段，所以两侧哈希相等是一次**真实比对**：
    /// 它证明两份报告用的是同一批指标、同一方向、同一单位。
    /// </summary>
    public string FormulaHash { get; init; } = string.Empty;

    /// <summary>指标行（按契约顺序；未测 / 不适用也在里面，Value 为 null）。</summary>
    public IReadOnlyList<BardKpiMetric> Metrics { get; init; } = [];

    /// <summary>逐动作行（父指标 id + 动作键 + 读数）。</summary>
    public IReadOnlyList<BardKpiActionMetric> PerAction { get; init; } = [];

    /// <summary>三 buff 交叠窗；没有窗的场次是空数组，不是缺失。</summary>
    public IReadOnlyList<BardKpiWindow> Windows { get; init; } = [];

    /// <summary>近似清单（公式两侧一致、但某一段被近似处理）。</summary>
    public IReadOnlyList<string> Approximate { get; init; } = [];

    /// <summary>未测清单：每条未测 / 未实现的判据一句原因（含无对应指标行的变体 / 兜底门槛）。</summary>
    public IReadOnlyList<string> UntestedReasons { get; init; } = [];

    /// <summary>按 id 取一条指标；不存在返回 null（报告组装与测试用）。</summary>
    public BardKpiMetric? Metric(string id)
    {
        for (var index = 0; index < Metrics.Count; index++)
        {
            if (string.Equals(Metrics[index].Id, id, StringComparison.Ordinal))
                return Metrics[index];
        }

        return null;
    }

    /// <summary>
    /// 校验每条指标的**值 / 状态不变式**：<c>Value</c> 非 null 当且仅当 <c>Status == measured</c>。
    /// 计算器在组装完报告后调用它，JSON 落盘前再调用一次——这样"未测却带着 0"或"measured 却是 null"
    /// 的组装 bug 不会静默出现在读数里。
    /// </summary>
    internal void Validate()
    {
        if (string.IsNullOrEmpty(FormulaHash))
            throw new InvalidOperationException("KPI report carries no formula hash.");
        for (var index = 0; index < Metrics.Count; index++)
        {
            var metric = Metrics[index];
            var needsValue = metric.Status == BardKpiStatus.Measured;
            if (needsValue == (metric.Value is not null))
                continue;
            throw new InvalidOperationException(
                $"KPI metric '{metric.Id}' violates the value/status invariant (status={metric.Status}).");
        }
    }
}
