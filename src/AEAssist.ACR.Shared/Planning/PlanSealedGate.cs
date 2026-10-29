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
    /// <summary>
    /// **为什么又跑了一次**（首次运行为空串）。
    ///
    /// <para>
    /// 这一栏存在的理由：sealed 的唯一价值来自"只跑一次"，所以第二次运行必须带着
    /// 一个可审计的理由出现，而不是让"上一次的记录去哪了"无从追问。空串表示
    /// 这是该产物上的**首次**运行；非空表示这是一次**刻意登记的重跑**。
    /// </para>
    /// </summary>
    public string Reason { get; init; } = string.Empty;

    /// <summary>
    /// 被本次取代的那条凭据的 <see cref="ArtifactHash"/>（首次运行为空串）。
    ///
    /// <para>
    /// 记的是**上一次的产物哈希**而不是时间戳：时间戳只能说明"有先后"，
    /// 产物哈希才能说明"上一次钉的是哪份东西"。两者都要，缺一个就没法回答
    /// "那次通过的是不是现在这份产物"。
    /// </para>
    /// </summary>
    public string Supersedes { get; init; } = string.Empty;

    /// <summary>这条记录是否完整（缺字段的记录不能作为"已经跑过"的凭据）。</summary>
    public readonly bool IsComplete =>
        !string.IsNullOrWhiteSpace(RanAtUtc)
        && !string.IsNullOrWhiteSpace(FrozenOn)
        && !string.IsNullOrWhiteSpace(ArtifactHash)
        && !string.IsNullOrWhiteSpace(Stages)
        && !string.IsNullOrWhiteSpace(Verdict);

    /// <summary>这条记录是不是一次刻意登记的重跑（而不是首次运行）。</summary>
    public readonly bool IsDeliberateRerun => !string.IsNullOrWhiteSpace(Reason);

    /// <summary>
    /// 这条记录自称能当凭据用的前提是否成立。
    ///
    /// <para>
    /// 除了字段齐全，还要求：**自称是重跑就必须指得出被取代的那一条**。
    /// 一条 <see cref="Reason"/> 非空而 <see cref="Supersedes"/> 为空的记录，
    /// 说明写它的人声称"这是有理由的第二次"，却没说清它取代了什么——
    /// 那正是"脱掉历史重跑"的形状，不能当凭据。
    /// </para>
    /// </summary>
    public readonly bool IsSelfConsistent =>
        IsComplete
        && (!IsDeliberateRerun || !string.IsNullOrWhiteSpace(Supersedes));

    /// <summary>一行可读描述（不含中文）。</summary>
    public readonly string Describe()
    {
        // 拼接式插值必须是**一个**插值串，否则 `string.Create` 收到的是 `string` 而不是
        // `FormattableString`（CS1620）。所以后半段先算好再拼进来。
        var rerun = IsDeliberateRerun
            ? $"; supersedes={Supersedes}; reason={Reason}"
            : string.Empty;
        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"ranAt={RanAtUtc}; frozenOn={FrozenOn}; stages={Stages}; starts={StartsPerStage}; meanGap={MeanGap}; worstGap={WorstGap}; verdict={Verdict}; artifact={ArtifactHash}{rerun}");
    }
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
        PriorRecordIncomplete = 2,

        /// <summary>可以跑，但这是**刻意登记的第二次**：理由与被取代的产物哈希都齐备且对得上。</summary>
        DeliberateRerunAllowed = 3,

        /// <summary>拒绝：声称这是重跑，却没给理由。没有理由的重跑就是重跑本身。</summary>
        RerunReasonMissing = 4,

        /// <summary>
        /// 拒绝：声称取代的那条记录，其产物哈希与**当前这条**记录不符。
        ///
        /// <para>
        /// 这一档存在的理由是：允许重跑时最容易被绕过的写法是"随便写个理由"。
        /// 要求重跑方**指名**它取代的是哪一份产物（哈希对得上），
        /// 就把"必须先读过旧记录"变成了机械可查的条件——删掉文件反而做不到，
        /// 因为删掉之后就不知道该填什么哈希。
        /// </para>
        /// </summary>
        RerunSupersedesMismatch = 5,

        /// <summary>拒绝：根本没有旧记录，却声称要取代它。调用方对状态的认知与事实不符。</summary>
        RerunRequestWithoutPrior = 6
    }

    /// <summary>
    /// 一次**刻意重跑**的登记请求。两个字段都必须由人填写，且都能被机械核对。
    /// </summary>
    /// <param name="Reason">为什么要再跑一次（"上次的产物在 X 处失效"这类可审计的理由）。</param>
    /// <param name="SupersedesArtifactHash">被取代的那次运行的产物哈希，必须与磁盘上那条记录逐字相等。</param>
    public readonly record struct RerunRequest(string Reason, string SupersedesArtifactHash);

    /// <summary>
    /// 判断这次能不能跑（首次运行口径）。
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
    /// <para>
    /// 要跑第二次请改用 <see cref="Evaluate(PlanSealedRunRecord?, RerunRequest?)"/>。
    /// 本重载等价于"不申请重跑"，即永远回答 <see cref="Decision.AlreadyRun"/>。
    /// </para>
    /// </summary>
    public static Decision Evaluate(PlanSealedRunRecord? prior) => Evaluate(prior, null);

    /// <summary>
    /// 判断这次能不能跑（含**刻意重跑**通道）。
    ///
    /// <para>
    /// <paramref name="request"/> 为 <c>null</c> ⇒ 与"不申请重跑"同义。给了请求时按顺序判：
    /// 没有旧记录 ⇒ <see cref="Decision.RerunRequestWithoutPrior"/>（申请重跑却不承认有前一次）；
    /// 旧记录残缺（或自称重跑却没指名取代对象）⇒ <see cref="Decision.PriorRecordIncomplete"/>（先查清它）；
    /// 理由为空 ⇒ <see cref="Decision.RerunReasonMissing"/>；
    /// 哈希对不上 ⇒ <see cref="Decision.RerunSupersedesMismatch"/>；
    /// 全过 ⇒ <see cref="Decision.DeliberateRerunAllowed"/>。
    /// </para>
    /// <para>
    /// 顺序不是随便排的：**"旧记录残缺"必须排在任何放行之前**。不然一条残缺记录
    /// 只要配上一个重跑请求就能被绕过——而残缺记录的整个问题是"没人知道那次跑的到底是什么"。
    /// 同样地，**重跑方自己给的哈希必须是被核对的**：若由程序从磁盘自动填，
    /// "必须先读过旧记录"这条就退化成空话（`RerunSupersedesMismatch` 永远命中不了）。
    /// </para>
    /// </summary>
    public static Decision Evaluate(PlanSealedRunRecord? prior, RerunRequest? request)
    {
        if (prior is not { } record)
            return request is null ? Decision.Allowed : Decision.RerunRequestWithoutPrior;

        // 用 `IsSelfConsistent` 而不是 `IsComplete`：字段齐全但**自称是重跑却没指名被取代的那一条**
        // 的记录，和缺字段的记录是同一个问题——没人能回答"那次跑的到底是什么"。
        // 若这里只查 `IsComplete`，这种记录会被判成 `AlreadyRun`（"去引用那一次"），
        // 而它恰恰是引用不了的。两者都必须先查清。
        if (!record.IsSelfConsistent)
            return Decision.PriorRecordIncomplete;

        if (request is not { } asked)
            return Decision.AlreadyRun;

        if (string.IsNullOrWhiteSpace(asked.Reason))
            return Decision.RerunReasonMissing;

        return string.Equals(asked.SupersedesArtifactHash, record.ArtifactHash, StringComparison.Ordinal)
            ? Decision.DeliberateRerunAllowed
            : Decision.RerunSupersedesMismatch;
    }

    /// <summary>放行的两个档之一（首次运行或刻意重跑）。</summary>
    public static bool IsAllowed(Decision decision) =>
        decision is Decision.Allowed or Decision.DeliberateRerunAllowed;

    /// <summary>
    /// 一行可读的拒绝理由（允许跑时返回 <c>null</c>）。
    ///
    /// <para>
    /// 理由必须指出**该做什么**：已经跑过 ⇒ 要引用那一次的结果，或按
    /// <see cref="RerunRequest"/> 登记一次重跑（指名被取代的产物哈希）；记录残缺 ⇒ 去查清它从哪来。
    /// </para>
    /// </summary>
    public static string? DescribeRefusal(PlanSealedRunRecord? prior, RerunRequest? request = null) =>
        Evaluate(prior, request) switch
        {
            Decision.Allowed or Decision.DeliberateRerunAllowed => null,
            Decision.AlreadyRun =>
                $"sealed has already been run ({prior!.Value.Describe()}); "
                + "cite that run instead of re-running, or pass a rerun request naming why and "
                + $"supersedes={prior!.Value.ArtifactHash}",
            Decision.PriorRecordIncomplete =>
                $"a prior sealed record exists but is incomplete ({prior!.Value.Describe()}); "
                + "resolve it before running again, because it can be read neither as run nor as not-run",
            Decision.RerunReasonMissing =>
                "a rerun request was passed without a reason; an unexplained rerun is just a rerun",
            Decision.RerunSupersedesMismatch =>
                $"the rerun request names supersedes={request!.Value.SupersedesArtifactHash} but the prior "
                + $"record is artifact={prior!.Value.ArtifactHash}; name the run you are actually replacing",
            _ =>
                "a rerun request was passed but there is no prior record to supersede; "
                + "run without a request, because this is the first run"
        };
}
