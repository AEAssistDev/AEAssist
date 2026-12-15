using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Monk;

[assembly: CombatRoutinePackage("AEAssist.ACR.MonkAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.MonkAI;

/// <summary>注册覆盖 PvE 等级同步的武僧纯优先级循环。</summary>
public sealed class MonkPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.mnk");
    private ICombatRoutineHostAbilities? _host;

    public PackageId PackageId => new("AEAssist.ACR.MonkAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(RotationId, "Monk", "AEAssist4", [JobId.Monk],
            MinLevel: MonkJobFacts.MinLevel, MaxLevel: MonkJobFacts.MaxLevel)
    ];

    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    public void Stop() => _host = null;

    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId != RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        var policy = new MonkPolicy(_host?.Services.Get<ICombatTimeline>());
        var debugPanel = new MonkDebugPanel(policy);

        return Rotation.Create()
            .ActionCatalog(MonkActions.Catalog)
            .Ui(MonkSettings.Ui)
            .StandalonePanels(debugPanel)
            .Facts(new RotationFactDeclaration("melee.desired_positional", RotationFactKind.Int64))
            .Command("mit.party.feint", MonkCommands.MitPartyFeint, MonkCommands.SpecFeint)
            .Command("mit.party.mantra", MonkCommands.MitPartyMantra, MonkCommands.SpecMantra)
            .Command("mit.self.riddle_of_earth", MonkCommands.MitSelfRiddleOfEarth, MonkCommands.SpecRiddleOfEarth)
            .Command("util.true_north", MonkCommands.UtilTrueNorth, MonkCommands.SpecTrueNorth)
            .Command("util.anti_kb", MonkCommands.UtilAntiKb, MonkCommands.SpecArmsLength)
            .Mitigation(MonkMitigation.Select)
            .OnEnter(_ => policy.Reset())
            .OnUpdate((frame, context) =>
            {
                policy.Observe(frame);
                try
                {
                    context.SetFact("melee.desired_positional", SettingValue.FromInt64(policy.EvaluateDesiredPositional(frame, context)));
                }
                catch (InvalidOperationException ex) when (ex.Message.Contains("named-value sink", StringComparison.Ordinal))
                {
                    // 最小测试上下文未挂载命名值面时静默跳过。
                }
            })
            .Resolver(ResolverLane.Pull, "monk-pull", (frame, context) => policy.Pull(frame, context))
            .Resolver(ResolverLane.Gcd, "monk-gcd", (frame, context) => policy.Gcd(frame, context))
            .Resolver(ResolverLane.Ogcd, "monk-ogcd", (frame, context) => policy.Ogcd(frame, context));
    }
}
