using AEAssist.ACR.BardAI;
using AEAssist4.Simulation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 三场各跑一遍 `eval` 的同一套装配（同一 <see cref="BardEpisodeRunner"/>、同一
/// <see cref="EpisodePolicyOptions.ToPolicyOptions"/>、同一个 <see cref="BardPolicy"/>），只把「策略」和
/// 「GCD 车道回调」各包一层只读记录器，然后把抓到的决策点折成账。不改决策：内层仍是
/// <see cref="GreedyPolicy"/>，候选域、强制续期与排班续期的代码路径一条都不动。
/// </summary>
internal sealed class DotRefreshExperiment
{
    private static readonly string[] Notes =
    [
        "read-only: the inner policy is GreedyPolicy with the same PlanConstraintSet/BardConstraintProfile the production resolver builds.",
        "every multiplier comes from BardMechanics.PlanStatusBonus.At with BardPartyWindow.ProfileFor(partyWindowStart) - the same yardstick the resolver uses.",
        "potion is a runtime fact (not a PlannerState field): the row's HasPotionBuff only scales the 'now' multiplier and the new snapshot, never m_at_expiry or m_at_T_plus_45.",
        "term 1 and term 2 use tick counts (BardRewardModel.CountTicksOver), not seconds: the owner formula writes N in seconds but a DoT ticks every 3 s.",
        "term 2a uses m at the old DoT expiry (what RefreshSlotGain does today); term 2b uses m at T+45 s.",
        "term 3 nets out Iron Jaws' own direct damage: both sequences contain one Iron Jaws and one filler, so the direct hit only swaps in time.",
        "term 3 uses the largest non-DoT GCD gain in the captured candidate domain; on forced/scheduled rows the domain was never built, so it falls back to the catalog maximum DirectRewardOf.",
        "code-form totals reproduce RefreshSlotGain: snapshot crit/dh expectation and the elapsedFraction discount on term 1.",
        "gate=policy means the policy lane chose; gate=safety means ironJawsOverrides moved on that call; gate=scheduled means the policy lane was skipped (window tail or a single-DoT safety refresh).",
    ];

    private readonly DotRefreshOptions _options;
    private readonly Action<string> _log;

    /// <summary>用一份已解析的选项跑三场。</summary>
    internal DotRefreshExperiment(DotRefreshOptions options, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _log = log;
    }

    /// <summary>跑完所有场景，返回一份完整的只读报告。</summary>
    internal DotRefreshReport Run()
    {
        var scenarios = new DotRefreshScenarioReport[_options.Scenarios.Count];
        for (var index = 0; index < scenarios.Length; index++)
            scenarios[index] = RunScenario(_options.Scenarios[index]);

        return new DotRefreshReport
        {
            Command = "analyze dot-refresh",
            AllowResearch = _options.AllowResearch,
            Scenarios = scenarios,
            Notes = Notes,
        };
    }

    private DotRefreshScenarioReport RunScenario(string name)
    {
        var episode = new EpisodeOptions(DurationMs: 150_000, CountdownMs: DotRefreshScenarios.CountdownMsFor(name));
        var scenario = DotRefreshScenarios.Resolve(name, episode.BurstStartGcd);
        var partyWindowStartMs = DotRefreshScenarios.PartyWindowStartMsOf(scenario, episode);

        // 与 BardResolver 的兜底同一条构造：同一份约束集、同一个约束档。
        var constraints = new PlanConstraintSet();
        BardPolicy? policy = null;
        var recorder = new DotRefreshRecorder(
            new GreedyPolicy(constraints, BardConstraintProfile.Default),
            partyWindowStartMs,
            () => policy?.HasPotionBuff ?? false);

        policy = BardPolicy.Create(episode.ToPolicyOptions() with
        {
            Policy = recorder,
            Constraints = constraints,
            ConstraintProfile = BardConstraintProfile.Default,
            PartyWindowStartMs = partyWindowStartMs,
        });

        // 走工厂构造拿不到 runner 内部的 `_policy`，所以时间轴在这里自己喂（与 Run 里那一行同源）。
        var schedule = scenario.Schedule ?? episode.Schedule ?? FightSchedule.Free;
        policy.Timeline = BardEpisodeRunner.ToTimeline(schedule);

        var bypassPoints = new List<DotRefreshPoint>();
        var inner = new PolicyRotationHost(
            policy,
            BardAiRotationEntry.CreateOpenerPlans(includePotion: !policy.SuppressPotion),
            episode.OpenerPlanKey);
        using var probe = new DotRefreshProbeHost(inner, policy, recorder, bypassPoints, partyWindowStartMs);

        var runner = new BardEpisodeRunner(
            _ => probe,
            episode.PullReady,
            gcdDurationMs: null,
            control: policy.Control);
        var result = runner.Run(episode, scenario);

        var ordered = recorder.Points
            .Concat(bypassPoints)
            .OrderBy(point => point.NowMs)
            .ToArray();

        var rows = new DotRefreshRow[ordered.Length];
        for (var index = 0; index < ordered.Length; index++)
            rows[index] = DotRefreshLedger.Build(name, in ordered[index]);

        var stats = DotRefreshStats.From(rows);
        // 工厂构造不持有 runner 内部的 policy，KPI 与违约统计被跳过（决策与世界不受影响），所以这里只报行数。
        _ = result;
        _log(
            $"  {name}: rows={stats.Rows} policy={stats.PolicyRows} forced={stats.ForcedRows} "
            + $"scheduled={stats.ScheduledRows} inWindow={stats.InWindowRows} refreshed={stats.Refreshed}");

        return new DotRefreshScenarioReport
        {
            Name = name,
            DurationMs = scenario.DurationMs ?? episode.DurationMs,
            PartyWindowStartMs = partyWindowStartMs,
            HasSchedule = scenario.Schedule is not null,
            Stats = stats,
            Rows = rows,
        };
    }
}
