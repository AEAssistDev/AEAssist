using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Warrior;

[assembly: CombatRoutinePackage("AEAssist.ACR.WarriorAI")]

namespace AEAssist.ACR.WarriorAI;

/// <summary>注册覆盖 PvE 等级同步的战士循环。</summary>
public sealed class WarriorPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.war");
    private readonly AcrTimelineView _timeline = new();
    private ICombatRoutineHostAbilities? _host;
    private ICombatTimeline? _timelineSource;

    public PackageId PackageId => new("AEAssist.ACR.WarriorAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
        [new(RotationId, "Warrior", "AEAssist4", [JobId.Warrior], MinLevel: 1, MaxLevel: 100)];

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

        return Rotation.Create()
            .ActionCatalog(WarriorActions.Catalog)
            .Ui(WarriorSettings.Ui)
            .Command(WarriorCommands.ShirkOtherTank)
            .Command("mit.party.reprisal", WarriorCommands.MitPartyReprisal)
            .Command("mit.party.shake_it_off", WarriorCommands.MitPartyShakeItOff)
            .Command("mit.self.rampart", WarriorCommands.MitSelfRampart)
            .Command("mit.self.vengeance", WarriorCommands.MitSelfVengeance)
            .Command("mit.self.bloodwhetting", WarriorCommands.MitSelfBloodwhetting)
            .Command("mit.self.thrill", WarriorCommands.MitSelfThrill)
            .Command("mit.self.holmgang", WarriorCommands.MitSelfHolmgang)
            .Command("mit.ally.nascent_flash", WarriorCommands.MitAllyNascentFlash)
            .Command("util.anti_kb", WarriorCommands.UtilAntiKb)
            .Mitigation(WarriorDefense.Mitigation)
            .TankBusterMitigation(WarriorDefense.TankBusterMitigation, includePartyTargets: true)
            .OnEnter(_ => _timeline.Refresh(_timelineSource))
            .OnUpdate((_, _) => _timeline.Refresh(_timelineSource))
            .Resolver(ResolverLane.Pull, "warrior-pull", WarriorEnmity.Pull)
            .Resolver(ResolverLane.Always, "warrior-idle-enmity-ogcd", WarriorEnmity.IdleOgcd)
            .Resolver(ResolverLane.Gcd, "warrior-enmity-gcd", WarriorEnmity.Gcd)
            .Resolver(ResolverLane.Gcd, "warrior-gcd", (frame, context) => WarriorPolicy.Gcd(frame, context, _timeline))
            .Resolver(ResolverLane.Ogcd, "warrior-ogcd", (frame, context) => WarriorPolicy.Ogcd(frame, context, _timeline));
    }
}
