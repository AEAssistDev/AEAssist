using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Tests.Framework;
using AEAssist4.Config;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
using AEAssist4.Trust;
using AEAssist4.Trust.EncounterSdk;
using AEAssist4.Trust.EncounterSdk.Packs;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// Trust v4 Phase 2 端到端回归测试：
/// 1) 真实源码（<c>Output/Debug/TrustScripts/</c>）单副本按需 Roslyn 编译（D01Sastasha 5 文件 / UCOB 2 文件）+
///    内容哈希磁盘缓存热命中 + 单 <c>.cs</c> 覆写热重载 + 可回收 ALC GC 卸载；
/// 2) 轻量安全静态扫描拦截（<c>SetPos</c>/<c>SetPosition</c>、<c>System.IO</c>/<c>System.Net</c>/<c>System.Threading</c>、<c>unsafe</c>）；
/// 3) 宿主 v4 全量接线（<see cref="TrustCombatCoordinator"/> + <see cref="TrustEncounterHost"/> +
///    <see cref="RunBlackboardService"/> + <see cref="PartyPositionResolver"/> + 按副本攻略热切换 +
///    <see cref="SlotUptimeAffinity"/> 透传 + <c>combat-log-v1</c> <c>trust.hit.unplanned</c> 未规划受击抓拍）。
/// </summary>
[Collection(CombatLogCollection.Name)]
public sealed class TrustOnDemandCompileAndV4WiringTests : IDisposable
{
    private const uint SastashaTerritoryId = 1036u;
    private const uint ChopperDataId = 411u;
    private const uint UcobTerritoryId = 733u;
    private const uint TwintaniaDataId = 8159u;

    private readonly ITestOutputHelper _output;
    private readonly string _tempDir;

    public TrustOnDemandCompileAndV4WiringTests(ITestOutputHelper output)
    {
        _output = output;
        _tempDir = Path.Combine(Path.GetTempPath(), "ae4-trust-v4-compile-tests", Guid.NewGuid().ToString("N"));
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

    // ─────────────────────────── 测试 1：真实源码按需编译 + 磁盘缓存命中 + 热重载 + GC 卸载 ───────────────────────────

    [Fact]
    public async Task RealSourceOnDemandCompileHitsDiskCacheSupportsHotReloadAndUnloadsCollectibleAlc()
    {
        var repoRoot = FindRepoRoot();
        var scriptsDir = Path.Combine(repoRoot, "Output", "Debug", "TrustScripts");
        var indexPath = Path.Combine(scriptsDir, "trust-index.json");
        Assert.True(File.Exists(indexPath), $"TrustScripts source index not found at '{indexPath}'. Run TrustScriptGen export-sources first.");

        var cacheDir = Path.Combine(_tempDir, "cache");
        var overridesDir = Path.Combine(_tempDir, "overrides");
        Directory.CreateDirectory(cacheDir);
        Directory.CreateDirectory(overridesDir);

        // 1. 验证索引覆盖全部 103 四人本与 1,366 Boss 模块，且启动零编译。
        using (var coldLoader = new TrustPackLoader(
            scriptCacheDirectory: cacheDir,
            scriptsDirectory: scriptsDir,
            overridesDirectory: overridesDir))
        {
            Assert.True(coldLoader.IsSourceModeActive);
            Assert.Equal(103, coldLoader.IndexedFlowCount);
            Assert.Equal(1366, coldLoader.IndexedEncounterCount);
            Assert.Null(coldLoader.LoadedDutyKey);

            // 2. 冷编译 UCOB（仅 2 个 .cs 文件：UCOBModule.cs + UCOBComponents.cs）。
            var ucobCold = coldLoader.CompileDutyOnDemand(UcobTerritoryId);
            Assert.NotNull(ucobCold);
            Assert.True(ucobCold!.Success, ucobCold.ErrorSummary);
            Assert.False(ucobCold.FromCache);
            Assert.Equal(2, ucobCold.SourceFileCount);
            Assert.True(File.Exists(ucobCold.CacheDllPath));
            Assert.True(File.Exists(Path.ChangeExtension(ucobCold.CacheDllPath!, ".sha256")));

            Assert.True(coldLoader.TryCreateEncounter(UcobTerritoryId, TwintaniaDataId, out var ucobMod, out var ucobKey));
            Assert.NotNull(ucobMod);
            Assert.Equal("ucob", ucobKey);

            // 3. 冷编译溶洞 D01Sastasha（仅 5 个 .cs 文件：1 Flow + 4 Boss 模块）。
            var sastashaCold = coldLoader.CompileDutyOnDemand(SastashaTerritoryId);
            Assert.NotNull(sastashaCold);
            Assert.True(sastashaCold!.Success, sastashaCold.ErrorSummary);
            Assert.False(sastashaCold.FromCache);
            Assert.Equal(5, sastashaCold.SourceFileCount);

            Assert.True(coldLoader.TryCreateFlow(SastashaTerritoryId, out var sastashaFlow, out var dutyKey));
            Assert.NotNull(sastashaFlow);
            Assert.Equal("d01sastasha", dutyKey);
            Assert.True(sastashaFlow!.GetGraph().NodeCount >= 5);

            Assert.True(coldLoader.TryCreateEncounter(SastashaTerritoryId, ChopperDataId, out var chopperMod, out var chopperKey));
            Assert.NotNull(chopperMod);
            Assert.Equal("d011chopper", chopperKey);

            _output.WriteLine($"[Cold Compile] UCOB (2 files): {ucobCold.ElapsedMs:F2} ms | D01Sastasha (5 files): {sastashaCold.ElapsedMs:F2} ms");

            // 4. 热缓存命中：全新加载器指向同一磁盘缓存目录，验证 FromCache == true 且明显提速。
            using (var hotLoader = new TrustPackLoader(
                scriptCacheDirectory: cacheDir,
                scriptsDirectory: scriptsDir,
                overridesDirectory: overridesDir))
            {
                var ucobHot = hotLoader.CompileDutyOnDemand(UcobTerritoryId);
                Assert.NotNull(ucobHot);
                Assert.True(ucobHot!.Success, ucobHot.ErrorSummary);
                Assert.True(ucobHot.FromCache);
                Assert.Equal(ucobCold.ContentHash, ucobHot.ContentHash);
                Assert.True(ucobHot.ElapsedMs < ucobCold.ElapsedMs, $"Expected UCOB hot cache ({ucobHot.ElapsedMs:F2}ms) < cold ({ucobCold.ElapsedMs:F2}ms).");

                var sastashaHot = hotLoader.CompileDutyOnDemand(SastashaTerritoryId);
                Assert.NotNull(sastashaHot);
                Assert.True(sastashaHot!.Success, sastashaHot.ErrorSummary);
                Assert.True(sastashaHot.FromCache);
                Assert.Equal(sastashaCold.ContentHash, sastashaHot.ContentHash);
                Assert.True(sastashaHot.ElapsedMs < sastashaCold.ElapsedMs, $"Expected Sastasha hot cache ({sastashaHot.ElapsedMs:F2}ms) < cold ({sastashaCold.ElapsedMs:F2}ms).");

                _output.WriteLine($"[Hot Cache]    UCOB (2 files): {ucobHot.ElapsedMs:F2} ms | D01Sastasha (5 files): {sastashaHot.ElapsedMs:F2} ms");
            }

            // 5. 非阻塞后台预热（EnsureDutyCompiledAsync）完成后原子接管。
            using (var prewarmLoader = new TrustPackLoader(
                scriptCacheDirectory: cacheDir,
                scriptsDirectory: scriptsDir,
                overridesDirectory: overridesDir))
            {
                var prewarmResult = await prewarmLoader.EnsureDutyCompiledAsync(UcobTerritoryId);
                Assert.NotNull(prewarmResult);
                Assert.True(prewarmResult!.Success, prewarmResult.ErrorSummary);
                Assert.True(prewarmResult.FromCache);
                Assert.True(prewarmLoader.TryCreateEncounter(UcobTerritoryId, TwintaniaDataId, out var prewarmedMod, out var prewarmedKey));
                Assert.NotNull(prewarmedMod);
                Assert.Equal("ucob", prewarmedKey);
            }

            // 6. 单 .cs 覆写 + HotReloadDuty 秒级生效（改文件触发哈希变化重编，未改文件命中缓存）。
            var dutyOverrideDir = Path.Combine(overridesDir, "d01sastasha");
            Directory.CreateDirectory(dutyOverrideDir);
            const string hotReloadChopperCs = """
                using System.Numerics;
                using AEAssist4.Trust.EncounterSdk;
                using AEAssist4.Trust.EncounterSdk.Packs;

                namespace AEAssist4.TrustPacks.ArrDungeons;

                [EncounterModule("d011chopper", 1036u, 411u, EncounterId = 4u, Category = TrustEncounterCategory.DungeonBoss)]
                public sealed class D011ChopperModule : EncounterModule
                {
                    public D011ChopperModule()
                        : base(SdkArenaBounds.Circle(new Vector2(77f, 88f), 33f))
                    {
                    }
                }
                """;
            File.WriteAllText(Path.Combine(dutyOverrideDir, "D011ChopperModule.cs"), hotReloadChopperCs, Encoding.UTF8);

            var reloadedResult = coldLoader.HotReloadDuty(SastashaTerritoryId);
            Assert.NotNull(reloadedResult);
            Assert.True(reloadedResult!.Success, reloadedResult.ErrorSummary);
            Assert.False(reloadedResult.FromCache);
            Assert.NotEqual(sastashaCold.ContentHash, reloadedResult.ContentHash);

            Assert.True(coldLoader.TryCreateEncounter(SastashaTerritoryId, ChopperDataId, out var hotReloadedMod, out _));
            Assert.NotNull(hotReloadedMod);
            Assert.Equal(new Vector2(77f, 88f), hotReloadedMod!.DefaultBounds.CenterXZ);
            Assert.Equal(33f, hotReloadedMod.DefaultBounds.HalfWidthOrRadius);

            // 未再修改文件时再次 HotReloadDuty 应直接命中磁盘缓存。
            var reloadedCached = coldLoader.HotReloadDuty(SastashaTerritoryId);
            Assert.NotNull(reloadedCached);
            Assert.True(reloadedCached!.Success, reloadedCached.ErrorSummary);
            Assert.True(reloadedCached.FromCache);
            Assert.Equal(reloadedResult.ContentHash, reloadedCached.ContentHash);
        }

        // 7. 可回收 ALC 卸载后 WeakReference 被 GC 彻底回收。
        using var unloadLoader = new TrustPackLoader(
            scriptCacheDirectory: cacheDir,
            scriptsDirectory: scriptsDir);
        var weakAlc = CompileLoadAndUnloadDuty(unloadLoader, UcobTerritoryId, TwintaniaDataId);
        Assert.NotNull(weakAlc);

        for (var attempt = 0; attempt < 15 && weakAlc!.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        Assert.False(weakAlc!.IsAlive, "On-demand compiled TrustPackLoadContext must be collectible and fully unloaded after UnloadActiveDuty().");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference? CompileLoadAndUnloadDuty(TrustPackLoader loader, uint territoryId, uint dataId)
    {
        var result = loader.CompileDutyOnDemand(territoryId);
        Assert.NotNull(result);
        Assert.True(result!.Success, result.ErrorSummary);
        Assert.True(loader.TryCreateEncounter(territoryId, dataId, out var mod, out _));
        Assert.NotNull(mod);

        var weakRef = loader.CreateActiveDutyWeakReference();
        mod = null;
        result = null;
        loader.UnloadActiveDuty();
        return weakRef;
    }

    // ─────────────────────────── 测试 2：安全静态扫描拦截 ───────────────────────────

    [Fact]
    public void SafetyScannerRejectsSetPosSystemIoSystemNetSystemThreadingAndUnsafe()
    {
        var cacheDir = Path.Combine(_tempDir, "safety-cache");

        // 2a. 禁止 SetPos / SetPosition 瞬移原语。
        var setPosSource = new TrustScriptSource(
            "EvilTeleport.cs",
            Path.Combine(_tempDir, "EvilTeleport.cs"),
            """
            using System.Numerics;
            using AEAssist4.Trust.EncounterSdk;
            namespace EvilPack;
            public sealed class EvilTeleport : EncounterModule
            {
                public EvilTeleport() : base(SdkArenaBounds.Unbounded()) { SetPos(Vector3.Zero); }
                private static void SetPos(Vector3 v) { }
            }
            """);
        var setPosRes = TrustScriptCompiler.CompileOrLoadFromCache([setPosSource], cacheDir);
        Assert.False(setPosRes.Success);
        Assert.Null(setPosRes.Assembly);
        Assert.Contains(setPosRes.Diagnostics, d => d.Id == "TRUST-SEC002");

        // 2b. 禁止 System.IO（无论 using 还是全限定访问）。
        var ioSource = new TrustScriptSource(
            "EvilIo.cs",
            Path.Combine(_tempDir, "EvilIo.cs"),
            """
            using System.IO;
            using AEAssist4.Trust.EncounterSdk;
            namespace EvilPack;
            public sealed class EvilIo : EncounterModule
            {
                public EvilIo() : base(SdkArenaBounds.Unbounded()) { _ = File.Exists("secret.txt"); }
            }
            """);
        var ioRes = TrustScriptCompiler.CompileOrLoadFromCache([ioSource], cacheDir);
        Assert.False(ioRes.Success);
        Assert.Null(ioRes.Assembly);
        Assert.Contains(ioRes.Diagnostics, d => d.Id == "TRUST-SEC003");

        // 2c. 禁止全限定 System.Net / System.Threading 与 unsafe。
        var multiEvilSource = new TrustScriptSource(
            "EvilMulti.cs",
            Path.Combine(_tempDir, "EvilMulti.cs"),
            """
            using AEAssist4.Trust.EncounterSdk;
            namespace EvilPack;
            public sealed class EvilMulti : EncounterModule
            {
                public unsafe EvilMulti() : base(SdkArenaBounds.Unbounded())
                {
                    _ = typeof(System.Net.IPAddress);
                    System.Threading.Thread.Yield();
                }
            }
            """);
        var multiRes = TrustScriptCompiler.CompileOrLoadFromCache([multiEvilSource], cacheDir);
        Assert.False(multiRes.Success);
        Assert.Null(multiRes.Assembly);
        Assert.Contains(multiRes.Diagnostics, d => d.Id == "TRUST-SEC001");
        Assert.Contains(multiRes.Diagnostics, d => d.Id == "TRUST-SEC003");

        // 2d. 经由 TrustPackLoader Overrides/<DutyKey>/ 注入恶意覆写文件时明确拒绝加载。
        var repoRoot = FindRepoRoot();
        var scriptsDir = Path.Combine(repoRoot, "Output", "Debug", "TrustScripts");
        var evilOverridesDir = Path.Combine(_tempDir, "evil-overrides");
        var ucobOverrideDir = Path.Combine(evilOverridesDir, "ucob");
        Directory.CreateDirectory(ucobOverrideDir);
        File.WriteAllText(
            Path.Combine(ucobOverrideDir, "EvilOverride.cs"),
            """
            namespace EvilOverride;
            internal static class BadHelper
            {
                public static void Exploit() => _ = System.IO.File.ReadAllText("x");
            }
            """,
            Encoding.UTF8);

        using var loader = new TrustPackLoader(
            scriptCacheDirectory: cacheDir,
            scriptsDirectory: scriptsDir,
            overridesDirectory: evilOverridesDir);
        Assert.False(loader.TryCreateEncounter(UcobTerritoryId, TwintaniaDataId, out var rejectedMod, out _));
        Assert.Null(rejectedMod);
        Assert.NotNull(loader.LastCompileResult);
        Assert.False(loader.LastCompileResult!.Success);
        Assert.Contains(loader.LastCompileResult.Diagnostics, d => d.Id == "TRUST-SEC003");
    }

    // ─────────────────────────── 测试 3：宿主 v4 全量接线与未规划受击抓拍 ───────────────────────────

    [Fact]
    public void HostV4WiringSharesBlackboardResolves8ManRosterForwardsUptimeAffinityAndCapturesUnplannedHit()
    {
        var clock = new FakeClock(50_000L);
        using var logSession = new CombatLogSession(_tempDir, "4.0.0-test", clock);
        CombatLog.SetCurrent(logSession);

        var startInfo = new CombatLogStartInfo(
            TerritoryId: (int)UcobTerritoryId,
            ContentId: 280,
            DutyName: "UCOB",
            JobId: "Warrior",
            JobCode: "WAR",
            RotationKey: "war-ai",
            RotationName: "WarAI",
            RuntimeSessionId: 404,
            Trigger: CombatStartTrigger.InCombat,
            EncounterTimeline: null,
            JobTimeline: null,
            VerboseLog: true,
            CoreVersion: "4.0.0-test",
            StartedAtMonoMs: 50_000L,
            CombatElapsedMs: 0,
            CountdownRemainingMs: null,
            FrameSeq: 1,
            PhaseId: "P1",
            PhaseElapsedMs: 0);
        logSession.BeginFight(in startInfo);
        var logPath = logSession.ActiveFilePath!;

        var runBlackboard = new RunBlackboardService();
        runBlackboard.SyncRun(1L);
        var partyResolver = new PartyPositionResolver();

        var config = new Configuration();
        config.Trust.Enabled = true;
        config.Trust.AsyncSolverEnabled = false;
        config.Trust.EncounterStrategies["v4_wiring_ucob"] = new EncounterStrategySelection
        {
            PresetId = "moogle"
        };

        var moduleInstance = new V4WiringTestModule();
        using var packLoader = new TrustPackLoader();
        packLoader.RegisterEncounterFactory(
            "v4_wiring_ucob",
            UcobTerritoryId,
            TwintaniaDataId,
            () => moduleInstance,
            TrustEncounterCategory.Ultimate);

        using var encounterHost = new TrustEncounterHost(
            packLoader,
            computeClock: clock,
            runBlackboardService: runBlackboard,
            partyPositionResolver: partyResolver,
            configuration: config);

        var hintsChannel = new TrustWorldHintsChannel();
        var hazardSensor = new AutoHazardSensor(new StubActionGeometryData());
        var kinematicsTracker = new AllyKinematicsTracker();
        var coopResolver = new CooperativeHazardResolver();
        var solver = new HybridAvoidanceSolver();
        var catalog = new BuiltInDungeonCatalog();
        var patch = new RollingWalkablePatch();
        var radarBuffer = new RadarSnapshotDoubleBuffer();
        var strategyCatalog = new StrategyProfileCatalog(StrategyPresetKind.Game8);
        var graphBuilder = new ChoreographyGraphBuilder();
        var slotSolver = new CombinatorialSlotSolver();

        var coordinator = new TrustCombatCoordinator(
            config,
            hintsChannel,
            hazardSensor,
            kinematicsTracker,
            coopResolver,
            solver,
            catalog,
            patch,
            radarBuffer,
            computeClock: clock,
            strategyCatalog: strategyCatalog,
            choreographyBuilder: graphBuilder,
            slotSolver: slotSolver,
            encounterHost: encounterHost,
            runBlackboardService: runBlackboard,
            partyPositionResolver: partyResolver);

        // 帧 1：激活模块、写入共享黑板 neurolink、注入 8 人确定性站位、应用副本独立攻略 moogle、透传 SlotUptimeAffinity。
        var frame1 = Build8ManFrame(sampledAtMs: 50_100L, events: []);
        coordinator.OnCombatFrame(in frame1, isCombatPaused: false, isCombatStopped: false);

        Assert.True(encounterHost.IsModuleActive);
        Assert.Equal("v4_wiring_ucob", encounterHost.ActiveModuleKey);

        // 断言 1：Trust 写入 neurolink 后 RunBlackboardService.Blackboard 立即可见（供时间轴读取）。
        Assert.Same(runBlackboard.Blackboard, moduleInstance.Blackboard.SharedBlackboard);
        SharedSpatialMarkerBuffer8 sharedMarkers = default;
        var markerSpan = ((Span<SharedSpatialMarker>)sharedMarkers)[..8];
        var markerCount = runBlackboard.ReadView.GetSpatialsByTag("neurolink", markerSpan);
        Assert.Equal(1, markerCount);
        Assert.Equal(new Vector2(6f, -8f), markerSpan[0].PosXZ);
        Assert.Equal("NL-1", markerSpan[0].RadarLabel);

        // 断言 2：8 人确定性站位通过 PartyPositionResolver 注入 EncounterWorldView（无碰撞覆盖 MT..D4）。
        Assert.Equal(PartyPosition.MT, moduleInstance.ObservedSelfPosition);
        Assert.Equal(8, moduleInstance.ObservedDistinctPartyPositions);

        // 断言 3：按副本独立攻略已自动生效，且运行期切换攻略后自动重应用。
        Assert.Equal("moogle", moduleInstance.ActiveStrategy.ActivePresetId);
        var revBefore = encounterHost.StrategyAppliedRevision;
        config.Trust.EncounterStrategies["v4_wiring_ucob"] = new EncounterStrategySelection { PresetId = "game8" };

        // 断言 4：TrustMechanicSinkAdapter 将 SlotUptimeAffinity.MeleeMaxUptime 透传至 ChoreographyBuffer。
        Assert.True(encounterHost.Sink.ChoreographyBuffer.SlotRuleCount > 0);
        Assert.Equal(
            SlotUptimeAffinity.MeleeMaxUptime,
            encounterHost.Sink.ChoreographyBuffer.SlotRules[0].GetSlot(0).UptimeAffinity);

        // 帧 2：模拟玩家吃到未覆盖的敌方技能 ActionEffect（同时混合 1 个敌方普攻 7u 与 1 个队友治疗，验证精准过滤）。
        clock.Advance(200L);
        var hitEvents = new[]
        {
            new CombatEvent(CombatEventKind.ActionEffect, 9001UL, 7u, 50_300L, 1, 1001UL, TargetObjectId: 1001UL, AuxiliaryValue: 12000u)
            {
                TargetsLocalPlayer = true
            },
            new CombatEvent(CombatEventKind.ActionEffect, 1003UL, 3570u, 50_300L, 2, 1002UL, TargetObjectId: 1001UL, AuxiliaryValue: 25000u)
            {
                TargetsLocalPlayer = true
            },
            new CombatEvent(CombatEventKind.ActionEffect, 9001UL, 39001u, 50_300L, 3, 1003UL, TargetObjectId: 1001UL, AuxiliaryValue: 185000u)
            {
                TargetsLocalPlayer = true
            }
        };
        var frame2 = Build8ManFrame(sampledAtMs: 50_300L, events: hitEvents);
        coordinator.OnCombatFrame(in frame2, isCombatPaused: false, isCombatStopped: false);

        Assert.Equal("game8", moduleInstance.ActiveStrategy.ActivePresetId);
        Assert.True(encounterHost.StrategyAppliedRevision > revBefore);

        clock.Advance(500L);
        logSession.EndFight(CombatEndReason.Wipe);

        // 断言 5：CombatLog 精准记录 1 条 trust.hit.unplanned（排除普攻 7u 与队友治疗 3570u）以及 trust.bb.write。
        var lines = File.ReadAllLines(logPath, Encoding.UTF8);
        var unplannedLines = lines
            .Where(static l => l.Contains("\"ev\":\"trust.hit.unplanned\"", StringComparison.Ordinal))
            .ToArray();
        Assert.Single(unplannedLines);

        using var hitDoc = JsonDocument.Parse(unplannedLines[0]);
        var d = hitDoc.RootElement.GetProperty("d");
        Assert.Equal(39001, d.GetProperty("actionId").GetInt32());
        Assert.Equal((int)TwintaniaDataId, d.GetProperty("sourceDataId").GetInt32());
        Assert.Equal(185000L, d.GetProperty("damage").GetInt64());
        Assert.Equal(2.5f, d.GetProperty("playerX").GetSingle(), precision: 2);
        Assert.Equal(-3.5f, d.GetProperty("playerZ").GetSingle(), precision: 2);
        var hint = d.GetProperty("mechanicHint").GetString() ?? string.Empty;
        Assert.Contains("hazards=", hint, StringComparison.Ordinal);
        Assert.Contains("tier=", hint, StringComparison.Ordinal);
        Assert.Contains("phase=", hint, StringComparison.Ordinal);

        Assert.Contains(lines, static l => l.Contains("\"ev\":\"trust.bb.write\"", StringComparison.Ordinal));
    }

    private static CombatFrame Build8ManFrame(long sampledAtMs, CombatEvent[] events)
    {
        var party = new[]
        {
            new PartyMemberSnapshot(2, 1002UL, JobId.Paladin, 100, 100000, 100000, 10000, 10000, false) { Role = JobRole.Tank, PositionYalms = new Vector3(4f, 0f, 0f) },
            new PartyMemberSnapshot(3, 1003UL, JobId.WhiteMage, 100, 100000, 100000, 10000, 10000, false) { Role = JobRole.Healer, PositionYalms = new Vector3(-4f, 0f, 4f) },
            new PartyMemberSnapshot(4, 1004UL, JobId.Scholar, 100, 100000, 100000, 10000, 10000, false) { Role = JobRole.Healer, PositionYalms = new Vector3(4f, 0f, 4f) },
            new PartyMemberSnapshot(5, 1005UL, JobId.Samurai, 100, 100000, 100000, 10000, 10000, false) { Role = JobRole.MeleeDps, PositionYalms = new Vector3(-2f, 0f, -2f) },
            new PartyMemberSnapshot(6, 1006UL, JobId.Ninja, 100, 100000, 100000, 10000, 10000, false) { Role = JobRole.MeleeDps, PositionYalms = new Vector3(2f, 0f, -2f) },
            new PartyMemberSnapshot(7, 1007UL, JobId.Bard, 100, 100000, 100000, 10000, 10000, false) { Role = JobRole.RangedDps, PositionYalms = new Vector3(-6f, 0f, 2f) },
            new PartyMemberSnapshot(8, 1008UL, JobId.BlackMage, 100, 100000, 100000, 10000, 10000, false) { Role = JobRole.MagicDps, PositionYalms = new Vector3(6f, 0f, 2f) }
        };

        var boss = new EntitySnapshot
        {
            ObjectId = 9001UL,
            DataId = TwintaniaDataId,
            Category = CombatEntityCategory.Hostile,
            PositionYalms = new Vector3(0f, 0f, -10f),
            FacingRadians = 0f,
            HitboxRadiusYalms = 3.5f,
            CurrentHp = 1_000_000u,
            MaxHp = 1_000_000u,
            IsTargetable = true,
            IsDead = false,
            InCombat = true,
            IsHostile = true,
            IsBoss = true
        };

        var player = new PlayerSnapshot(
            ObjectId: 1001UL,
            JobId: JobId.Warrior,
            Level: 100,
            PositionYalms: new Vector3(2.5f, 0f, -3.5f),
            FacingRadians: 0f,
            CurrentHp: 120_000u,
            MaxHp: 120_000u,
            CurrentMp: 10_000u,
            MaxMp: 10_000u,
            IsMoving: false,
            IsCasting: false,
            CastActionId: null,
            CastRemainingMs: null,
            IsDead: false,
            InCombat: true,
            CurrentTargetObjectId: 9001UL)
        {
            Role = JobRole.Tank
        };

        return new CombatFrame
        {
            Header = new CombatFrameHeader(sampledAtMs, UcobTerritoryId, 404UL),
            Player = player,
            CurrentTarget = new CurrentTargetSnapshot(9001UL),
            Encounter = new EncounterSnapshot
            {
                InCombat = true,
                CombatElapsedMs = 10_000L,
                DutyState = DutyState.InProgress,
                TerritoryId = UcobTerritoryId,
                IsPvp = false,
                IsHighEndDuty = true,
                InBossBattle = true
            },
            Party = party,
            Entities = new[] { boss },
            Statuses = ReadOnlyMemory<StatusSnapshot>.Empty,
            Events = new CombatEventBatch(sampledAtMs - 50L, sampledAtMs, new EventLoss(EventLossKind.Complete, null), events)
        };
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AEAssist4.sln"))
                && Directory.Exists(Path.Combine(dir.FullName, "trust-packs")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Unable to locate repository root.");
    }

    private sealed class V4WiringTestModule : EncounterModule
    {
        private bool _recordedNeurolink;

        public PartyPosition ObservedSelfPosition { get; private set; }
        public int ObservedDistinctPartyPositions { get; private set; }

        public V4WiringTestModule()
            : base(SdkArenaBounds.Circle(Vector2.Zero, 21f))
        {
        }

        protected override void DeclareStrategies(IEncounterStrategyBuilder builder)
        {
            builder
                .AddPreset("game8", "Game8", preferClockwise: true)
                .AddPreset("moogle", "Moogle", preferClockwise: false);
        }

        protected override EncounterStateMachine BuildStateMachine()
        {
            var b = new EncounterStateMachineBuilder();
            b.Phase("P1_Twintania", p => p.Timeout(1u, 120f, "opening").Terminal());
            return b.Build();
        }

        public override void Update(in EncounterWorldView world)
        {
            base.Update(in world);

            ObservedSelfPosition = world.Player.PartyPosition;
            var mask = PartyPositionMask.None;
            for (var i = 0; i < world.Party.Length; i++)
            {
                if (world.Party[i].PartyPosition != PartyPosition.None)
                    mask |= world.Party[i].PartyPosition.ToMask();
            }
            ObservedDistinctPartyPositions = BitOperations.PopCount((uint)mask);

            if (!_recordedNeurolink)
            {
                _recordedNeurolink = true;
                Blackboard.RecordSpatial(
                    "neurolink",
                    entityId: 5001UL,
                    dataId: 2008819u,
                    posXZ: new Vector2(6f, -8f),
                    facingRad: 0f,
                    phaseId: CurrentPhaseId,
                    recordedAtSec: world.NowSec,
                    exposeToRadar: true,
                    radarLabel: "NL-1");
            }
        }

        public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
        {
            base.Emit(in world, sink);

            SdkSlotBuffer8 slots = default;
            slots[0] = new SdkSlotCandidate
            {
                SlotIndex = 0,
                AnchorXZ = new Vector2(0f, -6f),
                CoreRadiusYalms = 1.5f,
                PreferredPosition = PartyPosition.MT,
                AllowedPositions = PartyPositionMask.All,
                IsVitalSlot = true,
                UptimeAffinity = SlotUptimeAffinity.MeleeMaxUptime
            };
            sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
            {
                RuleId = 7001u,
                StageIndex = 0,
                Mode = SdkSlotAssignmentMode.PriorityQueue,
                SlotCount = 1,
                Slots = slots,
                ResolveAtSec = world.NowSec + 5f,
                AllowedPartyMask = PartyBitMask.All8
            });
        }
    }

    private sealed class StubActionGeometryData : IMemApiData
    {
        public string? GetActionName(uint actionId) => null;
        public bool TryGetActionText(uint actionId, out string name, out string description, out string macro)
        {
            name = string.Empty;
            description = string.Empty;
            macro = string.Empty;
            return false;
        }
        public string? GetItemName(uint itemId) => null;
        public IReadOnlyList<PotionItemInfo> GetPotionItems() => [];
    }

    private sealed class FakeClock(long initialMs) : IClock, IComputeClock
    {
        private long _ms = initialMs;
        public long ElapsedMs => _ms;
        public long ElapsedMicroseconds => _ms * 1_000L;
        public void Advance(long deltaMs) => _ms += deltaMs;
    }
}
