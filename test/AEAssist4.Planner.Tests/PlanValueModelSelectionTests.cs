using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **训练 / validation / sealed 三桶里，validation 必须真的做一次决定。**
///
/// <para>
/// 这些用例钉的是 `PlanValueModelSelection`：它存在的唯一理由就是"分出来的桶
/// 到底有没有参与选择"。原先 `PlanDatasetSplit` 的 `Bucket.Validation` 在全仓
/// 零消费者——分桶只用来数条数，于是"训练用拟合 / validation 用于选模型 /
/// sealed 用于验收"这条流程一次都没执行过。
/// </para>
/// <para>
/// 判据不是"函数被调用过"，而是**换掉 validation 集的内容，选择结果就变**。
/// 一个只读训练集的选择器在这里会立刻红。
/// </para>
/// </summary>
public sealed class PlanValueModelSelectionTests
{
    /// <summary>造一个特征行：`[remaining, self, enemy]`。</summary>
    private static float[] Row(float remaining, float self, float enemy) => [remaining, self, enemy];

    /// <summary>
    /// **validation 误差决定胜者，训练误差不参与。** 三个候选的 validation 误差分别是
    /// 9 / 1 / 5，胜者必须是第二个；它在训练集上的误差刻意做成最差，如果实现
    /// 误用 `TrainError` 排序就会选到别的。
    /// </summary>
    [Fact]
    public void ValidationErrorPicksTheWinnerAndTrainingErrorIsOnlyReported()
    {
        var readings = new[]
        {
            new PlanValueModelReading("worst-on-validation-best-on-train", TrainError: 1f, ValidationError: 9f),
            new PlanValueModelReading("best-on-validation-worst-on-train", TrainError: 100f, ValidationError: 1f),
            new PlanValueModelReading("middling", TrainError: 5f, ValidationError: 5f)
        };

        Assert.Equal(1, PlanValueModelSelection.ChooseByValidation(readings));
    }

    /// <summary>
    /// **平局取先出现的那个**，于是把"不用模型"排在候选表第一位就等价于
    /// "线性模型要严格更好才换上去"。若平局取后者，一次浮点抖动就能让模型上位。
    /// </summary>
    [Fact]
    public void TiesGoToTheEarlierCandidateSoTheSimplerModelWins()
    {
        var readings = new[]
        {
            new PlanValueModelReading(PlanValueModelSelection.BlindName, TrainError: 4f, ValidationError: 2f),
            new PlanValueModelReading(PlanValueModelSelection.LinearName, TrainError: 1f, ValidationError: 2f)
        };

        Assert.Equal(0, PlanValueModelSelection.ChooseByValidation(readings));
    }

    /// <summary>
    /// **`NaN` 永远不赢，也不能赢**：一个没有可用标签的候选不是"误差为零"，
    /// 它根本没有被衡量过。三条候选里只有第三条可读，胜者必须是它。
    /// </summary>
    [Fact]
    public void AnUnmeasuredCandidateCanNeverWin()
    {
        var readings = new[]
        {
            new PlanValueModelReading("unmeasured-a", TrainError: float.NaN, ValidationError: float.NaN),
            new PlanValueModelReading("unmeasured-b", TrainError: 1f, ValidationError: float.NaN),
            new PlanValueModelReading("measured", TrainError: 50f, ValidationError: 50f)
        };

        Assert.Equal(2, PlanValueModelSelection.ChooseByValidation(readings));
        Assert.False(readings[0].IsSelectable);
        Assert.True(readings[2].IsSelectable);
    }

    /// <summary>
    /// **一个都量不出来时抛，而不是静默退回默认。** 那种情况意味着拆分或标签坏了，
    /// 悄悄取第一个会把一个坏数据集变成一条绿色读数。
    /// </summary>
    [Fact]
    public void AllUnmeasuredCandidatesThrowInsteadOfSilentlyDefaulting()
    {
        var readings = new[]
        {
            new PlanValueModelReading("a", float.NaN, float.NaN),
            new PlanValueModelReading("b", float.NaN, float.NaN)
        };

        Assert.Throws<ArgumentException>(() => PlanValueModelSelection.ChooseByValidation(readings));
        Assert.Throws<ArgumentException>(() => PlanValueModelSelection.ChooseByValidation([]));
    }

    /// <summary>
    /// **"不用模型"的误差就是标签自身的均方**，而线性模型的误差是
    /// `(预测 − 标签)²` 的均方。两者必须由同一个口径算出来，
    /// 否则"线性赢了多少"是两个不同单位相减。
    /// </summary>
    [Fact]
    public void TheBlindBaselineIsTheMeanSquareOfTheLabelsThemselves()
    {
        ReadOnlySpan<float> targets = [3f, 4f];

        // (9 + 16) / 2 = 12.5
        Assert.True(
            Math.Abs(PlanValueModelSelection.BlindMeanSquaredError(targets) - 12.5f) < 1e-4f,
            "the blind baseline is the mean of the squared labels");
    }

    /// <summary>
    /// **`NaN` 标签被跳过，不是当成零。** 若把不可用的样本当零误差，
    /// 一个只能预测 0 的模型会在满是 `NaN` 的集合上拿到完美分数。
    /// </summary>
    [Fact]
    public void UnlabelledSamplesAreSkippedRatherThanCountedAsZeroError()
    {
        ReadOnlySpan<float> targets = [float.NaN, 3f, float.NaN];

        Assert.True(
            Math.Abs(PlanValueModelSelection.BlindMeanSquaredError(targets) - 9f) < 1e-4f,
            "only the one labelled sample may enter the mean");

        Assert.True(
            float.IsNaN(PlanValueModelSelection.BlindMeanSquaredError([float.NaN])),
            "a set with no labelled sample has no error, so it must be NaN rather than zero");
    }

    /// <summary>
    /// **换掉 validation 集的内容，选择结果必须变。** 这条是整个文件的锚：
    /// 一个只读训练集的选择器（即"validation 零消费者"那件事的代码形状）
    /// 在这里给出的答案与这里相反，于是它会红。
    /// </summary>
    [Fact]
    public void SwappingTheValidationSetFlipsTheChoice()
    {
        // 同一对模型、同一份训练集，两份不同的 validation 集。
        var modelA = new PlanValueModelReading(PlanValueModelSelection.BlindName, TrainError: 10f, ValidationError: 1f);
        var modelB = new PlanValueModelReading(PlanValueModelSelection.LinearName, TrainError: 10f, ValidationError: 100f);

        Assert.Equal(0, PlanValueModelSelection.ChooseByValidation([modelA, modelB]));

        var flippedA = modelA with { ValidationError = 100f };
        var flippedB = modelB with { ValidationError = 1f };
        Assert.Equal(1, PlanValueModelSelection.ChooseByValidation([flippedA, flippedB]));
    }

    /// <summary>
    /// **线性模型在验证行上的误差用的是它自己的权重。** 一个在训练集上完美、
    /// 权重全是零之外的模型，在验证集上必须显示出误差，而不是复述训练误差。
    ///
    /// <para>
    /// 夹具刻意让**三列都取到不同的值**：若某一列在全部样本上恒为零，
    /// `Solve3` 会在主元 `< 1e-12` 时整组返回全零权重，那时"拟合误差很大"
    /// 是这个退化路径的结果，而不是本用例要证明的东西。
    /// </para>
    /// </summary>
    [Fact]
    public void TheMeanSquaredErrorUsesTheModelsOwnWeights()
    {
        // 目标恒等于 2 * self。三列必须**线性无关**：若 `remaining` 恰是 `self` 的倍数，
        // 正规方程奇异 ⇒ `Solve3` 走全零权重回退，"误差很大"就成了那个回退的后果。
        float[][] features = [Row(1_000f, 1f, 0f), Row(2_500f, 2f, 1f), Row(3_000f, 3f, 0f), Row(4_400f, 4f, 1f)];
        ReadOnlySpan<float> targets = [2f, 4f, 6f, 8f];
        var model = PlanLinearValue.Fit(features, targets);

        var trainError = PlanValueModelSelection.MeanSquaredError(model, features, targets);
        Assert.True(trainError < 1e-2f, $"a straight-line relation must fit exactly, got {trainError}");

        // 验证集上的标签翻倍——同一个模型现在必须报出真实误差。
        ReadOnlySpan<float> doubled = [4f, 8f, 12f, 16f];
        var validationError = PlanValueModelSelection.MeanSquaredError(model, features, doubled);
        Assert.True(validationError > 1e-3f, $"a wrong target scale must show up, got {validationError}");
    }

    /// <summary>**特征行必须是定长的**：短一行是调用方的错，不许按 0 补齐。</summary>
    [Fact]
    public void AShortFeatureRowIsRejected()
    {
        var model = PlanLinearValue.Fit([Row(1f, 1f, 1f), Row(2f, 2f, 2f), Row(3f, 3f, 3f)], [1f, 2f, 3f]);

        Assert.Throws<ArgumentOutOfRangeException>(() => model.ValueOf([1f]));
    }

    /// <summary>
    /// **"选中 blind"与"选中 linear"这两支都必须真的能走到。**
    ///
    /// <para>
    /// 这段分支原先写在 CLI 的局部函数里（`usesValue ? linearValue.ValueOf(...) : 0f`），
    /// 而实测盲搜的 validation 误差是线性模型的 29 倍
    /// （`443760.0000` vs `15195.4346`）⇒ 选择永远落在 `linear` 上 ⇒
    /// **`blind` 那一支在真实运行里一次都没有被执行过**。它看起来在那里，
    /// 但没有任何读数能作证。挪进
    /// <see cref="PlanValueModelSelection.ValueOf"/> 之后两支都能被直接调用，
    /// 这条用例把两支一起钉住。
    /// </para>
    /// </summary>
    [Fact]
    public void BothSelectableArmsProduceTheirOwnValue()
    {
        // 目标恒等于 2 * self，于是权重落在 self 这一维上，其余两维为 0。
        // 三列线性无关（理由同上一条用例），避免走到 `Solve3` 的全零回退。
        float[][] features = [Row(1_000f, 1f, 0f), Row(2_500f, 2f, 1f), Row(3_000f, 3f, 0f), Row(4_400f, 4f, 1f)];
        ReadOnlySpan<float> targets = [2f, 4f, 6f, 8f];
        var model = PlanLinearValue.Fit(features, targets);

        var query = Row(1_800f, 3f, 0f);
        var linearValue = PlanValueModelSelection.ValueOf(
            new PlanValueModelReading(PlanValueModelSelection.LinearName, 0f, 0f), model, query);

        // 3 * 2 = 6（允许拟合误差）。
        Assert.True(
            Math.Abs(linearValue - 6f) < 1e-2f,
            $"the linear arm must use the model's own weights, got {linearValue}");

        var blindValue = PlanValueModelSelection.ValueOf(
            new PlanValueModelReading(PlanValueModelSelection.BlindName, 0f, 0f), model, query);

        Assert.True(blindValue == 0f, $"the blind arm must be exactly zero, got {blindValue}");

        // 两支必须给出**不同**的答案，否则这条用例证明不了"分支真的起作用"。
        Assert.True(
            Math.Abs(linearValue - blindValue) > 1f,
            "the two arms must be distinguishable on this fixture");
    }
}
