using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 裁剪面每写一个来源族，角色表都必须认得：<see cref="BardConstraintRoleMap.TagOf"/> 给族、
/// <see cref="BardConstraintRoleMap.RoleOf"/> 给档、<see cref="BardConstraintRoleMap.SourceOf"/> 能反查回来源串，
/// 而且 <see cref="BardConstraintSource.Owns"/> 认它——缺任何一条，<see cref="BardConstraintSource"/> 重建约束时
/// 都会因"来源不可反查"把这条裁剪丢掉，裁剪于是既不进规划也不进不可行证据。
///
/// <para>
/// 扣留这一族曾经正是这种状态：ledger 记了、审计能数到，但约束集里没有它，
/// 于是"被裁掉的伶牙俐齿"在规划面上完全不存在。
/// </para>
/// </summary>
public class BardConstraintRoleMapTests
{
    [Fact]
    public void TheBurstHeadHoldIsRegisteredAsAPruneSource()
    {
        Assert.Equal(
            BardConstraintTag.ScheduledBurstHeadHold,
            BardConstraintRoleMap.TagOf(BardConstraintRoleMap.ScheduledBurstHeadHoldSource));
        Assert.Equal(
            BardConstraintRole.HeuristicPrune,
            BardConstraintRoleMap.RoleOf(BardConstraintRoleMap.ScheduledBurstHeadHoldSource));
        Assert.Equal(
            BardConstraintRoleMap.ScheduledBurstHeadHoldSource,
            BardConstraintRoleMap.SourceOf(BardConstraintTag.ScheduledBurstHeadHold));
    }

    // 每个裁剪族都必须能"来源串 → 族 → 来源串"回环；只登记一半（有 TagOf 没 SourceOf）
    // 会让 owner 判定与约束镜像各自看到不同的真相。
    [Fact]
    public void EveryPruneTagRoundTripsThroughItsSource()
    {
        BardConstraintTag[] pruneTags =
        [
            BardConstraintTag.RecoveryBurstHold,
            BardConstraintTag.ScheduledSongSwitch,
            BardConstraintTag.ScheduledBurstHeadHold,
        ];

        foreach (var tag in pruneTags)
        {
            var source = BardConstraintRoleMap.SourceOf(tag);
            Assert.False(string.IsNullOrEmpty(source), $"{tag} must map to a source string");
            Assert.Equal(tag, BardConstraintRoleMap.TagOf(source));
            Assert.Equal(BardConstraintRole.HeuristicPrune, BardConstraintRoleMap.RoleOf(source));
        }
    }

    [Fact]
    public void TheSourceOwnsItsOwnPruneTag()
    {
        var source = NewSource(out _);

        Assert.True(source.Owns(BardConstraintRoleMap.ScheduledBurstHeadHoldSource));
        Assert.False(source.Owns("ai.bard: some other producer"));
    }

    // 登记齐了才算"镜像成软约束"：裁剪进 ledger 之后，约束集里必须真的出现一条
    // "柔软、自动、禁止、主体是被扣留的那一发"的约束，且来源指回扣留这一族。
    [Fact]
    public void TheHoldIsMirroredIntoASoftProhibition()
    {
        var source = NewSource(out var scheduler);
        var ironJaws = (int)BardActions.Of(BardAction.IronJaws).CanonicalId;

        scheduler.Observe(new PlannerState { NowMs = 0, InBurstWindow = true, BurstWindowKnown = true });
        source.ObservePrune(BardSong.WanderersMinuet, ragingRemainingMs: 0, ragingCooldownMs: 0);

        Assert.True(source.Ledger.TryMatch(ironJaws, out var ledgerTag));
        Assert.Equal(BardConstraintTag.ScheduledBurstHeadHold, ledgerTag);

        var set = new PlanConstraintSet();
        source.Contribute(0, set, out _);

        var found = false;
        foreach (var constraint in set.Constraints)
        {
            if (constraint.Subject != ironJaws || constraint.Source != BardConstraintRoleMap.ScheduledBurstHeadHoldSource)
                continue;

            Assert.Equal(PlanConstraintKind.ActionBan, constraint.Kind);
            Assert.Equal(PlanHardness.Soft, constraint.Hardness);
            Assert.Equal(PlanConstraintOwnership.Automatic, constraint.Ownership);
            found = true;
        }

        Assert.True(found, "the held action must surface as a soft prohibition in the constraint set");
    }

    private static BardConstraintSource NewSource(out BardScheduler scheduler)
    {
        scheduler = new BardScheduler(SchedulePlan.Default, BardPolicyParameters.Default);
        return new BardConstraintSource(new BardControl(), recovery: null, scheduler);
    }
}
