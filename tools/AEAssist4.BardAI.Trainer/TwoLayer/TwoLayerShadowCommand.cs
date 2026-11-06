using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.TwoLayer;

/// <summary>影子对照的单场读数：两条链同一场景、同一份世界参数下的动作谱与威力。</summary>
public sealed record ShadowScenarioRow(
    string Scenario,
    string Schedule,
    long DurationMs,
    int OldGcd,
    int NewGcd,
    int OldOgcd,
    int NewOgcd,
    double OldDotPotency,
    double NewDotPotency,
    double OldTotalPotency,
    double NewTotalPotency,
    double OldObjective,
    double NewObjective,
    int OldViolations,
    int NewViolations,
    double GcdDelta,
    double DotDelta,
    double ObjectiveDelta,
    int NewNoneChoices,
    int NewWeaveBudgetRejections,
    int NewDirectiveChanges,
    IReadOnlyDictionary<string, int> OldActions,
    IReadOnlyDictionary<string, int> NewActions,
    IReadOnlyList<string> Notes);

/// <summary>`eval two-layer-shadow` 的报告（artifacts/reports/two-layer/switch-shadow.json）。</summary>
public sealed record ShadowReport(
    string Schema,
    string OldChain,
    string NewChain,
    string Model,
    IReadOnlyList<ShadowScenarioRow> Scenarios,
    double MaxAbsGcdDelta,
    double MaxAbsDotDelta,
    double MinObjectiveDelta,
    bool Passed,
    IReadOnlyList<string> Deviations);

/// <summary>
/// `eval two-layer-shadow`：**影子对照**——同一个场景分别跑影子装配（<see cref="BardPolicy"/>）、
/// 生产装配（<see cref="BardTwoLayerRotationHost"/> + <see cref="BardTwoLayerResolver"/>），比动作谱与威力。
///
/// <para>
/// 两边共用同一份 <see cref="BardControl"/>（场景开关写在它上面），所以"关爆发 / 关 DoT / 禁用名单"
/// 对两个装配是同一个约束源；差异只可能来自决策本身。这条命令只在训练器里存在，生产装配不含它。
/// </para>
/// <para>
/// 判据：GCD 发数与 DoT 威力两条装配相差 ≤ 5%。目标值只报不判——生产装配不追求在
/// 木桩上追平影子装配的绝对分数（指挥层还是 G1 蒸馏的那版），要判的是"循环没有走形"。
/// </para>
/// </summary>
internal static class TwoLayerShadowCommand
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private const string DefaultReportPath = "artifacts/reports/two-layer/switch-shadow.json";

    /// <summary>判据阈值：GCD 发数与 DoT 威力的相对差上限。</summary>
    private const double Tolerance = 0.05;

    /// <summary>默认模型：包里嵌入的那一份（与 W5 之后生产读的是同一个字节流）。</summary>
    private const string EmbeddedModel = "embedded";

    /// <summary>入口（args[0] = "eval"，args[1] = "two-layer-shadow"）。</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        CliOptions options;
        string modelOption;
        try
        {
            var split = SplitArgs(args, out modelOption);
            options = CliOptions.Parse(split);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or NotSupportedException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        try
        {
            TrainingWorld.Configure(options.AllowResearch);
        }
        catch (Exception exception) when (exception is ProfileNotCalibratedException or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);
        DirectiveNet net;
        string modelLabel;
        if (modelOption == EmbeddedModel)
        {
            net = DirectivePolicyResource.Load();
            modelLabel = $"embedded {DirectivePolicyResource.ResourceName}";
        }
        else
        {
            var modelPath = RepositoryPath.Resolve(modelOption);
            if (!File.Exists(modelPath))
            {
                Console.Error.WriteLine($"missing directive policy: {RepositoryPath.Display(modelPath)}");
                return 2;
            }

            net = DirectiveNet.TryParse(File.ReadAllText(modelPath), out var parsed) && parsed is not null
                ? parsed
                : throw new InvalidDataException($"'{RepositoryPath.Display(modelPath)}' is not a directive policy document.");
            modelLabel = RepositoryPath.Display(modelPath);
        }
        var outPath = RepositoryPath.Resolve(options.OutputPath, DefaultReportPath);

        var rows = new List<ShadowScenarioRow>();
        foreach (var scenario in EpisodeScenarios.Standard)
        {
            var oldArm = RunOldChain(options.Episode, scenario);
            var (newArm, resolver) = RunNewChain(options.Episode, scenario, net);
            rows.Add(Compare(scenario, oldArm, newArm, resolver));
        }

        var maxGcd = rows.Max(row => Math.Abs(row.GcdDelta));
        var maxDot = rows.Max(row => Math.Abs(row.DotDelta));
        var minObjective = rows.Min(row => row.ObjectiveDelta);
        var report = new ShadowReport(
            Schema: "two-layer-shadow-v1",
            OldChain: "BardPolicy（束搜索 + 规划器），生产起手 plan 不声明（与 BardAiRotationEntry 同形）。",
            NewChain: "BardTwoLayerRotationHost（BardTwoLayerResolver：投影 → L2 位 → GreedyExecutor），"
                      + "约束集 / 死亡恢复 / 伶牙俐齿安全 / 织入预算 / 预拉都在 resolver 里。",
            Model: modelLabel,
            Scenarios: rows,
            MaxAbsGcdDelta: maxGcd,
            MaxAbsDotDelta: maxDot,
            MinObjectiveDelta: minObjective,
            Passed: maxGcd <= Tolerance && maxDot <= Tolerance,
            Deviations: Deviations());

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllText(outPath, JsonSerializer.Serialize(report, JsonOptions));

        foreach (var row in rows)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"shadow {row.Scenario,-12} gcd {row.OldGcd,3}->{row.NewGcd,3} ({row.GcdDelta:+0.0%;-0.0%;0.0%}) "
                + $"ogcd {row.OldOgcd,3}->{row.NewOgcd,3} dot {row.OldDotPotency,8:0}->{row.NewDotPotency,8:0} "
                + $"({row.DotDelta:+0.0%;-0.0%;0.0%}) potency {row.OldTotalPotency,8:0}->{row.NewTotalPotency,8:0} "
                + $"objective {row.ObjectiveDelta:+0.0%;-0.0%;0.0%} violations {row.OldViolations}/{row.NewViolations} "
                + $"none={row.NewNoneChoices} weave={row.NewWeaveBudgetRejections} bits={row.NewDirectiveChanges}"));
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"shadow max|gcd|={maxGcd:0.0%} max|dot|={maxDot:0.0%} minObjective={minObjective:+0.0%;-0.0%;0.0%} "
            + $"passed={(maxGcd <= Tolerance && maxDot <= Tolerance ? "yes" : "no")}"));
        Console.WriteLine($"out={RepositoryPath.Display(outPath)}");
        return 0;
    }

    // --model 由本命令处理，其余原序交给 CliOptions。
    private static string[] SplitArgs(string[] args, out string modelOption)
    {
        modelOption = EmbeddedModel;
        var remaining = new List<string>(args.Length);
        foreach (var arg in args)
        {
            if (arg.StartsWith("--model=", StringComparison.Ordinal))
                modelOption = arg["--model=".Length..];
            else
                remaining.Add(arg);
        }

        return [.. remaining];
    }

    // 影子臂：与生产装配同形（不声明起手 plan），控制层由 runner 自建并按场景写入。
    private static EpisodeResult RunOldChain(EpisodeOptions episode, EpisodeScenario scenario)
    {
        var policy = BardPolicy.Create(new BardPolicyOptions());
        return new BardEpisodeRunner(policy, openerPlanKey: null, episode.PullReady)
            .Run(episode, scenario);
    }

    // 生产臂：控制层与约束集由本方法持有并交给 runner，场景开关才真的作用到 resolver 的候选域上。
    // 返回宿主持有的 resolver，用于把"为什么没出手"的计数一并写进报告。
    private static (EpisodeResult Result, BardTwoLayerResolver Resolver) RunNewChain(
        EpisodeOptions episode,
        EpisodeScenario scenario,
        DirectiveNet net)
    {
        var control = new BardControl();
        var constraints = new PlanConstraintSet();
        control.Constraints = constraints;
        BardTwoLayerRotationHost? host = null;
        var result = new BardEpisodeRunner(
                _ => host = new BardTwoLayerRotationHost(control, constraints, net, timeline: null),
                episode.PullReady,
                control: control)
            .Run(episode, scenario);
        return (result, host?.Resolver ?? throw new InvalidOperationException("the two-layer host was never built."));
    }

    private static ShadowScenarioRow Compare(
        EpisodeScenario scenario,
        EpisodeResult oldArm,
        EpisodeResult newArm,
        BardTwoLayerResolver resolver)
    {
        var gcdDelta = Relative(newArm.GcdSubmissions, oldArm.GcdSubmissions);
        var dotDelta = Relative(newArm.DotPotency, oldArm.DotPotency);
        var objectiveDelta = Relative(newArm.ObjectiveValue, oldArm.ObjectiveValue);
        return new ShadowScenarioRow(
            scenario.Name,
            oldArm.Schedule,
            oldArm.DurationMs,
            oldArm.GcdSubmissions,
            newArm.GcdSubmissions,
            oldArm.OgcdSubmissions,
            newArm.OgcdSubmissions,
            oldArm.DotPotency,
            newArm.DotPotency,
            oldArm.TotalPotency,
            newArm.TotalPotency,
            oldArm.ObjectiveValue,
            newArm.ObjectiveValue,
            oldArm.ControlViolations,
            newArm.ControlViolations,
            gcdDelta,
            dotDelta,
            objectiveDelta,
            resolver.NoneChoices,
            resolver.WeaveBudgetRejections,
            resolver.DirectiveChanges,
            Actions(oldArm),
            Actions(newArm),
            NotesFor(oldArm, newArm));
    }

    // 动作谱：键用目录名的短名（`burst-shot`），按发数降序、同名按序号排，报告里可以直接对照。
    private static IReadOnlyDictionary<string, int> Actions(EpisodeResult result)
    {
        var named = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (actionId, count) in result.UsedActions)
        {
            var name = BardActions.TryFindByCanonicalId(actionId, out var action)
                ? BardActions.Of(action).Key.Value
                : actionId.ToString(CultureInfo.InvariantCulture);
            named[name] = named.TryGetValue(name, out var existing) ? existing + count : count;
        }

        return named;
    }

    // 相对差：分母为 0 时按 0 报（"两边都是 0"是正确的相等，不该变成 NaN 或无穷）。
    private static double Relative(double value, double baseline) =>
        baseline == 0d ? 0d : (value - baseline) / baseline;

    private static IReadOnlyList<string> NotesFor(EpisodeResult oldArm, EpisodeResult newArm)
    {
        var notes = new List<string>(3);
        if (newArm.ControlViolations > 0)
            notes.Add($"新链在受限场景里提交了 {newArm.ControlViolations} 次被禁动作");
        if (newArm.GcdGaps > oldArm.GcdGaps)
            notes.Add($"新链空转 {newArm.GcdGaps} 格 vs 旧链 {oldArm.GcdGaps} 格");
        if (newArm.DotUptime + 0.05f < oldArm.DotUptime)
            notes.Add($"新链 DoT 覆盖 {newArm.DotUptime:P1} vs 旧链 {oldArm.DotUptime:P1}");

        // 发数差按车道拆开：GCD 之间的替换（爆发射击 ↔ 辉煌箭）说明的是弹道选择不同，
        // oGCD 的发数差才是"少打了织入"——两者混在一张表里会误导。
        var gcdNotes = new List<string>(3);
        var ogcdNotes = new List<string>(3);
        foreach (var (actionId, oldCount) in oldArm.UsedActions)
        {
            newArm.UsedActions.TryGetValue(actionId, out var newCount);
            if (oldCount - newCount < 3)
                continue;
            if (!BardActions.TryFindByCanonicalId(actionId, out var action))
                continue;
            var definition = BardActions.Of(action);
            var name = definition.Key.Value;
            var text = string.Create(CultureInfo.InvariantCulture, $"{name} {oldCount}->{newCount}");
            if ((definition.Tags & BardActionTag.Gcd) != 0)
                gcdNotes.Add(text);
            else
                ogcdNotes.Add(text);
        }

        if (ogcdNotes.Count > 0)
            notes.Add($"少打的织入：{Join(ogcdNotes)}");
        if (gcdNotes.Count > 0)
            notes.Add($"换掉的 GCD：{Join(gcdNotes)}");

        return notes;
    }

    private static string Join(List<string> items)
    {
        items.Sort(StringComparer.Ordinal);
        return string.Join("、", items);
    }

    private static IReadOnlyList<string> Deviations() =>
    [
        "两侧都不声明起手 plan（与生产 BardAiRotationEntry 同形：它没有 .Plans(...)）。",
        "新链的 L2 读 --model 指定的蒸馏位策略；旧链读先验参数集（BardTuning.Prior）。",
        "木桩与三个受限场景都跑完整时长；时间轴场景不在本命令里（影子对照只判循环形状）。",
        "目标值只报不判：判据是 GCD 发数与 DoT 威力的相对差 ≤ 5%。",
        "防御类 oGCD（troubadour / natures-minne / wardens-paean / second-wind / arms-length）"
        + "在新链里一次都不会出：它们零威力，L1 按威力期望估值时收益恒为 0，"
        + "而位表里没有对应的组。旧链靠序列分的防御权重会打。这是**已知缺口**，不是本命令能判的。",
    ];
}

