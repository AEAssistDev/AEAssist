using AEAssist4.ACR.Common;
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
                policy.CustomOpener = RedMagePolicy.ReadBoolSetting(context, RedMageSettings.AutoPull)
                    && RedMagePolicy.ReadBoolSetting(context, RedMageSettings.CustomOpener);
                policy.SetActions(
                    RedMagePolicy.ReadBoolSetting(context, RedMageSettings.Corps),
                    RedMagePolicy.ReadBoolSetting(context, RedMageSettings.Engage),
                    RedMagePolicy.ReadBoolSetting(context, RedMageSettings.Displace, false),
                    RedMagePolicy.ReadBoolSetting(context, RedMageSettings.ReserveCorps, false),
                    RedMagePolicy.ReadBoolSetting(context, RedMageSettings.ReserveDisplace, false),
                    RedMagePolicy.ReadBoolSetting(context, RedMageSettings.HoldDisplacementWhileMoving, true));
                policy.SetHeal(
                    RedMagePolicy.ReadBoolSetting(context, RedMageSettings.Heal, false),
                    RedMagePolicy.ReadFloatSetting(context, RedMageSettings.HealThreshold, RedMageSettings.DefaultHealThreshold));
                policy.Observe(frame);
            })
            .Resolver(ResolverLane.Always, "redmage-idle-ogcd", (frame, context) =>
                frame.ExecutionWindow is { CanSubmitOgcd: false, CanSubmitIdleOgcd: true }
                    ? policy.IdleOgcd(frame, context) : ResolverResult.NoDecision)
            .Resolver(ResolverLane.Gcd, "redmage-gcd", (frame, context) => policy.Gcd(frame, context))
            .Resolver(ResolverLane.Ogcd, "redmage-ogcd", (frame, context) => policy.Ogcd(frame, context));
    }

    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    public void Stop() => _host = null;
}
