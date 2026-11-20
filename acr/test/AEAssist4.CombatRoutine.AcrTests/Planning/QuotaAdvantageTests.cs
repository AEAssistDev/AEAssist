using System;
using System.Collections.Generic;
using System.Linq;
using AEAssist.ACR.BardAI.Bard;
using BardActionTable = AEAssist.ACR.BardAI.Bard.BardActionTable;
using AEAssist.ACR.BardAI.Decision;
using AEAssist4.JobPack.Bard;
using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

// These two delegates are the "state predicate -> action unlock" carrier. They
// live in the offline arm, not in the package, so the production assembly stays
// unchanged (the S3 clause "new types and tests, no production rewiring").
internal delegate bool ResourceFeature(in BardActionSpec spec);

internal delegate bool QuotaPredicate(in PlannerState state);

/// <summary>
/// Compiles a quota into a replayable trajectory. Action identities are looked
/// up from the fact table by a semantic feature; no action id is written here.
/// </summary>
internal sealed class QuotaCompiler
{
    private readonly long _periodMs;
    private readonly int _actionId;
    private readonly PlanActionKind _kind;

    public int ActionId => _actionId;

    public QuotaCompiler(long periodMs, ResourceFeature feature)
    {
        _periodMs = periodMs;

        BardActionSpec? selected = null;
        foreach (var spec in BardActionTable.Actions)
        {
            if (BardActionTable.IsSuperseded(spec.ActionId) || !feature(spec))
                continue;
            selected = spec;
            break;
        }

        var picked = selected ?? throw new InvalidOperationException(
            "the semantic feature must select at least one fact-table action");
        Assert.False(BardActionTable.RequiresHostileTarget(picked),
            "C1 uses a self-target action; a hostile-target action needs an enemy in the state");

        _actionId = picked.ActionId;
        _kind = picked.Kind;
    }

    public PlanStep[] Compile(ReadOnlySpan<ResourceQuota> quota, in PlannerState state, QuotaPredicate predicate)
    {
        var steps = new List<PlanStep>();
        var cursor = 0L;

        foreach (var item in quota.ToArray().Where(q => !q.IsEmpty).OrderBy(q => q.PhaseMs))
        {
            if (!predicate(state))
                continue;

            if (item.PhaseMs > cursor)
            {
                steps.Add(PlanStep.FromAction(PlanAction.Wait(item.PhaseMs)));
                cursor = item.PhaseMs;
            }

            for (var unit = 0; unit < item.Amount; unit++)
            {
                steps.Add(PlanStep.FromAction(PlanAction.Of(_actionId, _kind, PlanTarget.Self)));
                if (unit + 1 < item.Amount)
                {
                    cursor += GeneratedFacts.GcdSlotMs;
                    steps.Add(PlanStep.FromAction(PlanAction.Wait(cursor)));
                }
            }
        }

        if (cursor < _periodMs || steps.Count == 0)
            steps.Add(PlanStep.FromAction(PlanAction.Wait(_periodMs)));

        return steps.ToArray();
    }
}

/// <summary>
/// Same start, same period edge, same truncation: the advantage is a plain
/// score difference under one caliber (F3). No L1 DotDelta is involved.
/// </summary>
internal static class QuotaAdvantage
{
    public static float Of(
        BardPlanningKernel kernel,
        in PlannerState start,
        QuotaCompiler compiler,
        ReadOnlySpan<ResourceQuota> quota,
        ReadOnlySpan<ResourceQuota> baseline,
        QuotaPredicate predicate,
        long periodMs,
        out PlanIndependentReplayResult quotaReplay,
        out PlanIndependentReplayResult baselineReplay)
    {
        var quotaSteps = compiler.Compile(quota, in start, predicate);
        var baselineSteps = compiler.Compile(baseline, in start, predicate);

        Assert.True(PlanIndependentReplay.TryReplay(kernel, start, quotaSteps, periodMs, out quotaReplay),
            $"the quota trajectory must be independently replayable: {Trace(kernel, start, quotaSteps)}");
        Assert.True(PlanIndependentReplay.TryReplay(kernel, start, baselineSteps, periodMs, out baselineReplay),
            "the baseline trajectory must be independently replayable");
        Assert.True(quotaReplay.IsUsable);
        Assert.True(baselineReplay.IsUsable);
        Assert.Equal(quotaReplay.IsTruncated, baselineReplay.IsTruncated);

        return quotaReplay.Score - baselineReplay.Score;
    }

    private static string Trace(BardPlanningKernel kernel, in PlannerState start, PlanStep[] steps)
    {
        var cursor = start;
        var parts = new List<string>();
        for (var index = 0; index < steps.Length; index++)
        {
            var action = steps[index].Action;
            var legal = kernel.IsLegal(cursor, action, out var reason);
            parts.Add($"[{index}] id={action.ActionId} wait={action.IsWait} until={action.WaitUntilMs} " +
                      $"now={cursor.NowMs} legal={legal} why={reason}");
            if (!legal)
                break;
            if (!kernel.Apply(cursor, action, out var next, out var effectiveAtMs))
            {
                parts.Add("apply=false");
                break;
            }

            parts.Add($"reward={kernel.RewardOfTransition(cursor, action, next, cursor.NowMs, effectiveAtMs)}");
            cursor = next;
        }

        return string.Join(" | ", parts);
    }
}

public sealed class QuotaAdvantageTests(ITestOutputHelper output)
{
    private const long KernelHorizonMs = 800_000;
    private const long PeriodMs = 360_000;

    // A self-target direct-damage GCD with no precondition: the fact table is
    // the only source of the id, so renaming/reordering the catalog cannot
    // change this selection as long as the semantic fields stay the same.
    private static readonly ResourceFeature DirectGcdFeature =
        (in BardActionSpec spec) => spec.Potency > 0f && spec.IsGcd
                                    && !BardActionTable.RequiresHostileTarget(spec)
                                    && spec.Preconditions is not { Length: > 0 };

    private static readonly QuotaPredicate Always = (in PlannerState _) => true;

    [Fact]
    public void TheC1ScenarioChoosesToBankUntilTheWindow()
    {
        var kernel = new BardPlanningKernel(KernelHorizonMs);
        var start = kernel.CreateStart();
        var compiler = new QuotaCompiler(PeriodMs, DirectGcdFeature);

        var bank = new[] { new ResourceQuota(QuotaResource.Repertoire, 5_000, 1) };
        var spend = new[] { new ResourceQuota(QuotaResource.Repertoire, 0, 1) };

        var advantage = QuotaAdvantage.Of(kernel, start, compiler, bank, spend, Always,
            PeriodMs, out var bankReplay, out var spendReplay);

        output.WriteLine($"C1 actionId={compiler.ActionId} A(bank)-A(spend)={advantage} " +
                         $"bankScore={bankReplay.Score} spendScore={spendReplay.Score} " +
                         $"bankTrunc={bankReplay.IsTruncated} spendTrunc={spendReplay.IsTruncated}");

        Assert.True(advantage > 0f,
            "banking the unit until the party window must beat spending it at phase zero");
    }

    [Fact]
    public void AdvantageIsAntisymmetricAndMatchesTheScoreDifference()
    {
        var kernel = new BardPlanningKernel(KernelHorizonMs);
        var start = kernel.CreateStart();
        var compiler = new QuotaCompiler(PeriodMs, DirectGcdFeature);

        var bank = new[] { new ResourceQuota(QuotaResource.Repertoire, 5_000, 1) };
        var spend = new[] { new ResourceQuota(QuotaResource.Repertoire, 0, 1) };

        var forward = QuotaAdvantage.Of(kernel, start, compiler, bank, spend, Always,
            PeriodMs, out var bankReplay, out var spendReplay);
        var reverse = QuotaAdvantage.Of(kernel, start, compiler, spend, bank, Always,
            PeriodMs, out _, out _);

        Assert.Equal(forward, bankReplay.Score - spendReplay.Score, 6);
        Assert.Equal(forward, -reverse, 6);
    }

    [Fact]
    public void TheCompiledTrajectoryIsBitIdenticalAcrossThreeRuns()
    {
        var kernel = new BardPlanningKernel(KernelHorizonMs);
        var start = kernel.CreateStart();
        var compiler = new QuotaCompiler(PeriodMs, DirectGcdFeature);
        var quota = new[] { new ResourceQuota(QuotaResource.Repertoire, 5_000, 1) };

        var scores = new float[3];
        var ends = new long[3];
        for (var run = 0; run < 3; run++)
        {
            QuotaAdvantage.Of(kernel, start, compiler, quota, ReadOnlySpan<ResourceQuota>.Empty,
                Always, PeriodMs, out var replay, out _);
            scores[run] = replay.Score;
            ends[run] = replay.EndKey;
        }

        for (var run = 1; run < 3; run++)
        {
            Assert.Equal(BitConverter.SingleToInt32Bits(scores[0]), BitConverter.SingleToInt32Bits(scores[run]));
            Assert.Equal(ends[0], ends[run]);
        }
    }

    [Fact]
    public void ACountedActionInTheStateChangesTheCompiledTrajectory()
    {
        var kernel = new BardPlanningKernel(KernelHorizonMs);
        var compiler = new QuotaCompiler(PeriodMs, DirectGcdFeature);
        var quota = new[] { new ResourceQuota(QuotaResource.Repertoire, 5_000, 1) };

        var untouched = kernel.CreateStart();
        var used = kernel.CreateStart();
        used.RecordActionUse(compiler.ActionId);

        QuotaPredicate unused = (in PlannerState state) => state.ActionUseCountOf(compiler.ActionId) == 0;

        var openSteps = compiler.Compile(quota, in untouched, unused);
        var closedSteps = compiler.Compile(quota, in used, unused);

        output.WriteLine($"open={openSteps.Length} closed={closedSteps.Length}");

        Assert.True(openSteps.Length > closedSteps.Length,
            "a state fact alone must change the unlocked set; the carrier must not read an action id");
    }
}
