using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// <see cref="DirectWorldReplay"/> 的排队重试语义。
///
/// <para>
/// 这些断言钉的是一条**能吃掉 8 个百分点召回**的规则：oGCD 打不出去时该等什么。
/// 重放器原来对两条 lane 用同一个等待量 <c>max(剩余 GCD, 自己的复唱)</c>，于是每一个
/// 编织动作都在等 GCD 归零——可它本来就是插在 GCD 中间打的。症状不是"打不出去"，
/// 而是"打出去了但晚了半秒"，所以日志侧看起来只是"没在 100 ms 内对上"。
/// </para>
/// </summary>
public sealed class DirectWorldReplayTests
{
    /// <summary>
    /// **oGCD 的排队等待不看 GCD 剩余。** 踩在 GCD 中间记录的一发 oGCD 必须当场打出去；
    /// 若把它按 GCD 剩余去等，那一步会越过 500 ms 的等待上限，于是整发被放弃。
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
        // 它是在**动画锁结束**时打出去的（约 1 600），不是被推到下一个 GCD 起点（3 500）。
        Assert.InRange(ogcd.SubmittedAtMs, 1_600, 2_000);
    }

    /// <summary>
    /// **GCD 仍然要等 GCD 转好。** 这是上一条的反面：放宽 oGCD 之后不能把 GCD 也一起放宽，
    /// 否则"提前报出来的 GCD"会被当作合法，召回涨在错误的来源上。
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
    /// **动画锁仍然挡住 oGCD。** 放宽的是"等 GCD"，不是"无视动画锁"——
    /// 把两者混为一谈会让重放允许真机做不到的连打。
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
    /// **对齐的收敛判据比序号集合，不比数量。** `AlignProcScript` 改的是鹰眼序号（位置），
    /// 而集合大小常常不变——`HawksEyeLookbackGcds = 12` 的回看窗口会把计数补回同一个数。
    /// 比数量时函数在**最常见的情况下**直接返回对齐前那份脚本，于是对齐静默不生效：
    /// 实测 m1s 只差 1 发 `cast`（7 348 → 7 349）与 1 条 `3861` 区间（307 → 308），
    /// 没有任何东西会红。这条钉的正是那个"数量相同但序号不同"的形状。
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
    /// **只被动画锁挡住的 DoT 施法会被重试，别的动作不会。** `wait` 的两个加数（剩余 GCD、自己的复唱）
    /// 都不含动画锁：当前一条动作的锁还没还完、而 GCD 与复唱都读 0 时，`wait` 算出来是 0，于是
    /// `wait is > 0 and <= 500` 不成立——这一发**一次重试都没有**就被记成"当前不就绪"。
    ///
    /// <para>
    /// 对 DoT 施法这一条代价特别大：`3560`（Iron Jaws）的两条 DoT 是 `RefreshOnly`，丢一发就等于
    /// 那两条到期后再也续不上。实测（lindwurm，20 份 parse）boss=24 的 `107 915` 一次
    /// （`lock=197`、`gcd=0`、`cd=0`）直接让 DoT 在 `110 519` 到期后整场消失，此后 6 发 Iron Jaws
    /// 全部空转；修好之后 lindwurm 的 `dot-windows-main-target` 从 92.9 涨到 100.0 %。
    /// </para>
    ///
    /// <para>
    /// 反面同时钉住：非 DoT 的 GCD 在这种形状下**仍然不重试**。把 GCD 一律纳入动画锁会让三场 cast
    /// 掉到 93.8 / 95.1 / 89.4 %（重排队推着世界时钟走，后面每一条都跟着晚）。
    /// </para>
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
