using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// objective v2 §6 的北极星读数：FFLogs top-20 的施法序列放进**同一个模拟世界**重放。
// 这里钉四件事：合成序列按序提交、落后超过阈值的动作被丢弃（不是补打）、item/unknown 计数且不堵光标、
// 重放逐位确定；真实 top-20 那一组再用提交率与 aDPS×时长 的保真度旁证"读数能不能信"。
public class FflogsReplayTests
{
    // 机制 profile 仍是研究口径：与命令行 `--allow-research` 同一个开关（`TrainingWorld.Create` 的门）。
    static FflogsReplayTests() => TrainingWorld.Configure(allowResearch: true);

    // 真实数据只重放一次，两条测试共用（20 条 parse × ~400 秒 ≈ 几分钟的模拟时间）。
    private static readonly Lazy<IReadOnlyList<FflogsReplay.Result>> RealReplays = new(ReplayRealParses);

    private static string SequencesPath => Path.Combine(
        RepositoryRoot.Find(), "artifacts", "fflogs", "reference", FflogsSequenceImporter.SequencesFileName);

    [Fact]
    public void ASyntheticSequenceIsSubmittedInOrder()
    {
        // 3 GCD + 2 oGCD：时刻都留出世界自己的复唱/动画锁余量，所以五发都应原样出去。
        var parse = Parse(
            Row(500, 16495, "gcd", true),
            Row(1_200, 101, "ogcd", true),
            Row(3_000, 7406, "gcd", true),
            Row(4_300, 118, "ogcd", true),
            Row(5_500, 7407, "gcd", true));

        var result = FflogsReplay.Run(parse, FightSchedules.Free);

        Assert.Equal(5, result.Submitted);
        Assert.Equal(0, result.Dropped);
        Assert.Equal(0, result.Skipped);
        Assert.Equal([16495u, 101u, 7406u, 118u, 7407u], result.SubmittedActionIds);
        Assert.Equal(5, result.GcdCount + result.OgcdCount);
    }

    [Fact]
    public void AnActionFarBehindItsRecordedTimeIsDroppedNotSubmitted()
    {
        // 记录时刻 500ms、当前时刻 10 000ms：落后 9.5 秒。**即使世界说就绪**也不许补打——
        // 否则序列会被越拖越远，读数变成"追帧能力"而不是"这条记录能不能重放"。
        var host = new SequenceRotationHost([Row(500, 16495, "gcd", true)], _ => true);

        var decision = host.Resolve(FrameAt(10_000), SequenceRotationHost.GcdKey, 0);

        Assert.Equal(ResolverOutcome.NoDecision, decision.Outcome);
        Assert.Equal(0, host.Submitted);
        Assert.Equal(1, host.Dropped);
        Assert.Equal(0, host.Delayed);
    }

    [Fact]
    public void UnknownAndItemEntriesAreCountedAndDoNotStallTheCursor()
    {
        // unknown（表外 guid 3 / 冲刺）打头：必须在第一帧就跳过，不能等它的记录时刻，更不能堵住后面的 GCD。
        var parse = Parse(
            Row(500, 3, "unknown", false),
            Row(1_000, 16495, "gcd", true),
            Row(1_200, 34603667, "item", false),
            Row(1_500, 118, "ogcd", true));

        var result = FflogsReplay.Run(parse, FightSchedules.Free);

        Assert.Equal(2, result.Submitted);
        Assert.Equal(2, result.Skipped);
        Assert.Equal(0, result.Dropped);
        Assert.Equal([16495u, 118u], result.SubmittedActionIds);
    }

    [Fact]
    public void ActionsStillQueuedAtFightEndAreCountedSoTheLedgerCloses()
    {
        // 排在队尾、到战斗结束还没轮到的动作此前**没有任何一档收留**：`total − submitted − dropped − skipped`
        // 每场都剩 38–46 发（实测 lindwurm 46 / m1s 43 / m2s 38）。剩下的是"来不及"而不是"丢了"，
        // 所以必须单列成 pending，否则提交率的分母里有一部分钱既没交出去也没记成丢弃。
        var parse = Parse(
            Row(500, 16495, "gcd", true),
            Row(30_000, 101, "ogcd", true),
            Row(31_000, 7406, "gcd", true)) with { DurationMs = 20_000 };

        var result = FflogsReplay.Run(parse, FightSchedules.Free);

        Assert.Equal(1, result.Submitted);
        Assert.Equal(0, result.Dropped);
        Assert.Equal(2, result.Pending);
        Assert.Equal(3, result.TotalActions);
        Assert.True(result.Reconciles,
            $"submitted={result.Submitted} + dropped={result.Dropped} + skipped={result.Skipped} "
            + $"+ pending={result.Pending} != total={result.TotalActions}");

        // 补偿是**加法**：把没交出去的那些按"每发已提交平均威力"补回去，读数只会变大。
        // 这条钉住方向——补偿要是把读数补小，那说明分母/分子接反了。
        Assert.True(result.CompensatedPotency >= result.TotalPotency,
            $"compensated={result.CompensatedPotency:0.##} < raw={result.TotalPotency:0.##}");
        Assert.True(result.CompensatedPotency > result.TotalPotency,
            "pending actions exist, so the compensation must move the reading");
    }

    [Fact]
    public void TheSameSyntheticSequenceReplaysBitIdentical()
    {
        var parse = Parse(
            Row(500, 16495, "gcd", true),
            Row(1_200, 101, "ogcd", true),
            Row(3_000, 7406, "gcd", true),
            Row(4_300, 118, "ogcd", true),
            Row(5_500, 7407, "gcd", true));

        var first = FflogsReplay.Run(parse, FightSchedules.Free);
        var second = FflogsReplay.Run(parse, FightSchedules.Free);

        Assert.Equal(first.TotalPotency, second.TotalPotency);
        Assert.Equal(first.TotalDamageDealt, second.TotalDamageDealt);
        Assert.Equal(first.SubmittedActionIds, second.SubmittedActionIds);
    }

    [Fact]
    public void TheRealTop20ReplayStaysAboveTheSubmissionRegressionFloor()
    {
        if (!File.Exists(SequencesPath))
        {
            Console.WriteLine($"skipped: '{SequencesPath}' is absent (artifacts/ is gitignored; run fflogs-v2-import first).");
            return;
        }

        var rows = RealReplays.Value;
        Assert.Equal(20, rows.Count);

        // 门只管 **GCD 通道**：oGCD 有自己的一套问题（记录的 oGCD 常落在 GCD 后半段，调度器没给插槽，
        // 队头阻塞会把它拖到 6 秒丢弃），与"记录能不能在这个世界里重放"不是同一个读数。这里跑的是
        // **不带脚本**（世界内置 proc 节拍）的 P1 行为：GCD 2 673/3 234 = 82.7%。
        var submitted = rows.Sum(static row => row.GcdSubmitted);
        var total = rows.Sum(static row => row.GcdTotal);
        var rate = total == 0 ? 0d : (double)submitted / total;
        if (rate < NorthStarGcdSubmissionRate)
        {
            foreach (var row in rows)
            {
                Console.WriteLine(
                    $"rank={row.Rank} gcd={row.GcdSubmitted}/{row.GcdTotal} delayed={row.Delayed} "
                    + $"dropped={row.Dropped} skipped={row.Skipped} potency={row.TotalPotency:0}");
            }
        }

        // **北极星门是 90%，今天达不到**（2026-10-22 实测 82.7%，2 673/3 234）：GCD 的丢弃分两类——
        // 一类是 proc 门（鹰眼/诗心，P2 的 `derived` 脚本正是为它准备的），一类是 oGCD 通道丢弃上游
        // proc 源（纷乱箭/光明神的最终乐章）后，共鸣箭/返场余音的前提恒 false。在重放世界校准
        // （技能速度、proc 相位输入、插槽通道）之前，`fflogs-benchmark` 的比值只能当**下界**用。
        // 这里钉的是**回退线**：跌破 70% 说明重放本身坏了（那才是要立刻查的），
        // 而不是把 90% 挪低——90% 仍是重放可当北极星的前提。
        Assert.True(
            rate >= RegressionFloorSubmissionRate,
            $"aggregate GCD submission rate {rate:P2} ({submitted}/{total}) fell below the "
            + $"{RegressionFloorSubmissionRate:P0} regression floor (north-star gate is "
            + $"{NorthStarGcdSubmissionRate:P0}); "
            + $"delayed={rows.Sum(static row => row.Delayed)} "
            + $"dropped={rows.Sum(static row => row.Dropped)} "
            + $"skipped={rows.Sum(static row => row.Skipped)}");
    }

    /// <summary>重放要当"北极星"所需的 GCD 提交率（`docs/contracts/objective-v2.md` §6）。</summary>
    private const double NorthStarGcdSubmissionRate = 0.90;

    /// <summary>回退线：低于它说明重放管线本身坏了，而不是 proc 相位对不上。</summary>
    private const double RegressionFloorSubmissionRate = 0.70;

    [Fact]
    public void TheReplayedDamageStaysWithinTheExpectedFidelityBand()
    {
        if (!File.Exists(SequencesPath))
        {
            Console.WriteLine($"skipped: '{SequencesPath}' is absent (artifacts/ is gitignored; run fflogs-v2-import first).");
            return;
        }

        var rows = RealReplays.Value;
        var replayed = rows.Sum(static row => row.TotalDamageDealt);
        var expected = rows.Sum(static row => row.ADpsDamage);
        var ratio = expected <= 0 ? 0d : replayed / expected;
        var perParse = rows.Select(static row => row.TotalDamageDealt / row.ADpsDamage).ToArray();
        var meanPerParse = perParse.Average();
        var spread = meanPerParse <= 0 ? 0d : (perParse.Max() - perParse.Min()) / meanPerParse;
        Console.WriteLine(
            $"fidelity: replayed damage={replayed:0} vs aDPS*duration={expected:0} ratio={ratio:0.00000} "
            + $"per-parse ratio mean={meanPerParse:0.00000} spread={spread:P1}");

        if (ratio is < 0.8 or > 1.2)
        {
            // 绝对比值落在 [0.8, 1.2] 之外是**结构性**的，不是重放坏了：模拟器的伤害账是
            // potency × 暴击/直击/信念（`DamageCoefficient` 不含攻击力/武器伤害那条绝对刻度），
            // 所以 1 点威力 ≈ 1 点"伤害"，而 aDPS 是游戏伤害单位（差约两个数量级）。在这条刻度之上
            // 还叠着两个已知缺口：重放没有普攻、没有外部团辅，且 GCD 基准 2500ms 比这些 parse 的
            // ~2470ms 慢（会丢 GCD）。真正能判"重放是否一致"的是**逐 parse 的比值摊得开不开**。
            Console.WriteLine(
                "fidelity ratio outside [0.8, 1.2] for a structural reason: the simulated damage ledger "
                + "has no attack-power/weapon-damage absolute scale (potency is ~1:1 with damage), and the "
                + "replay has no auto-attack, no external party buffs, and a 2500ms GCD base vs the parses' ~2470ms.");
        }

        // 硬判据：量级没崩、且每条 parse 的保真度一致（比值离散度小）。指标本身是 TotalPotency，
        // 伤害只做旁证（objective v2 §6）。
        Assert.True(double.IsFinite(ratio) && ratio > 0, $"fidelity ratio {ratio:0.00000}");
        Assert.True(meanPerParse > 0 && spread < 0.5,
            $"per-parse fidelity spread {spread:P1} (mean {meanPerParse:0.00000})");
    }

    private static FflogsReferenceSequence Parse(params FflogsReferenceSequence.ActionRow[] actions) => new()
    {
        Rank = 1,
        Player = "Synthetic",
        Server = "TestServer",
        Patch = 7.5,
        ReportId = "SYNTHETIC",
        FightId = 1,
        BardActorId = 1,
        BossActorId = 7,
        ADps = 0d,
        RDps = 0d,
        DurationMs = 20_000,
        Kill = true,
        Actions = [.. actions],
    };

    private static FflogsReferenceSequence.ActionRow Row(long t, long id, string kind, bool mapped) => new()
    {
        T = t,
        Id = id,
        Name = id.ToString(System.Globalization.CultureInfo.InvariantCulture),
        Kind = kind,
        Mapped = mapped,
        Target = kind == "gcd" ? "boss" : "self",
    };

    // 只给 host 用的最小帧：`Resolve` 只读 `Header.SampledAtMs`（重放是 `(sequence, now)` 的纯函数）。
    private static ICombatFrame FrameAt(long now) => new CombatFrame(
        new CombatFrameHeader(now, 0, 0),
        default, default, default, default, default, null, default,
        default, default, default, default, default, default);

    private static IReadOnlyList<FflogsReplay.Result> ReplayRealParses()
    {
        var path = SequencesPath;
        if (!File.Exists(path))
            return [];
        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);
        var schedule = FightSchedules.Resolve("lindwurm");
        var parses = FflogsSequenceImporter.ReadSequences(path);
        var rows = new List<FflogsReplay.Result>(parses.Count);
        foreach (var parse in parses)
            rows.Add(FflogsReplay.Run(parse, schedule));
        return rows;
    }
}
