using System.Reflection;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;

namespace AEAssist.ACR.BardAI;

/// <summary>
/// **值模型产物的启动装载**：把嵌入 DLL 的 bundle 跑一遍装载器，坏产物就让包起不来。
///
/// <para>
/// 这条接线是 W4 的一条硬退出判据，而在它存在之前那句判据是**假的**：
/// <see cref="PlanModelBundleLoader.Load"/> 当时没有任何生产调用方，
/// 于是"坏形状/非有限/hash 错直接报错、不启动 ACR"只是一句设计意图——
/// 一份被改坏的 bundle 会被安静地忽略，ACR 照常起来、照常用别的估值跑。
/// </para>
/// <para>
/// <b>只在初始化时校验一次</b>：本类型在 <see cref="BardAiPackageEntry.CreateRotation"/> 里被调用，
/// 每次重建 rotation 都重新装载（热重载之后要重验）。装载之后每帧推理只读
/// <see cref="LoadedPlanModel"/> 里的数组，**不读文件、不读嵌入资源、不读墙钟**。
/// </para>
/// <para>
/// <b>失败即抛出，不降级。</b>没有"装不上就用旧估值"的分支：那会让坏产物在生产里
/// 表现成"能跑但打得差"，而这类症状在读数上要几周才看得出来。
/// </para>
/// </summary>
public static class BardModelBundleResource
{
    /// <summary>
    /// 嵌入资源的逻辑名。与 <c>AEAssist.ACR.BardAI.csproj</c> 里那条
    /// <c>EmbeddedResource</c> 的 <c>LogicalName</c> 必须逐字相同。
    /// </summary>
    public const string ResourceName = "AEAssist.ACR.BardAI.plan-model.bundle.json";

    /// <summary>
    /// 装载并校验产物。<paramref name="startState"/> 提供机制哈希的输入，
    /// 由调用方从内核取（本类型不持有内核）。
    /// </summary>
    /// <exception cref="InvalidDataException">资源缺失、JSON 读不出、或装载器拒绝。</exception>
    public static LoadedPlanModel Load(in PlannerState startState) =>
        Accept(ReadBundle(), in startState);

    /// <summary>
    /// **这份产物能不能驱动生产估值。**
    ///
    /// <para>
    /// 判据来自计划 §7b.1 分的那两层：<c>W4-dev</c> 用冻结未认证世界跑通整条链路，
    /// <c>W4-cert</c> 环境冻结后重采重训。两层产物形状相同、都能装载、都能前向，
    /// 但**只有认证过的可以当生产估值来源**。
    /// </para>
    /// <para>
    /// 实测依据：把 <c>train-model</c> 的 dev 产物（86 样本、验证集 24 行）接进生产估值后，
    /// 1200 帧读数从 GCD 48 / DoT 1 780 / 威力 19 415 掉到 GCD 31 / DoT 0 / 威力 12 840。
    /// 那份模型把绝大多数输入估到训练集均值附近，搜索因此对"哪条路更值"失去分辨力。
    /// 这不是接线错了，是**这份模型还不够好**——而那件事必须由产物自己声明，
    /// 不能靠调用方记得别装。
    /// </para>
    /// <para>
    /// <b>它与"坏产物"是两件事</b>：坏产物（形状错、非有限、哈希对不上）让
    /// <see cref="Load"/> 抛，ACR 起不来，那条判据不变；一份合格的 dev 产物是
    /// "能读、但还不能用"，于是 <see cref="Load"/> 通过、这个谓词返回 false、
    /// 生产路径退回闭式估值。把两者合成一条门会让"训练了一个还不够好的模型"
    /// 变成"插件装不上"，而那显然不是想要的。
    /// </para>
    /// </summary>
    public static bool IsUsableForProduction(LoadedPlanModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.Bundle.Certification == PlanModelCertification.Certified;
    }

    /// <summary>
    /// 校验一份**已经读出来**的产物。
    ///
    /// <para>
    /// 与 <see cref="Load"/> 分开，是为了让"坏产物会不会被拒"这件事能被钉在
    /// 生产入口所用的那条路径上：测试可以拿一份被改坏的 <see cref="PlanModelBundle"/>
    /// 直接走这里，而不必真的往 DLL 里塞坏 JSON（那需要重新构建，测不到运行期行为）。
    /// 生产装配**只调 <see cref="Load"/>**——它读完就交给这里，没有第二条判据。
    /// </para>
    /// </summary>
    /// <exception cref="InvalidDataException">装载器拒绝这份产物。</exception>
    public static LoadedPlanModel Accept(PlanModelBundle bundle, in PlannerState startState)
    {
        var environment = PlanModelIdentity.Environment(in startState);

        // `Load` 自己会先跑 `Inspect` 再抛；这里不预先判一遍——两处判据只会有两套理由。
        return PlanModelBundleLoader.Load(bundle, in environment);
    }

    /// <summary>只读产物、不校验；给测试与诊断用。</summary>
    public static PlanModelBundle ReadBundle()
    {
        var assembly = typeof(BardModelBundleResource).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidDataException(
                $"the value model bundle '{ResourceName}' is not embedded in {assembly.GetName().Name}; " +
                "the pack cannot start without it. Regenerate it with " +
                "'AEAssist4.Planner.Cli train-model --out src/AEAssist.ACR.BardAI/Resources/plan-model.bundle.json'.");

        using var reader = new StreamReader(stream);
        var json = reader.ReadToEnd();
        return PlanModelBundleSerializer.FromJson(json);
    }

    /// <summary>
    /// 装载之后对着**编译进本 DLL 的拓扑常量**复核一遍形状。
    ///
    /// <para>
    /// 装载器已经按 <c>PlanMlp.HiddenCount</c>/<c>WeightCount</c> 校验过，这一步看似重复；
    /// 它要挡的是另一种情况：<b>产物与代码出自不同的包版本</b>——例如有人换了一份 bundle
    /// 却没有重建 DLL，或者从别的分支拷了个产物进来。那时装载器用的是"新代码的常量"，
    /// 而这里问的是"这份产物与我现在这条推理路径对得上吗"，失败时给出的理由里带包名。
    /// </para>
    /// </summary>
    /// <exception cref="InvalidDataException">产物的拓扑与编译进包的推理路径不一致。</exception>
    public static void RequireConsistentTopology(LoadedPlanModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.HiddenCount != PlanMlp.HiddenCount || model.Mlp.ToWeights().Length != PlanMlp.WeightCount)
            throw new InvalidDataException(
                $"the embedded value model declares hidden={model.HiddenCount} " +
                $"with {model.Mlp.ToWeights().Length} weights, but this build infers " +
                $"{PlanMlp.HiddenCount}x{PlanMlp.HiddenLayerCount} with {PlanMlp.WeightCount} weights. " +
                "Rebuild the bundle against the current facts table.");
    }
}
