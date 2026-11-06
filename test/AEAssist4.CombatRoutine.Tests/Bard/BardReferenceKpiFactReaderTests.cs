using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// A5：参考侧事实读取（`FflogsCachedDataset` → `BardReferenceKpiFacts`）。
// 数据集全部在内存里手工搭：不需要真实缓存文件，也不建世界——读的只是事件流。
// 每个断言都要能追到"哪条事件、哪个判据"；拿不到输入的路径断言 `SkippedReason` 而不是 0。
public class BardReferenceKpiFactReaderTests
{
    private const long Start = 1_000;

    // ── buff 覆盖段 ─────────────────────────────────────────────────────────

    [Fact]
    public void BuffSpansCloseOnRemoveOrDuration()
    {
        var dataset = Dataset(
            events:
            [
                .. GcdCasts(BardAction.BurstShot, 12, 1_000, 2_500),
                SelfBuff(FflogsEventType.ApplyBuff, 2_000, BardReferenceKpiStatusIds.RagingStrikes, 20_000),
                SelfBuff(FflogsEventType.RemoveBuff, 6_000, BardReferenceKpiStatusIds.RagingStrikes),
                SelfBuff(FflogsEventType.ApplyBuff, 2_000, BardReferenceKpiStatusIds.BattleVoice, 20_000),
                SelfBuff(FflogsEventType.ApplyBuff, 1_000, BardReferenceKpiStatusIds.RadiantFinale, 10_000),
                SelfBuff(FflogsEventType.RefreshBuff, 5_000, BardReferenceKpiStatusIds.RadiantFinale, 10_000),
            ]);

        var facts = Read(dataset);

        // apply → remove：区间在移除处收口。
        Assert.Equal(new[] { new BardReferenceKpiSpan(2_000, 6_000) }, facts.Raging);
        // apply → duration 到期：没有 removebuff 时按事件带的 duration。
        Assert.Equal(new[] { new BardReferenceKpiSpan(2_000, 22_000) }, facts.BattleVoice);
        // refresh 覆盖旧段：旧段在刷新点关闭、新段接上，合并后是一段（不是两段、也没有 0 长度段）。
        Assert.Equal(new[] { new BardReferenceKpiSpan(1_000, 15_000) }, facts.RadiantFinale);
        Assert.All(facts.RadiantFinale, span => Assert.True(span.IsValid));
    }

    [Fact]
    public void AdjacentBuffSpansMergeWithoutZeroLengthGap()
    {
        var dataset = Dataset(
            events:
            [
                .. GcdCasts(BardAction.BurstShot, 12, 1_000, 2_500),
                SelfBuff(FflogsEventType.ApplyBuff, 1_000, BardReferenceKpiStatusIds.HawksEye, 3_000),
                // 上一段正好在 4 000 到期，下一段也在 4 000 施加：合并成一段，中间不出现空档。
                SelfBuff(FflogsEventType.ApplyBuff, 4_000, BardReferenceKpiStatusIds.HawksEye, 3_000),
            ]);

        var facts = Read(dataset);
        Assert.Equal(new[] { new BardReferenceKpiSpan(1_000, 7_000) }, facts.HawksEye);
    }

    [Fact]
    public void BuffDurationFallsBackToTheStatusConstant()
    {
        var dataset = Dataset(
            events:
            [
                .. GcdCasts(BardAction.BurstShot, 12, 1_000, 2_500),
                // 缺 duration：猛者回落到 20 000 ms，并在读数里记一次回落。
                SelfBuff(FflogsEventType.ApplyBuff, 2_000, BardReferenceKpiStatusIds.RagingStrikes, duration: null),
            ]);

        var facts = Read(dataset);
        Assert.Equal(new[] { new BardReferenceKpiSpan(2_000, 22_000) }, facts.Raging);
        Assert.Contains(facts.Readings, reading => reading.Kind == "buffs" && reading.Detail.Contains("durationFallbacks=1"));
    }

    // ── DoT 覆盖段 ─────────────────────────────────────────────────────────

    [Fact]
    public void DotSpansUseDurationAndRemoveBuff()
    {
        var dataset = Dataset(
            events:
            [
                .. GcdCasts(BardAction.BurstShot, 12, 1_000, 2_500),
                // 烈毒咬箭：没有 duration 时按 45 000，removedebuff 提前收口。
                Debuff(FflogsEventType.ApplyDebuff, 1_000, BardReferenceKpiStatusIds.CausticBite, duration: null),
                Debuff(FflogsEventType.RemoveDebuff, 20_000, BardReferenceKpiStatusIds.CausticBite, duration: null),
                // 狂风蚀箭：事件带 30 000，没有移除，跑到 31 000。
                Debuff(FflogsEventType.ApplyDebuff, 1_000, BardReferenceKpiStatusIds.Stormbite, duration: 30_000),
            ]);

        var facts = Read(dataset);
        Assert.Equal(new[] { new BardReferenceKpiSpan(1_000, 20_000) }, facts.Caustic.Select(static dot => dot.Span));
        Assert.Equal(new[] { new BardReferenceKpiSpan(1_000, 31_000) }, facts.Storm.Select(static dot => dot.Span));
    }

    [Fact]
    public void TwoBossesKeepThePrimaryTargetsApplications()
    {
        var dataset = Dataset(
            bosses: [20L, 21L],
            events:
            [
                .. GcdCasts(BardAction.BurstShot, 12, 1_000, 2_500),
                // 主目标 = 施加次数最多的 boss（20 两次、21 一次）：帧上的剩余只跟 20，
                // 21 的施加不会被算成"20 被提前刷新"（双目标场次里那会让裁剪虚高）。
                Debuff(FflogsEventType.ApplyDebuff, 1_000, BardReferenceKpiStatusIds.CausticBite, duration: 45_000, target: 20),
                Debuff(FflogsEventType.ApplyDebuff, 3_000, BardReferenceKpiStatusIds.CausticBite, duration: 45_000, target: 21),
                Debuff(FflogsEventType.ApplyDebuff, 6_000, BardReferenceKpiStatusIds.CausticBite, duration: 45_000, target: 20),
            ]);

        var facts = Read(dataset);
        // 逐次施加各一段（同一目标上重叠不合并——合并会把刷新点抹平）。
        Assert.Equal(
            new[] { new BardReferenceKpiSpan(1_000, 46_000), new BardReferenceKpiSpan(6_000, 51_000) },
            facts.Caustic.Select(static dot => dot.Span));
        Assert.Contains(facts.Readings, reading => reading.Detail.Contains("causticBoss=20"));
    }

    [Fact]
    public void DotOnANonBossTargetIsIgnored()
    {
        var dataset = Dataset(
            events:
            [
                .. GcdCasts(BardAction.BurstShot, 12, 1_000, 2_500),
                Debuff(FflogsEventType.ApplyDebuff, 1_000, BardReferenceKpiStatusIds.CausticBite, duration: 45_000, target: 99),
            ]);

        var facts = Read(dataset);
        Assert.Empty(facts.Caustic);
    }

    // ── boss 可选中 ─────────────────────────────────────────────────────────

    [Fact]
    public void ForcedIdleIsTheUntargetableWindowWithoutAnyGcd()
    {
        var dataset = Dataset(
            durationMs: 120_000,
            events:
            [
                // 所有 GCD 都在 0..17 500：不可选中窗里一发都没打。
                .. GcdCasts(BardAction.BurstShot, 12, 1_000, 1_500),
                Targetability(20_000, 10, 0),
                Targetability(40_000, 10, 1),
            ]);

        var facts = Read(dataset);
        Assert.Equal(new[] { new BardReferenceKpiSpan(20_000, 40_000) }, facts.Untargetable);
        Assert.Equal(new[] { new BardReferenceKpiSpan(20_000, 40_000) }, facts.ForcedIdle);
        Assert.Equal(20_000L, facts.ForcedIdleMs);
        Assert.Contains(
            facts.Readings,
            reading => reading.Kind == "boss-targetability" && reading.Detail.Contains("untargetable-idle windows=1 ms=20000"));
    }

    [Fact]
    public void AnUntargetableWindowWithGcdsIsNotForcedIdle()
    {
        var dataset = Dataset(
            durationMs: 120_000,
            events:
            [
                // GCD 每 2 秒一发，覆盖整场：不可选中窗里玩家照常输出（boss 撤退、adds 可打）。
                .. GcdCasts(BardAction.BurstShot, 12, 1_000, 2_000),
                Targetability(10_000, 10, 0),
                Targetability(20_000, 10, 1),
            ]);

        var facts = Read(dataset);
        Assert.Equal(new[] { new BardReferenceKpiSpan(10_000, 20_000) }, facts.Untargetable);
        Assert.Empty(facts.ForcedIdle);
        Assert.Contains(
            facts.Readings,
            reading => reading.Kind == "boss-targetability" && reading.Detail.Contains("untargetable-with-casts windows=1"));
    }

    [Fact]
    public void ASingleTargetableBossKeepsTheWindowOutOfForcedIdle()
    {
        var dataset = Dataset(
            durationMs: 120_000,
            bosses: [20L, 21L],
            events:
            [
                .. GcdCasts(BardAction.BurstShot, 12, 1_000, 1_500),
                // 只有 20 变成不可选中；21 一直可选，所以这不是"没有任何 boss 可选中"。
                Targetability(1_000, 21, 1),
                Targetability(20_000, 20, 0),
                Targetability(40_000, 20, 1),
            ]);

        var facts = Read(dataset);
        Assert.Empty(facts.Untargetable);
        Assert.Empty(facts.ForcedIdle);
    }

    [Fact]
    public void AddsAndOtherFightsBossesDoNotCount()
    {
        var dataset = Dataset(
            durationMs: 120_000,
            bosses: [20L, 30L],
            events:
            [
                .. GcdCasts(BardAction.BurstShot, 12, 1_000, 1_500),
                // 30 是 actors.json 里的 boss，但整场没有出现过——不能让它"永远可选中"把停手抹平。
                // 42 是 add（subType 不是 Boss），它可选中不代表 boss 可选中。
                Targetability(20_000, 20, 0),
                Targetability(25_000, 42, 1),
                Targetability(40_000, 20, 1),
            ]);

        var facts = Read(dataset);
        Assert.Equal(new[] { new BardReferenceKpiSpan(20_000, 40_000) }, facts.Untargetable);
        Assert.Equal(new[] { new BardReferenceKpiSpan(20_000, 40_000) }, facts.ForcedIdle);
    }

    [Fact]
    public void AnOpenEndedUntargetableWindowRunsToTheFightEnd()
    {
        var dataset = Dataset(
            durationMs: 120_000,
            events:
            [
                .. GcdCasts(BardAction.BurstShot, 12, 1_000, 1_500),
                Targetability(100_000, 10, 0),
            ]);

        var facts = Read(dataset);
        Assert.Equal(new[] { new BardReferenceKpiSpan(100_000, 120_000) }, facts.ForcedIdle);
        Assert.Contains(facts.Readings, reading => reading.Detail.Contains("openEnded=1"));
    }

    // ── 复唱与 DoT 覆盖率 ──────────────────────────────────────────────────

    [Fact]
    public void GcdRecastIsTheMedianOfNormalIntervals()
    {
        var dataset = Dataset(events: [.. GcdCasts(BardAction.BurstShot, 12, 1_000, 2_500)]);
        var facts = Read(dataset);
        Assert.Equal(2_500L, facts.GcdRecastMs);
        Assert.Equal(11, facts.GcdCastAtMs.Count - 1);
    }

    [Fact]
    public void GcdRecastIsClampedToThePlausibleRange()
    {
        // 全部 3 500 ms 的间隔：中位数 3 500 → 夹到 2 800。
        var slow = Read(Dataset(events: [.. GcdCasts(BardAction.BurstShot, 12, 1_000, 3_500)]));
        Assert.Equal(2_800L, slow.GcdRecastMs);

        // 全部 1 500 ms：夹到 1 800（这两个数写死在契约里，不跟实现常量比）。
        var fast = Read(Dataset(events: [.. GcdCasts(BardAction.BurstShot, 12, 1_000, 1_500)]));
        Assert.Equal(1_800L, fast.GcdRecastMs);
    }

    [Fact]
    public void FewerThanTenGcdIntervalsIsSkipped()
    {
        var dataset = Dataset(events: [.. GcdCasts(BardAction.BurstShot, 10, 1_000, 2_500)]);
        var facts = Read(dataset);
        Assert.NotNull(facts.SkippedReason);
        Assert.Contains("fewer than 10 GCD intervals", facts.SkippedReason);
    }

    [Fact]
    public void FullDotCoverageIsOneAndHalfCoverageIsAboutAHalf()
    {
        var full = Read(Dataset(
            events:
            [
                .. GcdCasts(BardAction.BurstShot, 12, 1_000, 2_500),
                Debuff(FflogsEventType.ApplyDebuff, 0, BardReferenceKpiStatusIds.CausticBite, duration: 60_000),
                Debuff(FflogsEventType.ApplyDebuff, 0, BardReferenceKpiStatusIds.Stormbite, duration: 60_000),
            ]));
        Assert.Equal(1d, full.DotUptime, 9);

        var half = Read(Dataset(
            events:
            [
                .. GcdCasts(BardAction.BurstShot, 12, 1_000, 2_500),
                Debuff(FflogsEventType.ApplyDebuff, 0, BardReferenceKpiStatusIds.CausticBite, duration: 30_000),
                Debuff(FflogsEventType.ApplyDebuff, 0, BardReferenceKpiStatusIds.Stormbite, duration: 30_000),
            ]));
        Assert.Equal(0.5d, half.DotUptime, 9);
    }

    [Fact]
    public void DotUptimeExcludesUntargetableTimeEvenWhenTheBardKeepsCasting()
    {
        // boss 从 60 s 到 90 s 不可选中，但诗人在这段里照常打 GCD（adds 可打）→ forcedIdle = 0。
        // DoT 覆盖 [0,60 s) 与 [90,180 s)：可折算 150 s / 50 跳，覆盖也是 150 s → uptime = 1。
        // 如果拿"被迫空转"（= 0）当排除集，分母会变成 180 s（60 跳）→ 读成 0.83，把机制算成漏挂。
        var dataset = Dataset(
            durationMs: 180_000,
            events:
            [
                .. GcdCasts(BardAction.BurstShot, 51, 1_000, 2_000),
                Debuff(FflogsEventType.ApplyDebuff, 0, BardReferenceKpiStatusIds.CausticBite, duration: 60_000),
                Debuff(FflogsEventType.ApplyDebuff, 0, BardReferenceKpiStatusIds.Stormbite, duration: 60_000),
                Debuff(FflogsEventType.ApplyDebuff, 90_000, BardReferenceKpiStatusIds.CausticBite, duration: 90_000),
                Debuff(FflogsEventType.ApplyDebuff, 90_000, BardReferenceKpiStatusIds.Stormbite, duration: 90_000),
                Targetability(60_000, 10, 0),
                Targetability(90_000, 10, 1),
            ]);

        var facts = Read(dataset);
        Assert.Equal(new[] { new BardReferenceKpiSpan(60_000, 90_000) }, facts.Untargetable);
        Assert.Empty(facts.ForcedIdle);          // 这段里诗人在打 GCD，不是停手
        Assert.Equal(0L, facts.ForcedIdleMs);
        Assert.Equal(1d, facts.DotUptime, 9);
        Assert.Contains(facts.Readings, reading => reading.Kind == "dot" && reading.Detail.Contains("activeForDotMs=150000"));
    }

    // ── 跳过条件 ───────────────────────────────────────────────────────────

    [Fact]
    public void ADatasetWithoutBardCastsIsSkipped()
    {
        var facts = Read(Dataset(events: [Cast(99, 1_000, BardAction.BurstShot)]));
        Assert.Equal("no cast events for bardActorId=1", facts.SkippedReason);
    }

    [Fact]
    public void ANonKillParseIsSkipped()
    {
        var dataset = Dataset(
            kill: false,
            events: [.. GcdCasts(BardAction.BurstShot, 12, 1_000, 2_500)]);
        var facts = Read(dataset);
        Assert.NotNull(facts.SkippedReason);
        Assert.Contains("kill=false", facts.SkippedReason);
    }

    [Fact]
    public void ABardDeathIsSkipped()
    {
        var dataset = Dataset(
            events:
            [
                .. GcdCasts(BardAction.BurstShot, 12, 1_000, 2_500),
                new FflogsEvent
                {
                    Timestamp = Start + 20_000,
                    Type = FflogsEventType.Death,
                    SourceId = 99,
                    TargetId = 1,
                },
            ]);
        var facts = Read(dataset);
        Assert.NotNull(facts.SkippedReason);
        Assert.Contains("the bard died", facts.SkippedReason);
    }

    [Fact]
    public void OgcdOnlyCastsAreSkipped()
    {
        var events = new List<FflogsEvent>();
        for (var index = 0; index < 12; index++)
            events.Add(Cast(1, 1_000 + (index * 15_000), BardAction.EmpyrealArrow));
        var facts = Read(Dataset(durationMs: 200_000, events: [.. events]));
        Assert.Equal("no GCD cast maps to the bard action table", facts.SkippedReason);
    }

    // ── 确定性 ─────────────────────────────────────────────────────────────

    [Fact]
    public void ReadingTheSameDatasetTwiceGivesTheSameFacts()
    {
        FflogsCachedDataset BuildDataset() => Dataset(
            durationMs: 120_000,
            bosses: [20L],
            events:
            [
                .. GcdCasts(BardAction.BurstShot, 12, 1_000, 2_500),
                SelfBuff(FflogsEventType.ApplyBuff, 2_000, BardReferenceKpiStatusIds.RagingStrikes, 20_000),
                SelfBuff(FflogsEventType.RemoveBuff, 6_000, BardReferenceKpiStatusIds.RagingStrikes),
                Debuff(FflogsEventType.ApplyDebuff, 1_000, BardReferenceKpiStatusIds.CausticBite, duration: 45_000, target: 20),
                Targetability(20_000, 20, 0),
                Targetability(40_000, 20, 1),
            ]);

        var first = Read(BuildDataset());
        var second = Read(BuildDataset());

        Assert.NotSame(first, second);
        Assert.NotEmpty(Signature(first));
        Assert.Equal(Signature(first), Signature(second));
    }

    // ── 爆发窗投影差 / DoT 快照倍率 / 末段刷新 ───────────────────────────────

    [Fact]
    public void BurstBuffSpansAreShiftedBackByTheCastProjectionLag()
    {
        // 每次猛者的 cast 都在对应 applybuff 之前 534 ms（实测中位差）：窗口边界按 cast 的时钟平移。
        var events = GcdCasts(BardAction.BurstShot, 12, 1_000, 2_500);
        for (var index = 0; index < 4; index++)
        {
            var castAt = 20_000 + (index * 30_000);
            events.Add(Cast(1, castAt, BardAction.RagingStrikes));
            events.Add(SelfBuff(FflogsEventType.ApplyBuff, castAt + 534, BardReferenceKpiStatusIds.RagingStrikes, 20_000));
        }

        var facts = Read(Dataset(durationMs: 120_000, events: [.. events]));
        Assert.Equal(4, facts.Raging.Count);
        Assert.Equal(20_000L, facts.Raging[0].StartMs);
        Assert.Equal(50_000L, facts.Raging[1].StartMs);
        Assert.Equal(80_000L, facts.Raging[2].StartMs);
        Assert.Contains(facts.Readings, reading => reading.Detail.Contains("burstLag raging=534"));
    }

    [Fact]
    public void DotSnapshotMultiplierComesFromTheTickMultipliers()
    {
        // 跳伤事件带 multiplier：施加后 3 秒内的中位数就是这段的快照倍率；没有跳伤的段回落 1.0。
        var events = GcdCasts(BardAction.BurstShot, 12, 1_000, 2_500);
        events.Add(Debuff(FflogsEventType.ApplyDebuff, 1_000, BardReferenceKpiStatusIds.CausticBite, duration: 45_000));
        events.Add(Damage(2_000, BardReferenceKpiStatusIds.CausticBite, 1.15));
        events.Add(Damage(5_000, BardReferenceKpiStatusIds.CausticBite, 1.15));
        events.Add(Damage(10_000, BardReferenceKpiStatusIds.CausticBite, 1.15));
        // 第二段没有跳伤 → 1.0 并计一次回落。
        events.Add(Debuff(FflogsEventType.ApplyDebuff, 50_000, BardReferenceKpiStatusIds.CausticBite, duration: 45_000));

        var facts = Read(Dataset(durationMs: 120_000, events: [.. events]));
        Assert.Equal(2, facts.Caustic.Count);
        Assert.Equal(1.15f, facts.Caustic[0].SnapshotMultiplier, 5);
        Assert.Equal(1f, facts.Caustic[1].SnapshotMultiplier);
        Assert.Contains(facts.Readings, reading => reading.Kind == "dot" && reading.Detail.Contains("snapshotFallbacks=1"));
    }

    [Fact]
    public void DotSpansAreNotClampedToTheFightEnd()
    {
        // 战斗最后 45 秒里的刷新：段的终点允许超过 DurationMs（覆盖率那边自己夹），
        // 这样帧上"刷新后的剩余"才是 45 000，计算器才认得出这是一次刷新。
        var events = GcdCasts(BardAction.BurstShot, 12, 1_000, 2_500);
        events.Add(Debuff(FflogsEventType.ApplyDebuff, 20_000, BardReferenceKpiStatusIds.CausticBite, duration: 45_000));
        events.Add(Debuff(FflogsEventType.RefreshDebuff, 50_000, BardReferenceKpiStatusIds.CausticBite, duration: 45_000));

        var facts = Read(Dataset(durationMs: 60_000, events: [.. events]));
        Assert.Equal(new[] { 20_000L, 50_000L }, facts.Caustic.Select(static dot => dot.Span.StartMs));
        Assert.Equal(95_000L, facts.Caustic[1].Span.EndMs);
    }

    // ── 定位器遍历 Bard actor ───────────────────────────────────────────────

    [Fact]
    public void TheLocatorTriesEveryBardActorInTheCache()
    {
        // meta.bardActorId 指向一个 0 cast 的诗人；真正在打的是 actors.json 里的另一个 Bard。
        var root = Path.Combine(RepositoryRoot.Find(), "artifacts", "tmp", "kpi-reference-locator-test");
        try
        {
            var setRoot = Path.Combine(root, "refset");
            Directory.CreateDirectory(setRoot);
            const string code = "LOCATORTEST0001";
            var meta = new FflogsDatasetMeta
            {
                ReportCode = code,
                FightId = 1,
                Realm = "cn",
                FightName = "locator",
                StartTime = 1_000,
                EndTime = 61_000,
                DurationMs = 60_000,
                BardActorId = 2,
                Kill = true,
            };
            var actors = new[]
            {
                new FflogsActor { Id = 2, GameId = 1_000_002, Name = "wrong bard", SubType = "Bard" },
                new FflogsActor { Id = 7, GameId = 1_000_007, Name = "real bard", SubType = "Bard" },
            };
            var events = new List<FflogsEvent>();
            for (var index = 0; index < 12; index++)
                events.Add(Cast(7, index * 2_500, BardAction.BurstShot));
            new FflogsRawCache(setRoot).Write(new FflogsCachedDataset(meta, actors, events));

            var sequence = new FflogsReferenceSequence
            {
                Rank = 1,
                Player = "tester",
                ReportId = code,
                FightId = 1,
                BardActorId = 7,
                DurationMs = 60_000,
                Actions =
                [
                    .. Enumerable.Range(0, 12).Select(index => new FflogsReferenceSequence.ActionRow
                    {
                        T = index * 2_500L,
                        Id = BardActions.Of(BardAction.BurstShot).CanonicalId,
                        Kind = "gcd",
                        Mapped = true,
                        Target = "boss",
                    }),
                ],
            };

            var match = BardReferenceKpiDatasetLocator.Locate(setRoot, sequence, out var reason);
            Assert.Null(reason);
            Assert.NotNull(match);
            Assert.Equal(7, match!.BardActorId);
            Assert.Equal("actors", match.PickedFrom);
            Assert.Equal(7, match.Dataset.Meta.BardActorId);
            Assert.Equal(1d, match.HitRate, 6);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    // ── 夹具 ───────────────────────────────────────────────────────────────

    private static BardReferenceKpiFacts Read(FflogsCachedDataset dataset) =>
        BardReferenceKpiFactReader.Read(
            dataset,
            new FflogsReferenceSequence { Rank = 1, Player = "tester", ReportId = "abc", FightId = 1 },
            "cache=test hitRate=1");

    private static FflogsCachedDataset Dataset(
        long durationMs = 60_000,
        bool? kill = true,
        IReadOnlyList<long>? bosses = null,
        params FflogsEvent[] events)
    {
        bosses ??= [10L];
        var actors = new List<FflogsActor>(bosses.Count + 2)
        {
            new() { Id = 1, GameId = 1000001, Name = "bard", SubType = "Bard" },
            new() { Id = 42, GameId = 2000042, Name = "add", SubType = "NPC" },
        };
        foreach (var boss in bosses)
            actors.Add(new FflogsActor { Id = boss, GameId = 19000 + boss, Name = "boss", SubType = "Boss" });
        var meta = new FflogsDatasetMeta
        {
            ReportCode = "abc",
            FightId = 1,
            Realm = "cn",
            FightName = "test fight",
            StartTime = Start,
            EndTime = Start + durationMs,
            DurationMs = durationMs,
            BardActorId = 1,
            Kill = kill,
        };
        return new FflogsCachedDataset(meta, actors, events);
    }

    // 诗人自己的一串 GCD；guid 用 BardAction 的规范 id（技能表里是 gcd）。
    private static List<FflogsEvent> GcdCasts(BardAction action, int count, long firstAtMs, long stepMs)
    {
        var events = new List<FflogsEvent>(count);
        for (var index = 0; index < count; index++)
            events.Add(Cast(1, firstAtMs + (index * stepMs), action));
        return events;
    }

    private static FflogsEvent Cast(int source, long atMs, BardAction action) => new()
    {
        Timestamp = Start + atMs,
        Type = FflogsEventType.Cast,
        SourceId = source,
        TargetId = 10,
        Ability = new FflogsAbility { Guid = BardActions.Of(action).CanonicalId },
    };

    private static FflogsEvent SelfBuff(string type, long atMs, long statusGuid, long? duration = null) => new()
    {
        Timestamp = Start + atMs,
        Type = type,
        SourceId = 1,
        TargetId = 1,
        Ability = new FflogsAbility { Guid = statusGuid },
        Duration = duration,
    };

    private static FflogsEvent Damage(long atMs, long statusGuid, double multiplier) => new()
    {
        Timestamp = Start + atMs,
        Type = FflogsEventType.Damage,
        SourceId = 1,
        TargetId = 10,
        Ability = new FflogsAbility { Guid = statusGuid },
        Multiplier = multiplier,
    };

    private static FflogsEvent Debuff(string type, long atMs, long statusGuid, long? duration, long target = 10) => new()
    {
        Timestamp = Start + atMs,
        Type = type,
        SourceId = 1,
        TargetId = target,
        Ability = new FflogsAbility { Guid = statusGuid },
        Duration = duration,
    };

    private static FflogsEvent Targetability(long atMs, long actorId, long targetable) => new()
    {
        Timestamp = Start + atMs,
        Type = FflogsEventType.TargetabilityUpdate,
        SourceId = actorId,
        TargetId = actorId,
        Targetable = targetable,
    };

    // 逐字段的可比签名（同一份数据读两次必须逐位相同）。
    private static string Signature(BardReferenceKpiFacts facts)
    {
        var builder = new System.Text.StringBuilder();
        builder.Append(facts.ReportCode).Append('|').Append(facts.FightId).Append('|').Append(facts.Rank)
            .Append('|').Append(facts.Player).Append('|').Append(facts.DurationMs).Append('|')
            .Append(facts.FightName).Append('|').Append(facts.BardActorId).Append('|')
            .Append(facts.GcdCastCount).Append('|').Append(facts.GcdRecastMs).Append('|')
            .Append(facts.DotUptime.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('|')
            .Append(facts.SkippedReason).Append('|');
        foreach (var entry in facts.Trace)
            builder.Append(entry.AtMs).Append(':').Append(entry.ActionId).Append(':').Append(entry.IsGcd).Append(';');
        Append(builder, facts.GcdCastAtMs.Select(static at => at.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        AppendSpans(builder, facts.Raging);
        AppendSpans(builder, facts.BattleVoice);
        AppendSpans(builder, facts.RadiantFinale);
        AppendSpans(builder, facts.HawksEye);
        AppendSpans(builder, facts.Caustic.Select(static dot => dot.Span));
        AppendSpans(builder, facts.Storm.Select(static dot => dot.Span));
        AppendMultipliers(builder, facts.Caustic);
        AppendMultipliers(builder, facts.Storm);
        AppendSpans(builder, facts.Untargetable);
        AppendSpans(builder, facts.ForcedIdle);
        foreach (var reading in facts.Readings)
            builder.Append(reading.Describe()).Append(';');
        return builder.ToString();
    }

    private static void AppendSpans(System.Text.StringBuilder builder, IEnumerable<BardReferenceKpiSpan> spans)
    {
        builder.Append('[');
        foreach (var span in spans)
            builder.Append(span.StartMs).Append('-').Append(span.EndMs).Append(',');
        builder.Append(']');
    }

    private static void AppendMultipliers(
        System.Text.StringBuilder builder,
        IReadOnlyList<BardReferenceKpiDotSpan> dots)
    {
        builder.Append('[');
        foreach (var dot in dots)
            builder.Append(dot.SnapshotMultiplier.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(',');
        builder.Append(']');
    }

    private static void Append(System.Text.StringBuilder builder, IEnumerable<string> values)
    {
        builder.Append('{');
        foreach (var value in values)
            builder.Append(value).Append(',');
        builder.Append('}');
    }
}

