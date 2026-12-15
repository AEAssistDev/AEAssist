using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Pictomancer;

[assembly: CombatRoutinePackage("AEAssist.ACR.PictomancerAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.PictomancerAI;

/// <summary>绘灵法师 PvE 轮转与倒计时起手入口。</summary>
public sealed class PictomancerPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private ICombatRoutineHostAbilities? _host;

    public PackageId PackageId => new("AEAssist.ACR.PictomancerAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(new("ai.pct"), "Pictomancer", "AEAssist4", [JobId.Pictomancer],
            MinLevel: PictomancerJobFacts.MinLevel, MaxLevel: PictomancerJobFacts.MaxLevel)
    ];

    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId.Value != "ai.pct")
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        var policy = new PictomancerPolicy(_host?.Services.Get<ICombatTimeline>());
        var targeting = new PictomancerTargeting(policy);
        var debugPanel = new PictomancerDebugPanel(policy);
        var motion = new MotionStateTracker();
        var motionObserved = false;
        return Rotation.Create()
            .ActionCatalog(PictomancerCommands.Catalog)
            .Ui(PictomancerSettings.Ui)
            .StandalonePanels(debugPanel)
            .Command(PictomancerCommands.CommandMitPartyAddle, PictomancerCommands.MitPartyAddle, PictomancerCommands.SpecAddle)
            .Command(PictomancerCommands.CommandMitPartyTemperaGrassa, PictomancerCommands.MitPartyTemperaGrassa, PictomancerCommands.SpecTemperaGrassa)
            .Command(PictomancerCommands.CommandMitSelfTemperaCoat, PictomancerCommands.MitSelfTemperaCoat, PictomancerCommands.SpecTemperaCoat)
            .Command(PictomancerCommands.CommandUtilAntiKb, PictomancerCommands.UtilAntiKb, PictomancerCommands.SpecAntiKb)
            .Plans([PictomancerOpener.Build()])
            .AoeTargeting(targeting.Select)
            .Mitigation(PictomancerMitigation.Select)
            .OnEnter(_ =>
            {
                policy.Reset();
                motion.Reset();
                motionObserved = false;
            })
            .OnUpdate((frame, _) =>
            {
                policy.Observe(frame);
                motion.Observe(frame, PictomancerPolicy.HasAttackTarget(frame));
                motionObserved = true;
            })
            .Resolver(ResolverLane.Pull, "pictomancer-pull", (frame, context) =>
            {
                var result = policy.PickGcd(frame, context: context);
                // Pull 只负责自身准备，攻击由常规 GCD 规则按当前量谱选择。
                if (result.Outcome == ResolverOutcome.Execute && result.Intent.Target.Kind != ActionTargetKind.Self)
                    return ResolverResult.NoDecision;
                policy.RecordDecision(frame.Header.SampledAtMs, ResolverLane.Pull, "pct-pull", in result);
                return result;
            })
            .Resolver(ResolverLane.Always, "pictomancer-idle-ogcd", (frame, context) =>
                frame.ExecutionWindow is { CanSubmitOgcd: false, CanSubmitIdleOgcd: true }
                    ? policy.IdleOgcd(frame, context, motionObserved ? motion : null) : ResolverResult.NoDecision)
            .Resolver(ResolverLane.Gcd, "pictomancer-gcd", (frame, context) => policy.Gcd(frame, context))
            .Resolver(ResolverLane.Ogcd, "pictomancer-ogcd", (frame, context) => policy.Ogcd(frame, context, motionObserved ? motion : null));
    }

    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    public void Stop() => _host = null;
}
