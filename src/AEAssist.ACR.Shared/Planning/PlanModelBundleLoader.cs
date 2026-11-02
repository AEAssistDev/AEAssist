namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **模型 bundle 的唯一装载入口**：先做全部拒载判据，再交出一份可估值的模型。
///
/// <para>
/// 契约 §7.3："初始化只做必要的格式、维度、版本/特征、hash 和有限值检查……
/// 统一预期为'报错，ACR 不启动'。不为每种错误设计恢复分支。"
/// </para>
/// <para>
/// <b>为什么是静态类而不是 bundle 上的实例方法。</b> 判据里有一半（当前版本、当前容差、
/// 钉住的哈希）**不在产物里**。把它们做成实例方法，就等于让产物参与定义
/// "它自己算不算合格"。
/// </para>
/// <para>
/// <b>判据的顺序是刻意的</b>：先判版本/形状/有限性（"这半截字节读出来像不像一个模型"），
/// 再判环境（"它属于这个世界吗"），最后判黄金向量（"两份前向是不是同一条"）。
/// 顺序反了会给出误导性的理由——一份被截断的产物不该被报成"环境不匹配"，
/// 因为重新导出也修不好它。
/// </para>
/// <para>
/// **所有判据都只在这里**。<see cref="PlanModelBundle"/> 的构造器不校验任何数据，
/// 于是本方法里的每一条分支都真的可以被构造出来并被执行到——不存在
/// "看起来在检查、实际永远走不到"的装饰性判据。
/// </para>
/// </summary>
public static class PlanModelBundleLoader
{
    /// <summary>
    /// 判定：给出拒绝理由，或接受。**永不返回"部分可用"的模型**。
    /// </summary>
    public static PlanBundleVerdict Inspect(PlanModelBundle? bundle, in PlanModelLoadEnvironment environment)
    {
        if (bundle is null)
            return Reject(PlanBundleRejection.Shape, "the bundle is null");

        try
        {
            environment.Validate();
        }
        catch (Exception exception) when (exception is ArgumentException or ArgumentOutOfRangeException)
        {
            return Reject(PlanBundleRejection.Version, "the load environment is not well-formed: " + exception.Message);
        }

        // ① 版本：这份产物是给别的一版代码的。
        if (bundle.Version != PlanModelBundle.CurrentVersion)
        {
            return Reject(
                PlanBundleRejection.Version,
                $"bundle version {bundle.Version} is not this build's ({PlanModelBundle.CurrentVersion})");
        }

        // ② 出处与单位不能是空的：它们进哈希，也进拒绝理由。
        if (string.IsNullOrWhiteSpace(bundle.Source))
            return Reject(PlanBundleRejection.Shape, "the bundle does not name its source");
        if (string.IsNullOrWhiteSpace(bundle.LabelUnit))
            return Reject(PlanBundleRejection.Shape, "the bundle does not declare a label unit");
        if (string.IsNullOrWhiteSpace(bundle.FactsHash))
            return Reject(PlanBundleRejection.Shape, "the bundle does not carry a facts hash");
        if (string.IsNullOrWhiteSpace(bundle.MechanicsHash))
            return Reject(PlanBundleRejection.Shape, "the bundle does not carry a mechanics hash");

        // ②b 认证等级必须是**已知的**枚举值。未知值不能按 "None/Development" 读：
        // 那会把一份将来才有的等级（比如 Required）静默降级成 dev，而两边都自洽。
        // 注意：**dev 产物本身是可以装载的**——装载回答"这个文件能不能被读成一份模型"，
        // 不回答"它该不该当生产估值来源"。后者由 `BardModelBundleResource.LoadForProduction` 判。
        if (bundle.Certification is not (PlanModelCertification.Development or PlanModelCertification.Certified))
        {
            return Reject(
                PlanBundleRejection.Shape,
                $"certification {(byte)bundle.Certification} is not a known level");
        }

        // ③ 拓扑：**形状是固定的，不是可选的**。计划 §7.2 第 5 条把"两层 64 单元"写成
        // 目标本身，所以一份声明了别的拓扑的产物不是"另一种模型"，而是给别的一版代码的。
        // 这里刻意不留"任意隐层宽"的后门：留了它，"验证误差比线性好多少"就多出一个
        // 无人登记的调节旋钮，而 W4 要回答的正是"这个函数类够不够"。
        if (bundle.HiddenCount != PlanMlp.HiddenCount)
        {
            return Reject(
                PlanBundleRejection.Shape,
                $"hidden width {bundle.HiddenCount} is not the fixed {PlanMlp.HiddenCount}x{PlanMlp.HiddenLayerCount} topology");
        }

        var expectedWeights = PlanMlp.WeightCount;
        if (bundle.Weights is null)
            return Reject(PlanBundleRejection.Shape, "the bundle carries no weights");

        if (bundle.Weights.Count != expectedWeights)
        {
            return Reject(
                PlanBundleRejection.Shape,
                $"bundle carries {bundle.Weights.Count} weights, the two-layer topology needs {expectedWeights}");
        }

        // ④ 激活：**同样固定**。前向只实现 relu，一份声明 tanh 的产物在推理端会静默按
        // relu 算——那是"训练时 tanh、推理时 relu"这个经典错误的产物形态。
        if (bundle.Activation != PlanMlp.TopologyActivation)
        {
            return Reject(
                PlanBundleRejection.Shape,
                $"activation {(byte)bundle.Activation} is not the fixed {(byte)PlanMlp.TopologyActivation}");
        }

        // ⑤ 归一统计：长度、有限性、尺度为正。
        if (bundle.Normalization.Mean is null || bundle.Normalization.Mean.Length != PlanFeatures.Count)
            return Reject(PlanBundleRejection.Shape, $"normalization mean must carry {PlanFeatures.Count} entries");
        if (bundle.Normalization.Scale is null || bundle.Normalization.Scale.Length != PlanFeatures.Count)
            return Reject(PlanBundleRejection.Shape, $"normalization scale must carry {PlanFeatures.Count} entries");

        // ⑥ 有限性：权重、均值、尺度、黄金期望值，逐条查。
        for (var index = 0; index < bundle.Weights.Count; index++)
        {
            if (!float.IsFinite(bundle.Weights[index]))
                return Reject(PlanBundleRejection.NonFinite, $"weight {index} is not finite");
        }

        for (var index = 0; index < PlanFeatures.Count; index++)
        {
            if (!float.IsFinite(bundle.Normalization.Mean[index]))
                return Reject(PlanBundleRejection.NonFinite, $"normalization mean {index} is not finite");
            if (!float.IsFinite(bundle.Normalization.Scale[index]))
                return Reject(PlanBundleRejection.NonFinite, $"normalization scale {index} is not finite");
        }

        // 尺度必须严格为正：0 会让归一化产生无穷，而症状是"模型输出恒为 NaN"。
        // 这一条单独一档，因为它要的是"重新算统计"，不是"重新训练"。
        for (var index = 0; index < PlanFeatures.Count; index++)
        {
            if (bundle.Normalization.Scale[index] <= 0f)
            {
                return Reject(
                    PlanBundleRejection.Normalization,
                    $"normalization scale {index} must be positive, got {Format(bundle.Normalization.Scale[index])}");
            }
        }

        // ⑦ 上下界与预算。
        if (!float.IsFinite(bundle.InputLowerBound)
            || !float.IsFinite(bundle.InputUpperBound)
            || bundle.InputUpperBound <= bundle.InputLowerBound)
        {
            return Reject(
                PlanBundleRejection.Shape,
                $"input bounds must be finite and ordered, got [{Format(bundle.InputLowerBound)}, {Format(bundle.InputUpperBound)}]");
        }

        if (bundle.ComputeBudgetMicroseconds < 0)
            return Reject(PlanBundleRejection.Shape, $"compute budget must not be negative, got {bundle.ComputeBudgetMicroseconds}");
        if (bundle.NodeBudget < 0)
            return Reject(PlanBundleRejection.Shape, $"node budget must not be negative, got {bundle.NodeBudget}");

        // ⑧ 环境：产物属于这个世界吗。
        if (!string.Equals(bundle.FactsHash, environment.FactsHash, StringComparison.Ordinal))
        {
            return Reject(
                PlanBundleRejection.EnvironmentMismatch,
                $"bundle was exported against facts {bundle.FactsHash}, this build is {environment.FactsHash}");
        }

        if (!string.Equals(bundle.MechanicsHash, environment.MechanicsHash, StringComparison.Ordinal))
        {
            return Reject(
                PlanBundleRejection.EnvironmentMismatch,
                $"bundle was exported against mechanics {bundle.MechanicsHash}, this build is {environment.MechanicsHash}");
        }

        // ⑨ 外部钉住的内容哈希。
        if (environment.PinnedHash is not null
            && !string.Equals(bundle.Hash, environment.PinnedHash, StringComparison.Ordinal))
        {
            return Reject(
                PlanBundleRejection.HashMismatch,
                $"bundle hash {bundle.Hash} does not match the pinned {environment.PinnedHash}");
        }

        // ⑩ 黄金向量：形状 → 类别覆盖 → 逐条对账（用**代码声明的**容差）。
        if (bundle.Golden is null || bundle.Golden.Count == 0)
        {
            return Reject(
                PlanBundleRejection.GoldenMissing,
                "the bundle carries no golden vectors, so a reload cannot be reconciled");
        }

        for (var index = 0; index < bundle.Golden.Count; index++)
        {
            var vector = bundle.Golden[index];
            if (vector.Features is null || vector.Features.Length != PlanFeatures.Count)
                return Reject(PlanBundleRejection.Shape, $"golden vector {index} must carry {PlanFeatures.Count} features");
            if (vector.Mask is null || vector.Mask.Length != PlanFeatures.MaskBytes)
                return Reject(PlanBundleRejection.Shape, $"golden vector {index} must carry a {PlanFeatures.MaskBytes}-byte mask");
            if (!float.IsFinite(vector.Expected))
                return Reject(PlanBundleRejection.NonFinite, $"golden vector {index} carries a non-finite expectation");
        }

        foreach (var kind in RequiredGoldenKinds)
        {
            var found = false;
            for (var index = 0; index < bundle.Golden.Count; index++)
            {
                if (bundle.Golden[index].Kind == kind)
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                return Reject(
                    PlanBundleRejection.GoldenMissing,
                    $"no golden vector of kind '{kind}'; a reload without it cannot tell a broken forward from a healthy one");
            }
        }

        var mlp = new PlanMlp([.. bundle.Weights]);
        var row = new float[PlanFeatures.Count];
        for (var index = 0; index < bundle.Golden.Count; index++)
        {
            var vector = bundle.Golden[index];
            vector.Features.CopyTo(row, 0);
            bundle.Normalization.Apply(row);
            var actual = mlp.Forward(row);
            var error = MathF.Abs(actual - vector.Expected);
            if (!(error <= environment.GoldenTolerance))
            {
                return Reject(
                    PlanBundleRejection.GoldenMismatch,
                    string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $"golden vector {index} ({vector.Kind}) expected {vector.Expected:R} but the reload produced {actual:R} (|diff|={error:R} > {environment.GoldenTolerance:R}); the two forwards are not the same one"));
            }
        }

        return PlanBundleVerdict.Accepted;
    }

    /// <summary>
    /// 装载：拒绝就**抛**，接受就返回一份可估值的模型。
    ///
    /// <para>
    /// 生产路径唯一该用的入口。返回 `null` 或一个 `bool` 都会在实践中变成"尽力而为地读下去"。
    /// </para>
    /// </summary>
    /// <exception cref="InvalidDataException">任何一条拒载判据不成立。</exception>
    public static LoadedPlanModel Load(PlanModelBundle? bundle, in PlanModelLoadEnvironment environment)
    {
        Inspect(bundle, environment).ThrowIfRejected();
        // `ThrowIfRejected` 只保证"判定通过"，编译器看不到它对可空性的影响，
        // 所以这里显式取一次非空引用。**不要**改成 `bundle!`：那会把"校验真的跑过"
        // 这件事从代码里抹掉，而这个方法存在的全部理由就是"校验没通过就不返回模型"。
        var accepted = bundle ?? throw new InvalidDataException("the bundle is null");
        var weights = accepted.Weights ?? throw new InvalidDataException("the bundle carries no weights");
        var model = new PlanMlp([.. weights]);
        return LoadedPlanModel.Create(accepted, model);
    }

    // 加载时必须有这两类向量——只拿正常样本对账会漏掉"隐层偏置没加上"这类错误。
    private static readonly PlanGoldenVectorKind[] RequiredGoldenKinds =
        [PlanGoldenVectorKind.MissingInput, PlanGoldenVectorKind.Saturated];

    private static PlanBundleVerdict Reject(PlanBundleRejection rejection, string detail) => new(rejection, detail);

    private static string Format(float value) => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
}
