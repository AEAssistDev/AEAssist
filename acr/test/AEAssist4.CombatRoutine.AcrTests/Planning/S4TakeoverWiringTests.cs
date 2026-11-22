using System.Linq;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

// 接线第一段的验证：一个完全自有的宿主，真的从编译形状（数据，不是优先级表）在两个 lane 上提交动作，
// 不搜在线、不动生产。门 1 的判据读它产出的 trace。这里的形状是替身——本段要证的只是接线通，
// 真正的配额编译器输出属于后一段。
public sealed class S4TakeoverWiringTests(ITestOutputHelper output)
{
    static S4TakeoverWiringTests() => TrainingWorld.Configure(allowResearch: true);

    private const int EpisodeMs = 6_000;
    private const long FirstCycleMs = 120_000;

    private static readonly uint[] PartyBuffs = [101, 118, 25785];
    private static readonly uint[] Songs = [3559, 114, 116];

    // 编译形状的一条：什么时候、哪个 catalog key、哪条车道、打谁。
    // 动作身份以数据进来，永不作为决策分支。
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
        // 完全自有的宿主上没有策略观测层。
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

    // 完全自有的宿主：两条车道各一个游标，纯数据重放。
    // Resolve 从不对动作身份分支；它只沿编译形状走，问世界队头就绪了没有。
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
