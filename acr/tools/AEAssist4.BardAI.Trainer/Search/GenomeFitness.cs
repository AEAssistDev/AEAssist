using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// 基因组的适能函数：一份策略装配 → 一个越大越好的分数。
///
/// <para>
/// 口径就是 `eval --suite=…` 的 <c>aggregate objective</c>（120 秒归一化的加权平均），
/// 用的是同一条 <see cref="EpisodeSuite.Aggregate"/> 与同一条
/// <see cref="EpisodeEvaluation.EvaluateIndependent"/>，不另造评估通路。
/// </para>
/// <para>
/// 为什么不用成对评估（<see cref="PairedEvaluator"/>）当适能：一次成对评估要 20 份回放、约 11–12 秒，
/// 一代 100 个点就是 18 分钟，搜索根本跑不完。成对读数留给收尾那一次 `--select`，
/// 它才是「候选 vs 基线」的裁决口径；搜索过程只需要一个稳定的内部排序尺子。
/// </para>
/// </summary>
internal sealed class GenomeFitness
{
    private readonly EpisodeOptions _episode;
    private readonly IReadOnlyList<EpisodeScenario> _scenarios;
    private readonly int _threads;

    /// <summary>基因组模式认的套餐名（`--fit=` 的取值域）：与 `eval --suite=` 同名同场景。</summary>
    public static IReadOnlyList<string> Suites { get; } = ["selection", "reference", "phase", "death", "train"];

    /// <summary>造一个适能函数。</summary>
    /// <param name="suite">套餐名（进账目）。</param>
    /// <param name="episode">推演参数（源码里除 <c>Assembly</c> 外的全部字段）。</param>
    /// <param name="scenarios">这一族的场景。</param>
    /// <param name="threads">场景并行度。</param>
    public GenomeFitness(
        string suite,
        EpisodeOptions episode,
        IReadOnlyList<EpisodeScenario> scenarios,
        int threads)
    {
        if (scenarios.Count == 0)
        {
            throw new ArgumentException("fitness suite has no scenario", nameof(scenarios));
        }

        Suite = suite;
        _episode = episode;
        _scenarios = scenarios;
        _threads = Math.Max(1, threads);
    }

    /// <summary>套餐名，原样进账目的 <c>fitness=</c>。</summary>
    public string Suite { get; }

    /// <summary>这一族有几场。</summary>
    public int Scenes => _scenarios.Count;

    /// <summary>
    /// 与 `eval --suite=` 同口径的推演参数：步长 100ms、每步求值两次，时长取
    /// <see cref="FightSchedules.DurationFor"/> 对空轴（free）的推算值。
    ///
    /// <para>
    /// 三个数必须显式写出来：`EpisodeOptions` 是 record struct，`new EpisodeOptions()` 走的是
    /// 隐式无参构造函数（全零），而不是主构造函数的默认值；三个 0 会被
    /// <see cref="BardEpisodeRunner.Run"/> 当场拒收。
    /// </para>
    /// <para>
    /// 时长不能直接写 150 秒：`eval` 的 episode 时长是 `DurationFor(free)`（=120 秒），
    /// 只有场景自己钉了时长的 `free` 那场跑 150 秒；写成 150 秒会让受限场景多跑 30 秒，
    /// 起点分就与 `eval --suite=selection` 的 aggregate 对不上。
    /// </para>
    /// </summary>
    private static EpisodeOptions DefaultEpisode =>
        new((int)FightSchedules.DurationFor(FightSchedule.Free), 100, 2);

    /// <summary>按基因组条款取一个 episode 套餐：与 `eval --suite=` 同名的场景族。</summary>
    /// <param name="suite">套餐名：selection / reference / phase / death / train。</param>
    /// <param name="seed">`train` 族的扰动种子；其余族不用。</param>
    /// <param name="threads">场景并行度。</param>
    public static GenomeFitness ForSuite(string suite, int seed, int threads) => suite switch
    {
        "selection" => new GenomeFitness(suite, DefaultEpisode, EpisodeScenarios.Selection(), threads),
        "reference" => new GenomeFitness(suite, DefaultEpisode, EpisodeScenarios.Reference(), threads),
        "phase" => new GenomeFitness(suite, DefaultEpisode, EpisodeScenarios.Phase(), threads),
        "death" => new GenomeFitness(suite, DefaultEpisode, EpisodeScenarios.Death(), threads),
        "train" => new GenomeFitness(
            suite,
            DefaultEpisode,
            EpisodeScenarios.Training(0, seed).Where(s => s.Schedule is not null).ToArray(),
            threads),
        _ => throw new ArgumentException(
            $"unknown genome fitness '{suite}'; expected selection, reference, phase, death or train", nameof(suite)),
    };

    /// <summary>评估一份装配；值越大越好。</summary>
    /// <param name="assembly">策略装配（排班面 + 容差）。</param>
    public double Evaluate(PolicyAssembly assembly)
    {
        var results = EpisodeEvaluation.EvaluateIndependent(_episode, _scenarios, _threads, assembly);
        return EpisodeSuite.Aggregate(_scenarios, results);
    }
}
