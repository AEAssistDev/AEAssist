namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一个事实的来源与置信度标记。每个状态字段都带它：字段值回答"是多少"，它回答"凭什么这么说"。
///
/// <para>
/// 三条构造入口把合法的组合钉死：跨帧推断只能是 <see cref="PlanFactOrigin.Inferred"/> 且最高
/// <see cref="PlanFactConfidence.Estimated"/>，要标 <see cref="PlanFactConfidence.Exact"/> 就必须是
/// <see cref="PlanFactOrigin.Applied"/>。不让调用方手拼，因为"满时长冒充未知"这类错正是从手拼一个看起来没问题的标记开始的。
/// 零值即未知：<c>default(PlanFactStamp) == Unknown</c>，未知只能有一种编码。
/// </para>
/// </summary>
public readonly record struct PlanFactStamp(
    // 事实来源。
    PlanFactOrigin Origin,
    // 置信度。
    PlanFactConfidence Confidence)
{
    /// <summary>读不到的事实：来源推断、置信度未知；数值侧必须同时是未知哨兵。它就是 <c>default(PlanFactStamp)</c>。</summary>
    public static PlanFactStamp Unknown { get; } = default;

    /// <summary>宿主帧直接给出的观测事实（置信度 <see cref="PlanFactConfidence.Measured"/>）。</summary>
    public static PlanFactStamp Observed { get; } = new(PlanFactOrigin.Observed, PlanFactConfidence.Measured);

    /// <summary>规划器自己施加并确认的效果（置信度 <see cref="PlanFactConfidence.Exact"/>）。</summary>
    public static PlanFactStamp Applied { get; } = new(PlanFactOrigin.Applied, PlanFactConfidence.Exact);

    /// <summary>跨帧推断的估计值（来源推断、置信度估计）。</summary>
    public static PlanFactStamp Estimated { get; } = new(PlanFactOrigin.Inferred, PlanFactConfidence.Estimated);

    /// <summary>这个标记是否携带一个已知数值。</summary>
    public bool IsKnown => Confidence != PlanFactConfidence.Unknown;

    /// <summary>这个标记是否可以直接参与硬可行性判定（估计值不行）。硬判定只认测量与精确。</summary>
    public bool IsReliable => Confidence is PlanFactConfidence.Measured or PlanFactConfidence.Exact;

    /// <summary>
    /// 构造一个推断标记。只接受 <see cref="PlanFactConfidence.Unknown"/> 或 <see cref="PlanFactConfidence.Estimated"/>
    /// ——推断不得冒充测量或精确。
    /// </summary>
    public static PlanFactStamp FromInference(PlanFactConfidence confidence = PlanFactConfidence.Estimated) =>
        confidence is PlanFactConfidence.Unknown or PlanFactConfidence.Estimated
            ? new(PlanFactOrigin.Inferred, confidence)
            : throw new ArgumentOutOfRangeException(nameof(confidence), confidence, "Inferred facts can only be Unknown or Estimated.");

    /// <summary>取更可信的那个标记（置信度高者胜；相同则保留 <paramref name="current"/>）。</summary>
    public static PlanFactStamp Best(PlanFactStamp current, PlanFactStamp candidate) =>
        candidate.Confidence > current.Confidence ? candidate : current;

    /// <summary>两个标记的组合：来源取更可信的一方，置信度取较低者（"合取不可信"）。</summary>
    public PlanFactStamp Meet(PlanFactStamp other) =>
        new(Confidence <= other.Confidence ? Origin : other.Origin,
            Confidence <= other.Confidence ? Confidence : other.Confidence);
}
