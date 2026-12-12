using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Beastmaster;

[assembly: CombatRoutinePackage("AEAssist.ACR.BeastmasterAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.BeastmasterAI;

/// <summary>驯兽师（Lv 1–50 限定职业）PvE 战斗循环包入口。</summary>
public sealed class BeastmasterPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.bst");
    private readonly AcrTimelineView _timeline = new();
    private ICombatRoutineHostAbilities? _host;
    private ICombatTimeline? _timelineSource;

    public PackageId PackageId => new("AEAssist.ACR.BeastmasterAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(
            RotationId,
            "Beastmaster",
            "AEAssist4",
            [JobId.Beastmaster],
            MinLevel: BeastmasterJobFacts.MinLevel,
            MaxLevel: BeastmasterJobFacts.MaxLevel)
    ];

    public void Start(ICombatRoutineHostAbilities host)
    {
        _host = host;
        _timelineSource = host.Services.Get<ICombatTimeline>();
        _timeline.Refresh(_timelineSource);
    }

    public void Stop()
    {
        _host = null;
        _timelineSource = null;
        _timeline.Reset();
    }

    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId != RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        _timelineSource ??= _host?.Services.Get<ICombatTimeline>();
        _timeline.Refresh(_timelineSource);
        var debugState = new BeastmasterDebugState();
        var defense = new BeastmasterDefense();
        var debugPanel = new BeastmasterDebugPanel(debugState);

        return Rotation.Create()
            .ActionCatalog(BeastmasterActions.Catalog)
            .Ui(BeastmasterSettings.Ui)
            .StandalonePanels(debugPanel)
            .Command(BeastmasterCommands.CommandBattlehorn1, BeastmasterCommands.Battlehorn1, BeastmasterCommands.SpecBattlehorn1)
            .Command(BeastmasterCommands.CommandBattlehorn2, BeastmasterCommands.Battlehorn2, BeastmasterCommands.SpecBattlehorn2)
            .Command(BeastmasterCommands.CommandBattlehorn3, BeastmasterCommands.Battlehorn3, BeastmasterCommands.SpecBattlehorn3)
            .Command(BeastmasterCommands.CommandMitSelfBorrow, BeastmasterCommands.MitSelfBorrow, BeastmasterCommands.SpecMitSelfBorrow)
            .Mitigation(defense.Mitigation)
            .OnEnter(_ =>
            {
                _timeline.Refresh(_timelineSource);
                debugState.Reset();
                defense.Reset();
            })
            .OnUpdate((frame, _) =>
            {
                _timeline.Refresh(_timelineSource);
                debugState.Observe(frame);
                defense.Observe(frame);
            })
            .Resolver(ResolverLane.Pull, "beastmaster-pull", (frame, context) =>
            {
                var result = BeastmasterPolicy.Pull(frame, context);
                debugState.Record(frame.Header.SampledAtMs, ResolverLane.Pull, "bst-pull", in result);
                return result;
            })
            .Resolver(ResolverLane.Always, "beastmaster-always", (frame, context) =>
            {
                var result = BeastmasterPolicy.Always(frame, context);
                debugState.Record(frame.Header.SampledAtMs, ResolverLane.Always, "bst-always", in result);
                return result;
            })
            .Resolver(ResolverLane.Gcd, "beastmaster-gcd", (frame, context) =>
            {
                var result = BeastmasterPolicy.Gcd(frame, context, defense, _timeline);
                debugState.Record(frame.Header.SampledAtMs, ResolverLane.Gcd, "bst-gcd", in result);
                return result;
            })
            .Resolver(ResolverLane.Ogcd, "beastmaster-ogcd", (frame, context) =>
            {
                var result = BeastmasterPolicy.Ogcd(frame, context, _timeline);
                debugState.Record(frame.Header.SampledAtMs, ResolverLane.Ogcd, "bst-ogcd", in result);
                return result;
            });
    }
}
