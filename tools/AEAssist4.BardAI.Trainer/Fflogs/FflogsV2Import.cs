namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一份 v2 数据集的导入结果：**一行参考循环（与 v1 完全同形）** + 逐条带证据等级的读数 + 量谱解码。
///
/// 为什么读数与行分开：`FflogsReferenceSequence` 是**下游消费者共用的形状**（重放、评测、草稿都吃它），
/// 往里塞证据等级会污染所有既有读取方；而"这条 parse 的运气是从 buff 读出来的还是假设的"必须能被
/// 报告看见。所以证据留在旁边，行保持原样。
/// </summary>
public sealed record FflogsV2Import
{
    /// <summary>归一化后的参考循环（v1 同一条形状，可直接喂 `FflogsReplay`）。</summary>
    public FflogsReferenceSequence Sequence { get; init; } = new();

    /// <summary>逐条读数（顺序固定：先总账，再鹰眼，再诗心/歌，最后量谱归属）。</summary>
    public IReadOnlyList<FflogsV2Reading> Readings { get; init; } = [];

    /// <summary>量谱解码；这份数据没有 `gaugeupdate` 时为 null。</summary>
    public FflogsV2Gauge? Gauge { get; init; }

    /// <summary>鹰眼（1_003_861）的施加时刻（相对毫秒，按时间升序）。</summary>
    public IReadOnlyList<long> HawksEyeAtMs { get; init; } = [];

    /// <summary>
    /// 两条 DoT 跳伤害的时刻（相对毫秒，按时间升序）。**这是全局 3 秒节拍唯一精确的读数**：
    /// 相邻间隔实测 2980~3035ms，而 `gaugeupdate` 的样本时刻比它晚约 1.47 秒（同一条 3 秒时钟的两个投影）。
    /// </summary>
    public IReadOnlyList<long> DotTickAtMs { get; init; } = [];

    /// <summary>鹰眼施加次数。</summary>
    public int HawksEyeApplies { get; init; }

    /// <summary>辉煌箭 + 影噬箭的发数（鹰眼/纷乱箭的消费者）。</summary>
    public int ProcCasts { get; init; }

    /// <summary>纷乱箭的发数（它也能让辉煌箭可用，所以鹰眼发数 = 消费者 − 纷乱箭）。</summary>
    public int BarrageCasts { get; init; }

    /// <summary>记录里唱过几首歌。</summary>
    public int Songs { get; init; }

    /// <summary>诗心是否由**这份 parse 的诗人量谱**直接读出（否则是 `repertoire:full` 假设）。</summary>
    public bool RepertoireFromGauge { get; init; }    /// <summary>报告用的汇总行（ASCII）。</summary>
    public string Describe()
    {
        var gaugeOwner = Gauge is null
            ? "gauge=none"
            : $"gauge={Gauge.GaugeId} ownerJob={Gauge.OwnerJobId} bardOwned={Gauge.OwnerIsBard}";
        return string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "report={0} fight={1} actions={2} songs={3} hawksEye={4} procCasts={5} {6}",
            Sequence.ReportId,
            Sequence.FightId,
            Sequence.Actions.Count,
            Songs,
            HawksEyeApplies,
            ProcCasts,
            gaugeOwner);
    }
}
