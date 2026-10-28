namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **sealed test 的一次性凭据**：记录"这一次 sealed 是在什么条件下跑的"。
///
/// <para>
/// 契约（<c>planner-acceptance-v1.md</c> 二、数据拆分）对 sealed 集的要求是
/// "**冻结，只在门槛冻结后跑**；不得参与任何候选接受与重复调参"。
/// 这条要求有一个容易被忽略的后果：**sealed 之所以可信，正是因为它只跑一次**。
/// 一个可以随便重跑、每次都看结果的"sealed"不再是 held-out 集，
/// 它已经悄悄变成了 validation——而 validation 的作用是选模型，
/// 于是"泛化读数"实际上是在训练集上选的模型自己报的。
/// </para>
/// <para>
/// 所以本类型不评估任何东西，它只回答一件事：**这次 sealed 能不能跑**。
/// 判据是"此前是否已有一条记录"。没有记录 ⇒ 可以跑；有记录 ⇒ 拒绝，
/// 并把上一次的条件报出来，让调用方自己决定要不要人工介入（而不是悄悄覆盖）。
/// </para>
/// <para>
/// <b>为什么不直接删文件重跑。</b> 任何人当然可以删掉记录——但那时"重跑过"这件事
/// 就从**自动可查**变成了**人为隐瞒**。这两者在审计上是不同性质的：
/// 前者是流程缺陷，后者是伪造。本类型的职责是把第一次的门槛降到"必须说谎"，
/// 而不是假装能做到"物理上不可能"。
/// </para>
/// </summary>
public readonly record struct PlanSealedRunRecord(
    // 这次 sealed 跑的时刻（UTC，ISO-8601）。**唯一不可逐位复现的字段**。
    string RanAtUtc,
    // 门槛冻结标识（契约 §3.1/§3.3 的冻结日期）。
    string FrozenOn,
    // 产物头哈希（把这次用的模型/事实/机制钉住）。
    string ArtifactHash,
    // 参与评估的阶段（逗号分隔的枚举名）。
    string Stages,
    // 每格起点数。
    int StartsPerStage,
    // 实测的平均差距；`NaN` 以字符串 "NaN" 落盘。
    string MeanGap,
    // 实测的最坏差距。
    string WorstGap,
    // 结论：pass / fail / untested-only。
    string Verdict)
{
    /// <summary>这条记录是否完整（缺字段的记录不能作为"已经跑过"的凭据）。</summary>
    public readonly bool IsComplete =>
        !string.IsNullOrWhiteSpace(RanAtUtc)
        && !string.IsNullOrWhiteSpace(FrozenOn)
        && !string.IsNullOrWhiteSpace(ArtifactHash)
        && !string.IsNullOrWhiteSpace(Stages)
        && !string.IsNullOrWhiteSpace(Verdict);

    /// <summary>一行可读描述（不含中文）。</summary>
    public readonly string Describe() => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"ranAt={RanAtUtc}; frozenOn={FrozenOn}; stages={Stages}; starts={StartsPerStage}; "
        + $"meanGap={MeanGap}; worstGap={WorstGap}; verdict={Verdict}; artifact={ArtifactHash}");
}

/// <summary>
/// **sealed 的一次性门**：判断这一次能不能跑 sealed，并在跑完后写下凭据。
///
/// <para>
/// 它与 <see cref="PlanDeploymentGate"/> 是两件事，别混：
/// 部署门问"这个产物能不能上线"，本类型问"**这次评估**还算不算 held-out"。
/// 一个产物可以完全合格，而它的 sealed 评估已经用掉了——那时它就不能再被
/// 当作"在 sealed 上通过了"来引用。
/// </para>
/// </summary>
public static class PlanSealedGate
{
    /// <summary>能不能跑 sealed。</summary>
    public enum Decision : byte
    {
        /// <summary>可以跑：此前没有任何记录。</summary>
        Allowed = 0,

        /// <summary>拒绝：此前已经跑过一次。</summary>
        AlreadyRun = 1,

        /// <summary>
        /// 拒绝：已有的记录**不完整**（缺字段）。它既不能当作"跑过"的证据，
        /// 也不能当作"没跑过"——于是正确处置是人工查清，而不是二选一猜一个。
        /// </summary>
        PriorRecordIncomplete = 2
    }

    /// <summary>
    /// 判断这次能不能跑。
    ///
    /// <para>
    /// <paramref name="prior"/> 为 <c>null</c> 表示没有记录 ⇒ <see cref="Decision.Allowed"/>。
    /// 有记录且完整 ⇒ <see cref="Decision.AlreadyRun"/>。
    /// 有记录但缺字段 ⇒ <see cref="Decision.PriorRecordIncomplete"/>。
    /// </para>
    /// <para>
    /// **"不完整"单独一档**，因为它的处置与"跑过了"不同：把它算作"跑过了"会让一份
    /// 残缺的记录永久封死 sealed；把它算作"没跑过"则让任何人可以用一行空记录
    /// 换一次重跑的机会。两档都不对，所以它必须能被单独识别。
    /// </para>
    /// </summary>
    public static Decision Evaluate(PlanSealedRunRecord? prior)
    {
        if (prior is not { } record)
            return Decision.Allowed;

        return record.IsComplete ? Decision.AlreadyRun : Decision.PriorRecordIncomplete;
    }

    /// <summary>
    /// 一行可读的拒绝理由（允许跑时返回 <c>null</c>）。
    ///
    /// <para>
    /// 理由必须指出**该做什么**：已经跑过 ⇒ 要引用那一次的结果，或明确说明这是一次
    /// 需要登记的新评估（而不是静默重跑）；记录残缺 ⇒ 去查清它从哪来。
    /// </para>
    /// </summary>
    public static string? DescribeRefusal(PlanSealedRunRecord? prior) => Evaluate(prior) switch
    {
        Decision.Allowed => null,
        Decision.AlreadyRun =>
            $"sealed has already been run ({prior!.Value.Describe()}); "
            + "cite that run instead of re-running, or record a deliberate new evaluation",
        _ =>
            $"a prior sealed record exists but is incomplete ({prior!.Value.Describe()}); "
            + "resolve it before running again, because it can be read neither as run nor as not-run"
    };
}
