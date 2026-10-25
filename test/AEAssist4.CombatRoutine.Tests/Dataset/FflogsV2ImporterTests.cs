using System.Globalization;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// FFLogs v2 的**读数**门禁：量谱载荷怎么解、哪一档证据能用在哪个字段、鹰眼怎么落到 GCD 序号、
// 诗心从量谱出来时逐首脚本长什么样。合成的数据集覆盖每条判据；真实缓存（`artifacts/fflogs/v2`）
// 只在文件存在时读，缺失就用 `Assert.Skip` 标成 skipped（`artifacts/` 不进 CI，也没有网络）。
public class FflogsV2ImporterTests
{
    // 报告绝对毫秒的起点：相对时刻落在 500 / 1 200 / 3 000 这些好读的数上。
    private const long Start = 1_000_000;

    [Fact]
    public void GaugePayloadDecodesTheBardFields()
    {
        var gauge = FflogsV2Gauge.TryRead(BardOwnedDataset());

        Assert.NotNull(gauge);
        Assert.Equal("10023861", gauge!.GaugeId);
        Assert.True(gauge.OwnerIsBard);
        Assert.Equal(23, gauge.OwnerJobId);
        Assert.Equal(2, gauge.Samples.Count);

        var first = gauge.Samples[0];
        Assert.Equal(23, first.JobId);
        Assert.Equal(45_000, first.SongRemainingMs);
        Assert.Equal(40, first.SoulVoice);
        Assert.Equal(2, first.Repertoire);
        Assert.Equal(2_400, first.RollRemainingMs);
        Assert.Equal(0x0F, first.SongMask);
        Assert.Equal("WanderersMinuet", first.Song);
        Assert.Equal(3, FflogsV2Gauge.MaxRepertoireOf("WanderersMinuet"));
        Assert.Equal(4, FflogsV2Gauge.MaxRepertoireOf("ArmysPaeon"));
        Assert.Equal(0, FflogsV2Gauge.MaxRepertoireOf("MagesBallad"));
    }

    [Fact]
    public void GaugeOwnerIsReadFromTheLowByteOfData1()
    {
        // 枪刃的量谱：data1 最低字节 0x25 = 37。这不是"诗人没打诗心"，是"这份量谱不是诗人的"。
        var gauge = FflogsV2Gauge.TryRead(Dataset(0x0003_0025, 0x0000_BB8, 0x0F00, 0x00));

        Assert.NotNull(gauge);
        Assert.False(gauge!.OwnerIsBard);
        Assert.Equal(37, gauge.OwnerJobId);
        Assert.Equal(-1, gauge.RollPhaseMs);
    }

    [Fact]
    public void GaugeFromAnotherJobKeepsRepertoireDerived()
    {
        var dataset = Dataset(0x0003_0025, 0x0000_BB8, 0x0F00, 0x00);

        var import = FflogsV2Importer.Import(dataset);
        var script = FflogsV2ProcScript.Derive(import);

        Assert.False(import.RepertoireFromGauge);
        Assert.Contains(import.Readings, static reading =>
            reading.Kind == "repertoire" && reading.Label == "derived");
        Assert.Equal("derived", script.RepertoireEvidence);
        Assert.Contains("assumption=repertoire:full", script.Describe(), StringComparison.Ordinal);
        Assert.DoesNotContain("exact(gauge)", script.Describe(), StringComparison.Ordinal);
    }

    [Fact]
    public void SamplesKeepOnlyTheModalGaugeId()
    {
        // 同一报告里两份量谱：aaaa 两条（诗人），bbbb 一条（枪刃）。只有众数 id 的样本能进
        // OwnerJobId 与发放锚点，否则别的职业的层数会混进诗心账。
        var events = new List<FflogsEvent>
        {
            Cast(500, 16_495, "Burst Shot"),
            Gauge(1_000, 45_000, 10, 1, 3_000, 0x0F, "aaaa"),
            Gauge(2_000, 45_000, 20, 2, 3_000, 0x0F, "aaaa"),
            Gauge(3_000, 45_000, 30, 5, 3_000, 0x0F, "bbbb", jobId: 37)
        };

        var gauge = FflogsV2Gauge.TryRead(Dataset(events));

        Assert.NotNull(gauge);
        Assert.Equal("aaaa", gauge!.GaugeId);
        Assert.Equal(2, gauge.Samples.Count);
        Assert.Equal(23, gauge.OwnerJobId);
        Assert.Equal(3, gauge.Events);
        Assert.Single(FflogsV2Importer.GrantAnchors(gauge));
    }

    [Fact]
    public void GaugeOwnedByADifferentBardActorStaysDerived()
    {
        // data1 低字节是 23，但报告里唯一的 23 号职业 actor 不是 meta.BardActorId：
        // 这份量谱不能当成本次 parse 的诗心。
        var dataset = BardOwnedDataset() with
        {
            Actors = [new FflogsActor { GameId = 23, Id = 9, Name = "Other Bard", SubType = "Player" }]
        };

        var import = FflogsV2Importer.Import(dataset);

        Assert.False(import.RepertoireFromGauge);
        Assert.Contains(import.Readings, static reading => reading.Kind == "repertoire" && reading.Label == "derived");
        Assert.Equal("derived", FflogsV2ProcScript.Derive(import).RepertoireEvidence);
    }

    [Fact]
    public void MissingGaugeEventsTagTheOwnerReadingDerived()
    {
        var import = FflogsV2Importer.Import(Dataset([Cast(500, 16_495, "Burst Shot")]));

        var reading = Assert.Single(import.Readings, static item => item.Kind == "gauge-owner");
        Assert.Equal("derived", reading.Label);
    }

    [Fact]
    public void RepertoireAnchorsWithoutASlotDowngradeTheEvidence()
    {
        // 一首歌的跨度只有 4.8 秒（2 跳），量谱却发了 5 层：必然有锚点找不到落点。
        var events = new List<FflogsEvent>
        {
            Cast(100, 16_495, "Burst Shot"),
            Cast(1_200, 3_559, "The Wanderer's Minuet"),
            Cast(6_000, 16_495, "Burst Shot")
        };
        for (var index = 0; index < 6; index++)
            events.Add(Gauge(1_300 + index * 100, 40_000, 0, index + 1, 3_000, 0x0F));

        var import = FflogsV2Importer.Import(Dataset(events));
        var script = FflogsV2ProcScript.Derive(import);

        Assert.Equal("derived", script.RepertoireEvidence);
        Assert.Equal(3, script.DroppedRepertoireAnchors);
        Assert.Contains("repertoireDropped=3", script.Describe(), StringComparison.Ordinal);
    }

    [Fact]
    public void HawksEyeAppliesMapToThePrecedingWeaponSkillOrdinal()
    {
        // 三发 GCD；鹰眼在第 2 发与第 3 发的同一毫秒施加（实测间隔 0ms）→ 序号 {2,3}。
        var events = new List<FflogsEvent>
        {
            Cast(500, FflogsV2Importer.AutoAttack, "Shot"),
            Cast(500, 16_495, "Burst Shot"),
            Cast(3_000, 16_495, "Burst Shot"),
            Hawk(3_000, 1_003_861),
            Cast(5_500, 16_495, "Burst Shot"),
            Hawk(5_500, 3_861),
            Cast(8_000, 7_409, "Refulgent Arrow")
        };

        var import = FflogsV2Importer.Import(Dataset(events));
        var script = FflogsV2ProcScript.Derive(import);

        Assert.Equal([2, 3], script.Script.HawksEyeAfterWeaponUse.OrderBy(static value => value).ToArray());
        Assert.Equal(2, script.HawksEyeGrants);
        Assert.Equal("exact(buff)", script.HawksEyeEvidence);
        Assert.False(script.DegenerateHawksEye);
    }

    [Fact]
    public void AutoAttackCastsAreExcludedFromTheSequence()
    {
        var events = new List<FflogsEvent>
        {
            Cast(500, FflogsV2Importer.AutoAttack, "Shot"),
            Cast(1_000, 16_495, "Burst Shot")
        };

        var import = FflogsV2Importer.Import(Dataset(events));

        Assert.Single(import.Sequence.Actions);
        Assert.Equal(16_495, import.Sequence.Actions[0].Id);
        Assert.Contains(import.Readings, static reading =>
            reading.Detail.Contains("autoAttacksExcluded=1", StringComparison.Ordinal));
    }

    [Fact]
    public void BardGaugeDrivesThePerSongRepertoireFlags()
    {
        // 两首歌：放浪神 0~30 秒、贤者 30~60 秒。DoT 每 3 秒一跳，量谱只在其中几跳上层数 +1。
        var events = new List<FflogsEvent>
        {
            Cast(100, 16_495, "Burst Shot"),
            Cast(1_200, 3_559, "The Wanderer's Minuet"),
            Cast(30_000, 114, "Mage's Ballad"),
            Cast(59_000, 16_495, "Burst Shot")
        };
        var ticks = new long[] { 3_000, 6_000, 9_000, 12_000, 15_000, 18_000, 21_000, 24_000, 27_000 };
        foreach (var tick in ticks)
            events.Add(DotTick(tick, 1_001_201));
        var rep = new (long At, int Value)[] { (1_210, 0), (3_010, 1), (6_010, 2), (9_010, 3), (33_010, 0) };
        foreach (var (at, value) in rep)
            events.Add(Gauge(at, 0xAFC8, 40, value, 3_000, 0x0F));

        var import = FflogsV2Importer.Import(Dataset(events));
        var script = FflogsV2ProcScript.Derive(import);

        Assert.True(import.RepertoireFromGauge);
        Assert.Equal("exact(gauge)", script.RepertoireEvidence);
        Assert.Equal("derived(slot)", script.PlacementEvidence);
        Assert.Equal(2, script.Songs);
        Assert.Equal(3, script.RepertoireGrants);
        Assert.Equal(3, script.Script.RepertoirePerSong[0].Count(static grant => grant));
        Assert.All(script.Script.RepertoirePerSong[1], static grant => Assert.False(grant));
    }

    [Fact]
    public void CachedBardOwnedFixtureCountsRepertoireAnchorsWithoutASlot()
    {
        var dataset = ReadCached("ykqtmMjc3J7HLDF2", 22);

        var import = FflogsV2Importer.Import(dataset);
        var script = FflogsV2ProcScript.Derive(import);

        Assert.True(import.RepertoireFromGauge);
        Assert.True(import.HawksEyeApplies > 0);
        Assert.Equal(314, import.Sequence.Actions.Count);
        // 这份缓存里有一首歌发了 15 层、但落在歌跨度内的 DoT 跳只有 14 个：脚本必然少一个落点，
        // 所以诗心等级降回 derived，并把这个缺口写进报告行。
        Assert.True(script.DroppedRepertoireAnchors > 0);
        Assert.Contains("script=exact(buff)+derived", script.Describe(), StringComparison.Ordinal);
        Assert.Contains("placement=derived(slot)", script.Describe(), StringComparison.Ordinal);
        Assert.Contains("repertoireDropped=", script.Describe(), StringComparison.Ordinal);
        Assert.True(script.RepertoireGrants > 50);
        Assert.True(script.Script.HawksEyeAfterWeaponUse.Count > 30);
    }

    [Fact]
    public void CachedFixtureAgreesWithTheV1ActionCount()
    {
        var dataset = ReadCached("GMVC9JRTn4Ndj2vW", 5);

        var sequences = Path.Combine(
            RepositoryRoot.Find(), "artifacts", "fflogs", "reference", FflogsSequenceImporter.SequencesFileName);
        if (!File.Exists(sequences))
        {
            Assert.Skip(
                $"'{sequences}' is absent; the v1/v2 action-count cross-check needs both channels.");
        }

        var v1 = FflogsSequenceImporter.ReadSequences(sequences)
            .FirstOrDefault(row => row.ReportId == "GMVC9JRTn4Ndj2vW" && row.FightId == 5);
        if (v1 is null)
            Assert.Skip("report GMVC9JRTn4Ndj2vW fight 5 is not in the v1 reference sequences.");

        var import = FflogsV2Importer.Import(dataset);

        // 两条通道对同一条 parse 必须给出同样多的动作：v2 只是多出自动攻击，剔掉之后逐发同数。
        Assert.Equal(v1.Actions.Count, import.Sequence.Actions.Count);
        Assert.Equal(v1.BardActorId, import.Sequence.BardActorId);
    }

    private static FflogsCachedDataset ReadCached(string code, int fight)
    {
        var root = Path.Combine(RepositoryRoot.Find(), "artifacts", "fflogs", "v2");
        var directory = Path.Combine(root, code, "f" + fight);
        if (!File.Exists(Path.Combine(directory, "events.jsonl"))
            || !File.Exists(Path.Combine(directory, "meta.json"))
            || !File.Exists(Path.Combine(directory, "actors.json")))
        {
            Assert.Skip(
                $"no cached FFLogs v2 dataset at '{directory}' (artifacts/ is not in version control).");
        }

        return new FflogsRawCache(root).Read(code, fight)
            ?? throw new InvalidDataException($"cached dataset at '{directory}' disappeared after the existence check.");
    }

    private static FflogsCachedDataset BardOwnedDataset()
    {
        var events = new List<FflogsEvent>
        {
            Cast(500, 16_495, "Burst Shot"),
            Cast(1_200, 3_559, "The Wanderer's Minuet"),
            Gauge(1_200, 0xAFC8, 40, 2, 2_400, 0x0F),
            Gauge(4_400, 0xA3F0, 45, 1, 3_000, 0x0F)
        };

        return Dataset(events);
    }

    private static FflogsCachedDataset Dataset(long data1, long data2, long data3, long data4)
    {
        var events = new List<FflogsEvent>
        {
            Cast(500, 16_495, "Burst Shot"),
            Cast(3_000, 16_495, "Burst Shot"),
            new()
            {
                Timestamp = Start + 1_200,
                Type = FflogsEventType.GaugeUpdate,
                GaugeId = "10023861",
                Data1 = data1.ToString("X", CultureInfo.InvariantCulture),
                Data2 = data2.ToString("X2", CultureInfo.InvariantCulture),
                Data3 = data3.ToString("X", CultureInfo.InvariantCulture),
                Data4 = data4.ToString("X2", CultureInfo.InvariantCulture)
            }
        };

        return Dataset(events);
    }

    private static FflogsCachedDataset Dataset(List<FflogsEvent> events) => new(
        new FflogsDatasetMeta
        {
            ReportCode = "ABCD1234",
            FightId = 7,
            Realm = "cn",
            FightName = "Test Fight",
            StartTime = Start,
            EndTime = Start + 60_000,
            DurationMs = 60_000,
            BardActorId = 3,
            FetchedAtUtc = DateTimeOffset.UnixEpoch,
            EventCount = events.Count,
            Requests = 1
        },
        [new FflogsActor { GameId = 23, Id = 3, Name = "Test Bard", SubType = "Player" }],
        events);

    private static FflogsEvent Cast(long at, long guid, string name) => new()
    {
        Timestamp = Start + at,
        Type = FflogsEventType.Cast,
        SourceId = 3,
        TargetId = 46,
        Ability = new FflogsAbility { Guid = guid, Name = name }
    };

    private static FflogsEvent Hawk(long at, long guid) => new()
    {
        Timestamp = Start + at,
        Type = FflogsEventType.ApplyBuff,
        SourceId = 3,
        TargetId = 3,
        Ability = new FflogsAbility { Guid = guid, Name = "Hawk's Eye" },
        Duration = 30_000
    };

    private static FflogsEvent DotTick(long at, long guid) => new()
    {
        Timestamp = Start + at,
        Type = FflogsEventType.Damage,
        SourceId = 3,
        TargetId = 46,
        Ability = new FflogsAbility { Guid = guid },
        Amount = 1_000
    };

    private static FflogsEvent Gauge(
        long at,
        int songTimer,
        int soulVoice,
        int repertoire,
        int roll,
        int mask,
        string gaugeId = "10023861",
        int jobId = 23) => new()
    {
        Timestamp = Start + at,
        Type = FflogsEventType.GaugeUpdate,
        GaugeId = gaugeId,
        Data1 = (((long)songTimer << 16) | (long)jobId).ToString("X", System.Globalization.CultureInfo.InvariantCulture),
        Data2 = (((long)soulVoice << 24) | ((long)repertoire << 16) | (long)roll)
            .ToString("X", System.Globalization.CultureInfo.InvariantCulture),
        Data3 = (((long)mask << 8) | 1).ToString("X", System.Globalization.CultureInfo.InvariantCulture),
        Data4 = "00"
    };
}
