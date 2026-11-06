using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// 计划 §4.1 的行级 cast 对账表。这些用例钉的不是"表能写出来"，而是**它能被信任**：
/// 守恒必须逐位相等、证据必须挂在它自己那一行上、同一份输入必须得到同一份字节。
/// </summary>
public sealed class FidelityCastLedgerTests
{
    private static readonly uint Boulder = JobIds.Current.Actions.Boulder;
    private static readonly uint Burst = JobIds.Current.Actions.Burst;
    private static readonly uint Foe = JobIds.Current.Actions.FoeRequiem;
    private static readonly long Boss = JobIds.Current.Actor("castLedger", "boss");
    private static readonly long Self = JobIds.Current.Actor("castLedger", "self");
    private static readonly long Add = JobIds.Current.Actor("castLedger", "add");

    private static List<FidelityCastLedgerRow> Build(
        IReadOnlyList<FidelityStrictMatcher.StrictLogEvent> log,
        IReadOnlyList<FidelityCastEvidence?> logEvidence,
        IReadOnlyList<FidelityStrictMatcher.StrictWorldEvent> world,
        IReadOnlyList<FidelityWorldEvidence?> worldEvidence,
        out FidelityStrictMatcher.StrictMatch match)
    {
        match = FidelityStrictMatcher.Match(log, world);
        return FidelityCastLedger.Build(
            "report", 7, 9, log, logEvidence, world, worldEvidence, match).ToList();
    }

    [Fact]
    public void TheLedgerBalancesOnBothSidesAtEveryOutcome()
    {
        // 一发配上、一发日志独有、一发世界独有。三条边必须各自落在自己的种类里，
        // 且 1 + 1 = 2 与 1 + 1 = 2 两边都成立。
        var log = new[]
        {
            new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: true, Boss, 1_000),
            new FidelityStrictMatcher.StrictLogEvent(Burst, IsGcd: false, Boss, 2_000),
        };
        var world = new[]
        {
            new FidelityStrictMatcher.StrictWorldEvent(Boulder, IsGcd: true, Boss, 1_020),
            new FidelityStrictMatcher.StrictWorldEvent(Foe, IsGcd: false, Boss, 3_000),
        };

        var rows = Build(log, [null, null], world, [null, null], out var match);

        Assert.Equal(1, match.Matched);
        Assert.Single(match.UnmatchedLog);
        Assert.Single(match.UnmatchedWorld);
        Assert.Equal(
            match.Matched + match.UnmatchedLog.Count,
            rows.Count(row => row.Outcome is FidelityCastLedgerOutcome.Matched
                or FidelityCastLedgerOutcome.UnmatchedLog));
        Assert.Equal(
            match.Matched + match.UnmatchedWorld.Count,
            rows.Count(row => row.Outcome is FidelityCastLedgerOutcome.Matched
                or FidelityCastLedgerOutcome.UnmatchedWorld));
        Assert.Equal(3, rows.Count);
    }

    [Fact]
    public void AMatchedRowCarriesBothSidesEvidenceOnItsOwnLine()
    {
        // 证据必须挂在**它自己**那一行：包号/源行号来自日志，请求与排队来自世界。
        // 一旦错位，表还是"守恒"的，但每一行的因果都是错的——这比没有证据更糟。
        var log = new[] { new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: true, Boss, 1_000) };
        // 世界事件的时刻是 **cast 边**（推出去那一刻），不是生效时刻；这一发排了 80 ms 队才落地。
        var world = new[] { new FidelityStrictMatcher.StrictWorldEvent(Boulder, IsGcd: true, Boss, 1_000) };

        var rows = Build(
            log,
            [new FidelityCastEvidence(TargetActorId: 46, PacketId: 624, Line: 21)],
            world,
            [new FidelityWorldEvidence(RecordedAtMs: 1_000, QueuedMs: 80)],
            out _);

        var row = Assert.Single(rows);
        Assert.Equal(FidelityCastLedgerOutcome.Matched, row.Outcome);
        Assert.Equal(624, row.LogPacketId);
        Assert.Equal(21, row.LogLine);
        Assert.Equal(46, row.LogTargetActorId);
        // 三个时刻各就各位：请求 1 000、排队 80、生效 1 080。拿同一个数冒充两个就会读错。
        Assert.Equal(1_000, row.WorldRequestedAtMs);
        Assert.Equal(80, row.WorldQueuedMs);
        Assert.Equal(1_080, row.WorldAcceptedAtMs);
        Assert.Equal(0, row.DeltaMs);
        Assert.Null(row.Reason);
    }

    [Fact]
    public void AnExcludedRowKeepsItsReasonAndStaysOutOfTheDenominator()
    {
        // 排除项必须自带原因。写成"排除但不说为什么"，与把它算进分母一样会让人误判。
        // 排除项**不进** `log`（进分母的是 `log`，排除项单独一档），但它的行必须还在表里。
        var log = new[] { new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: true, Boss, 1_000) };
        var excluded = new[]
        {
            new FidelityStrictMatcher.StrictExclusion(
                new FidelityStrictMatcher.StrictLogEvent(Foe, IsGcd: false, Add, 2_000),
                "lane 'item': the world has no equivalent action"),
        };
        var match = FidelityStrictMatcher.Match(log, [], excluded);
        var rows = FidelityCastLedger.Build(
            "report", 7, 9, log, [null], [], [], match);

        Assert.Equal(1, match.LogTotal);
        Assert.Equal(2, rows.Count);
        var row = Assert.Single(rows, row => row.Outcome == FidelityCastLedgerOutcome.Excluded);
        Assert.Equal("lane 'item': the world has no equivalent action", row.Reason);
        Assert.Equal(2_000, row.LogAtMs);
        Assert.Equal(-1, row.LogIndex);
    }

    [Fact]
    public void TheRowsAreOrderedByEventTimeAndTheOrderIsStable()
    {
        // 三条边交错：世界多出来的那条按**世界接受时刻**插入，其余按日志时刻。
        // 排序不稳定的话，同一份输入两跑会得到不同字节，diff 就没法读。
        var log = new[]
        {
            new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: true, Boss, 1_000),
            new FidelityStrictMatcher.StrictLogEvent(Burst, IsGcd: false, Boss, 3_000),
        };
        var world = new[]
        {
            new FidelityStrictMatcher.StrictWorldEvent(Boulder, IsGcd: true, Boss, 1_000),
            new FidelityStrictMatcher.StrictWorldEvent(Foe, IsGcd: false, Boss, 2_000),
        };

        var first = Build(log, [null, null], world, [null, null], out _);
        var second = Build(log, [null, null], world, [null, null], out _);

        Assert.Equal(
            first.Select(Describe).ToArray(),
            second.Select(Describe).ToArray());
        Assert.Equal(
            [1_000L, 2_000L, 3_000L],
            first.Select(row => row.Outcome == FidelityCastLedgerOutcome.UnmatchedWorld
                ? row.WorldAcceptedAtMs
                : row.LogAtMs).ToArray());

        static string Describe(FidelityCastLedgerRow row) =>
            $"{row.Outcome}/{row.ActionId}/{LedgerTime(row)}";

        static long LedgerTime(FidelityCastLedgerRow row) =>
            row.Outcome == FidelityCastLedgerOutcome.UnmatchedWorld ? row.WorldAcceptedAtMs : row.LogAtMs;
    }

    [Fact]
    public void EvidenceListsThatDoNotLineUpAreRejectedInsteadOfShifted()
    {
        // 证据少一行是**读取端**出了问题，不是"这一条没有证据"。悄悄补 null 会让整张表
        // 从这一行起全部错位，而守恒自检看不出来（行数还是对的）。
        var log = new[] { new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: true, Boss, 1_000) };
        var match = FidelityStrictMatcher.Match(log, []);

        var error = Assert.Throws<ArgumentException>(() => FidelityCastLedger.Build(
            "report", 7, 9, log, [], [], [], match));
        Assert.Contains("1 log events", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AMissingOriginalCastLeavesTheEvidenceEmptyInsteadOfBorrowingAnotherOne()
    {
        // 参考序列的一行在原始事件里找不到同 (动作, 时刻) 的那条时，证据留空——
        // 不能拿"最近的一条同动作施法"顶替，否则包号指向的是别的事件。
        var log = new[]
        {
            new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: true, Boss, 1_000),
            new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: true, Boss, 2_500),
        };

        var rows = Build(log, [null, new FidelityCastEvidence(46, 900, 77)], [], [], out _);

        Assert.Equal(2, rows.Count);
        var withEvidence = Assert.Single(rows, row => row.LogLine != 0);
        Assert.Equal(2_500, withEvidence.LogAtMs);
        Assert.Equal(900, withEvidence.LogPacketId);
        Assert.Single(rows, row => row.LogLine == 0);
    }

    [Fact]
    public void AWorldRejectionIsReportedAsACauseAndNotAsAbsence()
    {
        // §4.1 要求未匹配原因能区分的正是这一条：世界**投递过并被拒**，与"世界压根没投递"
        // 在 cast 计数上完全一样，修法相反。以前两行都写"100 ms 内没有世界执行"。
        var log = new[] { new FidelityStrictMatcher.StrictLogEvent(Burst, IsGcd: false, Boss, 5_000) };
        var attempts = new[]
        {
            new FidelityWorldAttempt(Burst, IsGcd: false, Boss, 5_040, Accepted: false, "动作 16495 当前不就绪"),
        };

        var match = FidelityStrictMatcher.Match(log, []);
        var rows = FidelityCastLedger.Build(
            "report", 7, 9, log, [null], [], [], match, attempts);

        var row = Assert.Single(rows);
        Assert.Equal(FidelityCastLedgerOutcome.UnmatchedLog, row.Outcome);
        Assert.Contains("world rejected", row.Reason!, StringComparison.Ordinal);
        Assert.Contains("动作 16495 当前不就绪", row.Reason!, StringComparison.Ordinal);
    }

    [Fact]
    public void AbsenceOfAnySubmissionIsReportedAsAReplayGap()
    {
        // 反过来：世界根本没投递过要写作**重放缺口**，不能含混成"世界拒绝了"——
        // 那会把一个还没接上的重放排程说成世界的判据问题。
        var log = new[] { new FidelityStrictMatcher.StrictLogEvent(Burst, IsGcd: false, Boss, 5_000) };
        var attempts = new[]
        {
            // 另一个动作：连"投过这个动作"都谈不上。
            new FidelityWorldAttempt(Foe, IsGcd: false, Boss, 5_000, Accepted: true, "accepted"),
        };

        var match = FidelityStrictMatcher.Match(log, []);
        var rows = FidelityCastLedger.Build(
            "report", 7, 9, log, [null], [], [], match, attempts);

        var row = Assert.Single(rows);
        Assert.Contains("never submitted", row.Reason!, StringComparison.Ordinal);
        Assert.DoesNotContain("rejected", row.Reason!, StringComparison.Ordinal);
        Assert.Contains("replay did not schedule it", row.Reason!, StringComparison.Ordinal);
    }

    [Fact]
    public void AnActionSubmittedToAnotherTargetIsReportedAsARoutingMismatchAndNotAsAbsence()
    {
        // 同动作、同毫秒、投到了**别的目标格**：这是路由问题（§4.2 ① 说不能把两个 boss 合并），
        // 与"重放没排进队列"是两回事——前者要改落点，后者要改排程。
        var log = new[] { new FidelityStrictMatcher.StrictLogEvent(Burst, IsGcd: false, Boss, 5_000) };
        var attempts = new[]
        {
            new FidelityWorldAttempt(Burst, IsGcd: false, Add, 5_000, Accepted: true, "accepted"),
        };

        var match = FidelityStrictMatcher.Match(log, []);
        var rows = FidelityCastLedger.Build(
            "report", 7, 9, log, [null], [], [], match, attempts);

        var row = Assert.Single(rows);
        Assert.Contains("instead of", row.Reason!, StringComparison.Ordinal);
        Assert.Contains("targeted object", row.Reason!, StringComparison.Ordinal);
        Assert.Contains($"{Add}", row.Reason!, StringComparison.Ordinal);
        Assert.DoesNotContain("never submitted", row.Reason!, StringComparison.Ordinal);
    }

    [Fact]
    public void AnActionTheReplaySkippedBeforeTheWorldIsReportedAsATableGap()
    {
        // 事实表里有、动作目录里没有：重放在 `!TryResolveAction` 那一支就 `continue` 了，
        // 世界一次都没被问过。`skipped` 的 attempt 目标恒 0，所以判据必须在目标过滤之前，
        // 否则这条缺口会被写成"重放没排进队列"，而它其实是**动作表没接上**。
        var log = new[] { new FidelityStrictMatcher.StrictLogEvent(Burst, IsGcd: false, Boss, 5_000) };
        var attempts = new[]
        {
            new FidelityWorldAttempt(Burst, IsGcd: false, 0, 5_000, Accepted: false, "skipped"),
        };

        var match = FidelityStrictMatcher.Match(log, []);
        var rows = FidelityCastLedger.Build(
            "report", 7, 9, log, [null], [], [], match, attempts);

        var row = Assert.Single(rows);
        Assert.Contains("skipped action", row.Reason!, StringComparison.Ordinal);
        Assert.Contains("no entry in the action catalog", row.Reason!, StringComparison.Ordinal);
        Assert.DoesNotContain("never submitted", row.Reason!, StringComparison.Ordinal);
    }

    [Fact]
    public void ARequeuedRejectionOutsideTheWindowStillExplainsTheOriginalRequest()
    {
        // 重排队的那一次拒绝由本次请求推着世界往前走才发生：`SubmittedAtMs - QueuedMs` 就是日志时刻。
        // 它天然落在 100 ms 窗口之外（重排队最长 500 ms），若按窗口筛就会被误报成
        // "重放没排进队列"。实测来源：m2s `Y2HNPQgvhaxtfTjZ` 162 469 ms 的 7404 被拒两次。
        var log = new[] { new FidelityStrictMatcher.StrictLogEvent(Burst, IsGcd: false, Boss, 5_000) };
        var attempts = new[]
        {
            new FidelityWorldAttempt(Burst, IsGcd: false, Boss, 5_000, Accepted: false, "第一次被拒"),
            new FidelityWorldAttempt(Burst, IsGcd: false, Boss, 5_131, Accepted: false, "动作 16495 当前不就绪",
                131),
        };

        var match = FidelityStrictMatcher.Match(log, []);
        var rows = FidelityCastLedger.Build(
            "report", 7, 9, log, [null], [], [], match, attempts);

        var row = Assert.Single(rows);
        Assert.Contains("world rejected", row.Reason!, StringComparison.Ordinal);
        Assert.Contains("动作 16495 当前不就绪", row.Reason!, StringComparison.Ordinal);
        Assert.DoesNotContain("never submitted", row.Reason!, StringComparison.Ordinal);
        // 被拒的行没有接受时刻（世界没接受），但有**请求时刻**——那才是"这条投递回答的是哪一发"。
        Assert.Equal(5_000, row.WorldRequestedAtMs);
        Assert.Equal(131, row.WorldQueuedMs);
        Assert.Equal(0, row.WorldAcceptedAtMs);
        Assert.Equal(0, row.DeltaMs);
    }

    [Fact]
    public void AnExecutionOutsideTheWindowIsReportedAsTimingAndNotAsAbsence()
    {
        // 世界**打过这一发**、只是在 100 ms 之外。匹配器按窗口判它没配上，但把原因写成
        // "did not schedule it" 是错的：一个只是晚了的重放与一个压根没投递的重放要分开修。
        // 实测 m2s 的 530 条未匹配日志里有 431 条属于这一类（360 条只在 101–200 ms 外）。
        var log = new[] { new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: false, Boss, 5_000) };
        var attempts = new[]
        {
            new FidelityWorldAttempt(Boulder, IsGcd: false, Boss, 5_150, Accepted: true, "accepted"),
        };

        var match = FidelityStrictMatcher.Match(log, []);
        var rows = FidelityCastLedger.Build("report", 7, 9, log, [null], [], [], match, attempts);

        var row = Assert.Single(rows);
        Assert.Contains("world accepted", row.Reason!, StringComparison.Ordinal);
        Assert.Contains("150 ms outside", row.Reason!, StringComparison.Ordinal);
        Assert.DoesNotContain("never submitted", row.Reason!, StringComparison.Ordinal);
    }

    [Fact]
    public void ARejectionFarOutsideTheWindowIsNotBlamedForThisMiss()
    {
        // 远处的一枚拒绝不是这一发没打出去的原因；只有窗口内的拒绝才配当解释。
        var log = new[] { new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: false, Boss, 5_000) };
        var attempts = new[]
        {
            new FidelityWorldAttempt(Boulder, IsGcd: false, Boss, 9_000, Accepted: false, "动作 7409 当前不就绪"),
        };

        var match = FidelityStrictMatcher.Match(log, []);
        var rows = FidelityCastLedger.Build("report", 7, 9, log, [null], [], [], match, attempts);

        var row = Assert.Single(rows);
        Assert.Contains("never submitted", row.Reason!, StringComparison.Ordinal);
        Assert.DoesNotContain("rejected", row.Reason!, StringComparison.Ordinal);
    }

    [Fact]
    public void AnExecutionQueuedPastTheWindowStillCountsAsTheSameCast()
    {
        // 排队等待是**落地延迟**，不是"打晚了"。日志 5 000 ms 按下、世界差 150 ms 冷却，
        // 于是排队到 5 150 ms 才生效——它仍然是同一发，配对落在 cast 边。
        //
        // 这条口径来自计划 §4.2 ③："cast 边确认合法并冻结快照，延迟落地效果用因果队列"。
        // 拿生效时刻去比窗口，会把每一次排队都算成漏打一发外加多发一发：m2s 实测 787 条。
        var log = new[] { new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: false, Boss, 5_000) };
        var attempts = new[]
        {
            new FidelityWorldAttempt(
                Boulder, IsGcd: false, Boss, 5_150, Accepted: true, "accepted", QueuedMs: 150),
        };

        var match = FidelityStrictMatcher.Match(log, []);
        var rows = FidelityCastLedger.Build("report", 7, 9, log, [null], [], [], match, attempts);

        // 世界事件本身由 runner 用 `SubmittedAtMs - QueuedMs` 构造；这里直接验证对账表把
        // 一发"排了队但没迟到"的执行记成 Matched，并且三个时刻分得清。
        var world = new[] { new FidelityStrictMatcher.StrictWorldEvent(Boulder, IsGcd: false, Boss, 5_000) };
        var matched = FidelityStrictMatcher.Match(log, world);
        var matchedRows = FidelityCastLedger.Build(
            "report", 7, 9, log, [null], world, [new FidelityWorldEvidence(5_000, 150)], matched, attempts);

        var row = Assert.Single(matchedRows);
        Assert.Equal(FidelityCastLedgerOutcome.Matched, row.Outcome);
        Assert.Equal(5_000, row.WorldRequestedAtMs);
        Assert.Equal(150, row.WorldQueuedMs);
        Assert.Equal(5_150, row.WorldAcceptedAtMs);
        Assert.Equal(0, row.DeltaMs);

        // 而只拿生效时刻当世界事件（旧口径）就会掉进 UnmatchedLog —— 这正是被修掉的那件事。
        Assert.Equal(FidelityCastLedgerOutcome.UnmatchedLog, Assert.Single(rows).Outcome);
    }

    [Fact]
    public void AWorldExecutionWhoseCastEdgeIsOutsideTheWindowIsStillReportedAsLate()
    {
        // 队排不下（超过 QueueWindowMs）时世界直接拒，不排队。那种情况下确实"没打"，不是"晚到"。
        // 反过来，如果 cast 边本来就晚（世界推时钟推多了），仍要如实记成迟到——上一条不是万能免罪符。
        var log = new[] { new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: false, Boss, 5_000) };
        // cast 边（5 300 − 100 = 5 200）本身就晚了 200 ms，排队只占其中 100。
        var attempts = new[]
        {
            new FidelityWorldAttempt(
                Boulder, IsGcd: false, Boss, 5_300, Accepted: true, "accepted", QueuedMs: 100),
        };

        var match = FidelityStrictMatcher.Match(log, []);
        var rows = FidelityCastLedger.Build("report", 7, 9, log, [null], [], [], match, attempts);

        var row = Assert.Single(rows);
        Assert.Equal(FidelityCastLedgerOutcome.UnmatchedLog, row.Outcome);
        Assert.Equal(5_200, row.WorldRequestedAtMs);
        Assert.Equal(100, row.WorldQueuedMs);
        Assert.Equal(300, row.DeltaMs);
        Assert.Contains("outside the", row.Reason!, StringComparison.Ordinal);
    }

    [Fact]
    public void ALogEventTheReplayNeverSubmittedKeepsEveryWorldMomentAtZero()
    {
        // 反过来：世界压根没投递时，这三个字段必须留 0，不能被"最近的一条别的执行"填上——
        // 否则"没打"会被读成"打晚了"。6 条 never-submitted 行依赖这一点。
        var log = new[] { new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: false, Boss, 5_000) };
        var attempts = new[]
        {
            new FidelityWorldAttempt(
                Boulder, IsGcd: false, Boss, 9_000, Accepted: true, "accepted", QueuedMs: 40),
        };

        var match = FidelityStrictMatcher.Match(log, []);
        var rows = FidelityCastLedger.Build("report", 7, 9, log, [null], [], [], match, attempts);

        var row = Assert.Single(rows);
        Assert.Equal(FidelityCastLedgerOutcome.UnmatchedLog, row.Outcome);
        Assert.Equal(0, row.WorldAcceptedAtMs);
        Assert.Equal(0, row.WorldQueuedMs);
        Assert.Equal(0, row.DeltaMs);
    }
}
