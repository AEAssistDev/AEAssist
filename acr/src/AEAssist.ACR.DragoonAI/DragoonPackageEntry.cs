using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Dragoon;

[assembly: CombatRoutinePackage("AEAssist.ACR.DragoonAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.DragoonAI;

/// <summary>国服 7.58 龙骑士 PvE 轮转、时间轴命令与开怪入口。</summary>
public sealed class DragoonPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.drg");
    private ICombatRoutineHostAbilities? _host;

    public PackageId PackageId => new("AEAssist.ACR.DragoonAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(RotationId, "Dragoon", "AEAssist4", [JobId.Dragoon],
            MinLevel: DragoonJobFacts.MinLevel, MaxLevel: DragoonJobFacts.MaxLevel)
    ];

    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId != RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        var policy = new DragoonPolicy(_host?.Services.Get<ICombatTimeline>());
        var targeting = new DragoonTargeting(policy);
        var debugPanel = new DragoonDebugPanel(policy);
        return Rotation.Create()
            .ActionCatalog(DragoonActions.Catalog)
            .Ui(DragoonSettings.Ui)
            .StandalonePanels(debugPanel)
            .Command(DragoonCommands.CommandMitPartyFeint, DragoonCommands.MitPartyFeint, DragoonCommands.SpecFeint)
            .Command(DragoonCommands.CommandUtilTrueNorth, DragoonCommands.UtilTrueNorth, DragoonCommands.SpecTrueNorth)
            .Command(DragoonCommands.CommandUtilAntiKb, DragoonCommands.UtilAntiKb, DragoonCommands.SpecArmsLength)
            .AoeTargeting(targeting.Select)
            .Mitigation(DragoonMitigation.Select)
            .OnEnter(_ => policy.Reset())
            .OnUpdate((frame, _) => policy.Observe(frame))
            .Resolver(ResolverLane.Pull, "dragoon-pull", (frame, context) =>
            {
                var result = policy.Pull(frame, context);
                policy.RecordDecision(frame.Header.SampledAtMs, ResolverLane.Pull, "drg-pull", in result);
                return result;
            })
            .Resolver(ResolverLane.Gcd, "dragoon-gcd", (frame, context) => policy.Gcd(frame, context))
            .Resolver(ResolverLane.Ogcd, "dragoon-ogcd", (frame, context) => policy.Ogcd(frame, context));
    }

    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    public void Stop() => _host = null;
}
