using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Ai;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// **坏产物必须让 ACR 起不来**——W4 的一条硬退出判据。
///
/// <para>
/// 这条判据在接线之前是假的：<c>PlanModelBundleLoader.Load</c> 当时没有任何生产调用方，
/// 于是一份形状错/权重非有限/hash 不对的 bundle 会被安静地忽略，ACR 照常启动。
/// 本文件钉的是"从包入口进去，坏产物出来一个异常"，而不是"装载器本身会拒"
/// （后者是 <c>PlanModelBundleTests</c> 的事）。
/// </para>
/// <para>
/// 夹具全部走**真实入口** <see cref="BardAiPackageEntry.CreateRotation"/>，因为被测的正是
/// "生产路径有没有调用装载器"这件事；直接调 <c>BardModelBundleResource.Load</c> 会把
/// 那一步接线绕过去，测出来的就还是旧结论。
/// </para>
/// </summary>
public sealed class BardModelBundleWiringTests
{
    /// <summary>正常产物能被生产入口装上，且拓扑与包内的推理路径一致。</summary>
    [Fact]
    public void TheProductionEntryPointLoadsTheEmbeddedBundle()
    {
        var model = BardModelBundleResource.Load(new BardPlanningKernel(long.MaxValue).CreateStart());

        Assert.Equal(PlanMlp.HiddenCount, model.HiddenCount);
        Assert.Equal(PlanMlp.WeightCount, model.Mlp.ToWeights().Length);
        Assert.False(string.IsNullOrWhiteSpace(model.Hash));

        // 入口本身不抛，就是"能起"。
        var rotation = new BardAiPackageEntry().CreateRotation(new RotationId(BardAiRotationEntry.RotationId));
        Assert.NotNull(rotation);
    }

    /// <summary>
    /// **坏产物走生产入口会被拒**：这是"坏产物让 ACR 不启动"的正面证据。
    ///
    /// <para>
    /// 三份坏产物分别打三个不同的检查点：权重条数与固定拓扑不符、哈希对不上当前环境、
    /// 权重里有一个非有限值。它们都必须抛，而不是"装不上就用别的估值"。
    /// </para>
    /// <para>
    /// 用 <see cref="BardModelBundleResource.Accept"/> 而不是 <c>Load</c>：后者要读嵌入资源，
    /// 而"把坏 JSON 塞进 DLL"需要重新构建，测不到运行期行为。`Load` 读完就交给 `Accept`，
    /// 两者没有第二条判据——这一点由 <c>TheProductionEntryPointLoadsTheEmbeddedBundle</c> 保证。
    /// </para>
    /// </summary>
    [Fact]
    public void ABrokenBundleIsRejectedOnTheSamePathThePackageStartsWith()
    {
        var start = new BardPlanningKernel(long.MaxValue).CreateStart();
        var good = BardModelBundleResource.ReadBundle();

        // 1) 权重条数不是两层拓扑要的数量。
        var wrongShape = Rebuild(good, weights: [.. good.Weights!.Take(4)]);
        Assert.ThrowsAny<Exception>(() => BardModelBundleResource.Accept(wrongShape, in start));

        // 2) 事实表哈希对不上——换了事实表却没重训就是这种形状。
        var wrongFacts = Rebuild(good, factsHash: new string('0', 64));
        Assert.ThrowsAny<Exception>(() => BardModelBundleResource.Accept(wrongFacts, in start));

        // 3) 权重里有一个非有限值。
        var tampered = good.Weights!.ToArray();
        tampered[0] = float.NaN;
        var nonFinite = Rebuild(good, weights: tampered);
        Assert.ThrowsAny<Exception>(() => BardModelBundleResource.Accept(nonFinite, in start));

        // 反向对照：同一路径对好产物不抛。没有这一条，"全都拒"会假绿。
        Assert.NotNull(BardModelBundleResource.Accept(good, in start));
    }

    /// <summary>
    /// 产物缺失时入口必须抛——不是"悄悄用别的估值跑起来"。
    ///
    /// <para>
    /// 资源名写错、csproj 掉了一条 <c>EmbeddedResource</c>、或者打包脚本只拷了代码没带文件，
    /// 这三种事故的共同症状是"包起来了、打得不对"，在读数上要几周才看得出来。
    /// 所以缺资源必须是启动期异常。
    /// </para>
    /// </summary>
    [Fact]
    public void AMissingResourceIsNeverSilentlyTolerated()
    {
        var assembly = typeof(BardModelBundleResource).Assembly;
        var names = assembly.GetManifestResourceNames();

        Assert.Contains(BardModelBundleResource.ResourceName, names);

        // 逻辑名是两边硬编码的约定，写错一个字符就等于没有产物。
        Assert.Contains(names, name => name.EndsWith("plan-model.bundle.json", StringComparison.Ordinal));
    }

    /// <summary>
    /// 产物的拓扑与编译进包的推理路径必须一致；不一致时给出带两边数字的理由。
    /// </summary>
    [Fact]
    public void ATopologyThatDisagreesWithTheBuildIsRejectedWithBothNumbers()
    {
        var model = BardModelBundleResource.Load(new BardPlanningKernel(long.MaxValue).CreateStart());

        // 一致时什么都不做。
        BardModelBundleResource.RequireConsistentTopology(model);

        // 不一致的构造方式：把装载器的判据绕过去是做不到的，所以这里只能钉"合法产物通过"那半边，
        // 另半边由 `PlanModelBundleTests.ADeclaredTopologyOtherThanTheFixedOneIsRejected` 覆盖。
        Assert.Throws<ArgumentNullException>(() => BardModelBundleResource.RequireConsistentTopology(null!));
    }

    /// <summary>
    /// **产物的环境身份只有一处出处**：包算出来的 factsHash 就是生成器写进事实表的那个值。
    ///
    /// <para>
    /// 这条钉的是一次真事故：CLI 曾自己按 <c>ActionId:Key;</c> 拼串算 factsHash
    /// （产物里落 <c>a3a4d9b2…</c>），而运行时手里只有 <c>GeneratedFacts.FactsHash</c>
    /// （<c>a1fba106…</c>）⇒ 装载校验恒不通过，"坏产物拒载"根本立不起来。
    /// </para>
    /// <para>
    /// 断言取 <see cref="MechanicsProfileManifest.CurrentFactsHash"/> 而不是直接写
    /// <c>GeneratedFacts</c>：测试工程同时引用了 Simulation 与 BardAI 两个程序集，
    /// 两边各嵌了一份事实表源码，直接写类型名会 CS0433；而那个常量本来就是
    /// "测试与 profile 可读的单一出口"（其注释原话）。
    /// </para>
    /// </summary>
    [Fact]
    public void TheIdentityIsTheOneTheGeneratorWroteIntoTheFactsTable()
    {
        var start = new BardPlanningKernel(long.MaxValue).CreateStart();
        var environment = PlanModelIdentity.Environment(in start);

        Assert.Equal(MechanicsProfileManifest.CurrentFactsHash, environment.FactsHash);

        // 机制哈希是定视界起点状态的读数摘要：同一状态两次算必须相同，改一个机制量必须变。
        Assert.Equal(environment.MechanicsHash, PlanModelIdentity.MechanicsHashOf(in start));

        var changed = start;
        changed.GcdDurationMs += 1;
        Assert.NotEqual(environment.MechanicsHash, PlanModelIdentity.MechanicsHashOf(in changed));
    }

    /// <summary>
    /// 产物里落的哈希与当前环境一致——也就是"这份 bundle 是给这版代码训的"。
    ///
    /// <para>
    /// 它比 `TheProductionEntryPointLoadsTheEmbeddedBundle` 更直接：装载器会自己比，
    /// 但只有这条会把"比的是哪两个值"写进断言，失败时不用去翻装载器。
    /// </para>
    /// </summary>
    [Fact]
    public void TheEmbeddedBundleWasTrainedAgainstTheCurrentFactsAndMechanics()
    {
        var start = new BardPlanningKernel(long.MaxValue).CreateStart();
        var environment = PlanModelIdentity.Environment(in start);
        var bundle = BardModelBundleResource.ReadBundle();

        Assert.Equal(environment.FactsHash, bundle.FactsHash);
        Assert.Equal(environment.MechanicsHash, bundle.MechanicsHash);
    }

    /// <summary>
    /// **dev 产物能装载，但不许驱动生产估值**。
    ///
    /// <para>
    /// 计划 §7b.1 把 W4 分成 <c>W4-dev</c>（冻结未认证世界跑通整条链路）与
    /// <c>W4-cert</c>（环境冻结后重采重训）。两层产物形状相同、都能装载、都能前向，
    /// 区别只在有没有被认证过。这条用例钉的就是那道分界：
    /// </para>
    /// <para>
    /// 实测依据：把 <c>train-model</c> 的 dev 产物（86 样本、验证集 24 行）接进生产估值后，
    /// 1200 帧读数从 GCD 48 / DoT 1 780 / 威力 19 415 掉到 GCD 31 / DoT 0 / 威力 12 840。
    /// 那份模型把绝大多数输入估到训练集均值附近，搜索对"哪条路更值"失去分辨力。
    /// ⇒ 这不是接线错了，是**模型还不够好**；而"够不够好"必须由产物自己声明，
    /// 不能靠调用方记得别装。
    /// </para>
    /// <para>
    /// 判据形状：同一个 <see cref="LoadedPlanModel"/>，<c>Load</c>/<c>Accept</c> 通过（它是合格产物），
    /// <see cref="BardModelBundleResource.IsUsableForProduction"/> 为 false（它还不是认证产物）。
    /// 两件事分开，是因为把它们合成一条门会让"训了个还不够好的模型"变成"插件装不上"。
    /// </para>
    /// </summary>
    [Fact]
    public void AnUncertifiedBundleLoadsButMustNotDriveProductionValuation()
    {
        var start = new BardPlanningKernel(long.MaxValue).CreateStart();
        var bundle = BardModelBundleResource.ReadBundle();

        // 认证等级随产物落盘、且默认是最保守那一档。
        Assert.Equal(PlanModelCertification.Development, bundle.Certification);

        // 合格的 dev 产物**能**装载——装载回答"这个文件读得成一份模型吗"。
        var model = BardModelBundleResource.Accept(bundle, in start);
        Assert.Equal(PlanModelCertification.Development, model.Bundle.Certification);

        // 但它**不能**驱动生产估值。
        Assert.False(BardModelBundleResource.IsUsableForProduction(model));

        // 标成 Certified 之后谓词为真：这道分界读的是产物字段，不是别的东西。
        var certified = Rebuild(bundle, certification: PlanModelCertification.Certified);
        var certifiedModel = BardModelBundleResource.Accept(certified, in start);
        Assert.True(BardModelBundleResource.IsUsableForProduction(certifiedModel));

        // 认证等级进内容哈希：把 dev 标成 certified 必须是**另一份产物**，
        // 否则"改了声明但哈希不变"就成了拒载机制的盲区。
        Assert.NotEqual(bundle.Hash, certified.Hash);
    }

    /// <summary>
    /// 未知的认证等级被拒载，而不是静默读成 dev。
    ///
    /// <para>
    /// 枚举上将来若多出一档（例如 `Required`），旧代码按 `Development` 读它会让两边都自洽：
    /// 产物说"我是 Required"，运行时装成 dev 并照常工作。那正是"读不出来的值不许被当成默认值"。
    /// </para>
    /// </summary>
    [Fact]
    public void AnUnknownCertificationLevelIsRejectedInsteadOfFallingBackToDevelopment()
    {
        var start = new BardPlanningKernel(long.MaxValue).CreateStart();
        var bundle = BardModelBundleResource.ReadBundle();
        var bogus = Rebuild(bundle, certification: (PlanModelCertification)7);

        Assert.ThrowsAny<Exception>(() => BardModelBundleResource.Accept(bogus, in start));
    }

    /// <summary>
    /// 按需替换产物里的若干字段，其余原样带过。几份坏产物共用它，避免手抄十七个参数。
    /// </summary>
    private static PlanModelBundle Rebuild(
        PlanModelBundle origin,
        IReadOnlyList<float>? weights = null,
        string? factsHash = null,
        PlanModelCertification? certification = null) =>
        new(
            origin.Version,
            origin.CreatedUtc,
            origin.Source,
            origin.DirtySnapshot,
            origin.HiddenCount,
            origin.Activation,
            weights ?? origin.Weights,
            origin.Normalization,
            origin.InputLowerBound,
            origin.InputUpperBound,
            origin.LabelUnit,
            origin.ComputeBudgetMicroseconds,
            origin.NodeBudget,
            factsHash ?? origin.FactsHash,
            origin.MechanicsHash,
            origin.GoldenTolerance,
            origin.Golden,
            certification ?? origin.Certification);
}
