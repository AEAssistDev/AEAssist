namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **模型的部署接受状态**：一个产物能不能被装载、以及为什么。
///
/// <para>
/// 契约（<c>planner-v1.md</c> "产物至少记录……**部署接受状态**"，
/// 以及装载契约"任何哈希或 schema 版本不匹配一律**明确拒绝**，不做兼容猜测"）要求两件事：
/// </para>
/// <list type="number">
/// <item><description>产物要**记录**自己是否被接受（不是只留在运行时的内存里）；</description></item>
/// <item><description>不接受时必须有**可读的理由**，而不是一个布尔。</description></item>
/// </list>
/// <para>
/// 做成四档而不是"接受/拒绝"两档，因为拒绝的成因处置不同：
/// 哈希不匹配要**重新拟合**；质量门未过要**继续训练**；未测要**去测**。
/// 压成一个 `false` 会让"该重训"与"该补测"在读数上同形。
/// </para>
/// </summary>
public enum PlanDeploymentVerdict : byte
{
    /// <summary>接受：可以装载并参与决策。</summary>
    Accepted = 0,

    /// <summary>产物的哈希/schema 与当前环境不符 —— 必须重新拟合，不是兼容猜测。</summary>
    ArtifactMismatch = 1,

    /// <summary>产物自洽但**没有通过质量门** —— 继续训练，不要装载。</summary>
    QualityGateFailed = 2,

    /// <summary>**没测**：质量门没有被评估过。它不许被算成通过。</summary>
    Untested = 3
}

/// <summary>
/// 一个产物的部署门：把"能不能装载"与"凭什么"放在一起。
///
/// <para>
/// 它是 P4 第 6 条（"模型接受/拒绝与部署产物门"）的落点。契约里那条硬要求的形状是：
/// **未测不算过**（冻结规则第 3 条）、**哈希不匹配必须拒载**（不依赖阈值的固定要求）。
/// 两者都在这里被强制，而不是留给调用方记得检查。
/// </para>
/// <para>
/// <b>它不评估质量本身。</b> 质量门的值由训练侧算好传进来；本类型只负责
/// "在被要求装载时把它们组合成一个结论"。分开的理由：若部署门自己也能算质量，
/// 它就总能证明自己该被接受。
/// </para>
/// </summary>
public readonly record struct PlanDeploymentGate(
    // 产物头。
    PlannerArtifactHeader Header,
    // 质量门是否被评估过（`false` = 未测，不许算过）。
    bool QualityEvaluated,
    // 质量门是否通过（`QualityEvaluated` 为假时本字段无意义）。
    bool QualityPassed,
    // 质量读数的一行说明（进审计，不参与判定）。
    string QualitySummary)
{
    /// <summary>
    /// 对这个产物下结论。
    ///
    /// <para>
    /// 判定顺序是**刻意的**：先判哈希（那是"这份产物属于这个环境吗"），
    /// 再判"测过没有"，最后判质量。顺序反了会给出误导性的理由——
    /// 一个哈希不匹配的产物不该被报成"质量未过"，因为重新训练也修不好它。
    /// </para>
    /// </summary>
    /// <param name="expected">当前环境期望的头。</param>
    public PlanDeploymentVerdict Evaluate(in PlannerArtifactHeader expected)
    {
        // ① 产物属于这个环境吗。不匹配 ⇒ 拒载，且理由必须指向"重新拟合"。
        Header.Validate();
        expected.Validate();
        if (!Header.MatchesExactly(expected))
            return PlanDeploymentVerdict.ArtifactMismatch;

        // ② 测过没有。**未测不许算过**——这条是冻结规则第 3 条的直接落地。
        if (!QualityEvaluated)
            return PlanDeploymentVerdict.Untested;

        // ③ 质量过了没有。
        return QualityPassed ? PlanDeploymentVerdict.Accepted : PlanDeploymentVerdict.QualityGateFailed;
    }

    /// <summary>
    /// **能不能装载**。只有 <see cref="PlanDeploymentVerdict.Accepted"/> 为真。
    ///
    /// <para>
    /// 单独一个属性而不是让调用方比枚举：`Untested` 与 `QualityGateFailed` 都"不是接受"，
    /// 而写成 `verdict != ArtifactMismatch` 之类的判断会把未测放行——那正是本仓
    /// 反复禁止的"未测算过"。
    /// </para>
    /// </summary>
    public bool CanDeploy(in PlannerArtifactHeader expected) =>
        Evaluate(expected) == PlanDeploymentVerdict.Accepted;

    /// <summary>
    /// 一行可读的拒绝理由（不含中文）。接受时返回 <c>null</c>。
    ///
    /// <para>
    /// 理由必须指出**该做什么**，而不只是"不行"：
    /// `ArtifactMismatch` ⇒ 重新拟合；`QualityGateFailed` ⇒ 继续训练；
    /// `Untested` ⇒ 去测。一个只说"被拒绝"的部署门无法被处置。
    /// </para>
    /// </summary>
    public string? DescribeRejection(in PlannerArtifactHeader expected) => Evaluate(expected) switch
    {
        PlanDeploymentVerdict.Accepted => null,
        PlanDeploymentVerdict.ArtifactMismatch =>
            $"artifact does not match the current environment; refit required "
            + $"(artifact: {Header.ToCanonicalString()}; expected: {expected.ToCanonicalString()})",
        PlanDeploymentVerdict.QualityGateFailed =>
            $"artifact is well-formed but failed the quality gate; keep training ({QualitySummary})",
        _ =>
            $"quality gate was never evaluated; measure it first ({QualitySummary})"
    };
}
