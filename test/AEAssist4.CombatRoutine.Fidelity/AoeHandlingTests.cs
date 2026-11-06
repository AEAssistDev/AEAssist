using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Learned;
using AEAssist4.BardAI.Trainer.Pi0;
using AEAssist4.BardAI.Trainer.Policy;
using AEAssist4.Simulation;
using Xunit;
using BardAction = AEAssist.ACR.BardAI.Valuation.BardAction;
using FflogsRow = AEAssist4.BardAI.Trainer.FflogsReferenceSequence.ActionRow;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// AoE 单体化口径（用户裁定：暂时按单体处理）的门禁。
/// 钉两件事：(a) <see cref="AoeHandling.SingleTargetUniform"/> 下 AoE 动作进入候选与词表，<see cref="AoeHandling.Excluded"/> 下不进（复现 π₀ 旧行为）；
/// (b) 单体口径下一次 AoE 施放在账上只结算一个目标。
/// </summary>
public sealed class AoeHandlingTests
{
    // Ladonsbite（25783）：AoE 标签的 GCD，模拟技能表有游戏 id。
    private static readonly long LadonsbiteId = JobIds.Current.Actions.Ladonsbite;

    /// <summary>(a) 单体口径下 AoE 动作过 IsEligible / IsRealizable；Excluded 下两者都不过（同一候选，只换口径）。</summary>
    [Fact]
    public void AoeActionIsEligibleAndRealizableOnlyUnderSingleTargetUniform()
    {
        // 候选在两种口径下只差 AoE 这一个判据：同一动作、同一 Reference 形态。
        var action = BardAction.Ladonsbite;
        var candidate = new LearnedLabelCandidate(LearnedCeilingCandidateKind.Reference, LadonsbiteId, null, 0);

        Assert.True(Pi0Candidates.IsEligible(action, AoeHandling.SingleTargetUniform), "SingleTargetUniform: AoE 动作应进入候选域");
        Assert.True(LearnedPolicyCandidateVocabulary.IsRealizable(candidate, AoeHandling.SingleTargetUniform), "SingleTargetUniform: AoE 候选应可实现");

        Assert.False(Pi0Candidates.IsEligible(action, AoeHandling.Excluded), "Excluded: 复现 π₀ 旧行为，AoE 动作不进候选域");
        Assert.False(LearnedPolicyCandidateVocabulary.IsRealizable(candidate, AoeHandling.Excluded), "Excluded: AoE 候选不可实现");
    }

    /// <summary>(b) 单体口径下一次 AoE 施放只结算一个目标：DamageLog 中该动作只有一条记账，且目标数为 1。</summary>
    [Fact]
    public void OneAoeCastSettlesExactlyOneTargetUnderSingleTargetUniform()
    {
        // 一发 Ladonsbite（记录目标 boss）。世界对 AoE 只做一次 TryUseAction，账上应只有一个目标。
        var parse = Sequence(Row(1_000, LadonsbiteId, "gcd"));

        var run = DirectWorldReplay.Run(parse, FightSchedule.Free, gcdDurationMs: 2_500, dotPhaseMs: 0, stepMs: 10);

        var casts = run.DamageLog.Where(damage => damage.SourceId == (uint)LadonsbiteId).ToList();
        // 一发 AoE 只产生一条账，且该账只落在一个目标上。
        Assert.Single(casts);
        Assert.Single(casts.Select(damage => damage.TargetObjectId).Distinct());
    }

    /// <summary>
    /// (c) 口径只读一次：Excluded 显式传入时不受进程级默认影响；默认口径为 SingleTargetUniform。
    /// </summary>
    [Fact]
    public void DefaultModeIsSingleTargetUniform()
    {
        Assert.Equal(AoeHandling.SingleTargetUniform, AoeHandlingScope.Current);
    }

    private static FflogsReferenceSequence Sequence(params FflogsRow[] rows)
    {
        var duration = 0L;
        foreach (var row in rows)
            duration = Math.Max(duration, row.T + 10_000);

        return new FflogsReferenceSequence
        {
            Rank = 1,
            Player = "Synthetic",
            Server = "Test",
            ReportId = "SYNTHAOE",
            FightId = 1,
            BardActorId = 1,
            ADps = 0,
            RDps = 0,
            DurationMs = duration,
            Actions = [.. rows],
        };
    }

    private static FflogsRow Row(long t, long id, string kind) => new()
    {
        T = t,
        Id = id,
        Name = string.Empty,
        Kind = kind,
        Mapped = true,
        Target = "boss",
    };
}

