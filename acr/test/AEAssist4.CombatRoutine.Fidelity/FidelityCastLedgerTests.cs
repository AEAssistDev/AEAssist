using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// 行级 cast 对账表：守恒逐位相等、证据挂在自己那一行、同一输入得到同一份字节。
/// </summary>
public sealed class FidelityCastLedgerTests
{
    private static readonly uint Boulder = JobIds.Current.Actions.Boulder;
    private static readonly uint Burst = JobIds.Current.Actions.Burst;
    private static readonly uint Foe = JobIds.Current.Actions.FoeRequiem;
    private static readonly long Boss = JobIds.Current.Actor("castLedger", "boss");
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
        // 一发配上、一发日志独有、一发世界独有：三条边各自落在自己的种类里，两侧各 1+1。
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
        // 证据必须挂在它自己那一行：包号/源行号来自日志，请求与排队来自世界；错位时表仍守恒，但每行因果都错。
        var log = new[] { new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: true, Boss, 1_000) };
        // 世界事件的时刻是 cast 边（推出去那一刻），不是生效时刻；这一发排了 80 ms 队才落地。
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
        // 排除项必须自带原因；它不进 `log`（分母）但与其它行同在表里。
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
        // 三条边交错：世界多出来的那条按世界接受时刻插入，其余按日志时刻；排序不稳定 diff 就没法读。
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
        // 证据少一行是读取端出了问题。悄悄补 null 会让整张表从这一行起全部错位，而守恒自检看不出来。
        var log = new[] { new FidelityStrictMatcher.StrictLogEvent(Boulder, IsGcd: true, Boss, 1_000) };
        var match = FidelityStrictMatcher.Match(log, []);

        var error = Assert.Throws<ArgumentException>(() => FidelityCastLedger.Build(
            "report", 7, 9, log, [], [], [], match));
        Assert.Contains("1 log events", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AMissingOriginalCastLeavesTheEvidenceEmptyInsteadOfBorrowingAnotherOne()
    {
        // 参考序列的一行在原始事件里找不到同 (动作, 时刻) 时证据留空，不能拿「最近的一条同动作施法」顶替。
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
        // 世界投递过并被拒 vs 压根没投递：cast 计数一样，修法相反，两行必须能分开读。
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
        // 反过来：世界根本没投递过要写成重放缺口，不能含混成「世界拒绝了」。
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
        // 同动作、同毫秒、投到别的目标格：路由问题（要改落点），与「重放没排进队列」（要改排程）是两回事。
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
        // 事实表里有、动作目录里没有：重放直接 `continue`，世界一次没被问过。
        // `skipped` 的 attempt 目标恒 0，所以判据必须在目标过滤之前，否则会被误写成「重放没排进队列」。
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
        // 重排队的那次拒绝由这次请求推着世界前进才发生，`SubmittedAtMs - QueuedMs` 即日志时刻。
        // 它天然落在窗口外（重排队最长 500 ms），按窗口筛会误报成「重放没排进队列」。
        // 来源：m2s `Y2HNPQgvhaxtfTjZ` 162469 ms 的 7404 被拒两次。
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
        // 被拒的行没有接受时刻（世界没接受），但有请求时刻——那才是"这条投递回答的是哪一发"。
        Assert.Equal(5_000, row.WorldRequestedAtMs);
        Assert.Equal(131, row.WorldQueuedMs);
        Assert.Equal(0, row.WorldAcceptedAtMs);
        Assert.Equal(0, row.DeltaMs);
    }

    [Fact]
    public void AnExecutionOutsideTheWindowIsReportedAsTimingAndNotAsAbsence()
    {
        // 世界打过这一发、只在 100 ms 外：匹配器判它没配上，但原因不能写成「did not schedule it」。
        // 晚了的重放与压根没投递的重放要分开修；m2s 的 530 条未匹配日志里 431 条属此类。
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
        // 排队等待是落地延迟，不是打晚了：日志 5 000 按下、世界差 150 ms 冷却 → 5 150 生效，仍是同一发。
        // cast 边确认合法并锁快照、效果走因果队列；拿生效时刻比窗口会把每次排队算成漏一发又多一发。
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
        // 队排不下（超 QueueWindowMs）时世界直接拒，那种情况是真「没打」。cast 边本身晚仍要如实记迟到。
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
        // 世界压根没投递时三个字段必须留 0，不能被「最近的一条别的执行」填上，否则「没打」会读成「打晚了」。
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

    [Fact]
    public void ExplicitFidelityProfileDrivesDiagnosticOnlyBuffsAndExcludedReasonWithoutMutatingStaticDefault()
    {
        // 非诗人职业可以显式传入独立的 FidelityProfile，不依赖也不改写全局 FidelityMeasurement.Profile。
        const uint CustomDiagnosticBuff = 3_866u;
        const uint CustomExcludedAction = 2_890u;
        var customProfile = new FidelityProfile(
            dotStatuses: [],
            autoAttackActionIds: [7u],
            certifiedBuffStatuses: [CustomDiagnosticBuff],
            deliberatelyExcludedActionIds: [CustomExcludedAction],
            diagnosticOnlyBuffStatuses: [CustomDiagnosticBuff],
            excludedActionsReference: "MachinistActions.Excluded",
            castLedgerSchema: FidelityCastLedger.SchemaFor("mch"));

        Assert.Equal("mch-fidelity-cast-ledger-v1", customProfile.CastLedgerSchema);
        Assert.True(customProfile.IsDiagnosticOnlyBuff(CustomDiagnosticBuff));
        Assert.False(customProfile.IsDiagnosticOnlyBuff(2_216u));

        // 显式 profile 驱动 MatchAnchoredBuffIntervals 的 Semantic 归类（只认该 profile 声明的状态）。
        var anchored = FidelityMeasurement.MatchAnchoredBuffIntervals(
            log: [],
            world: [new FidelityBuffInterval(CustomDiagnosticBuff, 1_000, 11_000)],
            profile: customProfile);
        Assert.Equal(1, anchored.Extra);
        Assert.Equal(1, anchored.Semantic);

        // 显式 profile 驱动 FidelityCastLedger 的刻意排除文案与 ActorId。
        var log = new[] { new FidelityStrictMatcher.StrictLogEvent(CustomExcludedAction, IsGcd: false, Boss, 5_000) };
        var attempts = new[]
        {
            new FidelityWorldAttempt(CustomExcludedAction, IsGcd: false, 0, 5_000, Accepted: false, "skipped"),
        };
        var match = FidelityStrictMatcher.Match(log, []);
        var rows = FidelityCastLedger.Build(
            "report", 7, 42, log, [null], [], [], match, attempts, customProfile);
        var row = Assert.Single(rows);
        Assert.Equal(42, row.ActorId);
        Assert.Equal(42, row.BardActorId);
        Assert.Contains("MachinistActions.Excluded", row.Reason!, StringComparison.Ordinal);
        Assert.DoesNotContain("BardActions", row.Reason!, StringComparison.Ordinal);
    }
}
