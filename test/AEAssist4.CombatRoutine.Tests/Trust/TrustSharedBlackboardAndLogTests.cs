using System.Diagnostics;
using System.Numerics;
using System.Text;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Tests.Framework;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.Services;
using AEAssist4.Trust.EncounterSdk;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// 全宿主 Run 级共享黑板（Trust ↔ 时间轴感知/职业脚本）与 <c>combat-log-v1</c> <c>cat="trust"</c> 结构化日志端到端回归测试。
/// </summary>
[Collection(CombatLogCollection.Name)]
public sealed class TrustSharedBlackboardAndLogTests : IDisposable
{
    private static readonly IReadOnlySet<string> EmptySet = new HashSet<string>(StringComparer.Ordinal);
    private readonly string _tempDir;

    public TrustSharedBlackboardAndLogTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "ae4-trust-bb-log-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        CombatLog.ClearCurrent();
    }

    public void Dispose()
    {
        CombatLog.ClearCurrent();
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [Fact]
    public void SharedRunBlackboardSharesUcobNeurolinkAndQuoteAcrossPhasesZeroAllocAndResetsOnNextRun()
    {
        var runBlackboard = new RunBlackboardService();
        runBlackboard.SyncRun(1);
        Assert.Equal(1L, runBlackboard.RunGeneration);

        // Trust 侧 EncounterBlackboard 绑定宿主 RunBlackboardService。
        var trustBb = new EncounterBlackboard();
        trustBb.AttachSharedBlackboard(runBlackboard.Blackboard);

        // P1 写入 3 个 UCOB 拘束器地标、ucob_quote 台词序列、掩码与标量。
        Assert.True(trustBb.RecordSpatial("neurolink", 0x1001UL, 2008819u, new Vector2(0f, -8f), 0f, "p1_twintania", 42.5f, flags: 1u, exposeToRadar: true, radarLabel: "NL-N"));
        Assert.True(trustBb.RecordSpatial("neurolink", 0x1002UL, 2008819u, new Vector2(8f, 4f), 0f, "p1_twintania", 65.0f, flags: 1u, exposeToRadar: true, radarLabel: "NL-SE"));
        Assert.True(trustBb.RecordSpatial("neurolink", 0x1003UL, 2008819u, new Vector2(-8f, 4f), 0f, "p1_twintania", 90.0f, flags: 1u, exposeToRadar: true, radarLabel: "NL-SW"));

        Assert.True(trustBb.PushSequenceByte("ucob_quote", 1));
        Assert.True(trustBb.PushSequenceByte("ucob_quote", 3));
        Assert.True(trustBb.PushSequenceByte("ucob_quote", 2));
        Assert.True(trustBb.PushSequenceByte(0, 0xA1));
        Assert.True(trustBb.SetBitMask("ucob_fire_tether", PartyBitMask.FromSlot(1).With(4)));
        Assert.True(trustBb.SetInt64("ucob_trio_index", 5));
        Assert.True(trustBb.SetFloat("ucob_dive_angle", 1.25f));
        Assert.True(trustBb.SetVector2("ucob_bahamut_pos", new Vector2(0f, -20f)));
        Assert.True(trustBb.SetEntityId("ucob_nael_id", 0x4000_0007UL));

        // 模拟转阶段（P1 -> P3 -> P4 -> P5），同 runGeneration 同步绝不清空黑板。
        Assert.False(runBlackboard.SyncRun(1));

        using var sensorHost = EncounterSensorHost.CreateWithInitializer(
            static () => new DummyEncounterScript(),
            schedule: null,
            blackboard: runBlackboard.Blackboard);
        using var jobHost = TimelineScriptHost.CreateWithInitializer(
            static () => new DummyJobScript(),
            schedule: null,
            EmptySet,
            EmptySet,
            EmptySet,
            blackboard: runBlackboard.ReadView);

        var p5State = new TimelinePhaseState("p5_golden", 12_000, 4);
        var frame = default(CombatFrame);
        sensorHost.BeginFrame(in frame, p5State);
        jobHost.BeginFrame(in frame, p5State);

        try
        {
            // ITimelineEncounterContext.Blackboard 读到与 Trust 完全一致的真值，并可双向写入变量/标志。
            var encBb = sensorHost.Context.Blackboard;
            Assert.NotNull(encBb);
            Assert.Equal(3, encBb!.GetSpatialCount());

            SharedSpatialMarkerBuffer8 encMarkers = default;
            var encMarkerSpan = ((Span<SharedSpatialMarker>)encMarkers)[..8];
            var encCount = encBb.GetSpatialsByTag("neurolink", encMarkerSpan);
            Assert.Equal(3, encCount);
            encBb.SortClockwiseAround(Vector2.Zero, new Vector2(0f, -1f), encMarkerSpan[..encCount]);
            Assert.Equal(0x1001UL, encMarkerSpan[0].EntityId);
            Assert.Equal(0x1002UL, encMarkerSpan[1].EntityId);
            Assert.Equal(0x1003UL, encMarkerSpan[2].EntityId);

            Span<byte> quoteBuf = stackalloc byte[8];
            Assert.Equal(3, encBb.GetSequence("ucob_quote", quoteBuf));
            Assert.Equal((byte)1, quoteBuf[0]);
            Assert.Equal((byte)3, quoteBuf[1]);
            Assert.Equal((byte)2, quoteBuf[2]);

            Assert.True(encBb.SetVariable("ucob_route", "clockwise", "enc"));
            Assert.True(encBb.SetFlag("ucob_exaflares_seen", true, "enc"));

            // ITimelineJobContext.Blackboard 读到同一真值，且稳态热路径严格 0 B 堆分配。
            var jobBb = jobHost.Context.Blackboard;
            Assert.NotNull(jobBb);
            Assert.Equal("clockwise", jobBb!.GetVariable("ucob_route"));
            Assert.True(jobBb.GetFlag("ucob_exaflares_seen"));
            Assert.Equal(5L, jobBb.GetInt("ucob_trio_index"));
            Assert.Equal(1.25f, jobBb.GetFloat("ucob_dive_angle"));
            Assert.Equal(new Vector2(0f, -20f), jobBb.GetVec2("ucob_bahamut_pos"));
            Assert.Equal(0x4000_0007UL, jobBb.GetEntityId("ucob_nael_id"));
            Assert.Equal(PartyBitMask.FromSlot(1).With(4).Bits, jobBb.GetMask("ucob_fire_tether").Bits);

            // 预热后断言稳态只读热路径 0 B 托管堆分配。
            var tagHash = SharedEncounterBlackboard.Fnv1a64("neurolink");
            var quoteHash = SharedEncounterBlackboard.Fnv1a64("ucob_quote");
            var trioHash = SharedEncounterBlackboard.Fnv1a64("ucob_trio_index");
            var maskHash = SharedEncounterBlackboard.Fnv1a64("ucob_fire_tether");
            ReadHotPath(jobBb, tagHash, quoteHash, trioHash, maskHash);

            var beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 64; i++)
                ReadHotPath(jobBb, tagHash, quoteHash, trioHash, maskHash);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
            Assert.Equal(0L, allocated);
        }
        finally
        {
            jobHost.EndFrame();
            sensorHost.EndFrame();
        }

        // 切下一把（RunGeneration 1 -> 2）干净清空全部共享状态。
        Assert.True(runBlackboard.SyncRun(2));
        Assert.Equal(2L, runBlackboard.RunGeneration);
        Assert.Equal(0, trustBb.SpatialCount);
        Assert.Equal(0, trustBb.GetSequenceLength("ucob_quote"));
        Assert.Equal(0, trustBb.GetSequenceLength(0));
        Assert.Equal(PartyBitMask.Empty, trustBb.GetBitMask("ucob_fire_tether"));
        Assert.Equal(0L, trustBb.GetInt64("ucob_trio_index"));
        Assert.False(runBlackboard.ReadView.TryGetVariable("ucob_route", out _));
        Assert.False(runBlackboard.ReadView.TryGetFlag("ucob_exaflares_seen", out _));
    }

    [Fact]
    public void EncounterSensorHostMirrorsVariablesFlagsAndIntsToSharedBlackboard()
    {
        using var dir = new TemporaryDirectory();
        var encDir = Path.Combine(dir.Path, "Timelines", "encounters", "default");
        var scriptsDir = Path.Combine(encDir, "scripts");
        Directory.CreateDirectory(scriptsDir);

        File.WriteAllText(Path.Combine(scriptsDir, "MirrorSensor.cs"), """
            using AEAssist4.CombatRoutine.Contracts;

            namespace MirrorSensorTests;

            public sealed class MirrorSensor : ITimelineEncounterScript
            {
                public void Configure(ITimelineEncounterPlan plan)
                {
                    plan.Phases("p1");
                    plan.DeclareVariable("pattern", "none", "in_out", "out_in");
                    plan.DeclareFlag("saw_cast", false);
                    plan.DeclareInt("wave", 0);
                    plan.OnCombatEvent("p1", CombatEventKind.ActionEffect, actionId: 35001u).Observe(OnEffect);
                }

                private static void OnEffect(in CombatFrame frame, ITimelineEncounterContext context)
                {
                    context.SetVariable("pattern", "in_out");
                    context.SetFlag("saw_cast", true);
                    context.SetInt("wave", 3);
                }
            }
            """);

        var encPath = Path.Combine(encDir, "mirror.encounter.json");
        File.WriteAllText(encPath, """
            {
              "schemaVersion": 4,
              "id": "mirror",
              "scripts": [ "scripts/MirrorSensor.cs" ],
              "schedule": {
                "lengthMs": 60000,
                "phaseGraph": {
                  "initialPhaseId": "p1",
                  "phases": [ { "id": "p1" } ]
                }
              }
            }
            """);

        var sessionKey = PackageSessionKey.Create("bard");
        var loaded = new EncounterTimelineLoader().Load(
            encPath,
            sessionKey,
            EmptySet,
            EmptySet,
            EmptySet,
            EmptySet,
            EmptySet);
        Assert.Equal(EncounterTimelineLoadOutcome.Loaded, loaded.Outcome);
        Assert.NotNull(loaded.Publication);

        var runBlackboard = new RunBlackboardService();
        using var compiled = loaded.CompiledEncounterScript!;
        using var sensorHost = new EncounterSensorHost(
            compiled,
            loaded.Publication!.EncounterPlan,
            loaded.Publication.Schedule,
            blackboard: runBlackboard.Blackboard);

        var interpreter = new TimelineInterpreter();
        Assert.Equal(TimelineRejectionReason.None, interpreter.Publish(loaded.Publication, sessionKey));

        var harness = new HeadlessCombatHarness
        {
            NowMs = 1000,
            Encounter = new EncounterSnapshot(true, 0, null, 1, 1, DutyState.InProgress, 1, false, true, false, 100),
        };
        Assert.True(harness.Publish(f => interpreter.Tick(in f, facts: null, scriptHost: null, encounterSensorHost: sensorHost)));

        harness.Events.Add(new CombatEvent(CombatEventKind.ActionEffect, 10, 35001u, 1200, 1, 1));
        harness.NowMs = 1200;
        harness.Encounter = new EncounterSnapshot(true, 200, null, 1, 1, DutyState.InProgress, 1, false, true, false, 100);
        Assert.True(harness.Publish(f => interpreter.Tick(in f, facts: null, scriptHost: null, encounterSensorHost: sensorHost)));

        Assert.Equal("in_out", runBlackboard.ReadView.GetVariable("pattern"));
        Assert.True(runBlackboard.ReadView.GetFlag("saw_cast"));
        Assert.Equal(3L, runBlackboard.ReadView.GetInt("wave"));
    }

    [Fact]
    public void DetachedEncounterBlackboardRemainsFullyIndependent()
    {
        var localBb = new EncounterBlackboard();
        Assert.Null(localBb.SharedBlackboard);

        Assert.True(localBb.RecordSpatial("neurolink", 0x99UL, 100u, new Vector2(1f, 2f), 0f, "p1", 10f));
        Assert.True(localBb.PushSequenceByte("ucob_quote", 7));
        Assert.True(localBb.SetBitMask("mask", PartyBitMask.FromSlot(2)));

        Span<byte> seq = stackalloc byte[4];
        Assert.Equal(1, localBb.GetSequence("ucob_quote", seq));
        Assert.Equal((byte)7, seq[0]);
        Assert.Equal(1, localBb.SpatialCount);

        localBb.ResetRun();
        Assert.Equal(0, localBb.SpatialCount);
        Assert.Equal(0, localBb.GetSequenceLength("ucob_quote"));
        Assert.Equal(PartyBitMask.Empty, localBb.GetBitMask("mask"));
    }

    [Fact]
    public void CombatLogWritesTrustCategoryAndAnalyzerDiagnosesFocusTrustAndHtml()
    {
        // 非活跃状态下调用 Trust 辅助方法严格零堆分配。
        CombatLog.ClearCurrent();
        CombatLog.TrustHitUnplanned(99001u, "Twister", 0x4000UL, 7922u, 999999L, "missed_twister");
        var beforeInactive = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 64; i++)
        {
            CombatLog.TrustLoad("trust-pack-ultimate", 733u, ok: true, elapsedMs: 12.5);
            CombatLog.TrustBlackboardWrite("spatial", "neurolink", "(0,-8)@p1", 0x1001UL, 1L);
            CombatLog.TrustHitUnplanned(99001u, "Twister", 0x4000UL, 7922u, 999999L, "missed_twister");
        }
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - beforeInactive);

        var clock = new FakeClock(10_000);
        using var session = new CombatLogSession(_tempDir, "4.0.0-test", clock);
        CombatLog.SetCurrent(session);

        var startInfo = new CombatLogStartInfo(
            TerritoryId: 733,
            ContentId: 280,
            DutyName: "The Unending Coil of Bahamut (Ultimate)",
            JobId: "Bard",
            JobCode: "BRD",
            RotationKey: "bard-ai",
            RotationName: "BardAI",
            RuntimeSessionId: 101,
            Trigger: CombatStartTrigger.InCombat,
            EncounterTimeline: "ucob.encounter.json",
            JobTimeline: "ucob.brd.job.json",
            VerboseLog: true,
            CoreVersion: "4.0.0-test",
            StartedAtMonoMs: 10_000,
            CombatElapsedMs: 0,
            CountdownRemainingMs: null,
            FrameSeq: 1,
            PhaseId: "p1_twintania",
            PhaseElapsedMs: 0);

        session.BeginFight(in startInfo);
        var logPath = session.ActiveFilePath!;

        var runBlackboard = new RunBlackboardService();
        runBlackboard.SyncRun(1);
        var trustBb = new EncounterBlackboard();
        trustBb.AttachSharedBlackboard(runBlackboard.Blackboard);

        CombatLog.TrustLoad("trust-pack-ultimate", 733u, ok: true, elapsedMs: 14.2, kind: "encounter");
        CombatLog.TrustCompile("UcobEncounterModule", ok: true, elapsedMs: 38.6, diagnosticCount: 0);
        CombatLog.TrustFlowNode("node_p1_pull", "Boss", "entered", nextNodeId: "node_p2_nael");

        // 通过共享黑板写入自动落盘 trust.bb.write 与 enc.bb.write。
        trustBb.RecordSpatial("neurolink", 0x1001UL, 2008819u, new Vector2(0f, -8f), 0f, "p1_twintania", 42f, exposeToRadar: true, radarLabel: "NL-1");
        trustBb.PushSequenceByte("ucob_quote", 2);
        runBlackboard.Blackboard.SetVariable("ucob_route", "cw", "enc");

        clock.Advance(45_000);
        session.UpdateContext(55_000, 45_000, null, 2700, "p2_nael", 1_000, inCombat: true);
        CombatLog.TrustPhase("p1_twintania", "p2_nael", trigger: "boss_spawn", phaseElapsedMs: 0);
        CombatLog.TrustFlowNode("node_p2_nael", "Boss", "entered");
        CombatLog.TrustSlotAssign("nael_thunder", 2, "NE", 0xFFUL, "priority_order");
        CombatLog.TrustSlotRebind("nael_thunder", 2, 5, "partner_dead", "SE");
        CombatLog.TrustMovePlan("dodge", 6.5f, -4.2f, 8.1f, urgency: 0.9, reason: "iron_chariot");
        CombatLog.TrustSprintPlan("schedule", 18.5f, 2.4, hasSprintReady: true, reason: "long_run_to_neurolink");
        CombatLog.TrustGuardFallback("sync_budget_exceeded", elapsedMs: 0.24, budgetMs: 0.15, consecutiveBreaches: 2, fallbackLevel: "L0");

        // 写入 3 次未规划受击（2 个不同 actionId）。
        CombatLog.TrustHitUnplanned(9908u, "Twister", 0x4000_0001UL, 7922u, 999999L, "twister_bait_overlap", 1.5f, -7.2f);
        CombatLog.TrustHitUnplanned(9908u, "Twister", 0x4000_0001UL, 7922u, 999999L, "twister_bait_overlap", 2.0f, -6.8f);
        CombatLog.TrustHitUnplanned(9924u, "Lunar Dynamo", 0x4000_0002UL, 7923u, 185000L, "donut_inner_radius", 12.1f, 3.4f);

        clock.Advance(5_000);
        session.EndFight(CombatEndReason.Wipe);

        var lines = File.ReadAllLines(logPath, Encoding.UTF8);
        Assert.Contains(lines, static l => l.Contains("\"cat\":\"trust\"", StringComparison.Ordinal) && l.Contains("\"ev\":\"trust.bb.write\"", StringComparison.Ordinal));
        Assert.Contains(lines, static l => l.Contains("\"cat\":\"enc\"", StringComparison.Ordinal) && l.Contains("\"ev\":\"enc.bb.write\"", StringComparison.Ordinal));
        Assert.Contains(lines, static l => l.Contains("\"ev\":\"trust.hit.unplanned\"", StringComparison.Ordinal));

        using var endDoc = JsonDocument.Parse(lines[^1]);
        var trustCount = endDoc.RootElement.GetProperty("d").GetProperty("countsByCategory").GetProperty("trust").GetInt32();
        Assert.True(trustCount >= 13, $"Expected >= 13 trust events in countsByCategory, got {trustCount}");

        // 实跑 node tools/combat-log-analyzer.mjs diagnose <file> --focus trust --json。
        var repoRoot = FindRepoRoot();
        var analyzerPath = Path.Combine(repoRoot, "tools", "combat-log-analyzer.mjs");
        Assert.True(File.Exists(analyzerPath), $"Analyzer not found at {analyzerPath}");

        var diagJson = RunNodeAnalyzer(analyzerPath, ["diagnose", logPath, "--focus", "trust", "--json"]);
        using var diagDoc = JsonDocument.Parse(diagJson);
        var root = diagDoc.RootElement;
        Assert.Equal("trust", root.GetProperty("focus").GetString());
        Assert.Equal("issues", root.GetProperty("status").GetString());

        var trustObj = root.GetProperty("trust");
        Assert.Equal(1, trustObj.GetProperty("loads").GetProperty("count").GetInt32());
        Assert.Equal(1, trustObj.GetProperty("compiles").GetProperty("count").GetInt32());
        Assert.Equal(2, trustObj.GetProperty("flowNodes").GetProperty("count").GetInt32());
        Assert.Equal("node_p2_nael", trustObj.GetProperty("flowNodes").GetProperty("lastNodeId").GetString());
        Assert.True(trustObj.GetProperty("blackboard").GetProperty("writeCount").GetInt32() >= 2);
        Assert.Equal(1, trustObj.GetProperty("slots").GetProperty("rebindCount").GetInt32());
        Assert.Equal(1, trustObj.GetProperty("guardFallbacks").GetProperty("count").GetInt32());

        var unplanned = trustObj.GetProperty("unplannedHits");
        Assert.Equal(3, unplanned.GetProperty("total").GetInt32());
        Assert.Equal(2, unplanned.GetProperty("distinctActions").GetInt32());
        var byAction = unplanned.GetProperty("byAction");
        Assert.Equal(9908, byAction[0].GetProperty("actionId").GetInt32());
        Assert.Equal(2, byAction[0].GetProperty("count").GetInt32());
        Assert.Contains("9908", byAction[0].GetProperty("suggestion").GetString() ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(9924, byAction[1].GetProperty("actionId").GetInt32());
        Assert.Equal(1, byAction[1].GetProperty("count").GetInt32());

        var findingIds = root.GetProperty("findings").EnumerateArray()
            .Select(static f => f.GetProperty("id").GetString())
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("trust_hit_unplanned", findingIds);
        Assert.Contains("trust_guard_fallback", findingIds);
        Assert.Contains("trust_slot_rebind", findingIds);
        Assert.Contains("trust_summary", findingIds);

        // 同步验证 HTML 报告输出 Trust 决策摘要与未规划受击表。
        var htmlPath = Path.Combine(_tempDir, "trust-report.html");
        RunNodeAnalyzer(analyzerPath, ["html", logPath, "--out", htmlPath]);
        var html = File.ReadAllText(htmlPath, Encoding.UTF8);
        Assert.Contains("Trust Decision Summary", html, StringComparison.Ordinal);
        Assert.Contains("trust.hit.unplanned", html, StringComparison.Ordinal);
        Assert.Contains("Lunar Dynamo", html, StringComparison.Ordinal);
    }

    private static void ReadHotPath(IRunBlackboardRead bb, ulong tagHash, ulong quoteHash, ulong trioHash, ulong maskHash)
    {
        SharedSpatialMarkerBuffer8 markers = default;
        var span = ((Span<SharedSpatialMarker>)markers)[..8];
        var count = bb.GetSpatialsByTag(tagHash, span);
        if (count > 1)
            bb.SortClockwiseAround(Vector2.Zero, new Vector2(0f, -1f), span[..count]);

        Span<byte> seq = stackalloc byte[8];
        var seqLen = bb.GetSequence(quoteHash, seq);
        var trio = bb.GetInt(trioHash);
        var mask = bb.GetMask(maskHash);
        if (seqLen < 0 || trio < 0 || mask.Count < 0)
            throw new InvalidOperationException("Unreachable");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AEAssist4.sln"))
                && File.Exists(Path.Combine(dir.FullName, "tools", "combat-log-analyzer.mjs")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Unable to locate repository root containing tools/combat-log-analyzer.mjs.");
    }

    private static string RunNodeAnalyzer(string analyzerPath, string[] args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "node",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add(analyzerPath);
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start node process.");
        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        Assert.True(proc.WaitForExit(15_000), "combat-log-analyzer.mjs timed out");
        Assert.True(proc.ExitCode == 0, $"combat-log-analyzer.mjs exited with {proc.ExitCode}: {stderr}");
        return stdout;
    }

    private sealed class DummyEncounterScript : ITimelineEncounterScript
    {
        public void Configure(ITimelineEncounterPlan plan) { }
    }

    private sealed class DummyJobScript : ITimelineJobScript
    {
        public void Configure(ITimelineJobPlan plan) { }
    }

    private sealed class FakeClock(long initialMs) : IClock
    {
        private long _ms = initialMs;
        public long ElapsedMs => _ms;
        public long ElapsedMicroseconds => _ms * 1_000L;
        public void Advance(long deltaMs) => _ms += deltaMs;
    }
}
