using System.Linq;
using System.Reflection;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

// Step 1 of the B' wiring: a fully proprietary host that really submits actions
// from a compiled shape (data, not a priority table), on both lanes, with no
// online search and no production changes. The door-1 judges read the trace it
// produces. The shape here is a stand-in: proving the wiring is the whole point
// of this step, the real quota compiler output belongs to a later step.
public sealed class S4TakeoverWiringTests(ITestOutputHelper output)
{
    static S4TakeoverWiringTests() => TrainingWorld.Configure(allowResearch: true);

    private const int EpisodeMs = 6_000;
    private const long FirstCycleMs = 120_000;
    private const long OneGcdMs = 2_500;

    private static readonly uint[] PartyBuffs = [101, 118, 25785];
    private static readonly uint[] Songs = [3559, 114, 116];

    // One entry of the compiled shape: when, which catalog key, which lane,
    // which target. Action identity enters as data, never as a decision branch.
    private readonly record struct CompiledStep(
        long AtMs, uint CanonicalId, ActionCatalogKey Key, ResolverLane Lane, ActionTarget Target);

    private static CompiledStep[] Shape() =>
    [
        new(0, 16495, BardActions.Of(BardAction.BurstShot).Key, ResolverLane.Gcd, ActionTarget.CurrentTarget),
        new(0, 101, BardActions.Of(BardAction.RagingStrikes).Key, ResolverLane.Ogcd, ActionTarget.Self),
        new(2_500, 16495, BardActions.Of(BardAction.BurstShot).Key, ResolverLane.Gcd, ActionTarget.CurrentTarget),
        new(700, 118, BardActions.Of(BardAction.BattleVoice).Key, ResolverLane.Ogcd, ActionTarget.Self),
        new(5_000, 7406, BardActions.Of(BardAction.CausticBite).Key, ResolverLane.Gcd, ActionTarget.CurrentTarget),
        new(1_400, 3559, BardActions.Of(BardAction.WanderersMinuet).Key, ResolverLane.Ogcd, ActionTarget.Self),
        new(7_500, 7407, BardActions.Of(BardAction.Stormbite).Key, ResolverLane.Gcd, ActionTarget.CurrentTarget),
    ];

    [Fact]
    public void ATakeoverHostSubmitsOnBothLanesAndPopulatesTheTrace()
    {
        CompiledShapeHost? host = null;
        var runner = new BardEpisodeRunner(world => host = new CompiledShapeHost(Shape(), world.IsReady));
        var result = runner.Run(
            new EpisodeOptions(DurationMs: EpisodeMs),
            new EpisodeScenario("s4-wiring", DurationMs: EpisodeMs));

        Assert.NotNull(host);
        Assert.True(host.ResolveCalls > 0, "the scheduler must reach the proprietary host");
        Assert.Contains(CompiledShapeHost.GcdKey, host.Keys);
        Assert.Contains(CompiledShapeHost.OgcdKey, host.Keys);
        Assert.True(host.Executes > 0, "the host must actually hand over actions");
        Assert.NotEmpty(result.Trace);
        Assert.Contains(result.Trace, entry => entry.IsGcd);
        Assert.Contains(result.Trace, entry => !entry.IsGcd);
        // No policy observation layer exists on a fully proprietary host.
        Assert.Null(result.KpiSamples);
        Assert.True(result.TotalPotency > 0f, "submitted actions must land in the world");

        var gcdCount = result.Trace.Count(entry => entry.IsGcd);
        var ogcdCount = result.Trace.Count(entry => !entry.IsGcd);
        output.WriteLine($"resolveCalls={host.ResolveCalls} executes={host.Executes} "
            + $"keys=[{string.Join(",", host.Keys)}] trace={result.Trace.Count} "
            + $"gcd={gcdCount} ogcd={ogcdCount} potency={result.TotalPotency} "
            + $"first=[{string.Join(",", result.Trace.Take(8).Select(e => $"{e.ActionId}@{e.AtMs}{(e.IsGcd ? "G" : "o")}"))}] "
            + $"kpiSamples=null door1=[partyBuffsNear3G={PartyBuffsNearThirdGcd(result.Trace)},"
            + $"songBeforeBuff={SongNotLaterThanFirstPartyBuff(result.Trace)},"
            + $"ironJawsInFirstCycle={IronJawsWithinFirstCycle(result.Trace)}]");
    }

    [Fact]
    public void TheOnlineHostRunsNoSearchAndNamesNoActionKeys()
    {
        var resolve = typeof(CompiledShapeHost).GetMethod("Resolve")!;
        Assert.NotNull(resolve);

        foreach (var call in IlReferenceScan.CalledMethods(resolve))
        {
            var owner = call.DeclaringType;
            Assert.False(owner == typeof(PlanDeadlineSearch)
                         || owner == typeof(PlanIndependentReplay)
                         || owner == typeof(BardPolicy)
                         || owner == typeof(BardTwoLayerResolver),
                $"the online path must not call {owner?.Name}.{call.Name}");
        }

        var keys = new[] { "burst-shot", "raging-strikes", "battle-voice", "wanderers-minuet", "iron-jaws" };
        foreach (var literal in IlReferenceScan.StringLiterals(resolve))
            foreach (var key in keys)
                Assert.DoesNotContain(key, literal, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheThreeObservationJudgesSeparateTheReferenceShapeFromTheRealMachineShape()
    {
        var reference = new[]
        {
            new EpisodeTrace(0, 7407, true),
            new EpisodeTrace(2_500, 7406, true),
            new EpisodeTrace(5_000, 16495, true),
            new EpisodeTrace(5_000, 3559, false),
            new EpisodeTrace(5_200, 101, false),
            new EpisodeTrace(42_800, 3560, true),
        };
        var realMachine = new[]
        {
            new EpisodeTrace(19_243, 7407, true),
            new EpisodeTrace(20_111, 101, false),
            new EpisodeTrace(21_618, 7409, true),
            new EpisodeTrace(22_263, 118, false),
            new EpisodeTrace(22_935, 3559, false),
            new EpisodeTrace(28_869, 7406, true),
            new EpisodeTrace(144_867, 3560, true),
        };

        Assert.True(PartyBuffsNearThirdGcd(reference));
        Assert.True(SongNotLaterThanFirstPartyBuff(reference));
        Assert.True(IronJawsWithinFirstCycle(reference));

        Assert.False(PartyBuffsNearThirdGcd(realMachine));
        Assert.False(SongNotLaterThanFirstPartyBuff(realMachine));
        Assert.False(IronJawsWithinFirstCycle(realMachine));

        // Door-1 (3) uses the strict remaining-duration difference chosen by the
        // user, not the application-time gap. Same two shapes, same verdicts.
        Assert.True(StrictPhaseAligned(30_000, 30_000));
        Assert.False(StrictPhaseAligned(44_988, 35_316));
    }

    private static bool PartyBuffsNearThirdGcd(IReadOnlyList<EpisodeTrace> trace)
    {
        var gcds = 0;
        foreach (var entry in trace)
        {
            if (entry.IsGcd)
                gcds++;
            if (System.Array.IndexOf(PartyBuffs, entry.ActionId) >= 0)
                return gcds is >= 2 and <= 4;
        }
        return false;
    }

    private static bool SongNotLaterThanFirstPartyBuff(IReadOnlyList<EpisodeTrace> trace)
    {
        long? firstSong = null;
        long? firstBuff = null;
        foreach (var entry in trace)
        {
            if (System.Array.IndexOf(Songs, entry.ActionId) >= 0)
                firstSong ??= entry.AtMs;
            if (System.Array.IndexOf(PartyBuffs, entry.ActionId) >= 0)
                firstBuff ??= entry.AtMs;
        }
        return firstSong is { } song && (firstBuff is null || song <= firstBuff.Value);
    }

    private static bool IronJawsWithinFirstCycle(IReadOnlyList<EpisodeTrace> trace) =>
        trace.Any(entry => entry.ActionId == 3560 && entry.AtMs <= FirstCycleMs);

    private static bool StrictPhaseAligned(long causticRemaining, long stormRemaining) =>
        System.Math.Abs(causticRemaining - stormRemaining) <= OneGcdMs;

    // Fully proprietary host: two lanes, one cursor each, pure data replay.
    // Resolve never branches on an action identity; it only walks a compiled
    // shape and asks the world whether the head is ready.
    private sealed class CompiledShapeHost : IRotationCallbackHost
    {
        public const string GcdKey = "Gcd:compiled";
        public const string OgcdKey = "Ogcd:compiled";

        private static readonly ResolverRegistration[] Registrations =
        [
            new(GcdKey, ResolverLane.Gcd),
            new(OgcdKey, ResolverLane.Ogcd),
        ];

        private readonly CompiledStep[] _gcd;
        private readonly CompiledStep[] _ogcd;
        private readonly Func<uint, bool> _ready;
        private int _gcdIndex;
        private int _ogcdIndex;

        public CompiledShapeHost(IReadOnlyList<CompiledStep> shape, Func<uint, bool> ready)
        {
            _ready = ready;
            _gcd = shape.Where(step => step.Lane == ResolverLane.Gcd).OrderBy(step => step.AtMs).ToArray();
            _ogcd = shape.Where(step => step.Lane == ResolverLane.Ogcd).OrderBy(step => step.AtMs).ToArray();
        }

        public SortedSet<string> Keys { get; } = [];
        public int ResolveCalls { get; private set; }
        public int Executes { get; private set; }

        public string Name => "s4-takeover-wiring";
        public string Author => "test";
        public string Kind => "Combat";
        public IReadOnlyList<JobId> SupportedJobs => [JobId.Bard];
        public int MinLevel => 1;
        public int MaxLevel => 100;
        public IReadOnlyList<ResolverRegistration> ResolverRegistrations => Registrations;
        public IReadOnlyList<PlanDefinition> Plans => [];
        public IReadOnlyList<Command> NamedCommands => [];
        public PackageSessionKey SessionKey { get; } = PackageSessionKey.Create("s4-takeover-wiring");
        public ActionCatalog ActionCatalog => BardActions.Catalog;
        public TimelinePublication? Timeline => null;
        public IReadOnlyList<ICustomUiTab> CustomUiTabs => [];
        public IReadOnlyDictionary<string, SettingValue>? SettingsValues { get; set; }

        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
        {
            ResolveCalls++;
            Keys.Add(resolverKey);
            var now = frame.Header.SampledAtMs;
            if (resolverKey == GcdKey)
                return Take(_gcd, ref _gcdIndex, now, isGcd: true);
            if (resolverKey == OgcdKey)
                return Take(_ogcd, ref _ogcdIndex, now, isGcd: false);
            return ResolverResult.StopLane;
        }

        private ResolverResult Take(CompiledStep[] queue, ref int index, long now, bool isGcd)
        {
            while (index < queue.Length)
            {
                var step = queue[index];
                if (step.AtMs > now)
                    return ResolverResult.StopLane;
                if (!_ready(step.CanonicalId))
                    return ResolverResult.NoDecision;

                index++;
                Executes++;
                return isGcd
                    ? IntentBuild.Gcd(step.Key, step.Target)
                    : IntentBuild.Ogcd(step.Key, WeaveTiming.Asap, step.Target);
            }
            return ResolverResult.StopLane;
        }

        public void OnUpdate(ICombatFrame frame, long epoch) { }
        public void Dispose() { }
    }
}
