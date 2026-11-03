using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **认证凭据能不能把一份产物放上生产**（计划 §7b.1 的 dev/cert 两层、§7b 退出判据末句
/// "dev 与 cert 的报告、目录、hash 和主张分开"）。
///
/// <para>
/// 为什么需要这一层：<see cref="PlanModelCertification.Certified"/> 是产物**自己说自己**。
/// 把 JSON 里的 `certification` 从 0 改成 1 只需要一个字节，而它确实会改变产物哈希——
/// 但没有人拿旧哈希来对的时候，"改了声明"就没有代价。凭据把那次改动变成一件有后果的事：
/// 哈希变了 ⇒ 旧凭据对不上 ⇒ 判据红。
/// </para>
/// <para>
/// 每条拒绝都配一个**反向对照**：同样的夹具只把那一栏修好就必须被接受。否则一个
/// "无条件拒绝"的实现也能让所有正例（那些只断言"红"的）全绿。
/// </para>
/// </summary>
public sealed class PlanModelCertificateGateTests
{
    private static string Hash(char c) => new(c, 64);

    // 一份在"本环境"上签发的、证据齐全的凭据。
    private static PlanModelCertificate Certificate(
        string? bundleHash = null,
        string? facts = null,
        string? mechanics = null,
        int version = PlanModelCertificate.CurrentVersion,
        int examples = PlanModelCertificateGate.MinimumExamples,
        int validationRows = 40,
        int productionFrames = 1_200,
        float ranking = 0.70f,
        float linear = 0.50f,
        double productionGain = 24_600d,
        double baselineGain = 24_600d,
        int productionGcdCount = 48,
        int truncated = 0,
        PlanTrainingLoss loss = PlanTrainingLoss.MeanSquaredError) =>
        new(
            version,
            certifiedOn: "2026-11-02",
            bundleHash ?? Bundle(PlanModelCertification.Certified).Hash,
            facts ?? Hash('a'),
            mechanics ?? Hash('b'),
            profileId: "brd-research-7x-l100",
            loss,
            examples,
            truncated,
            validationRows,
            ranking,
            linear,
            productionFrames,
            productionGain,
            baselineGain,
            productionGcdCount);

    // 恒等归一 + 本 build 固定拓扑（两层 64）的最小可装载产物。
    // `certification` 默认给 Certified：本组测的是认证判据，产物那一侧应当是"已经声称认证过"，
    // 否则 `NotCertified` 分支会把别的判据全遮住。
    private static PlanModelBundle Bundle(
        PlanModelCertification certification = PlanModelCertification.Certified,
        string? facts = null,
        string? mechanics = null,
        IReadOnlyList<float>? weights = null)
    {
        var actualWeights = weights ?? new float[PlanMlp.WeightCount];
        var mlp = new PlanMlp([.. actualWeights]);
        var kinds = new[]
        {
            PlanGoldenVectorKind.Sample,
            PlanGoldenVectorKind.MissingInput,
            PlanGoldenVectorKind.Saturated,
            PlanGoldenVectorKind.Zero,
        };
        var golden = new PlanGoldenVector[kinds.Length];
        for (var index = 0; index < kinds.Length; index++)
        {
            var features = new float[PlanFeatures.Count];
            var mask = new byte[PlanFeatures.MaskBytes];
            if (kinds[index] == PlanGoldenVectorKind.MissingInput)
                mask[0] = 0xFF;
            golden[index] = new PlanGoldenVector(features, mask, mlp.Forward(features), kinds[index]);
        }

        return new PlanModelBundle(
            PlanModelBundle.CurrentVersion,
            createdUtc: null,
            source: "test",
            dirtySnapshot: false,
            hiddenCount: PlanMlp.HiddenCount,
            activation: PlanMlp.TopologyActivation,
            actualWeights,
            PlanFeatureNormalization.Identity,
            inputLowerBound: -1e9f,
            inputUpperBound: 1e9f,
            labelUnit: "return-to-go",
            computeBudgetMicroseconds: 0,
            nodeBudget: 0,
            facts ?? Hash('a'),
            mechanics ?? Hash('b'),
            PlanModelBundle.DefaultGoldenTolerance,
            golden,
            certification);
    }

    private static PlanModelLoadEnvironment Environment(string? facts = null, string? mechanics = null) =>
        new(facts ?? Hash('a'), mechanics ?? Hash('b'));

    /// <summary>证据齐全、哈希与环境都对得上 —— 唯一的接受路径。</summary>
    [Fact]
    public void ACompleteCertificateForThisBundleInThisEnvironmentIsAccepted()
    {
        var bundle = Bundle();

        Assert.Equal(
            PlanCertificateVerdict.Accepted,
            PlanModelCertificateGate.Evaluate(Certificate(), bundle, Environment()));
        Assert.True(PlanModelCertificateGate.CanDeploy(Certificate(), bundle, Environment()));
        Assert.Null(PlanModelCertificateGate.DescribeRefusal(Certificate(), bundle, Environment()));
    }

    /// <summary>
    /// 产物说自己认证过、旁边却没有凭据 —— 拒绝，且理由是"去跑认证"。
    ///
    /// <para>
    /// 这一条是整套机制的存在理由：没有它，`certification: 1` 就是一句无人核对的自称。
    /// </para>
    /// </summary>
    [Fact]
    public void ACertifiedBundleWithoutACertificateIsRefused()
    {
        Assert.Equal(
            PlanCertificateVerdict.MissingCertificate,
            PlanModelCertificateGate.Evaluate(null, Bundle(), Environment()));

        var refusal = PlanModelCertificateGate.DescribeRefusal(null, Bundle(), Environment());
        Assert.NotNull(refusal);
        Assert.Contains("certification step", refusal, StringComparison.Ordinal);

        // 反向对照：同一份产物配上凭据就被接受。
        Assert.True(PlanModelCertificateGate.CanDeploy(Certificate(), Bundle(), Environment()));
    }

    /// <summary>
    /// 凭据是给**另一份**产物签的 —— 拒绝。
    ///
    /// <para>
    /// 这正是"把 dev 改成 cert 再沿用旧凭据"撞上的那条：改动会改变产物哈希。
    /// 断言里额外钉住"改一个字节确实改变哈希"，因为整条论证依赖那个性质。
    /// </para>
    /// </summary>
    [Fact]
    public void ACertificateForAnotherBundleIsRefused()
    {
        var original = Bundle();
        var tampered = Bundle(weights: WeightsOffset(1));
        Assert.NotEqual(original.Hash, tampered.Hash);

        var certificate = Certificate(bundleHash: tampered.Hash);
        Assert.Equal(
            PlanCertificateVerdict.BundleMismatch,
            PlanModelCertificateGate.Evaluate(certificate, original, Environment()));

        // 反向对照：同一份凭据配它真正签的那份产物就被接受。
        Assert.True(PlanModelCertificateGate.CanDeploy(certificate, tampered, Environment()));

        var refusal = PlanModelCertificateGate.DescribeRefusal(certificate, original, Environment());
        Assert.Contains("refit and re-sign", refusal!, StringComparison.Ordinal);
    }

    /// <summary>凭据格式版本不符 —— 视为对不上（字段含义变了，"哈希相同"不再意味着同一件事）。</summary>
    [Fact]
    public void ACertificateFromAnotherFormatVersionIsRefused()
    {
        var bundle = Bundle();
        var stale = Certificate(
            bundleHash: bundle.Hash,
            version: PlanModelCertificate.CurrentVersion + 1);

        Assert.Equal(
            PlanCertificateVerdict.BundleMismatch,
            PlanModelCertificateGate.Evaluate(stale, bundle, Environment()));

        // 反向对照：版本对上的同一份凭据被接受。
        Assert.True(PlanModelCertificateGate.CanDeploy(Certificate(bundleHash: bundle.Hash), bundle, Environment()));
    }

    /// <summary>
    /// 凭据是在**另一个环境**签的 —— 拒绝，处置是重采重训。
    ///
    /// <para>
    /// 计划 §7b.1 的原文是"世界或评分改变须重新标记数据"。事实表与机制表是那个世界的两把尺子，
    /// 任一变化都必须让旧凭据失效，否则改完机制继续用旧读数就是没重采。
    /// </para>
    /// </summary>
    [Fact]
    public void ACertificateSignedInAnotherEnvironmentIsRefused()
    {
        var bundle = Bundle();

        Assert.Equal(
            PlanCertificateVerdict.EnvironmentMismatch,
            PlanModelCertificateGate.Evaluate(Certificate(facts: Hash('c')), bundle, Environment()));
        Assert.Equal(
            PlanCertificateVerdict.EnvironmentMismatch,
            PlanModelCertificateGate.Evaluate(Certificate(mechanics: Hash('d')), bundle, Environment()));

        var refusal = PlanModelCertificateGate.DescribeRefusal(Certificate(facts: Hash('c')), bundle, Environment());
        Assert.Contains("recollect and retrain", refusal!, StringComparison.Ordinal);

        // 反向对照：环境一致时接受。
        Assert.True(PlanModelCertificateGate.CanDeploy(Certificate(), Bundle(), Environment()));
    }

    /// <summary>
    /// 产物自己声明是开发档，配一份"认证凭据" —— 拒绝。
    ///
    /// <para>
    /// **凭据不能替产物改口**：一份 dev 产物配一份认证凭据只说明有人签错了东西。
    /// 要上生产必须重新拟合并声明认证（那会换一个哈希，凭据也得重签）。
    /// </para>
    /// </summary>
    [Fact]
    public void ACertificateCannotPromoteADevelopmentBundle()
    {
        var dev = Bundle(PlanModelCertification.Development);

        Assert.Equal(
            PlanCertificateVerdict.NotCertified,
            PlanModelCertificateGate.Evaluate(Certificate(bundleHash: dev.Hash), dev, Environment()));

        var refusal = PlanModelCertificateGate.DescribeRefusal(Certificate(bundleHash: dev.Hash), dev, Environment());
        Assert.Contains("only a retrain can", refusal!, StringComparison.Ordinal);

        // 反向对照：同样权重、只把声明改成认证（哈希因此不同、凭据也重签）就被接受。
        var certified = Bundle(PlanModelCertification.Certified);
        Assert.NotEqual(dev.Hash, certified.Hash);
        Assert.True(PlanModelCertificateGate.CanDeploy(
            Certificate(bundleHash: certified.Hash), certified, Environment()));
    }

    /// <summary>
    /// 证据不够 —— 拒绝。四种"不够"各钉一次，因为它们的处置不同（去测 / 继续训练）。
    ///
    /// <para>
    /// 样本量那一档不是随手取的数：实测 `--starts 12 --budget 2000000` 采到 195 条完整回报，
    /// 差 5 条就够不到 200 —— 门槛咬得住，但不是永远达不到。
    /// </para>
    /// </summary>
    [Fact]
    public void ACertificateWithoutEnoughEvidenceIsRefused()
    {
        var bundle = Bundle();

        // ① 样本太少。
        Assert.Equal(
            PlanCertificateVerdict.InsufficientEvidence,
            PlanModelCertificateGate.Evaluate(
                Certificate(examples: PlanModelCertificateGate.MinimumExamples - 1), bundle, Environment()));

        // ② 没跑端到端（ProductionFrames == 0 就是"没测"，不是"跑了 0 帧"）。
        Assert.Equal(
            PlanCertificateVerdict.InsufficientEvidence,
            PlanModelCertificateGate.Evaluate(
                Certificate(productionFrames: 0), bundle, Environment()));

        // ③ 没有留出集。
        Assert.Equal(
            PlanCertificateVerdict.InsufficientEvidence,
            PlanModelCertificateGate.Evaluate(
                Certificate(validationRows: 0), bundle, Environment()));

        // ④ 赢不过线性臂（不到 5 个百分点）。
        Assert.Equal(
            PlanCertificateVerdict.InsufficientEvidence,
            PlanModelCertificateGate.Evaluate(
                Certificate(ranking: 0.52f, linear: 0.50f), bundle, Environment()));

        // 反向对照：刚好压线的优势必须被接受（判据是 `<`，不是 `<=`）。
        Assert.True(PlanModelCertificateGate.CanDeploy(
            Certificate(
                ranking: 0.50f + PlanModelCertificateGate.MinimumAdvantageOverLinear,
                linear: 0.50f),
            bundle,
            Environment()));
    }

    /// <summary>
    /// 端到端打不过闭式估值基线 —— 拒绝。
    ///
    /// <para>
    /// 这是"接模型的唯一理由是打得多"这条的判据形态。实测过的反例：dev 产物接进生产之后
    /// 1200 帧从 GCD 48 / 威力 19 415 掉到 GCD 31 / 威力 12 840。那时候如果没有这一档，
    /// 掉分会一直等到有人去比对读数为它才发现。
    /// </para>
    /// <para>
    /// <b>比的是总贡献增益，不是原始威力。</b>2026-11-03 之前这一档比的是 `TotalPotency`，
    /// 而那个量不含增伤、不含发动率期望 ⇒ "把爆发对齐队友窗口""让 DoT 快照吃满增益"在它上面
    /// 一分不动。一本读不出差别的账会把"策略变好了"和"策略没变"判成同一个结果；
    /// 换成 `ExpectedDamage + PartyBuffDamage` 之后，同一份读数才与五原则第 1、3 条同量纲。
    /// </para>
    /// </summary>
    [Fact]
    public void ACertificateThatScoresBelowTheBaselineIsRefused()
    {
        var bundle = Bundle();

        Assert.Equal(
            PlanCertificateVerdict.WorseThanBaseline,
            PlanModelCertificateGate.Evaluate(
                Certificate(productionGain: 12_840d, baselineGain: 19_415d), bundle, Environment()));

        var refusal = PlanModelCertificateGate.DescribeRefusal(
            Certificate(productionGain: 12_840d, baselineGain: 19_415d), bundle, Environment());
        Assert.Contains("keep the fallback", refusal!, StringComparison.Ordinal);

        // 反向对照：打平就够（不要求赢过基线，只要求不更差）——门槛写在"更差才拒"。
        Assert.True(PlanModelCertificateGate.CanDeploy(
            Certificate(productionGain: 19_415d, baselineGain: 19_415d), bundle, Environment()));

        // 多打一点当然也接受。
        Assert.True(PlanModelCertificateGate.CanDeploy(
            Certificate(productionGain: 20_100d, baselineGain: 19_415d), bundle, Environment()));
    }

    /// <summary>
    /// **原始威力相同、增益不同 ⇒ 判据必须跟着增益走。**
    ///
    /// <para>
    /// 这一条钉的正是"换 ledger"本身：两行凭据的 `potency` 一样（都是 19 415），
    /// 增益一高一低。旧判据会把它们判成同一个结果（都通过），新判据必须只放行高的那一份。
    /// 反过来说，如果哪天有人把判据换回原始威力，这条会红。
    /// </para>
    /// </summary>
    [Fact]
    public void TheCriterionFollowsContributionAndNotRawPotency()
    {
        var bundle = Bundle();

        // 原始威力与基线一模一样，但增益只有 88 % ⇒ 真实收益是负的，必须拒。
        Assert.Equal(
            PlanCertificateVerdict.WorseThanBaseline,
            PlanModelCertificateGate.Evaluate(
                Certificate(productionGain: 17_100d, baselineGain: 19_415d), bundle, Environment()));

        // 原始威力同样一模一样，增益 104 % ⇒ 接。
        Assert.True(PlanModelCertificateGate.CanDeploy(
            Certificate(productionGain: 20_190d, baselineGain: 19_415d), bundle, Environment()));
    }

    /// <summary>判据顺序：哈希不符的产物必须报成"对不上"，而不是"证据不足"——继续训练修不好它。</summary>
    [Fact]
    public void TheVerdictOrderBlamesTheEarliestBrokenLink()
    {
        var bundle = Bundle();

        // 同时"凭据是别人的" + "证据也不够" ⇒ 必须报哈希那一档。
        var both = Certificate(
            bundleHash: Hash('e'),
            examples: 1,
            productionFrames: 0,
            productionGain: 0d,
            baselineGain: 19_415d);
        Assert.Equal(
            PlanCertificateVerdict.BundleMismatch,
            PlanModelCertificateGate.Evaluate(both, bundle, Environment()));

        // 哈希对、环境不对、证据也不够 ⇒ 必须报环境那一档。
        var environmentAndEvidence = Certificate(
            bundleHash: bundle.Hash,
            facts: Hash('f'),
            examples: 1);
        Assert.Equal(
            PlanCertificateVerdict.EnvironmentMismatch,
            PlanModelCertificateGate.Evaluate(environmentAndEvidence, bundle, Environment()));
    }

    /// <summary>凭据的 JSON 往返逐字段稳定，且非有限读数不许落盘。</summary>
    [Fact]
    public void TheCertificateRoundTripsThroughItsFileFormat()
    {
        var original = Certificate(ranking: 0.6971f, linear: 0.4971f, examples: 195);

        var restored = PlanModelCertificateSerializer.FromJson(PlanModelCertificateSerializer.ToJson(original));

        Assert.Equal(original.Version, restored.Version);
        Assert.Equal(original.CertifiedOn, restored.CertifiedOn);
        Assert.Equal(original.BundleHash, restored.BundleHash);
        Assert.Equal(original.FactsHash, restored.FactsHash);
        Assert.Equal(original.MechanicsHash, restored.MechanicsHash);
        Assert.Equal(original.ProfileId, restored.ProfileId);
        Assert.Equal(original.Loss, restored.Loss);
        Assert.Equal(original.Examples, restored.Examples);
        Assert.Equal(original.Truncated, restored.Truncated);
        Assert.Equal(original.ValidationRows, restored.ValidationRows);
        Assert.Equal(original.RankingAgreement, restored.RankingAgreement);
        Assert.Equal(original.LinearAgreement, restored.LinearAgreement);
        Assert.Equal(original.ProductionFrames, restored.ProductionFrames);
        Assert.Equal(original.ProductionGain, restored.ProductionGain);
        Assert.Equal(original.BaselineGain, restored.BaselineGain);
        Assert.Equal(original.ProductionGcdCount, restored.ProductionGcdCount);

        // 缺字段读成默认值（由判定器报告），不在反序列化时炸。
        var empty = PlanModelCertificateSerializer.FromJson("{}");
        Assert.Equal(0, empty.Version);
        Assert.True(float.IsNaN(empty.RankingAgreement));

        // 非有限读数不许进凭据：它是"实测记录"，NaN 不是一次测量。
        Assert.Throws<ArgumentException>(() =>
            PlanModelCertificateSerializer.ToJson(Certificate(ranking: float.NaN)));
    }

    // 只改一个权重的产物——用来证明"改一个数就换一个哈希"。
    private static float[] WeightsOffset(int index)
    {
        var weights = new float[PlanMlp.WeightCount];
        weights[index] = 0.25f;
        return weights;
    }
}
