using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 专用的强制时刻重放：到记录时刻就交，不等就绪、不排队、不重试；每次尝试都留
/// (recordedAtMs, submittedAtMs, id, lane)。被宿主拒绝由事后 `EpisodeTrace` 对账，host 不猜。
/// 与 `SequenceRotationHost` 的“威力重放”语义完全分开；后者不改。
/// </summary>
public sealed class FidelityRotationHost : IRotationCallbackHost
{
    public const string GcdKey = "Gcd:fidelity";
    public const string OgcdKey = "Ogcd:fidelity";

    private static readonly ResolverRegistration[] Registrations =
    [
        new(GcdKey, ResolverLane.Gcd),
        new(OgcdKey, ResolverLane.Ogcd),
    ];

    private readonly List<Queued> _gcd = [];
    private readonly List<Queued> _ogcd = [];
    private readonly List<Attempt> _attempts = [];
    private readonly Func<uint, bool>? _isReady;
    private int _gcdIndex;
    private int _ogcdIndex;

    public FidelityRotationHost(IReadOnlyList<FflogsReferenceSequence.ActionRow> actions, Func<uint, bool>? isReady = null)
    {
        ArgumentNullException.ThrowIfNull(actions);
        _isReady = isReady;
        foreach (var row in actions)
        {
            if (!row.Mapped || row.Kind is not ("gcd" or "ogcd") || row.Id is <= 0 or > uint.MaxValue
                || !BardActionTable.TryGetBardActionKey((uint)row.Id, out var key)
                || !BardActions.TryParseKey(key, out var action))
            {
                Skipped++;
                continue;
            }

            var queued = new Queued(row.T, action, (uint)row.Id);
            if (row.Kind == "gcd")
                _gcd.Add(queued);
            else
                _ogcd.Add(queued);
        }
    }

    public int Skipped { get; }

    public IReadOnlyList<Attempt> Attempts => _attempts;

    public IReadOnlyList<JobId> SupportedJobs => [JobId.Bard];

    public string Name => "AI Bard (fidelity forced replay)";

    public string Author => "AEAssist4";

    public IReadOnlyList<ResolverRegistration> ResolverRegistrations => Registrations;

    public ActionCatalog ActionCatalog => BardActions.Catalog;

    public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
    {
        var now = frame.Header.SampledAtMs;
        return resolverKey switch
        {
            GcdKey => Emit(_gcd, ref _gcdIndex, ResolverLane.Gcd, now),
            OgcdKey => Emit(_ogcd, ref _ogcdIndex, ResolverLane.Ogcd, now),
            _ => ResolverResult.NoDecision,
        };
    }

    private ResolverResult Emit(List<Queued> queue, ref int index, ResolverLane lane, long now)
    {
        if (index >= queue.Count)
            return ResolverResult.NoDecision;
        var entry = queue[index];
        if (entry.RecordedAtMs > now)
            return ResolverResult.NoDecision;
        index++;
        _attempts.Add(new Attempt(entry.RecordedAtMs, now, entry.ActionId, lane, _isReady?.Invoke(entry.ActionId) ?? false));
        ref readonly var definition = ref BardActions.Of(entry.Action);
        var target = definition.Target == ActionTargetCompatibility.Hostile
            ? ActionTarget.CurrentTarget
            : ActionTarget.Self;
        return lane == ResolverLane.Gcd
            ? IntentBuild.Gcd(definition.Key, target)
            : IntentBuild.Ogcd(definition.Key, WeaveTiming.Asap, target);
    }

    public void Dispose() { }

    public readonly record struct Attempt(long RecordedAtMs, long SubmittedAtMs, uint ActionId, ResolverLane Lane, bool ReadyAtSubmit);

    private readonly record struct Queued(long RecordedAtMs, BardAction Action, uint ActionId);
}

