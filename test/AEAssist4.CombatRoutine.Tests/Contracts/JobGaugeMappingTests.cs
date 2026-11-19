using System.Numerics;
using System.Reflection;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.HostTestKit;
using AEAssist4.JobPack;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 职业量谱分发相关测试。
//
// 归 `JobPackRegistryCollection`：本类按职业遍历全部量谱种类，读数取决于进程级注册表里有谁；
// 与 `JobPackCatalogTests`（会把 HostTestKit 里的 `GaugeBoundsJobPack` 注册到 Bard）并行就会赛跑。
[Collection(JobPackRegistryCollection.Name)]
public sealed class JobGaugeMappingTests
{
    // 诗人/机工的量谱由职业包回答，宿主不再为这两个职业保留分支。宿主测试不引用 `acr/`，
    // 所以这里注册两个合成包，只把"有包 → 包回答"这条路由钉住；包实现本身在 ACR 侧的测试里。
    private static readonly IJobPack BardPack = new SourceJobPack(
        JobId.Bard, JobGaugeKind.Bard,
        source => new(JobGaugeKind.Bard, JobGaugeMapping.PayloadSchemaVersion, source.Bard));
    private static readonly IJobPack MachinistPack = new SourceJobPack(
        JobId.Machinist, JobGaugeKind.Machinist,
        source => new(JobGaugeKind.Machinist, JobGaugeMapping.PayloadSchemaVersion, null) { Machinist = source.Machinist });

    static JobGaugeMappingTests()
    {
        JobPackRegistry.Register(BardPack);
        JobPackRegistry.Register(MachinistPack);
    }
    // JobGaugeKind 的成员名与 JobId 的成员名一一对应（青魔是个例外：它有种类名但没有分区）。
    // 用名字对上，是为了让"加了枚举成员忘了加槽位/忘了接分发"必然打挂下面几条测试。
    private static IEnumerable<(JobId Job, JobGaugeKind Kind)> CombatJobs()
        => Enum.GetValues<JobGaugeKind>()
            .Where(kind => kind != JobGaugeKind.BlueMage)
            .Select(kind => (Enum.Parse<JobId>(kind.ToString()), kind));

    // 每个战斗职业都装得出载荷：种类对得上、只填了那一个槽位、槽位里的值来自同名源属性。
    [Fact]
    public void EveryCombatJobBuildsAMatchingPayload()
    {
        var source = new FakeJobGauge();
        var slotNames = new List<string>();
        foreach (var (job, kind) in CombatJobs())
        {
            Assert.True(JobGaugeMapping.TryBuild(job, source, out var payload), job.ToString());
            Assert.Equal(kind, payload.Kind);
            Assert.Equal(1, FilledSlotCount(payload));

            // 源接口与载荷的属性同名，所以"装错源属性"能被这条抓住。
            var name = kind.ToString();
            var expected = typeof(IJobGaugeSource).GetProperty(name)!.GetValue(source);
            Assert.Equal(expected, typeof(JobGaugePayload).GetProperty(name)!.GetValue(payload));
            slotNames.Add(name);
        }

        // 21 个职业，一个不少。写死个数是为了让"以后加了职业但这条没跟着改"当场可见。
        Assert.Equal(21, slotNames.Count);
    }

    // 每个 JobGaugeKind 成员（青魔除外）都在 JobGaugePayload 上有同名槽位。
    // 青魔没有槽位是有意的：游戏侧根本没有这个量谱分区，不要为了"凑齐 22"给它编一个。
    [Fact]
    public void EveryGaugeKindHasAMatchingPayloadSlot()
    {
        foreach (var kind in Enum.GetValues<JobGaugeKind>())
        {
            var slot = typeof(JobGaugePayload).GetProperty(kind.ToString());
            if (kind == JobGaugeKind.BlueMage)
            {
                Assert.Null(slot);
                continue;
            }

            Assert.NotNull(slot);
        }
    }

    // 没有量谱分区的职业一律报"没有量谱"：基础职业、能工采集匠、以及游戏侧就没有分区的青魔。
    [Theory]
    [InlineData(JobId.BlueMage)]
    [InlineData(JobId.Gladiator)]
    [InlineData(JobId.Arcanist)]
    [InlineData(JobId.Rogue)]
    [InlineData(JobId.Carpenter)]
    [InlineData(JobId.Miner)]
    public void JobsWithoutAGaugePartitionReportNoGauge(JobId job)
        => Assert.False(JobGaugeMapping.TryBuild(job, new FakeJobGauge(), out _));

    // 来源抛错（量谱类型在当前客户端不存在、职业刚切换导致缓存里那个对象还没建起来）时，
    // 这一帧只是"没有量谱"，异常不许往上抛——发布器遇到异常是整帧跳过，那会把别的分区一起丢掉。
    [Fact]
    public void AThrowingSourceReportsNoGaugeAndStillPublishesTheFrame()
    {
        Assert.False(JobGaugeMapping.TryBuild(JobId.Dancer, new ThrowingJobGauge(), out _));

        var source = new MappingSource(JobId.Dancer, new ThrowingJobGauge());
        Assert.True(new CombatFramePublisher(source, new TargetMemory()).TryPublish(frame => Assert.False(frame.JobGauge.HasValue)));
    }

    // 端到端：映射出来的每一份载荷都必须真的能过发布器的合法性闸门。
    // 这两层分居 MemApi 与 Targeting，只有跑一遍才知道口径没走岔——载荷里多填一个槽位就红了。
    [Fact]
    public void EveryMappedPayloadPassesThePublisherGate()
    {
        var gauges = new FakeJobGauge();
        foreach (var (job, kind) in CombatJobs())
        {
            Assert.True(JobGaugeMapping.TryBuild(job, gauges, out _), job.ToString());
            var source = new MappingSource(job, gauges);
            CombatFrame published = default;
            Assert.True(new CombatFramePublisher(source, new TargetMemory()).TryPublish(frame => published = frame), kind.ToString());
            Assert.Equal(kind, published.JobGauge?.Kind);
        }
    }

    // 只数"职业槽位"：可空属性就是槽位，`Kind` 与 `SchemaVersion` 是载荷自己的字段，不是槽位。
    private static int FilledSlotCount(JobGaugePayload payload)
        => typeof(JobGaugePayload).GetProperties()
            .Where(property => Nullable.GetUnderlyingType(property.PropertyType) is not null)
            .Count(property => property.GetValue(payload) is not null);

    // 每个属性都给一个能一眼认出来的值，装错源属性时断言会立刻发现。
    private class FakeJobGauge : IMemApiJobGauge
    {
        public PaladinGauge Paladin => new(11);
        public WarriorGauge Warrior => new(12);
        public DarkKnightGauge DarkKnight => new(13, true, 14, 15, DarkKnightDeliriumStep.Torcleaver);
        public GunbreakerGauge Gunbreaker => new(16, 17);
        public MonkGauge Monk => new(18, MonkBeastChakra.OpoOpo, MonkBeastChakra.Raptor, MonkBeastChakra.Coeurl, MonkNadi.Solar, 19, 20, 21, 22);
        public DragoonGauge Dragoon => new(23, 24, true, 25);
        public NinjaGauge Ninja => new(26, 27);
        public SamuraiGauge Samurai => new(28, 29, SamuraiSen.Setsu | SamuraiSen.Ka, SamuraiKaeshi.Namikiri);
        public ReaperGauge Reaper => new(30, 31, 32, 33, 34);
        public ViperGauge Viper => new(35, 36, 37, ViperDreadCombo.HuntersDen, ViperSerpentCombo.FourthLegacy);
        // 魂之声与诗心必须落在发布器认的范围内，否则"过闸门"那条测的就不是映射而是边界。
        public BardGauge Bard => new(BardSong.ArmysPaeon, 38, 2, 40, BardCoda.Mage, BardCoda.Army, BardCoda.Wanderer) { LastSong = BardSong.MagesBallad };
        public MachinistGauge Machinist => new(41, 42, true, false, 43, 44, 45);
        public DancerGauge Dancer => new(46, 47, 48, true, 49);
        public BlackMageGauge BlackMage => new(50, 51, 52, 53, 54, 55, true, false, true, false);
        public SummonerGauge Summoner => new(56, 57, 58, 59, true, SummonerPet.Carbuncle, SummonerPetGlam.Garuda, SummonerAttunement.Titan,
            true, false, true, false, true, false, true, false);
        public RedMageGauge RedMage => new(60, 61, 62);
        public WhiteMageGauge WhiteMage => new(63, 64, 65);
        public ScholarGauge Scholar => new(66, 67, 68, ScholarDismissedFairy.Selene);
        public AstrologianGauge Astrologian => new(AstrologianCard.Balance, AstrologianCard.Lord, AstrologianCard.None, AstrologianCard.Lady, AstrologianDraw.Umbral);
        public SageGauge Sage => new(69, 70, true, 71);
        public PictomancerGauge Pictomancer => new(72, 73, PictomancerCanvasFlags.Weapon, PictomancerCreatureFlags.MadeenPortrait);
        public bool HasPet => true;
    }

    private sealed class ThrowingJobGauge : IMemApiJobGauge
    {
        private static T Fail<T>() => throw new InvalidOperationException("模拟量谱来源故障");
        public PaladinGauge Paladin => Fail<PaladinGauge>();
        public WarriorGauge Warrior => Fail<WarriorGauge>();
        public DarkKnightGauge DarkKnight => Fail<DarkKnightGauge>();
        public GunbreakerGauge Gunbreaker => Fail<GunbreakerGauge>();
        public MonkGauge Monk => Fail<MonkGauge>();
        public DragoonGauge Dragoon => Fail<DragoonGauge>();
        public NinjaGauge Ninja => Fail<NinjaGauge>();
        public SamuraiGauge Samurai => Fail<SamuraiGauge>();
        public ReaperGauge Reaper => Fail<ReaperGauge>();
        public ViperGauge Viper => Fail<ViperGauge>();
        public BardGauge Bard => Fail<BardGauge>();
        public MachinistGauge Machinist => Fail<MachinistGauge>();
        public DancerGauge Dancer => Fail<DancerGauge>();
        public BlackMageGauge BlackMage => Fail<BlackMageGauge>();
        public SummonerGauge Summoner => Fail<SummonerGauge>();
        public RedMageGauge RedMage => Fail<RedMageGauge>();
        public WhiteMageGauge WhiteMage => Fail<WhiteMageGauge>();
        public ScholarGauge Scholar => Fail<ScholarGauge>();
        public AstrologianGauge Astrologian => Fail<AstrologianGauge>();
        public SageGauge Sage => Fail<SageGauge>();
        public PictomancerGauge Pictomancer => Fail<PictomancerGauge>();
        public bool HasPet => Fail<bool>();
    }

    // 与真实采样器同形状：量谱这一项直接走 JobGaugeMapping，映射失败就是"这一帧没有量谱"。
    // 其余分区一律报"有、但是空的"，玩家必须有（否则发布器整帧跳过，那就测不到量谱这条了）。
    private sealed class MappingSource(JobId job, IMemApiJobGauge gauges) : ICombatFrameSnapshotSource
    {
        public long MonotonicTimeMs => 100;
        public CombatFrameHeader ReadHeader(long sampledAtMs) => new(sampledAtMs, 1, 1);
        public PlayerSnapshot? ReadPlayer() => new(1, null, null, Vector3.Zero, 0, 100, 100, null, null);
        public bool TryCopyEntities(Span<EntitySnapshot> destination, out int count) { count = 0; return true; }
        public bool TryCopyParty(Span<PartyMemberSnapshot> destination, out int count) { count = 0; return true; }
        public bool TryCopyStatuses(Span<StatusSnapshot> destination, out int count) { count = 0; return true; }
        public int CopyEvents(long windowStartMs, long windowEndMs, Span<CombatEvent> destination, out EventLoss loss) { loss = new(EventLossKind.Complete, null); return 0; }
        public bool TryReadGauge(out JobGaugePayload value) => JobGaugeMapping.TryBuild(job, gauges, out value);
    }

    // 只回答量谱的合成包：世界侧借 `TestJobWorld`（空规则表），读数面按构造时给的读法回答。
    // 它不是任何真实职业，只为把宿主侧"按 `JobPackRegistry` 路由"这条行为钉住。
    private sealed class SourceJobPack(JobId job, JobGaugeKind kind, Func<IJobGaugeSource, JobGaugePayload> read) : IJobPack
    {
        public string Id => $"mapping-test-{job}";
        public JobId Job => job;
        public JobGaugeKind GaugeKind => kind;
        public string FactsHash => string.Empty;
        public IJobWorld World { get; } = new TestJobWorld();
        public IJobClient Client { get; } = new SourceJobClient(read);
    }

    private sealed class SourceJobClient(Func<IJobGaugeSource, JobGaugePayload> read) : IJobClient
    {
        public bool TryReadGauge(IJobGaugeSource source, out JobGaugePayload payload)
        {
            payload = read(source);
            return true;
        }

        public IReadOnlyList<JobGaugeBound> GaugeBounds => [];

        public IJobProbeTracker CreateProbeTracker() => new TestProbeTracker();

        public bool TryReadTimelineField(in JobGaugePayload gauge, string field, out long value)
        {
            value = 0;
            return false;
        }

        public IReadOnlyList<JobStatsDebugField> StatsDebugFields => [];
    }
}
