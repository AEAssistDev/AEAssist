using System.Globalization;

using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 配对验证：同一场景 / 运气脚本 / 扰动设置下跑两臂（无基因 / 有基因），按 `EpisodeSuite.Aggregate` 的加权口径比较。
/// 无基因臂每场只跑一次并共用（episode 链确定性，同命令两次逐位相同）。有基因臂的注入面只有
/// `BardPolicyOptions.Schedule` 与 `Policy` 两处；另有空参数包装器的对照臂（<see cref="RunControl"/>），
/// 证明包装器本身不改读数。
/// </summary>
internal sealed class GenePairing
{
    // 三集口径：木桩 / 受限三场 / 窗口场。名字来自 `EpisodeScenarios.Selection`，不按序号。
    private const string FreeScene = "free";
    private const string WindowScene = "lindwurm";

    private readonly EpisodeOptions _episode;
    private readonly string? _axisScene;

    /// <summary>按一套 episode 参数造配对器。</summary>
    /// <param name="episode">两臂共用的 episode 参数（时长 / 步长 / 运气脚本 / 扰动种子）。</param>
    /// <param name="axisScene">ledger 自己那条轴的场景名（不在三集口径里，单列一行读数）。</param>
    public GenePairing(EpisodeOptions episode, string? axisScene = null)
    {
        _episode = episode;
        _axisScene = axisScene;
    }

    /// <summary>跑无基因臂（生产默认装配）。</summary>
    public EpisodeResult RunBaseline(EpisodeScenario scenario) =>
        RunEpisode(scenario, BardPolicy.Create(_episode.ToPolicyOptions()));

    /// <summary>跑一个有基因臂并给出配对判定。</summary>
    /// <param name="candidate">候选基因。</param>
    /// <param name="scenes">场景表（顺序 = 报告顺序）。</param>
    /// <param name="baselines">与 <paramref name="scenes"/> 一一对应的无基因臂读数。</param>
    public GenePairResult Run(
        GeneCandidate candidate,
        IReadOnlyList<EpisodeScenario> scenes,
        IReadOnlyList<EpisodeResult> baselines)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(scenes);
        ArgumentNullException.ThrowIfNull(baselines);
        if (scenes.Count != baselines.Count)
            throw new ArgumentException("scenes and baselines must have the same length.", nameof(baselines));

        var geneResults = new EpisodeResult[scenes.Count];
        var appliedPerScene = new int[scenes.Count];
        var applied = 0;
        for (var index = 0; index < scenes.Count; index++)
        {
            var (result, appliedHere) = RunGene(scenes[index], candidate);
            geneResults[index] = result;
            appliedPerScene[index] = appliedHere;
            applied += appliedHere;
        }

        return Judge(scenes, baselines, geneResults, appliedPerScene, applied);
    }

    /// <summary>
    /// 对照臂：装上 `weave-order` 包装器但参数为空（一次都不该改口），六场读数应与无基因臂逐位相同。
    /// </summary>
    /// <param name="scenes">场景表。</param>
    /// <param name="baselines">与 <paramref name="scenes"/> 一一对应的无基因臂读数。</param>
    public GeneControlResult RunControl(IReadOnlyList<EpisodeScenario> scenes, IReadOnlyList<EpisodeResult> baselines)
    {
        ArgumentNullException.ThrowIfNull(scenes);
        ArgumentNullException.ThrowIfNull(baselines);
        if (scenes.Count != baselines.Count)
            throw new ArgumentException("scenes and baselines must have the same length.", nameof(baselines));

        var differences = new List<string>(scenes.Count);
        var applied = 0;
        for (var index = 0; index < scenes.Count; index++)
        {
            var constraints = new PlanConstraintSet();
            var options = _episode.ToPolicyOptions() with { Constraints = constraints };
            var wrapper = new GeneWeaveOrderPolicy(
                new GreedyPolicy(constraints, options.ConstraintProfile),
                GeneWeaveOrder.None);
            var result = RunEpisode(scenes[index], BardPolicy.Create(options with { Policy = wrapper }));
            applied += wrapper.Applied;
            var reading = BuildReading(scenes[index], baselines[index], result, wrapper.Applied);
            if (!reading.SameAsBaseline)
                differences.Add(scenes[index].Name);
        }

        var detail = differences.Count == 0
            ? null
            : string.Join(", ", differences);
        return new GeneControlResult(
            scenes.Count,
            differences.Count,
            applied,
            differences.Count == 0 && applied == 0,
            detail);
    }

    // 两臂读数 + 判定：加权聚合 ≥ 0 且最差场次 ≥ 0 才接受；全部场次逐位相同的记 inert，不参与接受计数。
    private GenePairResult Judge(
        IReadOnlyList<EpisodeScenario> scenes,
        IReadOnlyList<EpisodeResult> baselines,
        IReadOnlyList<EpisodeResult> geneResults,
        IReadOnlyList<int> appliedPerScene,
        int applied)
    {
        var readings = new List<GeneSceneReading>(scenes.Count);
        for (var index = 0; index < scenes.Count; index++)
            readings.Add(BuildReading(scenes[index], baselines[index], geneResults[index], appliedPerScene[index]));

        var baselineAggregate = EpisodeSuite.Aggregate(scenes, baselines);
        var geneAggregate = EpisodeSuite.Aggregate(scenes, geneResults);
        var worst = Worst(readings);

        var inert = true;
        foreach (var reading in readings)
        {
            if (!reading.SameAsBaseline)
            {
                inert = false;
                break;
            }
        }

        var accepted = !inert && geneAggregate >= baselineAggregate && worst.Delta >= 0;
        return new GenePairResult(
            readings,
            Classes(readings),
            baselineAggregate,
            geneAggregate,
            worst.Scene,
            worst.Delta,
            applied,
            inert,
            accepted);
    }

    // 一场的读数：objective + 观测读数。口径与 `EpisodeResult.ObservabilitySuffix` 一致。
    private static GeneSceneReading BuildReading(
        EpisodeScenario scenario,
        EpisodeResult baseline,
        EpisodeResult gene,
        int applied)
    {
        var left = baseline.Observability;
        var right = gene.Observability;
        return new GeneSceneReading(
            scenario.Name,
            EpisodeScenarios.Weight(scenario),
            baseline.ObjectiveValue,
            gene.ObjectiveValue,
            applied,
            left.WeaveDenied,
            right.WeaveDenied,
            left.NoteSkippedSong,
            right.NoteSkippedSong,
            left.NoteSkippedBurst,
            right.NoteSkippedBurst,
            left.DotAliveMs,
            right.DotAliveMs,
            left.DotBuckets ?? [],
            right.DotBuckets ?? [],
            left.PpStacks1,
            left.PpStacks2,
            left.PpStacks3,
            right.PpStacks1,
            right.PpStacks2,
            right.PpStacks3);
    }

    // 有基因臂：排班面基因改 `Schedule`，先后偏好换 `Policy`。两处都只在这条研究路径上。
    private (EpisodeResult Result, int Applied) RunGene(EpisodeScenario scenario, GeneCandidate candidate)
    {
        var constraints = new PlanConstraintSet();
        var options = _episode.ToPolicyOptions() with { Constraints = constraints };
        if (candidate.Schedule is { } edit)
            options = options with { Schedule = edit.Apply(options.Schedule) };

        GeneWeaveOrderPolicy? wrapper = null;
        if (candidate.Order is { } order)
        {
            wrapper = new GeneWeaveOrderPolicy(
                new GreedyPolicy(constraints, options.ConstraintProfile),
                order);
            options = options with { Policy = wrapper };
        }

        return (RunEpisode(scenario, BardPolicy.Create(options)), wrapper?.Applied ?? 0);
    }

    // 一场推演：与 `EpisodeEvaluation.RunOnce` 同一条装配（同样的扰动、技能速度、动画锁档）。
    // 场景钉的 GCD 基准（`phase` 族）同样优先，扰动的余量叠在它上面。
    private EpisodeResult RunEpisode(EpisodeScenario scenario, BardPolicy policy)
    {
        var perturbation = _episode.PerturbSeed is { } seed
            ? TrainingPerturbation.For(seed, scenario)
            : (TrainingPerturbation?)null;
        return new BardEpisodeRunner(
                policy,
                _episode.OpenerPlanKey,
                _episode.PullReady,
                gcdDurationMs: scenario.GcdDurationMsFor(perturbation),
                skillSpeed: _episode.SkillSpeed,
                lockProfile: _episode.LockProfile)
            .Run(_episode, scenario);
    }

    // 最差场次：绝对变化最小的那一场；同值时按场景名定序（保证两次运行给出同一行）。
    private static GeneSceneReading Worst(IReadOnlyList<GeneSceneReading> readings)
    {
        var worst = readings[0];
        for (var index = 1; index < readings.Count; index++)
        {
            var reading = readings[index];
            if (reading.Delta < worst.Delta
                || (reading.Delta == worst.Delta && string.CompareOrdinal(reading.Scene, worst.Scene) < 0))
                worst = reading;
        }

        return worst;
    }

    // 三集：木桩 / 受限三场 / 窗口场；ledger 自己那条轴的场景单列，不进三集。
    private IReadOnlyList<GeneSceneClassDelta> Classes(IReadOnlyList<GeneSceneReading> readings)
    {
        var classes = new List<GeneSceneClassDelta>(3);
        foreach (var name in new[] { "training", "restricted", "window" })
        {
            var baseline = 0d;
            var total = 0d;
            var gene = 0d;
            var count = 0;
            foreach (var reading in readings)
            {
                if (_axisScene is not null && string.Equals(reading.Scene, _axisScene, StringComparison.Ordinal))
                    continue;
                if (!string.Equals(ClassOf(reading.Scene), name, StringComparison.Ordinal))
                    continue;
                baseline += reading.Weight * reading.BaselineObjective;
                gene += reading.Weight * reading.GeneObjective;
                total += reading.Weight;
                count++;
            }

            if (count == 0)
                continue;
            classes.Add(new GeneSceneClassDelta(name, baseline / total, gene / total, count));
        }

        return classes;
    }

    private static string ClassOf(string scene)
    {
        if (string.Equals(scene, FreeScene, StringComparison.Ordinal))
            return "training";
        return string.Equals(scene, WindowScene, StringComparison.Ordinal) ? "window" : "restricted";
    }
}
