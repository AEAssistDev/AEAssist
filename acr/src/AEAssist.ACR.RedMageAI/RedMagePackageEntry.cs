using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.RedMage;

[assembly: CombatRoutinePackage("AEAssist.ACR.RedMageAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.RedMageAI;

/// <summary>赤魔法师 7.58 PvE 轮转、减伤控制与倒计时起手入口。</summary>
public sealed class RedMagePackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.rdm");
    private ICombatRoutineHostAbilities? _host;

    public PackageId PackageId => new("AEAssist.ACR.RedMageAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(RotationId, "Red Mage", "AEAssist4", [JobId.RedMage],
            MinLevel: RedMageJobFacts.MinLevel, MaxLevel: RedMageJobFacts.MaxLevel)
    ];

    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId != RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        var policy = new RedMagePolicy(_host?.Services.Get<ICombatTimeline>());
        var targeting = new RedMageTargeting(policy);
        var debugPanel = new RedMageDebugPanel(policy);
        return Rotation.Create()
            .ActionCatalog(RedMageActions.Catalog)
            .Ui(RedMageSettings.Ui)
            .StandalonePanels(debugPanel)
            .Command("mit.party.addle", RedMageCommands.MitPartyAddle, RedMageCommands.SpecAddle)
            .Command("mit.party.magick_barrier", RedMageCommands.MitPartyMagickBarrier, RedMageCommands.SpecMagickBarrier)
            .Command("util.anti_kb", RedMageCommands.UtilAntiKb, RedMageCommands.SpecAntiKb)
            .Plans([RedMageOpener.Build()])
            .AoeTargeting(targeting.Select)
            .Mitigation(RedMageMitigation.Select)
            .OnEnter(_ => policy.Reset())
            .OnUpdate((frame, context) =>
            {
                policy.CustomOpener = context.ReadBool(RedMageSettings.AutoPull) && context.ReadBool(RedMageSettings.CustomOpener);
                policy.SetActions(context.ReadBool(RedMageSettings.Corps), context.ReadBool(RedMageSettings.Engage),
                    context.ReadBool(RedMageSettings.Displace));
                policy.Observe(frame);
            })
            .Resolver(ResolverLane.Pull, "redmage-pull", (frame, _) =>
            {
                var result = policy.PickGcd(frame);
                policy.RecordDecision(frame.Header.SampledAtMs, ResolverLane.Pull, "rdm-pull", in result);
                return result;
            })
            .Resolver(ResolverLane.Gcd, "redmage-gcd", (frame, _) => policy.Gcd(frame))
            .Resolver(ResolverLane.Ogcd, "redmage-ogcd", (frame, _) => policy.Ogcd(frame));
    }

    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    public void Stop() => _host = null;
}
