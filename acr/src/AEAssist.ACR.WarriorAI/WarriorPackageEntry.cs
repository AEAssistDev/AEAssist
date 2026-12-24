using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Warrior;

[assembly: CombatRoutinePackage("AEAssist.ACR.WarriorAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.WarriorAI;

/// <summary>注册覆盖 PvE 等级同步的战士与斧术师循环。</summary>
public sealed class WarriorPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.war");
    private static readonly RotationId MarauderRotationId = new("ai.mrd");
    private const byte MarauderMaxLevel = 30;
    private static readonly ActionCatalog MarauderCatalog = BuildMarauderCatalog();
    private readonly AcrTimelineView _timeline = new();
    private ICombatRoutineHostAbilities? _host;
    private ICombatTimeline? _timelineSource;

    private static ActionCatalog BuildMarauderCatalog()
    {
        var allowed = WarriorActionTable.ForLevel(MarauderMaxLevel)
            .Select(static action => action.ActionId)
            .ToHashSet();
        return new(WarriorActions.Catalog.Entries
            .Where(entry => allowed.Contains(entry.CanonicalId))
            .ToArray());
    }

    public PackageId PackageId => new("AEAssist.ACR.WarriorAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(RotationId, "Warrior", "AEAssist4", [JobId.Warrior], MinLevel: 1, MaxLevel: 100),
        new(MarauderRotationId, "Marauder", "AEAssist4", [JobId.Marauder], MinLevel: 1, MaxLevel: MarauderMaxLevel)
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
        var isMarauder = rotationId == MarauderRotationId;
        if (!isMarauder && rotationId != RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        _timelineSource ??= _host?.Services.Get<ICombatTimeline>();
        _timeline.Refresh(_timelineSource);
        var monitor = new AcrDebugMonitor<WarriorDebugMetrics>();
        var debugPanel = new WarriorDebugPanel(monitor);
        var expectedJob = isMarauder ? JobId.Marauder : JobId.Warrior;
        var maxRuleLevel = isMarauder ? MarauderMaxLevel : (byte)100;
        var policy = new WarriorPolicy(expectedJob, maxRuleLevel);
        var targeting = new WarriorTargeting(policy, _timeline);
        var motion = new MotionStateTracker();
        var motionObserved = false;

        var rotation = Rotation.Create()
            .ActionCatalog(isMarauder ? MarauderCatalog : WarriorActions.Catalog)
            .Ui(isMarauder ? MarauderSettings.Ui : WarriorSettings.Ui)
            .StandalonePanels(debugPanel)
            .AoeTargeting(targeting.Select)
            .Mitigation((frame, context, request) =>
                WarriorDefense.Mitigation(frame, context, request, expectedJob, maxRuleLevel))
            .TankBusterMitigation(
                (frame, context, request) =>
                    WarriorDefense.TankBusterMitigation(frame, context, request, _timeline, expectedJob, maxRuleLevel),
                includePartyTargets: true)
            .OnEnter(_ =>
            {
                _timeline.Refresh(_timelineSource);
                monitor.Reset();
                policy.Reset();
                motion.Reset();
                motionObserved = false;
            })
            .OnUpdate((frame, lifecycle) =>
            {
                _ = lifecycle;
                _timeline.Refresh(_timelineSource);
                policy.Observe(frame, _timeline);
                monitor.Observe(frame, WarriorDebugPanel.Sampler);
                motion.Observe(frame, TargetQuery.TryAttackTarget(frame, out _, out _));
                motionObserved = true;
            })
            .Resolver(ResolverLane.Pull, "warrior-pull", (frame, context) =>
            {
                var spec = policy.EnmitySpecForRotation;
                var result = TankDungeonEnmity.Pull(frame, context, in spec);
                monitor.Record(frame.Header.SampledAtMs, ResolverLane.Pull, "war-pull", in result);
                return result;
            })
            .Resolver(ResolverLane.Always, "warrior-idle-enmity-ogcd", (frame, context) =>
            {
                var spec = policy.EnmitySpecForRotation;
                var result = TankDungeonEnmity.IdleOgcd(frame, context, in spec);
                monitor.Record(frame.Header.SampledAtMs, ResolverLane.Always, "war-idle-enmity", in result);
                return result;
            })
            .Resolver(ResolverLane.Gcd, "warrior-enmity-gcd", (frame, context) =>
            {
                var spec = policy.EnmitySpecForRotation;
                var result = TankDungeonEnmity.Gcd(frame, context, in spec);
                monitor.Record(frame.Header.SampledAtMs, ResolverLane.Gcd, "war-enmity-gcd", in result);
                return result;
            })
            .Resolver(ResolverLane.Gcd, "warrior-gcd", (frame, context) =>
            {
                var result = policy.Gcd(frame, context, _timeline, out var ruleId, motionObserved ? motion : null);
                monitor.Record(frame.Header.SampledAtMs, ResolverLane.Gcd, ruleId ?? "war-gcd", in result);
                return result;
            })
            .Resolver(ResolverLane.Ogcd, "warrior-ogcd", (frame, context) =>
            {
                var result = policy.Ogcd(frame, context, _timeline, out var ruleId, motionObserved ? motion : null);
                monitor.Record(frame.Header.SampledAtMs, ResolverLane.Ogcd, ruleId ?? "war-ogcd", in result);
                return result;
            });

        if (isMarauder)
        {
            return rotation
                .Command("mit.party.reprisal", (frame, context) => WarriorCommands.MitPartyReprisal(frame, context, expectedJob, maxRuleLevel), WarriorCommands.SpecMitPartyReprisal)
                .Command("mit.self.rampart", (frame, context) => WarriorCommands.MitSelfRampart(frame, context, expectedJob, maxRuleLevel), WarriorCommands.SpecMitSelfRampart)
                .Command("util.interrupt", (frame, context) => WarriorCommands.UtilInterrupt(frame, context, expectedJob, maxRuleLevel), WarriorCommands.SpecUtilInterrupt);
        }

        return rotation
            .Command(WarriorCommands.ShirkOtherTank, WarriorCommands.SpecShirkOtherTank)
            .Command("mit.party.reprisal", (frame, context) => WarriorCommands.MitPartyReprisal(frame, context, expectedJob, maxRuleLevel), WarriorCommands.SpecMitPartyReprisal)
            .Command("mit.party.shake_it_off", WarriorCommands.MitPartyShakeItOff, WarriorCommands.SpecMitPartyShakeItOff)
            .Command("mit.self.rampart", (frame, context) => WarriorCommands.MitSelfRampart(frame, context, expectedJob, maxRuleLevel), WarriorCommands.SpecMitSelfRampart)
            .Command("mit.self.vengeance", WarriorCommands.MitSelfVengeance, WarriorCommands.SpecMitSelfVengeance)
            .Command("mit.self.bloodwhetting", WarriorCommands.MitSelfBloodwhetting, WarriorCommands.SpecMitSelfBloodwhetting)
            .Command("mit.self.thrill", WarriorCommands.MitSelfThrill, WarriorCommands.SpecMitSelfThrill)
            .Command("mit.self.holmgang", WarriorCommands.MitSelfHolmgang, WarriorCommands.SpecMitSelfHolmgang)
            .Command("mit.ally.nascent_flash", WarriorCommands.MitAllyNascentFlash, WarriorCommands.SpecMitAllyNascentFlash)
            .Command("util.anti_kb", WarriorCommands.UtilAntiKb, WarriorCommands.SpecUtilAntiKb)
            .Command("util.interrupt", (frame, context) => WarriorCommands.UtilInterrupt(frame, context, expectedJob, maxRuleLevel), WarriorCommands.SpecUtilInterrupt);
    }
}
