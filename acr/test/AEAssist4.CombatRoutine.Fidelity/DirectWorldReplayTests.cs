using AEAssist4.BardAI.Trainer;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// <see cref="DirectWorldReplay"/> 的排队重试语义：钉的是一条能吃掉 8 个百分点召回的规则——oGCD 打不出去时等什么。
/// 两条 lane 的等待量不能共用：oGCD 踩在 GCD 中间记录时等 GCD 转好会晚半秒才出手，日志侧只表现成"没在 100 ms 内对上"。
/// </summary>
public sealed class DirectWorldReplayTests
{
    /// <summary>
    /// oGCD 的排队等待不看 GCD 剩余：踩在 GCD 中间记录的一发必须当场打出去，按 GCD 剩余去等会越过 500 ms 上限而整发放弃。
    /// </summary>
    [Fact]
    public void AnOgcdRecordedInsideAGcdWindowIsNotMadeToWaitForTheGcd()
    {
        var parse = Sequence(
            Row(1_000, 7_406, "gcd"),          // 立起一个 GCD：动画锁到 1 600，复唱到 3 500
            Row(1_200, 118, "ogcd"));          // 记录时动画锁还剩 400 ms

        var run = DirectWorldReplay.Run(parse, FightSchedule.Free, gcdDurationMs: 2_500, dotPhaseMs: 0, stepMs: 10);

        var ogcd = AttemptFor(run, 118);
        Assert.True(
            ogcd.Accepted,
            $"an oGCD recorded mid-GCD must wait out the animation lock, not the GCD: {ogcd.Reason}");
        // 它是在动画锁结束时打出去的（约 1 600），不是被推到下一个 GCD 起点（3 500）。
        Assert.InRange(ogcd.SubmittedAtMs, 1_600, 2_000);
    }

    /// <summary>
    /// GCD 仍要等 GCD 转好：放宽 oGCD 之后不能把 GCD 一起放宽，否则提前报出来的 GCD 会被当作合法。
    /// </summary>
    [Fact]
    public void AGcdRecordedBeforeTheGcdIsUpStillWaits()
    {
        var parse = Sequence(
            Row(1_000, 7_406, "gcd"),
            Row(2_000, 7_407, "gcd"));         // 距上一发只有 1 s，GCD 还没转好

        var run = DirectWorldReplay.Run(parse, FightSchedule.Free, gcdDurationMs: 2_500, dotPhaseMs: 0, stepMs: 10);

        var second = AttemptFor(run, 7_407);
        // 要么被 500 ms 上限挡住直接放弃，要么被推到 GCD 真的转好之后——两者都不许在 2 s 出手。
        if (second.Accepted)
            Assert.True(second.SubmittedAtMs >= 3_000, $"submitted at {second.SubmittedAtMs} ms, before the GCD was up");
        else
            Assert.Contains("当前不就绪", second.Reason);
    }

    /// <summary>
    /// 动画锁仍然挡住 oGCD：放宽的是"等 GCD"而不是"无视动画锁"，混为一谈会让重放允许真机做不到的连打。
    /// </summary>
    [Fact]
    public void TheAnimationLockStillBlocksAnOgcdEvenWithTheRelaxedWait()
    {
        var parse = Sequence(
            Row(1_000, 7_406, "gcd"),          // GCD 的动画锁是 600 ms，到 1 600 结束
            Row(1_200, 118, "ogcd"));          // 记录时还剩 400 ms，在 500 ms 的重排队上限内

        var run = DirectWorldReplay.Run(parse, FightSchedule.Free, gcdDurationMs: 2_500, dotPhaseMs: 0, stepMs: 10);

        var ogcd = AttemptFor(run, 118);
        Assert.True(ogcd.Accepted, $"the requeue should still clear the animation lock: {ogcd.Reason}");
        Assert.True(ogcd.QueuedMs > 0, "the attempt should have been requeued, not fired immediately");
        Assert.True(
            ogcd.SubmittedAtMs >= 1_600,
            $"submitted at {ogcd.SubmittedAtMs} ms, inside the 600 ms animation lock of the preceding GCD");
    }

    /// <summary>
    /// 收敛判据比的是序号集合，不是数量：`AlignProcScript` 改的是鹰眼序号，而 `HawksEyeLookbackGcds = 12`
    /// 常把计数补回同一个数。比数量时对齐静默不生效——实测 m1s 只差 1 发 cast（7 348 → 7 349）
    /// 与 1 条 `3861` 区间（307 → 308），没有任何东西会红。
    /// </summary>
    [Fact]
    public void TheAlignmentConvergenceComparesOrdinalsNotGrantCounts()
    {
        // 数量相同（都是 2）但序号不同——比数量会判成"已收敛"，比集合才知道要再来一轮。
        var recorded = new SimulatedProcScript([2, 5]);
        var shifted = new SimulatedProcScript([3, 6]);

        Assert.Equal(recorded.ScriptedGrantCount, shifted.ScriptedGrantCount);
        Assert.False(
            FidelityFightRunner.IsSameProcScript(recorded, shifted),
            "two scripts with the same grant count but different ordinals are not converged");

        // 序号集合相同（构造顺序不同、重复项被去重）就是真收敛。
        var reordered = new SimulatedProcScript([5, 2, 5]);
        Assert.True(
            FidelityFightRunner.IsSameProcScript(recorded, reordered),
            "the same ordinal set is converged regardless of construction order");

        // 诗心那一侧参与判据：行数或某一行长度变了就不算收敛（对齐只动鹰眼，但判据不能漏这一半）。
        var otherSongs = new SimulatedProcScript([2, 5], [[true, true]]);
        Assert.False(
            FidelityFightRunner.IsSameProcScript(recorded, otherSongs),
            "a script that suddenly carries repertoire rows is not the same script");
    }

    /// <summary>
    /// 只被动画锁挡住的 DoT 施法会重试，普通 GCD 不会。`wait` 的两个加数（剩余 GCD、自己复唱）都不含动画锁，
    /// 所以前一条动作的锁没还完而两者读 0 时 `wait` 算出 0，一次重试都没有就记成"当前不就绪"。
    /// 对 `3560`（Iron Jaws，两条 DoT 是 `RefreshOnly`）代价特别大：lindwurm 的 `107 915` 一次
    /// （`lock=197`、`gcd=0`、`cd=0`）直接让 DoT 在 `110 519` 到期后整场消失、6 发 Iron Jaws 空转，
    /// 修好后 `dot-windows-main-target` 从 92.9 涨到 100.0%。反面：把 GCD 一律纳入动画锁会让三场 cast 掉到 93.8 / 95.1 / 89.4%。
    /// </summary>
    [Fact]
    public void ADotCastBlockedOnlyByTheAnimationLockIsRetriedAndAPlainGcdIsNot()
    {
        // GCD 复唱 400 ms、动画锁 600 ms：1 500 ms 那一发记录时 GCD 已经转好（1 400 到），
        // 但前一个动作的锁要到 1 600 才还完 ⇒ `wait` 的两个加数都是 0，只有锁挡着。
        const long gcdMs = 400;

        var dotRun = DirectWorldReplay.Run(
            Sequence(Row(1_000, 7_407, "gcd"), Row(1_500, 7_406, "gcd")),
            FightSchedule.Free, gcdDurationMs: gcdMs, dotPhaseMs: 0, stepMs: 10);
        var dot = AttemptFor(dotRun, 7_406);
        Assert.True(dot.Accepted, $"a DoT cast blocked only by the lock must be retried: {dot.Reason}");
        Assert.True(dot.QueuedMs > 0, "the DoT cast should have been requeued, not fired immediately");
        Assert.True(dot.SubmittedAtMs >= 1_600, $"submitted at {dot.SubmittedAtMs} ms, inside the lock");

        // 同一个形状的普通 GCD：不重试（把 GCD 一律纳入动画锁会让三场 cast 掉到 93.8 / 95.1 / 89.4 %）。
        var plainRun = DirectWorldReplay.Run(
            Sequence(Row(1_000, 7_407, "gcd"), Row(1_500, 100, "gcd")),
            FightSchedule.Free, gcdDurationMs: gcdMs, dotPhaseMs: 0, stepMs: 10);
        var plain = AttemptFor(plainRun, 100);
        Assert.Equal(0, plain.QueuedMs);
        Assert.False(plain.Accepted, "a plain GCD in this shape is still not requeued");
    }

    private static DirectWorldReplay.Attempt AttemptFor(DirectWorldReplay.Result run, long actionId)
    {
        foreach (var attempt in run.Attempts)
        {
            if (attempt.ActionId == (uint)actionId)
                return attempt;
        }

        throw new Xunit.Sdk.XunitException($"the replay never attempted action {actionId}");
    }

    private static FflogsReferenceSequence Sequence(params FflogsReferenceSequence.ActionRow[] rows)
    {
        var duration = 0L;
        foreach (var row in rows)
            duration = Math.Max(duration, row.T + 10_000);

        return new FflogsReferenceSequence
        {
            Rank = 1,
            Player = "Synthetic",
            Server = "Test",
            ReportId = "SYNTHREPLAY",
            FightId = 1,
            BardActorId = 1,
            ADps = 0,
            RDps = 0,
            DurationMs = duration,
            Actions = [.. rows],
        };
    }

    private static FflogsReferenceSequence.ActionRow Row(long t, long id, string kind) => new()
    {
        T = t,
        Id = id,
        Name = string.Empty,
        Kind = kind,
        Mapped = true,
        Target = "boss",
    };
}
