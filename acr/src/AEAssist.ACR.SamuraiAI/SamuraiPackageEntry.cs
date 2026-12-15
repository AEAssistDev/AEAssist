using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Samurai;

[assembly: CombatRoutinePackage("AEAssist.ACR.SamuraiAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.SamuraiAI;

/// <summary>注册覆盖 PvE 等级同步的武士循环。</summary>
public sealed class SamuraiPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.sam");
    private readonly AcrTimelineView _timeline = new();
    private ICombatRoutineHostAbilities? _host;
    private ICombatTimeline? _timelineSource;

    public PackageId PackageId => new("AEAssist.ACR.SamuraiAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
        [new(RotationId, "Samurai", "AEAssist4", [JobId.Samurai], MinLevel: SamuraiJobFacts.MinLevel, MaxLevel: SamuraiJobFacts.MaxLevel)];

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
        var debugState = new SamuraiDebugState();
        var debugPanel = new SamuraiDebugPanel(debugState);
        var frameCache = new SamuraiPolicy.FrameCache();

        return Rotation.Create()
            .ActionCatalog(SamuraiActions.Catalog)
            .Ui(SamuraiSettings.Ui)
            .StandalonePanels(debugPanel)
            .Facts(new RotationFactDeclaration("melee.desired_positional", RotationFactKind.Int64))
            .Command(SamuraiCommands.CommandFeint, SamuraiCommands.MitPartyFeint, SamuraiCommands.SpecFeint)
            .Command(SamuraiCommands.CommandTengentsu, SamuraiCommands.MitSelfTengentsu, SamuraiCommands.SpecTengentsu)
            .Command(SamuraiCommands.CommandTrueNorth, SamuraiCommands.UtilTrueNorth, SamuraiCommands.SpecTrueNorth)
            .Command(SamuraiCommands.CommandAntiKb, SamuraiCommands.UtilAntiKb, SamuraiCommands.SpecAntiKb)
            .Mitigation(SamuraiMitigation.Select)
            .OnEnter(_ =>
            {
                _timeline.Refresh(_timelineSource);
                debugState.Reset();
                frameCache.Reset();
            })
            .OnUpdate((frame, context) =>
            {
                _timeline.Refresh(_timelineSource);
                debugState.Observe(frame);
                try
                {
                    context.SetFact(
                        "melee.desired_positional",
                        SettingValue.FromInt64(SamuraiPolicy.EvaluateDesiredPositional(frame, context, _timeline, frameCache)));
                }
                catch (InvalidOperationException ex) when (ex.Message.Contains("named-value sink", StringComparison.Ordinal))
                {
                    // 最小测试上下文未挂载命名值面时静默跳过。
                }
            })
            .Resolver(ResolverLane.Gcd, "samurai-gcd", (frame, context) =>
            {
                var result = SamuraiPolicy.Gcd(frame, context, _timeline, frameCache);
                debugState.Record(frame.Header.SampledAtMs, ResolverLane.Gcd, "sam-gcd", in result);
                return result;
            })
            .Resolver(ResolverLane.Ogcd, "samurai-ogcd", (frame, context) =>
            {
                var result = SamuraiPolicy.Ogcd(frame, context, _timeline, frameCache);
                debugState.Record(frame.Header.SampledAtMs, ResolverLane.Ogcd, "sam-ogcd", in result);
                return result;
            });
    }
}
