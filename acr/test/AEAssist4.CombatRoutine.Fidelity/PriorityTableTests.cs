using AEAssist4.BardAI.Trainer.Analysis;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Valuation;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// S3 优先级表的四条门禁：桶键稳定、表序列化往返逐字节相同、注入策略在候选缺失时退回贪心、
/// 同一份决策账出发的提议次序稳定（两次搜索同表的前提）。
///
/// <para>
/// 这里不跑真实重放：表是"决策账的纯函数"，重放只负责给 Δ。真实的三轴 20 副本读数在
/// <c>search table</c> 里跑，本文件只钉那些一旦漂了就会让整张表无法复核的性质。
/// </para>
/// </summary>
public sealed class PriorityTableTests
{
    [Fact]
    public void TheBucketKeyIsStableAndItsTiersSplitAtTheDocumentedBoundaries()
    {
        // 桶键是全表的主键：格式一变，旧表与旧报告就对不上，所以逐字钉住。
        // `-n` 段是窗距离档，追加在末尾——旧九维键因此仍是新键的前缀。
        Assert.Equal(
            "s3-v2-r1-p1-d3-f1-b2-e0-w2-n4",
            new PriorityBucket(BardSong.WanderersMinuet, 2, 1, true, 3, SelfBuff: true, BurstTier: 2, EnemyTier: 0, WeaveTier: 2, BurstDistanceTier: 4).Key);

        // 灵魂之声：0 / 1–39 / 40–79 / 80–100。
        Assert.Equal(0, PriorityBucket.SoulVoiceTierOf(0));
        Assert.Equal(1, PriorityBucket.SoulVoiceTierOf(1));
        Assert.Equal(1, PriorityBucket.SoulVoiceTierOf(39));
        Assert.Equal(2, PriorityBucket.SoulVoiceTierOf(40));
        Assert.Equal(2, PriorityBucket.SoulVoiceTierOf(79));
        Assert.Equal(3, PriorityBucket.SoulVoiceTierOf(80));
        Assert.Equal(3, PriorityBucket.SoulVoiceTierOf(100));

        // 诗心：0 / 1 / 2 / ≥3。
        Assert.Equal(0, PriorityBucket.RepertoireTierOf(0));
        Assert.Equal(1, PriorityBucket.RepertoireTierOf(1));
        Assert.Equal(2, PriorityBucket.RepertoireTierOf(2));
        Assert.Equal(3, PriorityBucket.RepertoireTierOf(3));
        Assert.Equal(3, PriorityBucket.RepertoireTierOf(5));

        // DoT 剩余：断 / <7 s / 7–20 s / >20 s，两条取更差的那一档。
        Assert.Equal(0, PriorityBucket.DotTierOf(0));
        Assert.Equal(0, PriorityBucket.DotTierOf(-1));
        Assert.Equal(1, PriorityBucket.DotTierOf(6_999));
        Assert.Equal(2, PriorityBucket.DotTierOf(7_000));
        Assert.Equal(2, PriorityBucket.DotTierOf(19_999));
        Assert.Equal(3, PriorityBucket.DotTierOf(20_000));
        Assert.Equal(1, PriorityBucket.DotTierOf(30_000, 1_000));

        // 爆发窗：未声明 / 窗外 / 窗内——"没声明"与"声明了窗外"是两种不同的知识状态，不能并成一档。
        Assert.Equal(2, PriorityBucket.BurstTierOf(inBurstWindow: false, known: false));
        Assert.Equal(0, PriorityBucket.BurstTierOf(inBurstWindow: false, known: true));
        Assert.Equal(1, PriorityBucket.BurstTierOf(inBurstWindow: true, known: true));

        // 目标数：1 / 2 / ≥3。
        Assert.Equal(0, PriorityBucket.EnemyTierOf(0));
        Assert.Equal(0, PriorityBucket.EnemyTierOf(1));
        Assert.Equal(1, PriorityBucket.EnemyTierOf(2));
        Assert.Equal(2, PriorityBucket.EnemyTierOf(3));

        // weave 空位：没报读数按"不拦"读（与内核同一极性），所以它落进 ≥2 那一档。
        Assert.Equal(2, PriorityBucket.WeaveTierOf(0, known: false));
        Assert.Equal(0, PriorityBucket.WeaveTierOf(0, known: true));
        Assert.Equal(1, PriorityBucket.WeaveTierOf(1, known: true));
        Assert.Equal(2, PriorityBucket.WeaveTierOf(2, known: true));

        // 窗距离：窗内 / ≤1 GCD / ≤3 GCD / >3 GCD / 不可知，边界用当帧 GCD 时长。
        Assert.Equal(0, PriorityBucket.BurstDistanceTierOf(inBurstWindow: true, known: true, nextBurstInMs: 0, gcdDurationMs: 2_500));
        Assert.Equal(4, PriorityBucket.BurstDistanceTierOf(inBurstWindow: true, known: false, nextBurstInMs: 0, gcdDurationMs: 2_500));
        Assert.Equal(1, PriorityBucket.BurstDistanceTierOf(inBurstWindow: false, known: true, nextBurstInMs: 2_500, gcdDurationMs: 2_500));
        Assert.Equal(2, PriorityBucket.BurstDistanceTierOf(inBurstWindow: false, known: true, nextBurstInMs: 2_501, gcdDurationMs: 2_500));
        Assert.Equal(2, PriorityBucket.BurstDistanceTierOf(inBurstWindow: false, known: true, nextBurstInMs: 7_500, gcdDurationMs: 2_500));
        Assert.Equal(3, PriorityBucket.BurstDistanceTierOf(inBurstWindow: false, known: true, nextBurstInMs: 7_501, gcdDurationMs: 2_500));
        // 加锁装：GCD 2.0 s 时"一拍"就是 2.0 s，不是固定 2.5 s。
        Assert.Equal(2, PriorityBucket.BurstDistanceTierOf(inBurstWindow: false, known: true, nextBurstInMs: 2_100, gcdDurationMs: 2_000));
        // 没有 GCD 读数时退回 2500 ms 兜底。
        Assert.Equal(1, PriorityBucket.BurstDistanceTierOf(inBurstWindow: false, known: true, nextBurstInMs: 2_500, gcdDurationMs: 0));
        // `-1` 是"等不到窗"（没声明，或声明里再没有未来窗）——与窗内分开。
        Assert.Equal(4, PriorityBucket.BurstDistanceTierOf(inBurstWindow: false, known: true, nextBurstInMs: -1, gcdDurationMs: 2_500));

        // 空状态落到的桶与"再算一次"的键都必须逐字相同。
        var empty = default(PlannerState);
        var bucket = PriorityBucket.Of(empty);
        Assert.Equal(
            new PriorityBucket(BardSong.None, 0, 0, false, 0, SelfBuff: false, BurstTier: 2, EnemyTier: 0, WeaveTier: 2, BurstDistanceTier: 4),
            bucket);
        Assert.Equal(bucket.Key, PriorityBucket.Of(empty).Key);

        // 键空间 138240 大于表行数上限 2000：上限保护的是产物大小，不是"桶维度够不够细"。
        Assert.Equal(138_240, PriorityBucket.SpaceSize);
        Assert.True(PriorityBucket.SpaceSize > PriorityBucket.MaxBuckets);
    }

    [Fact]
    public void TheTableRefusesToGrowPastItsRowCap()
    {
        var table = new PriorityTable();
        var added = 0;
        foreach (var bucket in AllBuckets())
        {
            if (added == PriorityBucket.MaxBuckets)
                break;
            table.Set(bucket, isGcd: true, [100]);
            added++;
        }

        Assert.Equal(PriorityBucket.MaxBuckets, table.BucketCount);

        // 第 2001 行必须炸，不许静默丢行——静默截断会让报告里的桶数骗人。
        var overflow = Assert.Throws<InvalidOperationException>(() =>
            table.Set(AllBuckets().ElementAt(PriorityBucket.MaxBuckets), isGcd: true, [100]));
        Assert.Contains("cap", overflow.Message, StringComparison.Ordinal);
    }

    private static IEnumerable<PriorityBucket> AllBuckets()
    {
        for (var song = 0; song < 4; song++)
        for (var soul = 0; soul < 4; soul++)
        for (var repertoire = 0; repertoire < 4; repertoire++)
        for (var proc = 0; proc < 2; proc++)
        for (var dot = 0; dot < 4; dot++)
        for (var selfBuff = 0; selfBuff < 2; selfBuff++)
        for (var burst = 0; burst < 3; burst++)
        for (var enemy = 0; enemy < 3; enemy++)
        for (var weave = 0; weave < 3; weave++)
        for (var distance = 0; distance < PriorityBucket.BurstDistanceTierCount; distance++)
            yield return new PriorityBucket(
                (BardSong)song,
                soul,
                repertoire,
                proc == 1,
                dot,
                selfBuff == 1,
                burst,
                enemy,
                weave,
                distance);
    }

    [Fact]
    public void TheTableSerializesToTheSameBytesWhateverTheInsertionOrder()
    {
        var first = new PriorityTable();
        first.Set(Bucket(1), isGcd: true, [100, 200]);
        first.Set(Bucket(2), isGcd: false, [300]);
        first.Set(Bucket(3), isGcd: true, [400, 500, 600]);

        var second = new PriorityTable();
        second.Set(Bucket(3), isGcd: true, [400, 500, 600]);
        second.Set(Bucket(2), isGcd: false, [300]);
        second.Set(Bucket(1), isGcd: true, [100, 200]);

        Assert.Equal(first.ToJson(), second.ToJson());

        var directory = Path.Combine(Path.GetTempPath(), "aeassist4-priority-table", Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(directory, "priority-table.json");
            first.Write(path);
            var once = File.ReadAllBytes(path);
            first.Write(path);
            var twice = File.ReadAllBytes(path);
            Assert.Equal(once, twice);

            var loaded = PriorityTable.Load(path);
            Assert.Equal(first.ToJson(), loaded.ToJson());
            Assert.Equal(first.BucketCount, loaded.BucketCount);
            Assert.Equal(first.EntryCount, loaded.EntryCount);

            // 去重与截断是表的语义：写进去的次序就是优先级，重复动作只保留第一条。
            first.Set(Bucket(4), isGcd: true, [700, 700, 0, 701]);
            Assert.True(first.TryGet(Bucket(4), isGcd: true, out var lane));
            Assert.Equal([700u, 701u], lane);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void TheHotTierQuotaIsParsedAndDefaultsToOff()
    {
        Assert.Equal(0, PriorityTableOptions.Parse(["search", "table"]).HotPerTier);
        Assert.Equal(4, PriorityTableOptions.Parse(["search", "table", "--hot-tiers=4"]).HotPerTier);
        Assert.Throws<ArgumentException>(() =>
            PriorityTableOptions.Parse(["search", "table", "--hot-tiers=0"]));
    }

    [Fact]
    public void ThePromoteDepthAndHoldMovesDefaultToTheHistoricalBehaviour()
    {
        var defaults = PriorityTableOptions.Parse(["search", "table"]);
        Assert.Equal(2, defaults.PromoteDepth);
        Assert.False(defaults.HoldMoves);

        var wide = PriorityTableOptions.Parse(["search", "table", "--promote-depth=4", "--moves=promote+hold"]);
        Assert.Equal(4, wide.PromoteDepth);
        Assert.True(wide.HoldMoves);

        Assert.Throws<ArgumentException>(() =>
            PriorityTableOptions.Parse(["search", "table", "--promote-depth=0"]));
        Assert.Throws<ArgumentException>(() =>
            PriorityTableOptions.Parse(["search", "table", "--moves=everything"]));
    }

    [Fact]
    public void TheJudgeSwitchIsGoneBecauseTheOnlyJudgeIsWeightedPotency()
    {
        // 判据只有一个：`ScenarioReplicaReading.PolicyObjectiveValue`（加权威力 / 120 s）。
        // `--judge` 保留键名只为给出明确的迁移错误——静默忽略会让一份旧脚本以为自己在跑
        // `damage` 判据，实际读的却是加权威力，报告里从此多出一个不存在的第二判据。
        Assert.Throws<ArgumentException>(() =>
            PriorityTableOptions.Parse(["search", "table", "--judge=expected"]));
        Assert.Throws<ArgumentException>(() =>
            PriorityTableOptions.Parse(["search", "table", "--judge=damage"]));
        Assert.Throws<ArgumentException>(() =>
            PriorityTableOptions.Parse(["search", "table", "--judge=potency"]));
    }

    [Fact]
    public void TheTableRejectsKeysFromBeforeTheWindowDistanceDimension()
    {
        var directory = Path.Combine(Path.GetTempPath(), "aeassist4-priority-table", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "priority-table.json");
            File.WriteAllText(path,
                """
                {
                  "kind": "priority-table",
                  "version": 1,
                  "buckets": [
                    {
                      "key": "s1-v1-r0-p0-d2-f0-b0-e1-w2",
                      "ogcd": [7408]
                    }
                  ]
                }
                """);

            var error = Assert.Throws<InvalidDataException>(() => PriorityTable.Load(path));
            Assert.Contains("window-distance", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void TheInjectedPolicyFallsBackToTheHostGreedyWhenItsBucketHasNoCandidateInTheDomain()
    {
        var state = default(PlannerState);
        var bucket = PriorityBucket.Of(state);
        Assert.Equal(
            new PriorityBucket(BardSong.None, 0, 0, false, 0, SelfBuff: false, BurstTier: 2, EnemyTier: 0, WeaveTier: 2, BurstDistanceTier: 4),
            bucket);

        GreedyCandidate[] candidates = [Candidate(800), Candidate(801)];

        // 表里这一桶只写了 999，当帧候选域里没有它 → 退回宿主贪心，并记一次 NoCandidate。
        var misses = new PriorityTable();
        misses.Set(bucket, isGcd: true, [999]);
        var missFallback = new FirstCandidatePolicy();
        var missPolicy = new PriorityTablePolicy(misses, missFallback);
        Assert.True(missPolicy.TrySelect(state, candidates, PlanActionKind.Gcd, default, out var missChoice));
        Assert.Equal(800, missChoice.Action.ActionId);
        Assert.Equal(1, missFallback.Calls);
        Assert.Equal(1, missPolicy.Gcd.NoCandidate);

        // 桶根本不在表里 → 同样退回，但记的是 NoBucket。
        var absentFallback = new FirstCandidatePolicy();
        var absentPolicy = new PriorityTablePolicy(new PriorityTable(), absentFallback);
        Assert.True(absentPolicy.TrySelect(state, candidates, PlanActionKind.Gcd, default, out var absentChoice));
        Assert.Equal(800, absentChoice.Action.ActionId);
        Assert.Equal(1, absentFallback.Calls);
        Assert.Equal(1, absentPolicy.Gcd.NoBucket);

        // 表里第一条就在域里 → 听表的，不许再问贪心。
        var hits = new PriorityTable();
        hits.Set(bucket, isGcd: true, [801, 800]);
        var hitFallback = new FirstCandidatePolicy();
        var hitPolicy = new PriorityTablePolicy(hits, hitFallback);
        Assert.True(hitPolicy.TrySelect(state, candidates, PlanActionKind.Gcd, default, out var hitChoice));
        Assert.Equal(801, hitChoice.Action.ActionId);
        Assert.Equal(0, hitFallback.Calls);
        Assert.Equal(1, hitPolicy.Gcd.Accepted);
    }

    [Fact]
    public void AHeldLaneMakesThePolicyChooseNothingAndRoundTripsThroughTheFile()
    {
        var state = default(PlannerState);
        var bucket = PriorityBucket.Of(state);
        var table = new PriorityTable();
        table.Set(bucket, isGcd: false, []);

        // 桶存在 + 空序列 = 显式扣住，不是"没学过"。
        Assert.True(table.TryGet(bucket, isGcd: false, out var actions, out var held));
        Assert.True(held);
        Assert.Empty(actions);

        var json = table.ToJson();
        Assert.Contains("\"hold\": [\"ogcd\"]", json, StringComparison.Ordinal);

        var directory = Path.Combine(Path.GetTempPath(), "aeassist4-priority-table", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "priority-table.json");
            File.WriteAllText(path, json);
            var loaded = PriorityTable.Load(path);
            Assert.True(loaded.TryGet(bucket, isGcd: false, out var loadedActions, out var loadedHeld));
            Assert.True(loadedHeld);
            Assert.Empty(loadedActions);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }

        // 策略侧：扣住 = 明确不决策，既不问退路也不打动作。
        GreedyCandidate[] candidates = [Candidate(400), Candidate(500)];
        var fallback = new FirstCandidatePolicy();
        var policy = new PriorityTablePolicy(table, fallback);
        Assert.False(policy.TrySelect(state, candidates, PlanActionKind.Ogcd, default, out _));
        Assert.Equal(1, policy.Ogcd.Held);
        Assert.Equal(0, fallback.Calls);
    }

    [Fact]
    public void TwoSearchesOverTheSameDecisionLogProposeTheSameExchangesInTheSameOrder()
    {
        var hot = Bucket(1);
        var cold = Bucket(2);
        List<PriorityDecision> decisions =
        [
            new(hot, IsGcd: true, AtMs: 0, Candidates: [100, 200, 300], SelectedActionId: 100),
            new(cold, IsGcd: false, AtMs: 300, Candidates: [400, 500], SelectedActionId: 400),
            new(hot, IsGcd: true, AtMs: 2_500, Candidates: [300, 100, 200], SelectedActionId: 300),
            new(cold, IsGcd: false, AtMs: 2_900, Candidates: [400, 500], SelectedActionId: 400),
        ];

        var first = PriorityTableSearch.HotGroups(decisions);
        var second = PriorityTableSearch.HotGroups(decisions);

        // 次序是"频次降序 → 桶键 → 车道"：hot(2 次) 在 cold(2 次) 之前由桶键决定，与输入次序无关。
        Assert.Equal(
            first.Select(group => $"{group.Bucket.Key}/{(group.IsGcd ? "gcd" : "ogcd")}/{string.Join(',', group.Promotions)}"),
            second.Select(group => $"{group.Bucket.Key}/{(group.IsGcd ? "gcd" : "ogcd")}/{string.Join(',', group.Promotions)}"));

        // 两条 hot 决策的候选并集是 [100, 200, 300]：第 2/3 名各一条提议。
        var hotGroup = Assert.Single(first, group => group.Bucket == hot);
        Assert.Equal([200u, 300u], hotGroup.Promotions);

        // 同一份提议应用到两张空表上，逐字节相同。
        var left = new PriorityTable();
        var right = new PriorityTable();
        foreach (var group in first)
        {
            left.Set(group.Bucket, group.IsGcd, [.. group.Promotions]);
            right.Set(group.Bucket, group.IsGcd, [.. group.Promotions]);
        }

        Assert.Equal(left.ToJson(), right.ToJson());
    }

    private static PriorityBucket Bucket(int song) =>
        new((BardSong)song, 1, 1, false, 2, SelfBuff: true, BurstTier: 1, EnemyTier: 0, WeaveTier: 2, BurstDistanceTier: 4);

    private static GreedyCandidate Candidate(uint actionId) =>
        new(default(BardAction), PlanAction.Of((int)actionId, PlanActionKind.Gcd, PlanTarget.Self), 1f);

    // 退路：永远选候选域第一条，并数被问了几次。
    private sealed class FirstCandidatePolicy : IPolicyProvider
    {
        public int Calls { get; private set; }

        public bool TrySelect(
            in PlannerState state,
            ReadOnlySpan<GreedyCandidate> candidates,
            PlanActionKind lane,
            in WeaveCapacityFact weave,
            out GreedyCandidate choice)
        {
            Calls++;
            if (candidates.Length == 0)
            {
                choice = default;
                return false;
            }

            choice = candidates[0];
            return true;
        }
    }
}
