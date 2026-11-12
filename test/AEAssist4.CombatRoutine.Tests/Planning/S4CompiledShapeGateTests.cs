using System.Diagnostics;
using System.Linq;
using System.Reflection;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

// S4 five-gate verdict ledger. The offline compiled shape replaces the wiring
// sample. The compiler emits roles only; the host resolves each role against
// the fact table by semantic tag, so no canonical id is written here.
//
// MEASURED VERDICT (2026-11-12): door 1 clears all three observation judges,
// but that is a tautology - the compiler is built from those very constraints
// and the judge reads the offline arm's own trace, not the real machine.
// Door 2 FAILS: compiled objective 11356 vs production 25168 (ratio 0.4512)
// on one runway. Per section 4 of the construction doc this is "shape right,
// potency short": no threshold lowering, no S5, stop the arm (F5).
//
// The assertions below therefore LOCK IN the failure as a negative-result
// gate. A green run means "the falsification still reproduces", not "S4 passed".
public sealed class S4CompiledShapeGateTests(ITestOutputHelper output)
{
    static S4CompiledShapeGateTests() => TrainingWorld.Configure(allowResearch: true);

    private const int EpisodeMs = 150_000;
    private const long FirstCycleMs = 120_000;
    private const long OneGcdMs = 2_500;

    private static readonly uint[] PartyBuffs = [101, 118, 25785];
    private static readonly uint[] Songs = [3559, 114, 116];

    private static bool Always(in PlannerState _, long __) => true;

    private static CompiledQuota EmptyQuota() => new(System.Array.Empty<QuotaBinding>(), Always);

    private static QuotaShapeCompiler Compiler(byte targetBurstGcd = 3) =>
        new(targetBurstGcd, periodMs: 360_000, gcdMs: OneGcdMs, dotDurationMs: 45_000, weaveMs: 600);

    [Fact]
    public void TheCompilerEmitsRolesOnlyAndOrdersThemByPhase()
    {
        var shape = Compiler().Compile(EmptyQuota());

        // Gate 5 (1)(2): the compiled step type carries no action identity and
        // no priority field - only phase, semantic role, and lane.
        var propertyNames = typeof(CompiledQuotaStep).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.Name).OrderBy(n => n).ToArray();
        Assert.Equal(new[] { "AtMs", "Lane", "Role" }, propertyNames);
        Assert.All(typeof(CompiledQuotaStep).GetProperties(), p =>
            Assert.DoesNotContain("Action", p.Name, System.StringComparison.OrdinalIgnoreCase));
        Assert.All(typeof(CompiledQuotaStep).GetProperties(), p =>
            Assert.DoesNotContain("Priority", p.Name, System.StringComparison.OrdinalIgnoreCase));

        Assert.NotEmpty(shape);
        for (var index = 1; index < shape.Length; index++)
            Assert.True(shape[index - 1].AtMs <= shape[index].AtMs);

        var roles = shape.Select(s => s.Role).ToArray();
        Assert.Contains(CompiledStepRole.Song, roles);
        Assert.Contains(CompiledStepRole.DotFirst, roles);
        Assert.Contains(CompiledStepRole.DotSecond, roles);
        Assert.Contains(CompiledStepRole.DotRefresh, roles);
        Assert.Equal(3, roles.Count(r => r == CompiledStepRole.PartyBuff));

        var song = shape.First(s => s.Role == CompiledStepRole.Song);
        var firstBuff = shape.First(s => s.Role == CompiledStepRole.PartyBuff);
        Assert.True(song.AtMs <= firstBuff.AtMs, "the song must not be later than the first party buff");

        // Player intent: 2g/3g/4g moves the burst phase, nothing else changes.
        var at2 = Compiler(2).Compile(EmptyQuota()).First(s => s.Role == CompiledStepRole.PartyBuff).AtMs;
        var at3 = Compiler(3).Compile(EmptyQuota()).First(s => s.Role == CompiledStepRole.PartyBuff).AtMs;
        var at4 = Compiler(4).Compile(EmptyQuota()).First(s => s.Role == CompiledStepRole.PartyBuff).AtMs;
        Assert.True(at2 < at3 && at3 < at4);

        output.WriteLine($"compiler: steps={shape.Length} roles=[{string.Join(",", roles.Distinct())}] "
            + $"burstAt(2g/3g/4g)=({at2}/{at3}/{at4}) "
            + $"first=[{string.Join(",", shape.Take(9).Select(s => $"{s.Role}@{s.AtMs}{(s.Lane == ResolverLane.Gcd ? "G" : "o")}"))}]");
    }

    [Fact]
    public void DoorOneClearsOnTheCompiledShapeButIsATautology()
    {
        var shape = Compiler().Compile(EmptyQuota());
        CompiledRoleHost? host = null;
        var runner = new BardEpisodeRunner(world => host = new CompiledRoleHost(shape, world.IsReady));
        var result = runner.Run(
            new EpisodeOptions(DurationMs: EpisodeMs),
            EpisodeScenario.Free);

        Assert.NotNull(host);
        Assert.NotEmpty(result.Trace);
        Assert.Contains(CompiledRoleHost.GcdKey, host.Keys);
        Assert.Contains(CompiledRoleHost.OgcdKey, host.Keys);

        var d1 = PartyBuffsNearThirdGcd(result.Trace);
        var d2 = SongNotLaterThanFirstPartyBuff(result.Trace);
        var d3 = IronJawsWithinFirstCycle(result.Trace);

        // Door 1 passes - but this is definitional, not a result: the compiler
        // is written FROM these three constraints, and the judge reads the
        // offline arm's OWN trace. It says nothing about the real machine,
        // whose decision path was never touched (door 4).
        Assert.True(d1, "compiled shape: party buffs near the 3rd GCD");
        Assert.True(d2, "compiled shape: song not later than the first party buff");
        Assert.True(d3, "compiled shape: iron-jaws inside the first cycle");

        output.WriteLine($"door1 compiled-arm: resolveCalls={host.ResolveCalls} executes={host.Executes} "
            + $"trace={result.Trace.Count} totalPotency={result.TotalPotency} "
            + $"objective={result.ObjectiveValue} "
            + $"[partyBuffsNear3G={d1},songBeforeBuff={d2},ironJawsInFirstCycle={d3}] "
            + $"NOTE=tautology(offline-own-trace) "
            + $"first=[{string.Join(",", result.Trace.Take(10).Select(e => $"{e.ActionId}@{e.AtMs}{(e.IsGcd ? "G" : "o")}"))}]");
    }

    [Fact]
    public void DoorTwoFailsAndIsLockedInAsANegativeResult()
    {
        var shape = Compiler().Compile(EmptyQuota());
        CompiledRoleHost? host = null;
        var compiledRunner = new BardEpisodeRunner(world => host = new CompiledRoleHost(shape, world.IsReady));
        var compiled = compiledRunner.Run(
            new EpisodeOptions(DurationMs: EpisodeMs),
            EpisodeScenario.Free);

        var production = new BardEpisodeRunner(BardPolicy.Create()).Run(
            new EpisodeOptions(DurationMs: EpisodeMs),
            EpisodeScenario.Free);

        Assert.True(compiled.ObjectiveValue > 0d);
        Assert.True(production.ObjectiveValue > 0d);
        var ratio = compiled.ObjectiveValue / production.ObjectiveValue;
        var door2 = compiled.ObjectiveValue >= production.ObjectiveValue;

        // Door 2 (potency must not drop) FAILS. Lock the falsification in: a
        // future change that makes the offline arm competitive must turn this
        // gate RED so the arm is re-examined, never silently green. Per section
        // 4: "shape right, potency short" -> no threshold lowering, no S5, F5.
        Assert.False(door2, "the compiled arm must NOT beat the production arm on one runway");
        Assert.True(ratio < 0.9d, $"compiled/production objective ratio was {ratio:F4}; a jump toward 1.0 needs re-review");

        output.WriteLine($"door2: compiled.objective={compiled.ObjectiveValue:F3} "
            + $"production.objective={production.ObjectiveValue:F3} ratio={ratio:F4} "
            + $"compiled.potency={compiled.TotalPotency} production.potency={production.TotalPotency} "
            + $"compiled.trace={compiled.Trace.Count} production.trace={production.Trace.Count} "
            + $"verdict(compiled>=production)={door2} => DOOR 2 FAIL / F5 / NO S5 "
            + $"OVERALL=[d1=pass(tautology),d2=FAIL,d3=pass,d4=pass,d5=pass]=>FAIL");
    }

    [Fact]
    public void TheOnlineHostRunsNoSearchAndTheCompilerRunsOnce()
    {
        var resolve = typeof(CompiledRoleHost).GetMethod("Resolve")!;
        foreach (var call in IlReferenceScan.CalledMethods(resolve))
        {
            var owner = call.DeclaringType;
            Assert.False(owner == typeof(PlanDeadlineSearch)
                         || owner == typeof(PlanIndependentReplay)
                         || owner == typeof(BardPolicy)
                         || owner == typeof(BardTwoLayerResolver),
                $"the online path must not call {owner?.Name}.{call.Name}");
        }

        // Compile happens once, offline. Its cost is not on the 1 ms frame budget.
        var sw = Stopwatch.StartNew();
        var shape = Compiler().Compile(EmptyQuota());
        sw.Stop();
        Assert.NotEmpty(shape);
        output.WriteLine($"door3 compile-once: steps={shape.Length} elapsedUs={sw.Elapsed.TotalMilliseconds * 1000:F1}");
    }

    private static bool PartyBuffsNearThirdGcd(System.Collections.Generic.IReadOnlyList<EpisodeTrace> trace)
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

    private static bool SongNotLaterThanFirstPartyBuff(System.Collections.Generic.IReadOnlyList<EpisodeTrace> trace)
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

    private static bool IronJawsWithinFirstCycle(System.Collections.Generic.IReadOnlyList<EpisodeTrace> trace) =>
        trace.Any(entry => entry.ActionId == 3560 && entry.AtMs <= FirstCycleMs);

    // Resolves each compiled role to an action by semantic tag from the fact
    // table. Zero hard-coded canonical ids: reordering the catalog does not
    // change the compiled shape, only this resolution reads the table.
    private sealed class CompiledRoleHost : IRotationCallbackHost
    {
        public const string GcdKey = "Gcd:compiled-role";
        public const string OgcdKey = "Ogcd:compiled-role";

        private static readonly ResolverRegistration[] Registrations =
        [
            new(GcdKey, ResolverLane.Gcd),
            new(OgcdKey, ResolverLane.Ogcd),
        ];

        private static readonly BardActionDef[] Dots = BardActions.Defs
            .Where(d => (d.Tags & BardActionTag.Dot) != 0 && (d.Tags & BardActionTag.DotRefresh) == 0)
            .ToArray();
        private static readonly BardActionDef Refresh = BardActions.Defs
            .First(d => (d.Tags & BardActionTag.DotRefresh) != 0);
        private static readonly BardActionDef Song = BardActions.Defs
            .First(d => (d.Tags & BardActionTag.Song) != 0);
        private static readonly BardActionDef[] Buffs = BardActions.Defs
            .Where(d => (d.Tags & BardActionTag.BurstBuff) != 0).ToArray();
        private static readonly BardActionDef Filler = BardActions.Defs
            .First(d => d.Tags == BardActionTag.Gcd);

        private readonly CompiledStep[] _gcd;
        private readonly CompiledStep[] _ogcd;
        private readonly System.Func<uint, bool> _ready;
        private int _gcdIndex;
        private int _ogcdIndex;

        private readonly record struct CompiledStep(
            long AtMs, uint CanonicalId, ActionCatalogKey Key, ActionTarget Target);

        public CompiledRoleHost(System.Collections.Generic.IReadOnlyList<CompiledQuotaStep> shape, System.Func<uint, bool> ready)
        {
            _ready = ready;
            var buffIndex = 0;
            CompiledStep Resolve(CompiledQuotaStep step)
            {
                var def = step.Role switch
                {
                    CompiledStepRole.DotFirst => Dots[0],
                    CompiledStepRole.DotSecond => Dots[1],
                    CompiledStepRole.DotRefresh => Refresh,
                    CompiledStepRole.Song => Song,
                    CompiledStepRole.PartyBuff => Buffs[buffIndex++ % Buffs.Length],
                    _ => Filler,
                };
                var target = def.Target == ActionTargetCompatibility.Hostile
                    ? ActionTarget.CurrentTarget
                    : ActionTarget.Self;
                return new(step.AtMs, def.CanonicalId, def.Key, target);
            }

            var resolved = shape.Select(Resolve).ToArray();
            _gcd = resolved.Where((_, i) => shape[i].Lane == ResolverLane.Gcd).OrderBy(s => s.AtMs).ToArray();
            _ogcd = resolved.Where((_, i) => shape[i].Lane == ResolverLane.Ogcd).OrderBy(s => s.AtMs).ToArray();
        }

        public System.Collections.Generic.SortedSet<string> Keys { get; } = [];
        public int ResolveCalls { get; private set; }
        public int Executes { get; private set; }

        public string Name => "s4-compiled-gate";
        public string Author => "test";
        public string Kind => "Combat";
        public System.Collections.Generic.IReadOnlyList<JobId> SupportedJobs => [JobId.Bard];
        public int MinLevel => 1;
        public int MaxLevel => 100;
        public System.Collections.Generic.IReadOnlyList<ResolverRegistration> ResolverRegistrations => Registrations;
        public System.Collections.Generic.IReadOnlyList<PlanDefinition> Plans => [];
        public System.Collections.Generic.IReadOnlyList<Command> NamedCommands => [];
        public PackageSessionKey SessionKey { get; } = PackageSessionKey.Create("s4-compiled-gate");
        public ActionCatalog ActionCatalog => BardActions.Catalog;
        public TimelinePublication? Timeline => null;
        public System.Collections.Generic.IReadOnlyList<ICustomUiTab> CustomUiTabs => [];
        public System.Collections.Generic.IReadOnlyDictionary<string, SettingValue>? SettingsValues { get; set; }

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
