using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **R4.2 模型 bundle 的拒载与黄金向量对账**（契约 §7.2 / §7.3）。
///
/// <para>
/// 这一组测试的全部意义是让"损坏的产物必须报错、不许 ACR 启动"变成可执行的判据。
/// 每条拒载分支都有一个**反向对照**：同样的夹具只改一处就必须被接受——否则一条
/// "任何输入都拒绝"的实现也能让正例全绿。
/// </para>
/// <para>
/// 判据清单：版本 / 形状 / 非有限值 / 环境哈希 / 缺失的黄金向量类别 / 黄金向量不符 /
/// 归一秒度 / 钉住的哈希 / 空出处。**每一档只允许一种反应：不装载。**
/// </para>
/// <para>
/// <b>这些测试也是"判据只有一处"的守护者。</b> 校验若被写进 <see cref="PlanModelBundle"/>
/// 的构造器，下面的 <c>Inspect(...)</c> 断言就会变成构造期抛异常，测试当场红——
/// 于是"看起来在检查、实际永远走不到"的分支不可能悄悄存在。
/// </para>
/// </summary>
public sealed class PlanModelBundleTests
{
    private static string Hash(char c) => new(c, 64);

    // 一个恒等归一 + 本 build 固定拓扑（两层 64）的可装载模型。
    private static PlanModelBundle Bundle(
        int hiddenCount = PlanMlp.HiddenCount,
        PlanActivation activation = PlanActivation.Relu,
        string? facts = null,
        string? mechanics = null,
        string? source = "test",
        string? labelUnit = "potency",
        IReadOnlyList<float>? weights = null,
        PlanFeatureNormalization? normalization = null,
        IReadOnlyList<PlanGoldenVector>? golden = null,
        float inputLowerBound = -1e9f,
        float inputUpperBound = 1e9f,
        float goldenTolerance = PlanModelBundle.DefaultGoldenTolerance,
        int version = PlanModelBundle.CurrentVersion,
        string? createdUtc = "2026-10-30T00:00:00.0000000Z")
    {
        var normalizationValue = normalization ?? PlanFeatureNormalization.Identity;
        var actualWeights = weights ?? ZeroWeights();

        // 黄金向量默认按**完好**的形状与权重算：本组测试里有几条故意把权重/激活/隐层宽弄坏，
        // 那种情况下必须给出一份完好的黄金向量，否则夹具本身会先被 `PlanMlp` 拒掉
        // （而"坏权重进不了 `PlanMlp`"正是它的职责）。装载器的形状判据排在黄金对账之前，
        // 所以"黄金向量是按固定拓扑算的、产物却声明别的宽"不会影响那几条测试要钉的结论。
        var goldenWeights = actualWeights.All(float.IsFinite) && actualWeights.Count == PlanMlp.WeightCount
            ? actualWeights
            : ZeroWeights();
        var goldenValue = golden ?? BuildGolden(
            normalizationValue,
            goldenWeights,
            inputLowerBound,
            inputUpperBound);
        return new PlanModelBundle(
            version,
            createdUtc,
            source,
            dirtySnapshot: false,
            hiddenCount,
            activation,
            actualWeights,
            normalizationValue,
            inputLowerBound,
            inputUpperBound,
            labelUnit,
            computeBudgetMicroseconds: 800,
            nodeBudget: 512,
            facts ?? Hash('a'),
            mechanics ?? Hash('b'),
            goldenTolerance,
            goldenValue);
    }

    private static PlanModelLoadEnvironment Environment(string? facts = null, string? mechanics = null, string? pinned = null) =>
        new(facts ?? Hash('a'), mechanics ?? Hash('b'), pinned);

    // 全零权重：输出恒等于 outputBias（0），于是黄金向量的期望值也是 0——
    // 这刻意让"隐层偏置没被加上"这类错误看不出来，所以另写一条非零权重的测试。
    private static float[] ZeroWeights() => new float[PlanMlp.WeightCount];

    // 一组非零权重：两层偏置都非零、输出权重非零，于是任何"漏加某一项"或"漏掉某一层"
    // 的实现都会给出不同读数。
    private static float[] WeightsWithBias()
    {
        var weights = new float[PlanMlp.WeightCount];
        for (var index = 0; index < weights.Length; index++)
            weights[index] = 0.01f * (index + 1);
        return weights;
    }

    // 用与装载**完全相同**的流程（归一化 → 前向）算黄金向量，即"导出时算的"。
    // `activationForGolden` 与 `weightsForGolden` 允许与产物不同：本组里"产物坏了"的那几条
    // 要的是一份**完好**的黄金向量，否则夹具会先被 `PlanMlp` 拒掉。
    private static PlanGoldenVector[] BuildGolden(
        PlanFeatureNormalization normalization,
        IReadOnlyList<float> weights,
        float lower,
        float upper)
    {
        var mlp = new PlanMlp([.. weights]);
        var kinds = new[]
        {
            PlanGoldenVectorKind.Sample,
            PlanGoldenVectorKind.MissingInput,
            PlanGoldenVectorKind.Saturated,
            PlanGoldenVectorKind.Zero
        };

        var vectors = new PlanGoldenVector[kinds.Length];
        for (var index = 0; index < kinds.Length; index++)
        {
            var features = new float[PlanFeatures.Count];
            var mask = new byte[PlanFeatures.MaskBytes];
            switch (kinds[index])
            {
                case PlanGoldenVectorKind.Sample:
                    for (var i = 0; i < features.Length; i++)
                        features[i] = 1f + i * 0.25f;
                    break;
                case PlanGoldenVectorKind.MissingInput:
                    // 掩码置上：这一行里有读不到的量。
                    mask[0] = 0xFF;
                    mask[1] = 0x07;
                    break;
                case PlanGoldenVectorKind.Saturated:
                    for (var i = 0; i < features.Length; i++)
                        features[i] = upper;
                    break;
                case PlanGoldenVectorKind.Zero:
                    break;
            }

            var row = (float[])features.Clone();
            normalization.Apply(row);
            vectors[index] = new PlanGoldenVector(features, mask, mlp.Forward(row), kinds[index]);
        }

        return vectors;
    }

    /// <summary>正常产物被接受，且 `Load` 交回的模型保留它的身份。</summary>
    [Fact]
    public void AWellFormedBundleIsAccepted()
    {
        var bundle = Bundle();

        Assert.Equal(PlanBundleVerdict.Accepted, PlanModelBundleLoader.Inspect(bundle, Environment()));

        var model = PlanModelBundleLoader.Load(bundle, Environment());
        Assert.Equal(bundle.Hash, model.Hash);
        Assert.Equal(bundle.HiddenCount, model.HiddenCount);
        Assert.Same(bundle, model.Bundle);
    }

    /// <summary>版本不符 → 拒绝，且理由是版本（处置 = 重新导出）。</summary>
    [Fact]
    public void AnUnknownVersionIsRejected()
    {
        var verdict = PlanModelBundleLoader.Inspect(
            Bundle(version: PlanModelBundle.CurrentVersion + 1),
            Environment());

        Assert.Equal(PlanBundleRejection.Version, verdict.Rejection);

        // 反向对照：版本号不变时同一份产物必须被接受。
        Assert.True(PlanModelBundleLoader.Inspect(Bundle(), Environment()).IsAccepted);
    }

    /// <summary>权重条数与拓扑不符 → 拒绝（形状）。</summary>
    [Fact]
    public void AWeightCountThatDoesNotMatchTheShapeIsRejected()
    {
        var weights = new float[PlanMlp.WeightCount + 1];

        var verdict = PlanModelBundleLoader.Inspect(Bundle(weights: weights), Environment());

        Assert.Equal(PlanBundleRejection.Shape, verdict.Rejection);
        Assert.Contains("needs", verdict.Detail ?? string.Empty, StringComparison.Ordinal);
    }

    /// <summary>含 NaN 的权重 → 拒绝（非有限），且**不是**在第一次前向时才炸。</summary>
    [Fact]
    public void ANonFiniteWeightIsRejected()
    {
        var weights = ZeroWeights();
        weights[3] = float.NaN;

        Assert.Equal(
            PlanBundleRejection.NonFinite,
            PlanModelBundleLoader.Inspect(Bundle(weights: weights), Environment()).Rejection);

        // 无穷也一样。
        weights[3] = float.PositiveInfinity;
        Assert.Equal(
            PlanBundleRejection.NonFinite,
            PlanModelBundleLoader.Inspect(Bundle(weights: weights), Environment()).Rejection);
    }

    /// <summary>事实/机制哈希不符 → 拒绝（环境不匹配），处置是重新导出。</summary>
    [Fact]
    public void AnEnvironmentMismatchIsRejected()
    {
        var bundle = Bundle();

        Assert.Equal(
            PlanBundleRejection.EnvironmentMismatch,
            PlanModelBundleLoader.Inspect(bundle, Environment(facts: Hash('c'))).Rejection);
        Assert.Equal(
            PlanBundleRejection.EnvironmentMismatch,
            PlanModelBundleLoader.Inspect(bundle, Environment(mechanics: Hash('d'))).Rejection);
    }

    /// <summary>缺少"缺值"或"饱和"类的黄金向量 → 拒绝（**不接受只有正常样本的产物**）。</summary>
    [Fact]
    public void AMissingGoldenCategoryIsRejected()
    {
        var complete = BuildGolden(PlanFeatureNormalization.Identity, ZeroWeights(), -1e9f, 1e9f);

        var withoutMissing = Array.FindAll(complete, vector => vector.Kind != PlanGoldenVectorKind.MissingInput);
        Assert.Equal(
            PlanBundleRejection.GoldenMissing,
            PlanModelBundleLoader.Inspect(Bundle(golden: withoutMissing), Environment()).Rejection);

        var withoutSaturated = Array.FindAll(complete, vector => vector.Kind != PlanGoldenVectorKind.Saturated);
        Assert.Equal(
            PlanBundleRejection.GoldenMissing,
            PlanModelBundleLoader.Inspect(Bundle(golden: withoutSaturated), Environment()).Rejection);

        // 一条都没有是另一条分支（"完全无法对账"），同样拒。
        Assert.Equal(
            PlanBundleRejection.GoldenMissing,
            PlanModelBundleLoader.Inspect(Bundle(golden: []), Environment()).Rejection);

        // 反向对照：完整的那份必须被接受。
        Assert.True(PlanModelBundleLoader.Inspect(Bundle(golden: complete), Environment()).IsAccepted);
    }

    /// <summary>
    /// **黄金向量对不上 → 拒绝**：那是"两份前向不是同一条"的信号。
    ///
    /// <para>
    /// 造法：先按一组权重算好黄金向量，再换一组权重。这正是"训练器 / 包内推理两份代码对不上"
    /// 的形状——**唯一能发现它的就是这条对账**。
    /// </para>
    /// </summary>
    [Fact]
    public void AGoldenMismatchIsRejected()
    {
        // 非零权重才让对账有意义：全零权重下两条不同的前向仍然给出同一个 0。
        var good = WeightsWithBias();
        var golden = BuildGolden(PlanFeatureNormalization.Identity, good, -1e9f, 1e9f);

        var tampered = (float[])good.Clone();
        tampered[0] += 10f;

        var verdict = PlanModelBundleLoader.Inspect(Bundle(weights: tampered, golden: golden), Environment());

        Assert.Equal(PlanBundleRejection.GoldenMismatch, verdict.Rejection);
        Assert.Contains("the two forwards are not the same one", verdict.Detail ?? string.Empty, StringComparison.Ordinal);

        // 反向对照：原封不动的那份必须被接受。
        Assert.True(PlanModelBundleLoader.Inspect(Bundle(weights: good, golden: golden), Environment()).IsAccepted);
    }

    /// <summary>
    /// **归一秒度为 0 → 拒绝**。这是"读不到的列方差为 0"那个真实形状：
    /// 不拒的话 <c>(x−mean)/0</c> 会把整行污染成 NaN，症状是"模型输出恒为 NaN"。
    /// </summary>
    [Fact]
    public void AZeroNormalizationScaleIsRejected()
    {
        var scale = new float[PlanFeatures.Count];
        Array.Fill(scale, 1f);
        scale[17] = 0f;
        var normalization = new PlanFeatureNormalization(new float[PlanFeatures.Count], scale);

        Assert.Equal(
            PlanBundleRejection.Normalization,
            PlanModelBundleLoader.Inspect(Bundle(normalization: normalization), Environment()).Rejection);

        // 负尺度同样拒（那不是"换方向"，那是归一化算错了）。
        scale[17] = -1f;
        Assert.Equal(
            PlanBundleRejection.Normalization,
            PlanModelBundleLoader.Inspect(Bundle(normalization: normalization), Environment()).Rejection);
    }

    /// <summary>输入超界 → 抛（不静默裁剪到边界上）。</summary>
    [Fact]
    public void AnOutOfBoundsInputIsRejected()
    {
        var model = PlanModelBundleLoader.Load(Bundle(inputLowerBound: -10f, inputUpperBound: 10f), Environment());
        var features = new float[PlanFeatures.Count];
        features[0] = 11f;

        var exception = Assert.Throws<InvalidDataException>(() => model.Evaluate(features));
        Assert.Contains("outside the declared range", exception.Message, StringComparison.Ordinal);

        // 边界本身是允许的（闭区间），否则"上界"就少了一格。
        features[0] = 10f;
        _ = model.Evaluate(features);

        // 非有限输入也抛：`NaN` 永远不是"在范围内"。
        features[0] = float.NaN;
        Assert.Throws<InvalidDataException>(() => model.Evaluate(features));
    }

    /// <summary>外部钉住的哈希不符 → 拒绝。</summary>
    [Fact]
    public void APinnedHashMismatchIsRejected()
    {
        var bundle = Bundle();

        Assert.Equal(
            PlanBundleRejection.HashMismatch,
            PlanModelBundleLoader.Inspect(bundle, Environment(pinned: Hash('f'))).Rejection);

        // 反向对照：钉住正确的哈希必须通过。
        Assert.True(PlanModelBundleLoader.Inspect(bundle, Environment(pinned: bundle.Hash)).IsAccepted);
    }

    /// <summary>哈希只取决于内容：换导出时刻不换哈希，换一个权重就换哈希。</summary>
    [Fact]
    public void TheHashCoversContentAndNotTheExportStamp()
    {
        var first = Bundle();
        var second = Bundle(weights: WeightsWithBias());

        Assert.NotEqual(first.Hash, second.Hash);

        // 同一个内容、不同导出时刻 ⇒ 同一个哈希（导出时刻不是内容）。
        var reassigned = Bundle(createdUtc: "2027-01-01T00:00:00.0000000Z");
        Assert.Equal(first.Hash, reassigned.Hash);
    }

    /// <summary>
    /// **装载用的容差是代码声明的，不是产物自报的。**
    ///
    /// <para>
    /// 一份把容差写成 <c>1e9</c> 的产物若能用它自己的容差自证清白，那这条判据就等于没有。
    /// </para>
    /// </summary>
    [Fact]
    public void TheToleranceComesFromTheLoadEnvironmentNotFromTheBundle()
    {
        var good = WeightsWithBias();
        var golden = BuildGolden(PlanFeatureNormalization.Identity, good, -1e9f, 1e9f);

        var tampered = (float[])good.Clone();
        tampered[0] += 0.5f;

        // 产物自报一个巨大的容差：装载期仍然用环境给的默认容差，于是必须拒。
        var loose = Bundle(weights: tampered, golden: golden, goldenTolerance: 1e9f);
        Assert.Equal(
            PlanBundleRejection.GoldenMismatch,
            PlanModelBundleLoader.Inspect(loose, Environment()).Rejection);

        // 环境放宽才允许通过——证明拒的原因确实是容差，而不是别的什么。
        //
        // 为什么是 1e20 而不是随手一个"很大"：`BuildGolden` 的 `Saturated` 向量把 68 个输入全部按
        // 上界（默认 1e9）填满，两层 64 宽的前向会把它放大到约 3.4e19，而 float32 在那个量级上的
        // ulp 已经是 1e12 量级。任何小于 ulp 的绝对容差都会拒绝一份**正确**的产物，所以这里的"宽松"
        // 必须比输出本身还大。生产产物的标签是威力量级（几百），这个天文数字只在测试夹具里出现。
        var permissive = Environment() with { GoldenTolerance = 1e20f };
        var permissiveVerdict = PlanModelBundleLoader.Inspect(loose, permissive);
        Assert.True(permissiveVerdict.IsAccepted, $"a permissive tolerance still rejected the bundle: {permissiveVerdict.Detail}");
    }

    /// <summary>装载失败必须是抛：`Load` 不给调用方"尽力而为地读下去"的机会。</summary>
    [Fact]
    public void LoadThrowsInsteadOfReturningAPartialModel()
    {
        var bundle = Bundle();

        var exception = Assert.Throws<InvalidDataException>(
            () => PlanModelBundleLoader.Load(bundle, Environment(facts: Hash('c'))));
        Assert.Contains("rejected", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>全零向量那一类必须存在之外的判别：隐层偏置被漏掉时它会露馅。</summary>
    [Fact]
    public void TheZeroVectorCatchesADroppedHiddenBias()
    {
        // 权重里隐层偏置非零、输出权重非零：全零输入下的输出就是 `w₂ · relu(b₁) + b₂`，
        // 一个漏加 b₁ 的前向会给出另一个值。
        var weights = WeightsWithBias();
        var golden = BuildGolden(PlanFeatureNormalization.Identity, weights, -1e9f, 1e9f);
        var zero = Array.Find(golden, vector => vector.Kind == PlanGoldenVectorKind.Zero);

        Assert.NotEqual(0f, zero.Expected);
        Assert.True(PlanModelBundleLoader.Inspect(Bundle(weights: weights, golden: golden), Environment()).IsAccepted);
    }

    /// <summary>激活函数必须进哈希：同一份权重换个激活就是另一个模型。</summary>
    [Fact]
    public void TheActivationIsPartOfTheHash()
    {
        var weights = WeightsWithBias();
        var relu = Bundle(weights: weights, activation: PlanActivation.Relu);
        var tanh = Bundle(weights: weights, activation: PlanActivation.Tanh);

        // 两份产物**都装不进去**（激活固定 relu），但它们仍是不同的模型身份——
        // 哈希必须先把这件事说清楚，否则"改了激活但哈希不变"会让拒载机制失效。
        Assert.NotEqual(relu.Hash, tanh.Hash);
        Assert.Contains("activation=1", tanh.ToCanonicalString(), StringComparison.Ordinal);
    }

    /// <summary>不认识的激活档 → 拒载，且**在构造 `PlanMlp` 之前**（否则会先炸出无关异常）。</summary>
    [Fact]
    public void AnUnrecognisedActivationIsRejectedBeforeAnyForward()
    {
        var verdict = PlanModelBundleLoader.Inspect(Bundle(activation: (PlanActivation)200), Environment());

        Assert.Equal(PlanBundleRejection.Shape, verdict.Rejection);
        // 理由串现在比对的是"本 build 的固定激活"，所以它报的是不匹配而不是"不认识"。
        // 这一点刻意保留：`Inspect` 不该去猜一个未知枚举值叫什么名字。
        Assert.Contains("activation 200 is not the fixed", verdict.Detail ?? string.Empty, StringComparison.Ordinal);

        // 解析口对"不认识"负责：不认识的名字不许被当成 relu。
        Assert.Throws<InvalidDataException>(() => PlanActivations.Parse("swish"));
        Assert.Equal(PlanActivation.Tanh, PlanActivations.Parse("tanh"));
    }

    /// <summary>
    /// **拓扑是固定的**：声明别的隐层宽的产物一律拒载，不论那个宽度本身是否"合理"。
    ///
    /// <para>
    /// 这条取代了原先的"宽度越界才拒"。区别是要回答的问题变了：以前问"这个宽度物理上可行吗"，
    /// 现在问"这份产物是不是给这一版代码的"。后者不能靠区间回答——64 与 128 都在旧区间里，
    /// 但只有 64 是本 build 的形状。
    /// </para>
    /// </summary>
    [Fact]
    public void ADeclaredTopologyOtherThanTheFixedOneIsRejected()
    {
        Assert.Equal(
            PlanBundleRejection.Shape,
            PlanModelBundleLoader.Inspect(Bundle(hiddenCount: 0), Environment()).Rejection);
        Assert.Equal(
            PlanBundleRejection.Shape,
            PlanModelBundleLoader.Inspect(Bundle(hiddenCount: PlanMlp.HiddenCount * 2), Environment()).Rejection);

        // 反向对照：声明本 build 拓扑的同一份产物必须被接受——否则上两条会因为"全都拒"而假绿。
        Assert.True(PlanModelBundleLoader.Inspect(Bundle(), Environment()).IsAccepted);
    }

    /// <summary>出处/单位/哈希为空 → 拒绝（那些字段进哈希，也进追溯）。</summary>
    [Fact]
    public void AnEmptyProvenanceIsRejected()
    {
        Assert.Equal(
            PlanBundleRejection.Shape,
            PlanModelBundleLoader.Inspect(Bundle(source: "  "), Environment()).Rejection);
        Assert.Equal(
            PlanBundleRejection.Shape,
            PlanModelBundleLoader.Inspect(Bundle(labelUnit: null), Environment()).Rejection);
        Assert.Equal(
            PlanBundleRejection.Shape,
            PlanModelBundleLoader.Inspect(Bundle(facts: ""), Environment()).Rejection);
        Assert.Equal(
            PlanBundleRejection.Shape,
            PlanModelBundleLoader.Inspect(Bundle(mechanics: "  "), Environment()).Rejection);
    }

    /// <summary>null 产物 → 拒绝而不是 NRE。</summary>
    [Fact]
    public void ANullBundleIsRejected()
    {
        Assert.Equal(PlanBundleRejection.Shape, PlanModelBundleLoader.Inspect(null, Environment()).Rejection);
    }

    /// <summary>
    /// **模型的估值路径与黄金向量的算法是同一套**：装载后拿黄金向量再跑一遍必须复现。
    ///
    /// <para>
    /// 这条与 `AGoldenMismatchIsRejected` 是两件事：那条测"对不上会拒"，
    /// 这条测"对得上意味着真的算得对"——否则对账可能只是在比两个同样的错误。
    /// </para>
    /// </summary>
    [Fact]
    public void TheLoadedModelReproducesEveryGoldenVector()
    {
        var weights = WeightsWithBias();
        var golden = BuildGolden(PlanFeatureNormalization.Identity, weights, -1e9f, 1e9f);
        var model = PlanModelBundleLoader.Load(Bundle(weights: weights, golden: golden), Environment());

        foreach (var vector in golden)
        {
            var actual = model.Evaluate(vector.Features);
            Assert.Equal(vector.Expected, actual, 5);
        }
    }

    /// <summary>
    /// **保存 → 读回 → 装载**：黄金向量与权重必须逐位一致。
    ///
    /// <para>
    /// 契约 §7.3："导出/构建期验证完整性与保存/重载推理一致。"这条测试钉的就是那句话——
    /// 但真正要防的不是"JSON 坏了"，而是"落盘与读回走的两条路各自做了点小变换"
    /// （例如某一侧把权重截断成 <c>float</c>、另一侧留成了 <c>double</c>）。
    /// 所以判据是**内容哈希相同**，不是"能读回来"。
    /// </para>
    /// </summary>
    [Fact]
    public void ARoundTripKeepsTheHashAndTheGoldenVectors()
    {
        var weights = WeightsWithBias();
        var golden = BuildGolden(PlanFeatureNormalization.Identity, weights, -1e9f, 1e9f);
        var original = Bundle(hiddenCount: PlanMlp.HiddenCount, weights: weights, golden: golden);

        var restored = PlanModelBundleSerializer.FromJson(PlanModelBundleSerializer.ToJson(original));

        Assert.Equal(original.Hash, restored.Hash);
        Assert.Equal(original.HiddenCount, restored.HiddenCount);
        Assert.Equal(original.Activation, restored.Activation);
        Assert.Equal(original.GoldenTolerance, restored.GoldenTolerance);

        // `Golden` 在产物类型上是可空的（那是"文件可能半截"的表达），装载器负责拒掉那种；
        // 这里既然已经往返成功，就先钉住"非空"再逐条比。
        Assert.NotNull(original.Golden);
        Assert.NotNull(restored.Golden);
        Assert.Equal(original.Golden.Count, restored.Golden.Count);
        for (var index = 0; index < original.Golden.Count; index++)
        {
            Assert.Equal(original.Golden[index].Expected, restored.Golden[index].Expected);
            Assert.Equal(original.Golden[index].Mask, restored.Golden[index].Mask);
        }

        // 读回来的那份仍然是**可装载**的，且估值起点一致。
        var model = PlanModelBundleLoader.Load(restored, Environment());
        Assert.Equal(original.Hash, model.Hash);

        // 反向对照：把权重改一个最低位，哈希必须变——证明上面那条相等不是"哈希恒等"。
        var tamperedWeights = (float[])weights.Clone();
        tamperedWeights[0] = BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(tamperedWeights[0]) + 1);
        var tampered = Bundle(hiddenCount: PlanMlp.HiddenCount, weights: tamperedWeights, golden: golden);
        Assert.NotEqual(original.Hash, PlanModelBundleSerializer.FromJson(PlanModelBundleSerializer.ToJson(tampered)).Hash);
    }

    /// <summary>
    /// **非有限值连落盘都做不到**：BCL 的 JSON 写出会拒。
    ///
    /// <para>
    /// 这是"坏数据不可能一路走到装载期"的前半句。它成立的理由不是我们写了什么检查，
    /// 而是<b>没有</b>把 <c>JsonNumberHandling.AllowNamedFloatingPointLiterals</c> 打开。
    /// 这条测试的作用是让"有人顺手加上那个开关"变成一次红灯。
    /// </para>
    /// </summary>
    [Fact]
    public void ANonFiniteWeightCannotBeSerializedAtAll()
    {
        var weights = ZeroWeights();
        weights[0] = float.NaN;

        Assert.Throws<ArgumentException>(
            () => PlanModelBundleSerializer.ToJson(Bundle(weights: weights)));
    }

    /// <summary>读不懂的文本 → `InvalidDataException`，而不是一个半成品产物。</summary>
    [Fact]
    public void UnreadableJsonIsRejected()
    {
        Assert.Throws<InvalidDataException>(() => PlanModelBundleSerializer.FromJson("{ this is not json"));
        Assert.Throws<InvalidDataException>(() => PlanModelBundleSerializer.FromJson("null"));
    }

    /// <summary>文件往返还必须过装载器：**保存不代表合格**。</summary>
    [Fact]
    public void AFileRoundTripStillGoesThroughTheLoader()
    {
        var bundle = Bundle();
        var path = Path.Combine(Path.GetTempPath(), $"plan-model-{Guid.NewGuid():N}.json");
        try
        {
            PlanModelBundleSerializer.Save(bundle, path);
            var restored = PlanModelBundleSerializer.LoadFile(path);

            Assert.Equal(bundle.Hash, restored.Hash);
            Assert.True(PlanModelBundleLoader.Inspect(restored, Environment()).IsAccepted);

            // 换一个环境读同一份文件：装载器必须拒——文件本身没有"我是对的"这个属性。
            Assert.Equal(
                PlanBundleRejection.EnvironmentMismatch,
                PlanModelBundleLoader.Inspect(restored, Environment(facts: Hash('e'))).Rejection);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
