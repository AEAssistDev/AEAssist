namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **一份产物该不该进生产估值的判定结果**。
///
/// <para>
/// 分成七档而不是"通过与不通过"，因为每种拒绝的处置完全不同：
/// 没有凭据要**去跑认证**；哈希不符要**重新拟合**；环境不符要**重采数据**；
/// 端到端没测要**去测**；端到端打不过基线要**继续训练或改回闭式**。
/// 压成一个布尔会让这五件事在读数上同形。
/// </para>
/// </summary>
public enum PlanCertificateVerdict : byte
{
    /// <summary>接受：可以当生产估值来源。</summary>
    Accepted = 0,

    /// <summary>产物声称自己认证过，但旁边没有凭据文件。</summary>
    MissingCertificate = 1,

    /// <summary>凭据指向的不是这一份产物（哈希不符）——必须重新拟合并重新签发。</summary>
    BundleMismatch = 2,

    /// <summary>凭据是在另一个环境签的（事实表或机制表变了）——必须重采数据。</summary>
    EnvironmentMismatch = 3,

    /// <summary>产物自己声明是开发档。凭据不能把 dev 变成 cert。</summary>
    NotCertified = 4,

    /// <summary>凭据声称认证过，但证据不够（样本太少、没测端到端、或赢不过线性臂）。</summary>
    InsufficientEvidence = 5,

    /// <summary>端到端打不过闭式估值基线——接了它只会更差。</summary>
    WorseThanBaseline = 6,
}

/// <summary>
/// **认证能不能成立**：把"产物 + 凭据 + 当前环境"三者对账成一个结论。
///
/// <para>
/// 它补的是 <see cref="PlanModelCertification"/> 单独存在时的漏洞：那个字段是产物
/// **自己说自己**，改一个字节就能把 dev 变成 cert（虽然会改变哈希，但没人拿旧哈希来对）。
/// 本类型问的是三件互相独立的事：①凭据说的是不是这份产物 ②凭据是不是在这个环境签的
/// ③凭据里的读数够不够格。三者全过才算认证成立。
/// </para>
/// <para>
/// <b>为什么"赢过基线"是硬条件而不是参考读数。</b>闭式估值（<c>HorizonScore</c> +
/// <c>BuffCarryValue</c>）是生产路径在模型不可用时的 fallback。接一份模型进生产的
/// **唯一**理由是它比 fallback 打得多。实测过一次反例：dev 产物接进去之后 1200 帧
/// 从 GCD 48 / DoT 1 780 / 威力 19 415 掉到 GCD 31 / DoT 0 / 威力 12 840。
/// 那时候如果有一条"赢过基线"的判据，这件事在签发阶段就会红，而不是等读者去比对读数。
/// </para>
/// <para>
/// <b>判据顺序是刻意的</b>（同 <see cref="PlanDeploymentGate"/>）：先问"这份凭据说的是这份
/// 产物吗"，再问"它属于这个环境吗"，再问"它自己声称认证过吗"，最后才问读数。
/// 顺序反了会给出误导性的理由——一份哈希不匹配的产物不该被报成"证据不足"，
/// 因为继续训练也修不好它。
/// </para>
/// </summary>
public static class PlanModelCertificateGate
{
    /// <summary>
    /// **认证要求模型在留出集上的排序一致率比线性臂高出多少个百分点。**
    ///
    /// <para>
    /// 计划 §7b 的额外退出判据第 2 条要求报告"MLP 比线性好多少、是否好到值得这个复杂度"，
    /// 但没说"多少算够"。这个数就是那个判断，登记在这里而不是散在文档里：
    /// 5 个百分点是"函数类差异"与"抽样噪声"之间的分界——同一批数据上重复训练，
    /// 留出集一致率的抖动在 1~2 个百分点量级（882 对里 10~18 对），
    /// 小 5 个百分点就分不清"MLP 更强"与"这一批种子运气好"。
    /// </para>
    /// <para>
    /// 它是**判据的一部分**而不是参数：改了它，之前签发过的凭据全部失效，
    /// 因为"够不够格"这个问题的答案变了。
    /// </para>
    /// </summary>
    public const float MinimumAdvantageOverLinear = 0.05f;

    /// <summary>
    /// 认证要求的最少完整回报样本数。
    ///
    /// <para>
    /// 取 200：三层划分（训练/验证/sealed）之后每层约 60~70 行，而 165 维输入（<see cref="PlanFeatures.Count"/>）配
    /// 14 785 个权重（<see cref="PlanMlp.WeightCount"/>）的两层 MLP 在这个量级上才刚开始有泛化可言。低于这个数，
    /// "验证误差"仍然主要是样本方差（实测 86 样本时验证集只有 24 行，
    /// 模型把输入估向训练集均值）。
    /// </para>
    /// </summary>
    public const int MinimumExamples = 200;

    /// <summary>凭据与产物、环境对账，再判它够不够格。</summary>
    /// <param name="certificate">凭据；<c>null</c> 表示没有。</param>
    /// <param name="bundle">被检的产物。</param>
    /// <param name="environment">当前装载环境（事实表与机制表身份）。</param>
    public static PlanCertificateVerdict Evaluate(
        PlanModelCertificate? certificate,
        PlanModelBundle bundle,
        in PlanModelLoadEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(bundle);

        // ① 有凭据吗。
        if (certificate is null)
            return PlanCertificateVerdict.MissingCertificate;

        // ② 凭据说的是这份产物吗。版本先判：字段含义变了，"哈希相同"不再意味着"同一件事"。
        if (certificate.Version != PlanModelCertificate.CurrentVersion)
            return PlanCertificateVerdict.BundleMismatch;

        if (!string.Equals(certificate.BundleHash, bundle.Hash, StringComparison.Ordinal))
            return PlanCertificateVerdict.BundleMismatch;

        // ③ 凭据是在这个环境签的吗。事实表与机制表任一变化都必须重采数据（计划 §7b.1 第 2 条）。
        if (!string.Equals(certificate.FactsHash, environment.FactsHash, StringComparison.Ordinal)
            || !string.Equals(certificate.MechanicsHash, environment.MechanicsHash, StringComparison.Ordinal))
        {
            return PlanCertificateVerdict.EnvironmentMismatch;
        }

        // ④ 产物自己声称认证过吗。凭据不能替产物改口：一份 dev 产物配一份"认证凭据"
        //    只说明有人签错了东西，不说明它可以上生产。
        if (bundle.Certification != PlanModelCertification.Certified)
            return PlanCertificateVerdict.NotCertified;

        // ⑤ 证据够不够。
        if (certificate.Examples < MinimumExamples
            || certificate.ValidationRows <= 0
            || certificate.ProductionFrames <= 0
            || !float.IsFinite(certificate.RankingAgreement)
            || !float.IsFinite(certificate.LinearAgreement)
            || certificate.RankingAgreement - certificate.LinearAgreement < MinimumAdvantageOverLinear)
        {
            return PlanCertificateVerdict.InsufficientEvidence;
        }

        // ⑥ 接了它会不会更差。比的是**总贡献增益**（含增伤与发动率期望、含团辅给队友的增量），
        //    不是原始威力——拿原始威力比，等于问"把爆发对齐窗口之后威力涨了多少"，答案恒为 0。
        //    打平不算更差：README 里"接模型的唯一理由是打得多"要的是"不比闭式差"，
        //    把打平判红会让一份只在窄场景下略强的模型永远过不了线。
        if (!double.IsFinite(certificate.ProductionGain)
            || !double.IsFinite(certificate.BaselineGain)
            || certificate.ProductionGain < certificate.BaselineGain)
        {
            return PlanCertificateVerdict.WorseThanBaseline;
        }

        return PlanCertificateVerdict.Accepted;
    }

    /// <summary>**能不能进生产估值**。只有 <see cref="PlanCertificateVerdict.Accepted"/> 为真。</summary>
    public static bool CanDeploy(
        PlanModelCertificate? certificate,
        PlanModelBundle bundle,
        in PlanModelLoadEnvironment environment) =>
        Evaluate(certificate, bundle, in environment) == PlanCertificateVerdict.Accepted;

    /// <summary>
    /// 一行可读的拒绝理由（不含中文）。接受时返回 <c>null</c>。
    /// 理由必须指出**该做什么**，而不只是"不行"。
    /// </summary>
    public static string? DescribeRefusal(
        PlanModelCertificate? certificate,
        PlanModelBundle bundle,
        in PlanModelLoadEnvironment environment) =>
        Evaluate(certificate, bundle, in environment) switch
        {
            PlanCertificateVerdict.Accepted => null,
            PlanCertificateVerdict.MissingCertificate =>
                "the bundle claims to be certified but no certificate accompanies it; run the certification step "
                + "and keep the certificate next to the bundle",
            // 注意：这些理由必须写成**一个**内插字符串字面量（`FormattableString.Invariant`）。
            // `string.Create(IFormatProvider, ...)` 的重载吃的是 `ref` 内插字符串处理器，
            // 用 `+` 把多段内插串拼起来会先退化成 string，编译器随即要求 ref 而报 CS1620。
            PlanCertificateVerdict.BundleMismatch => FormattableString.Invariant(
                $"the certificate was signed for a different bundle (certificate: {certificate?.BundleHash ?? "<null>"}, bundle: {bundle.Hash}); refit and re-sign"),
            PlanCertificateVerdict.EnvironmentMismatch => FormattableString.Invariant(
                $"the certificate belongs to another environment (facts: {certificate?.FactsHash ?? "<null>"} vs {environment.FactsHash}, mechanics: {certificate?.MechanicsHash ?? "<null>"} vs {environment.MechanicsHash}); recollect and retrain"),
            PlanCertificateVerdict.NotCertified =>
                "the bundle declares itself development-only; a certificate cannot promote it, only a retrain can",
            PlanCertificateVerdict.InsufficientEvidence => FormattableString.Invariant(
                $"the certificate does not carry enough evidence (examples {certificate?.Examples ?? 0} of {MinimumExamples}, validation {certificate?.ValidationRows ?? 0}, frames {certificate?.ProductionFrames ?? 0}, agreement {certificate?.RankingAgreement ?? float.NaN} vs linear {certificate?.LinearAgreement ?? float.NaN}, need +{MinimumAdvantageOverLinear}); measure it, or keep training"),
            _ => FormattableString.Invariant(
                $"the candidate earns {certificate?.ProductionGain ?? double.NaN:F1} of contribution against a closed-form baseline of {certificate?.BaselineGain ?? double.NaN:F1} over {certificate?.ProductionFrames ?? 0} frames; shipping it would be a regression, keep the fallback"),
        };
}
