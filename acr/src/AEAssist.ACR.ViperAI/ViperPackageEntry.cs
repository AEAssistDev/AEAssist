using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Viper;

[assembly: CombatRoutinePackage("AEAssist.ACR.ViperAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.ViperAI;

/// <summary>注册覆盖 1–100 级 PvE 的蝰蛇剑士（7.58 国服）循环包。</summary>
public sealed class ViperPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.vpr");
    private readonly AcrTimelineView _timeline = new();
    private ICombatRoutineHostAbilities? _host;
    private ICombatTimeline? _timelineSource;

    public PackageId PackageId => new("AEAssist.ACR.ViperAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
        [new(RotationId, "Viper", "AEAssist4", [JobId.Viper], MinLevel: ViperJobFacts.MinLevel, MaxLevel: ViperJobFacts.MaxLevel)];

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
        var debugState = new ViperDebugState();
        var debugPanel = new ViperDebugPanel(debugState);
        var frameCache = new ViperPolicy.FrameCache();

        return Rotation.Create()
            .ActionCatalog(ViperActions.Catalog)
            .Ui(ViperSettings.Ui)
            .StandalonePanels(debugPanel)
            .Facts(new RotationFactDeclaration("melee.desired_positional", RotationFactKind.Int64))
            .Command(ViperCommands.CommandMitPartyFeint, ViperCommands.MitPartyFeint, ViperCommands.SpecMitPartyFeint)
            .Command(ViperCommands.CommandUtilTrueNorth, ViperCommands.UtilTrueNorth, ViperCommands.SpecUtilTrueNorth)
            .Command(ViperCommands.CommandUtilAntiKb, ViperCommands.UtilAntiKb, ViperCommands.SpecUtilAntiKb)
            .Mitigation(ViperMitigation.Select)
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
                        SettingValue.FromInt64(ViperPolicy.EvaluateDesiredPositional(frame, context, _timeline, frameCache)));
                }
                catch (InvalidOperationException ex) when (ex.Message.Contains("named-value sink", StringComparison.Ordinal))
                {
                    // 最小测试上下文未挂载命名值面时静默跳过。
                }
            })
            .Resolver(ResolverLane.Gcd, "viper-gcd", (frame, context) =>
            {
                var result = ViperPolicy.Gcd(frame, context, _timeline, frameCache);
                debugState.Record(frame.Header.SampledAtMs, ResolverLane.Gcd, "vpr-gcd", in result);
                return result;
            })
            .Resolver(ResolverLane.Ogcd, "viper-ogcd", (frame, context) =>
            {
                var result = ViperPolicy.Ogcd(frame, context, _timeline, frameCache);
                debugState.Record(frame.Header.SampledAtMs, ResolverLane.Ogcd, "vpr-ogcd", in result);
                return result;
            });
    }
}
