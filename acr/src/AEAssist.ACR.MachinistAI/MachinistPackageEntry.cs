using AEAssist4.Jobs.Machinist;
using AEAssist4.CombatRoutine.Contracts;

[assembly: CombatRoutinePackage("AEAssist.ACR.MachinistAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.MachinistAI;

/// <summary>机工士包唯一入口；同一 PvE 循环覆盖同步后的等级。</summary>
public sealed class MachinistPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private ICombatRoutineHostAbilities? _host;

    public PackageId PackageId => new("AEAssist.ACR.MachinistAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(new("ai.mch"), "Machinist", "AEAssist4", [JobId.Machinist],
            MinLevel: MachinistJobFacts.MinLevel, MaxLevel: MachinistJobFacts.MaxLevel)
    ];

    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId.Value != "ai.mch")
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        var policy = new MachinistPolicy(_host?.Services.Get<ICombatTimeline>());
        var opener = new MachinistOpener(policy);
        var targeting = new MachinistTargeting(policy);
        var debugPanel = new MachinistDebugPanel(policy);
        return Rotation.Create()
            .ActionCatalog(MachinistActions.Catalog)
            .Ui(MachinistSettings.Ui)
            .StandalonePanels(debugPanel)
            .Command("mit.party.tactician", MachinistCommands.MitPartyTactician, MachinistCommands.SpecTactician)
            .Command("mit.party.dismantle", MachinistCommands.MitPartyDismantle, MachinistCommands.SpecDismantle)
            .Command("util.anti_kb", MachinistCommands.UtilAntiKb, MachinistCommands.SpecAntiKb)
            .Command("util.interrupt", MachinistCommands.UtilInterrupt, MachinistCommands.SpecUtilInterrupt)
            .AoeTargeting(targeting.Select)
            .Mitigation(MachinistMitigation.Select)
            .Plans([opener.Build()])
            .OnEnter(_ => policy.Reset())
            .OnUpdate((frame, context) => policy.Observe(frame, context.ExecutionEpoch))
            .Resolver(ResolverLane.Gcd, "machinist-gcd", (frame, context) => policy.Gcd(frame, context))
            .Resolver(ResolverLane.Ogcd, "machinist-ogcd", (frame, context) =>
            {
                var result = policy.Ogcd(frame, context);
                policy.RecordDecision(frame.Header.SampledAtMs, ResolverLane.Ogcd, "mch-ogcd", in result);
                return result;
            });
    }

    /// <summary>会话启动：保存宿主能力门面以读取副本时间轴。</summary>
    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    /// <summary>会话结束：释放宿主门面引用。</summary>
    public void Stop() => _host = null;
}
