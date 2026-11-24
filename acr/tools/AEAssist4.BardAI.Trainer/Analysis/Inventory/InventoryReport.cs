namespace AEAssist4.BardAI.Trainer.Analysis;

// 报告落盘用的形状（只读数据面）。字段名一律英文 camelCase（序列化时统一换名），
// 与账里 tolerance 无关：这里是给人看与给脚本读的投影，不做任何再计算。
//
/// <summary>一份窗口库存账报告：所有被测跑道分组的总和。</summary>
internal sealed record InventoryReport(
    int Copies,
    int StepMs,
    IReadOnlyList<InventoryReportGroup> Groups);

/// <summary>一组读数：同一个集/场景跑 N 个副本的结果（副本之间应当逐位相同）。</summary>
internal sealed record InventoryReportGroup(
    string Set,
    // 读数来源：episode（selection 集，走 BardEpisodeRunner 的逐停点轨迹）或 replay（fflogs 集，
    // 走 ScenarioRunner + RoutineHost 的世界出手日志）。两把尺子的窗口与施放不可比，所以必须标出来。
    string Probe,
    string Scenario,
    long DurationMs,
    int Replicas,
    bool IsReadable,
    bool Deterministic,
    long WindowCount,
    long HeartbreakCasts,
    long HeartbreakCastsInsideWindows,
    // 最后一窗结束之后的施放数：账的覆盖范围是 [0, 最后一窗结束)，这些发不进任何一格。
    long CastsAfterLastWindow,
    IReadOnlyList<long> HeartbreakShotsPerWindow,
    IReadOnlyList<InventoryReportWindow> Windows);

/// <summary>一窗的读数：区间 + 窗内可织入格估计 + 每行资源。</summary>
internal sealed record InventoryReportWindow(
    int Index,
    long StartMs,
    long EndMs,
    long LengthMs,
    // 窗内**估计**能腾出几个织入格（见 `InventoryWeaveCapacity`）：整 GCD 槽 × 每槽两发，
    // 减去窗头排班强制占掉的 oGCD 件数。不是严格上界也不是严格下界——窗尾不完整的槽偏小、
    // GCD 网格锚在爆发锚点偏大、同窗其它 oGCD 的占用这里没扣（最大的一项，在缺口队列里按行扣）。
    int WeaveSlotsEstimate,
    IReadOnlyList<InventoryReportRow> Resources);

/// <summary>
/// 一格：某窗起点上某一行资源的观测读数（单位见 <see cref="Unit"/>）。
/// <see cref="CapacityLowerBound"/> 为 null 表示这一行不参与缺口归因（DoT/尾声只报窗头余量）。
/// <see cref="Headroom"/> 为 null 表示这一档不给缺口（诗心行：产出受歌与概率门控，不可咎责）。
/// </summary>
internal sealed record InventoryReportRow(
    string Key,
    string Unit,
    int Cap,
    long CarriedOver,
    long Arrived,
    long? Headroom,
    long Increments,
    long? CapacityLowerBound,
    long SpentOutside,
    long UsedInside,
    string Kind,
    bool Inconsistent,
    long SampledAtMs,
    string? Note);

/// <summary>把档位翻成报告里的稳定标签（英文、kebab-case）。</summary>
internal static class InventoryKindLabel
{
    /// <summary>档位标签：full / regen-capped / headroom / not-applicable / observed-only / time-unbounded / unobserved / partial。</summary>
    public static string Of(InventoryRowKind kind) => kind switch
    {
        InventoryRowKind.Full => "full",
        InventoryRowKind.RegenCapped => "regen-capped",
        InventoryRowKind.Headroom => "headroom",
        InventoryRowKind.NotApplicable => "not-applicable",
        InventoryRowKind.ObservedOnly => "observed-only",
        InventoryRowKind.TimeUnbounded => "time-unbounded",
        InventoryRowKind.Unobserved => "unobserved",
        InventoryRowKind.Partial => "partial",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown row kind."),
    };
}
