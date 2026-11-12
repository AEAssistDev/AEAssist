using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

// B′ 形状下的整条跑道只读探针：验证 BardEpisodeRunner(createRotation:) 装配通、
// 完全自定义宿主每帧读得到两条 DoT 的剩余时长、且 KPI 采样器确实不产生。
// 本文件不实现任何配额决策：宿主两条 lane 都返回 NoDecision，不交动作、不改生产路径。
public sealed class S4TakeoverHostProbeTests(ITestOutputHelper output)
{
    static S4TakeoverHostProbeTests() => TrainingWorld.Configure(allowResearch: true);

    private const ulong TargetId = 7;
    private const long OneGcdMs = 2_500;
    private const int EpisodeMs = 1_000;

    [Theory]
    [InlineData(30_000, 30_000, true)]  // 同相
    [InlineData(30_000, 20_000, false)] // 错相 10000ms
    public void ATakeoverHostReadsDotRemainingTimesOnTheFullEpisodeRunway(long causticMs, long stormMs, bool expectAligned)
    {
        var host = new TakeoverHost();
        var runner = new BardEpisodeRunner(world =>
        {
            world.SetStatuses(
            [
                new StatusSnapshot(TrainingWorld.MainTargetObjectId, BardStatusIds.CausticBite, TrainingWorld.PartyMemberObjectId, causticMs, 1),
                new StatusSnapshot(TrainingWorld.MainTargetObjectId, BardStatusIds.Stormbite, TrainingWorld.PartyMemberObjectId, stormMs, 1),
            ]);
            return host;
        });

        var result = runner.Run(new EpisodeOptions(DurationMs: EpisodeMs, CollectKpi: true), new EpisodeScenario("s4-takeover-probe", DurationMs: EpisodeMs));

        Assert.True(host.ResolveCalls > 0, "the fully custom host must be reached by the scheduler");
        // 宿主声明了两条 lane；本帧实际触达哪条由 ExecutionWindow 决定（oGCD 插槽受窗口门控），
        // 所以这里只要求「至少一条被触达」，并把实际集合如实打进诊断输出。
        Assert.Equal(2, host.RegistrationCount);
        Assert.NotEmpty(host.Keys);
        Assert.NotEmpty(host.Frames);
        Assert.All(host.Frames, sample =>
        {
            Assert.Equal(TrainingWorld.MainTargetObjectId, sample.TargetId);
            // 两条 DoT 同时递减 ⇒ 剩余时长差在整个 episode 内保持恒定。
            Assert.Equal(Math.Abs(causticMs - stormMs), sample.Diff);
            Assert.Equal(expectAligned, sample.Diff <= OneGcdMs);
        });
        // 完全自定义宿主 ⇒ _policy 为 null ⇒ KPI 采样不产生，但帧面采样照样工作。
        Assert.Null(result.KpiSamples);
        Assert.Empty(result.Trace); // 宿主不交动作 ⇒ 无提交，不污染生产读数
        output.WriteLine($"resolveCalls={host.ResolveCalls} keys=[{string.Join(",", host.Keys)}] frames={host.Frames.Count} first=({host.Frames[0].Caustic},{host.Frames[0].Storm}) diff={host.Frames[0].Diff} aligned={expectAligned} kpiSamples=null trace=0");
    }

    private readonly record struct FrameSample(ulong TargetId, long Caustic, long Storm, long Diff);

    // 完全接管的宿主：两条 lane 各自注册、各自返回结果，链里没有 BardPolicy。
    private sealed class TakeoverHost : IRotationCallbackHost
    {
        private static readonly ResolverRegistration[] Registrations =
        [
            new("Gcd:takeover", ResolverLane.Gcd),
            new("Ogcd:takeover", ResolverLane.Ogcd),
        ];

        public List<FrameSample> Frames { get; } = [];
        public SortedSet<string> Keys { get; } = [];
        public int ResolveCalls { get; private set; }
        public int RegistrationCount => Registrations.Length;

        public string Name => "s4-takeover-probe";
        public string Author => "test";
        public string Kind => "Combat";
        public IReadOnlyList<JobId> SupportedJobs => [JobId.Bard];
        public int MinLevel => 1;
        public int MaxLevel => 100;
        public IReadOnlyList<ResolverRegistration> ResolverRegistrations => Registrations;
        public IReadOnlyList<PlanDefinition> Plans => [];
        public IReadOnlyList<Command> NamedCommands => [];
        public PackageSessionKey SessionKey { get; } = PackageSessionKey.Create("s4-takeover-probe");
        public ActionCatalog ActionCatalog => BardActions.Catalog;
        public TimelinePublication? Timeline => null;
        public IReadOnlyList<ICustomUiTab> CustomUiTabs => [];
        public IReadOnlyDictionary<string, SettingValue>? SettingsValues { get; set; }

        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
        {
            ResolveCalls++;
            Keys.Add(resolverKey);
            // 探针阶段不交动作；真正接线时这里改为按配额给 Execute / StopLane。
            return ResolverResult.NoDecision;
        }

        public void OnUpdate(ICombatFrame frame, long epoch)
        {
            var targetId = frame.CurrentTarget.ObjectId ?? 0;
            var caustic = FrameQuery.OwnedStatusRemaining(frame, targetId, BardStatusIds.CausticBite);
            var storm = FrameQuery.OwnedStatusRemaining(frame, targetId, BardStatusIds.Stormbite);
            if (caustic is { } c && storm is { } s)
                Frames.Add(new FrameSample(targetId, c, s, Math.Abs(c - s)));
        }

        public void Dispose() { }
    }
}
