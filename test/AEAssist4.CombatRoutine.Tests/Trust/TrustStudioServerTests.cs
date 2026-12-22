using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using AEAssist4.TrustStudio;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// <see cref="TrustStudioServer"/> 本地回环 HTTP 服务端到端自动化测试：
/// 覆盖静态资源投递、鉴权与路径穿越防护、103 四人本 + 1,366 Boss 索引、溶洞 DAG 投影、
/// UCOB 机制投影、安全扫描拦截 <c>SetPos</c> 与合法覆写保存/还原、以及 <c>combat-log-v1</c> 日志诊断与 2D 帧抽取。
/// </summary>
public sealed class TrustStudioServerTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static string LocateTrustPacksDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var depth = 0; depth < 10 && dir is not null; depth++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "trust-packs");
            if (File.Exists(Path.Combine(candidate, "trust-index.json")))
                return candidate;
        }

        throw new DirectoryNotFoundException("Unable to locate trust-packs/trust-index.json from test base directory.");
    }

    private static (TrustStudioServer Server, string TempRoot) StartIsolatedServer()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "ae4-trust-studio-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var overridesDir = Path.Combine(tempRoot, "Overrides");
        var cacheDir = Path.Combine(tempRoot, "Cache");
        var logsDir = Path.Combine(tempRoot, "Logs");
        Directory.CreateDirectory(overridesDir);
        Directory.CreateDirectory(cacheDir);
        Directory.CreateDirectory(logsDir);

        var server = new TrustStudioServer(new TrustStudioOptions
        {
            Port = 0,
            ScriptsDirectory = LocateTrustPacksDir(),
            OverridesDirectory = overridesDir,
            CacheDirectory = cacheDir,
            CombatLogsDirectory = logsDir,
            CoreAssemblyDirectory = AppContext.BaseDirectory,
            OpenBrowser = false,
        });
        server.Start();
        return (server, tempRoot);
    }

    private static void CleanupTempDir(string dir)
    {
        if (Directory.Exists(dir))
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task StaticAssets_RootAndStudioJs_Return200WithEmbeddedContent()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, tempRoot) = StartIsolatedServer();
        try
        {
            await using (server)
            using (var http = new HttpClient { BaseAddress = server.BaseUri })
            {
                Assert.Equal("127.0.0.1", server.BaseUri.Host);

                using var rootRes = await http.GetAsync("/", ct);
                Assert.Equal(HttpStatusCode.OK, rootRes.StatusCode);
                var html = await rootRes.Content.ReadAsStringAsync(ct);
                Assert.Contains("AEAssist4 Trust Studio", html, StringComparison.Ordinal);
                Assert.Contains($"content=\"{server.AuthToken}\"", html, StringComparison.Ordinal);

                using var jsRes = await http.GetAsync("/assets/studio-app.js", ct);
                Assert.Equal(HttpStatusCode.OK, jsRes.StatusCode);
                var js = await jsRes.Content.ReadAsStringAsync(ct);
                Assert.Contains("/api/compile-check", js, StringComparison.Ordinal);

                using var canvasRes = await http.GetAsync("/assets/studio-canvas.js", ct);
                Assert.Equal(HttpStatusCode.OK, canvasRes.StatusCode);

                using var cssRes = await http.GetAsync("/assets/studio.css", ct);
                Assert.Equal(HttpStatusCode.OK, cssRes.StatusCode);
            }
        }
        finally
        {
            CleanupTempDir(tempRoot);
        }
    }

    [Fact]
    public async Task SecurityGuards_MissingTokenAndPathTraversal_AreRejected()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, tempRoot) = StartIsolatedServer();
        try
        {
            await using (server)
            using (var http = new HttpClient { BaseAddress = server.BaseUri })
            {
                // 1. Missing X-Studio-Token on write endpoints must return 401.
                using var unauthCompile = await http.PostAsync(
                    "/api/compile-check",
                    new StringContent("{\"sourceText\":\"public class A {}\"}", Encoding.UTF8, "application/json"),
                    ct);
                Assert.Equal(HttpStatusCode.Unauthorized, unauthCompile.StatusCode);

                using var unauthSave = await http.PostAsync(
                    "/api/save-override",
                    new StringContent("{\"dutyKey\":\"d01sastasha\",\"fileName\":\"D01SastashaFlow.cs\",\"sourceText\":\"x\"}", Encoding.UTF8, "application/json"),
                    ct);
                Assert.Equal(HttpStatusCode.Unauthorized, unauthSave.StatusCode);

                using var unauthDel = await http.DeleteAsync("/api/override?dutyKey=d01sastasha&fileName=D01SastashaFlow.cs", ct);
                Assert.Equal(HttpStatusCode.Unauthorized, unauthDel.StatusCode);

                // 2. With valid token, path traversal on save-override must return 400 or 403.
                using var traversalReq = new HttpRequestMessage(HttpMethod.Post, "/api/save-override")
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(new
                        {
                            dutyKey = "..\\..\\escape",
                            fileName = "Evil.cs",
                            sourceText = "public class Evil {}",
                        }),
                        Encoding.UTF8,
                        "application/json"),
                };
                traversalReq.Headers.Add("X-Studio-Token", server.AuthToken);
                using var traversalRes = await http.SendAsync(traversalReq, ct);
                Assert.True(
                    traversalRes.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden,
                    $"Expected 400 or 403 for path traversal, got {traversalRes.StatusCode}.");

                // 3. Path traversal on parse-combat-log filePath must return 400 or 403.
                using var logTraversalReq = new HttpRequestMessage(HttpMethod.Post, "/api/parse-combat-log")
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(new { filePath = "..\\..\\AEAssist4.sln" }),
                        Encoding.UTF8,
                        "application/json"),
                };
                logTraversalReq.Headers.Add("X-Studio-Token", server.AuthToken);
                using var logTraversalRes = await http.SendAsync(logTraversalReq, ct);
                Assert.True(
                    logTraversalRes.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden,
                    $"Expected 400 or 403 for log path traversal, got {logTraversalRes.StatusCode}.");
            }
        }
        finally
        {
            CleanupTempDir(tempRoot);
        }
    }

    [Fact]
    public async Task IndexAndFlowProjection_Returns103Flows1366BossesAndSastashaDag()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, tempRoot) = StartIsolatedServer();
        try
        {
            await using (server)
            using (var http = new HttpClient { BaseAddress = server.BaseUri })
            {
                using var idxRes = await http.GetAsync("/api/index", ct);
                Assert.Equal(HttpStatusCode.OK, idxRes.StatusCode);
                var idxJson = await idxRes.Content.ReadAsStringAsync(ct);
                var idx = JsonSerializer.Deserialize<TrustIndexResponse>(idxJson, JsonOptions);
                Assert.NotNull(idx);
                Assert.True(idx.Ok);
                Assert.Equal(103, idx.TotalFlows);
                Assert.Equal(1366, idx.TotalEncounters);
                Assert.Equal(103, idx.Flows.Count);
                Assert.Equal(1366, idx.Encounters.Count);

                // Project d01sastasha flow DAG and coral puzzle node.
                using var flowRes = await http.GetAsync("/api/flow?dutyKey=d01sastasha", ct);
                Assert.Equal(HttpStatusCode.OK, flowRes.StatusCode);
                var flowJson = await flowRes.Content.ReadAsStringAsync(ct);
                var flow = JsonSerializer.Deserialize<FlowProjectionResponse>(flowJson, JsonOptions);
                Assert.NotNull(flow);
                Assert.True(flow.Ok);
                Assert.Equal("d01sastasha", flow.DutyKey);
                Assert.Equal(1036u, flow.TerritoryId);
                Assert.False(flow.HasOverride);
                Assert.Equal(5, flow.RoleProfiles.Count);
                Assert.Contains(flow.Nodes, n => n.NodeId == "pull_1" && n.Kind == "Pull");
                Assert.Contains(flow.Nodes, n => n.NodeId == "sastasha_touch_coral"
                    && n.Kind == "Interact"
                    && n.BlackboardKey == "sastasha_coral_data_id");
                Assert.Contains(flow.Nodes, n => n.NodeId == "boss_1_d011chopper"
                    && n.Kind == "Boss"
                    && n.ArenaBounds is not null);
                Assert.Contains("D01SastashaFlow", flow.SourceText, StringComparison.Ordinal);

                // Also verify /api/duty?territoryId=1036 routes identically.
                using var dutyRes = await http.GetAsync("/api/duty?territoryId=1036", ct);
                Assert.Equal(HttpStatusCode.OK, dutyRes.StatusCode);

                // Also verify /api/encounter?moduleKey=ucob projects UCOB states and bounds.
                using var encRes = await http.GetAsync("/api/encounter?moduleKey=ucob", ct);
                Assert.Equal(HttpStatusCode.OK, encRes.StatusCode);
                var encJson = await encRes.Content.ReadAsStringAsync(ct);
                var enc = JsonSerializer.Deserialize<EncounterProjectionResponse>(encJson, JsonOptions);
                Assert.NotNull(enc);
                Assert.True(enc.Ok);
                Assert.Equal("ucob", enc.ModuleKey);
                Assert.Equal("Ultimate", enc.Category);
                Assert.NotEmpty(enc.States);
                Assert.NotEmpty(enc.Phases);
                Assert.Contains("UCOBModule", enc.SourceText, StringComparison.Ordinal);
            }
        }
        finally
        {
            CleanupTempDir(tempRoot);
        }
    }

    [Fact]
    public async Task CompileCheckSaveAndRestoreOverride_BlocksSetPosAndRoundTripsValidOverride()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, tempRoot) = StartIsolatedServer();
        try
        {
            await using (server)
            using (var http = new HttpClient { BaseAddress = server.BaseUri })
            {
                // Fetch baseline d01sastasha source.
                using var flowRes = await http.GetAsync("/api/flow?dutyKey=d01sastasha", ct);
                Assert.Equal(HttpStatusCode.OK, flowRes.StatusCode);
                var flow = JsonSerializer.Deserialize<FlowProjectionResponse>(
                    await flowRes.Content.ReadAsStringAsync(ct),
                    JsonOptions)!;

                // 1. Illegal script invoking SetPos must be blocked by TrustScriptCompiler safety scan.
                var illegalSource = flow.SourceText.Replace(
                    "if (blackboard.GetInt64(CoralBlackboardKey) == 0L)",
                    "SetPos(0f, 0f, 0f); if (blackboard.GetInt64(CoralBlackboardKey) == 0L)",
                    StringComparison.Ordinal);
                Assert.NotEqual(flow.SourceText, illegalSource);

                using var badCheckReq = new HttpRequestMessage(HttpMethod.Post, "/api/compile-check")
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(new
                        {
                            dutyKey = "d01sastasha",
                            fileName = flow.FileName,
                            sourceText = illegalSource,
                        }),
                        Encoding.UTF8,
                        "application/json"),
                };
                badCheckReq.Headers.Add("X-Studio-Token", server.AuthToken);
                using var badCheckRes = await http.SendAsync(badCheckReq, ct);
                Assert.Equal(HttpStatusCode.OK, badCheckRes.StatusCode);
                var badCheck = JsonSerializer.Deserialize<CompileCheckResponse>(
                    await badCheckRes.Content.ReadAsStringAsync(ct),
                    JsonOptions)!;
                Assert.False(badCheck.Passed);
                Assert.True(badCheck.SafetyBlocked);
                Assert.NotEmpty(badCheck.Diagnostics);

                // Saving illegal script must also fail and not write any override file.
                using var badSaveReq = new HttpRequestMessage(HttpMethod.Post, "/api/save-override")
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(new
                        {
                            dutyKey = "d01sastasha",
                            fileName = flow.FileName,
                            sourceText = illegalSource,
                        }),
                        Encoding.UTF8,
                        "application/json"),
                };
                badSaveReq.Headers.Add("X-Studio-Token", server.AuthToken);
                using var badSaveRes = await http.SendAsync(badSaveReq, ct);
                Assert.Equal(HttpStatusCode.UnprocessableEntity, badSaveRes.StatusCode);
                Assert.False(File.Exists(Path.Combine(server.Workspace.OverridesDirectory, "d01sastasha", flow.FileName)));

                // 2. Valid modified script passes compile-check, saves override, and can be restored.
                var validModified = flow.SourceText.Replace(
                    "MaxNpcHealerDistanceYalms = 20f",
                    "MaxNpcHealerDistanceYalms = 23f",
                    StringComparison.Ordinal);
                Assert.NotEqual(flow.SourceText, validModified);

                using var okCheckReq = new HttpRequestMessage(HttpMethod.Post, "/api/compile-check")
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(new
                        {
                            dutyKey = "d01sastasha",
                            fileName = flow.FileName,
                            sourceText = validModified,
                        }),
                        Encoding.UTF8,
                        "application/json"),
                };
                okCheckReq.Headers.Add("X-Studio-Token", server.AuthToken);
                using var okCheckRes = await http.SendAsync(okCheckReq, ct);
                Assert.Equal(HttpStatusCode.OK, okCheckRes.StatusCode);
                var okCheck = JsonSerializer.Deserialize<CompileCheckResponse>(
                    await okCheckRes.Content.ReadAsStringAsync(ct),
                    JsonOptions)!;
                Assert.True(okCheck.Passed, okCheck.ErrorSummary);
                Assert.False(okCheck.SafetyBlocked);

                using var saveReq = new HttpRequestMessage(HttpMethod.Post, "/api/save-override")
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(new
                        {
                            dutyKey = "d01sastasha",
                            fileName = flow.FileName,
                            sourceText = validModified,
                        }),
                        Encoding.UTF8,
                        "application/json"),
                };
                saveReq.Headers.Add("X-Studio-Token", server.AuthToken);
                using var saveRes = await http.SendAsync(saveReq, ct);
                Assert.Equal(HttpStatusCode.OK, saveRes.StatusCode);
                var saveData = JsonSerializer.Deserialize<SaveOverrideResponse>(
                    await saveRes.Content.ReadAsStringAsync(ct),
                    JsonOptions)!;
                Assert.True(saveData.Ok);
                Assert.NotNull(saveData.OverridePath);
                Assert.True(File.Exists(saveData.OverridePath));

                // Re-project flow and confirm override is active and reflected in role matrix.
                using var overriddenFlowRes = await http.GetAsync("/api/flow?dutyKey=d01sastasha", ct);
                Assert.Equal(HttpStatusCode.OK, overriddenFlowRes.StatusCode);
                var overriddenFlow = JsonSerializer.Deserialize<FlowProjectionResponse>(
                    await overriddenFlowRes.Content.ReadAsStringAsync(ct),
                    JsonOptions)!;
                Assert.True(overriddenFlow.HasOverride);
                var tankProfile = Assert.Single(overriddenFlow.RoleProfiles, r => r.Role == "Tank");
                Assert.Equal(23f, tankProfile.MaxNpcHealerDistanceYalms);

                // Delete override and verify default is restored.
                using var delReq = new HttpRequestMessage(
                    HttpMethod.Delete,
                    $"/api/override?dutyKey=d01sastasha&fileName={Uri.EscapeDataString(flow.FileName)}");
                delReq.Headers.Add("X-Studio-Token", server.AuthToken);
                using var delRes = await http.SendAsync(delReq, ct);
                Assert.Equal(HttpStatusCode.OK, delRes.StatusCode);
                var delData = JsonSerializer.Deserialize<DeleteOverrideResponse>(
                    await delRes.Content.ReadAsStringAsync(ct),
                    JsonOptions)!;
                Assert.True(delData.Ok);
                Assert.True(delData.Deleted);
                Assert.False(File.Exists(saveData.OverridePath));
                Assert.Contains("MaxNpcHealerDistanceYalms = 20f", delData.RestoredSourceText ?? string.Empty, StringComparison.Ordinal);
            }
        }
        finally
        {
            CleanupTempDir(tempRoot);
        }
    }

    [Fact]
    public async Task ParseCombatLog_ExtractsUnplannedHitsLandmarksAndFrames()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, tempRoot) = StartIsolatedServer();
        try
        {
            await using (server)
            using (var http = new HttpClient { BaseAddress = server.BaseUri })
            {
                var jsonl = string.Join('\n',
                [
                    """{"seq":1,"t":0,"f":1,"lvl":"inf","cat":"combat","ev":"combat.start","d":{"fightId":"ucob_log_1","territoryId":733,"dutyName":"UCOB","moduleKey":"ucob","jobId":"DRG","partyPosition":"D1","durationMs":10000}}""",
                    """{"seq":2,"t":0,"f":1,"lvl":"inf","cat":"enc","ev":"enc.target_seen","d":{"actorId":1,"entityKind":"Boss","name":"Twintania","x":0.0,"z":-8.0}}""",
                    """{"seq":3,"t":0,"f":1,"lvl":"inf","cat":"enc","ev":"enc.target_seen","d":{"actorId":101,"entityKind":"Player","partyPos":"D1","name":"Self","x":-3.0,"z":4.0}}""",
                    """{"seq":4,"t":1500,"f":30,"lvl":"inf","cat":"trust","ev":"trust.bb.write","phase":"P1","d":{"kind":"spatial","key":"neurolink","val":"NL-1 (6.5, -5.0)","entityId":2001,"runGen":1}}""",
                    """{"seq":5,"t":3000,"f":60,"lvl":"inf","cat":"enc","ev":"enc.cast","phase":"P1","d":{"actionId":9901,"sourceActorId":1,"x":-2.0,"z":3.0,"radius":6.0,"durationMs":3000}}""",
                    """{"seq":6,"t":3200,"f":64,"lvl":"inf","cat":"trust","ev":"trust.move.plan","phase":"P1","d":{"kind":"avoid","x":7.5,"z":1.5,"dist":10.8}}""",
                    """{"seq":7,"t":4500,"f":90,"lvl":"wrn","cat":"trust","ev":"trust.slot.rebind","phase":"P1","d":{"mechanic":"fireball","oldSlot":1,"newSlot":3,"reason":"ally_moved"}}""",
                    """{"seq":8,"t":5200,"f":104,"lvl":"wrn","cat":"trust","ev":"trust.guard.fallback","phase":"P1","d":{"reason":"budget_breach","elapsedMs":2.4,"budgetMs":1.5,"breaches":2}}""",
                    """{"seq":9,"t":6000,"f":120,"lvl":"wrn","cat":"trust","ev":"trust.hit.unplanned","phase":"P1","d":{"actionId":9899,"actionName":"TwisterAOE","sourceEntityId":1,"sourceDataId":8159,"damage":52000,"mechanicHint":"twister_clip","playerX":5.5,"playerZ":2.2}}""",
                    """{"seq":10,"t":8000,"f":160,"lvl":"inf","cat":"trust","ev":"trust.bb.write","phase":"P1","d":{"kind":"spatial","key":"CRYSTAL","val":"CRYSTAL (-6.0, 4.0)","entityId":2002,"runGen":1}}""",
                ]);

                using var req = new HttpRequestMessage(HttpMethod.Post, "/api/parse-combat-log")
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(new { jsonlContent = jsonl }),
                        Encoding.UTF8,
                        "application/json"),
                };
                req.Headers.Add("X-Studio-Token", server.AuthToken);

                using var res = await http.SendAsync(req, ct);
                Assert.Equal(HttpStatusCode.OK, res.StatusCode);
                var parsed = JsonSerializer.Deserialize<ParseCombatLogResponse>(
                    await res.Content.ReadAsStringAsync(ct),
                    JsonOptions);

                Assert.NotNull(parsed);
                Assert.True(parsed.Ok);
                Assert.Equal("ucob_log_1", parsed.Metadata.FightId);
                Assert.Equal(733u, parsed.Metadata.TerritoryId);
                Assert.Equal(6, parsed.Metadata.TrustEventCount);

                var hit = Assert.Single(parsed.UnplannedHits);
                Assert.Equal(9899u, hit.ActionId);
                Assert.Equal("TwisterAOE", hit.ActionName);
                Assert.Equal(52000L, hit.Damage);
                Assert.Equal(5.5f, hit.PlayerX);
                Assert.Equal(2.2f, hit.PlayerZ);

                var fb = Assert.Single(parsed.GuardFallbacks);
                Assert.Equal("budget_breach", fb.Reason);
                Assert.Equal(2, fb.Breaches);

                var rb = Assert.Single(parsed.SlotRebinds);
                Assert.Equal("fireball", rb.Mechanic);
                Assert.Equal(1, rb.OldSlot);
                Assert.Equal(3, rb.NewSlot);

                Assert.Contains(parsed.Landmarks, l => l.Label == "NL-1" && l.X == 6.5f && l.Z == -5.0f);
                Assert.Contains(parsed.Landmarks, l => l.Label == "CRYSTAL" && l.X == -6.0f && l.Z == 4.0f);

                Assert.NotEmpty(parsed.Frames);
                Assert.Contains(parsed.Frames, f => f.AtMs == 6000L && f.ClientX == 5.5f && f.ClientZ == 2.2f);
                Assert.Contains(parsed.Frames, f => f.AtMs == 8000L && f.Landmarks.Count >= 2);
            }
        }
        finally
        {
            CleanupTempDir(tempRoot);
        }
    }

    [Fact]
    public async Task ReplayEndpoint_CombatLogInput_ReturnsSingleAndAbScorecardWithFrameTrace()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, tempRoot) = StartIsolatedServer();
        try
        {
            await using (server)
            using (var http = new HttpClient { BaseAddress = server.BaseUri })
            {
                var jsonl = string.Join('\n',
                [
                    """{"seq":1,"t":0,"f":1,"lvl":"inf","cat":"combat","ev":"combat.start","d":{"fightId":"ucob_replay_1","territoryId":733,"dutyName":"UCOB","moduleKey":"ucob","jobId":"DRG","partyPosition":"D1","durationMs":1500}}""",
                    """{"seq":2,"t":0,"f":1,"lvl":"inf","cat":"enc","ev":"enc.target_seen","d":{"actorId":1,"dataId":8159,"entityKind":"Boss","name":"Twintania","x":0.0,"z":-6.0,"isTargetable":true}}""",
                    """{"seq":3,"t":0,"f":1,"lvl":"inf","cat":"enc","ev":"enc.target_seen","d":{"actorId":101,"entityKind":"Player","partyPos":"D1","jobId":"DRG","name":"Self","x":0.0,"z":4.0,"isTargetable":true}}""",
                    """{"seq":4,"t":0,"f":1,"lvl":"inf","cat":"enc","ev":"enc.target_seen","d":{"actorId":102,"entityKind":"Player","partyPos":"MT","jobId":"WAR","name":"Tank","x":0.0,"z":-10.0,"isTargetable":true}}""",
                    """{"seq":5,"t":500,"f":10,"lvl":"inf","cat":"enc","ev":"frame.actors","d":{"actors":[{"id":1,"x":0.0,"z":-6.0},{"id":101,"x":0.0,"z":4.0},{"id":102,"x":0.0,"z":-10.0}]}}""",
                    """{"seq":6,"t":1500,"f":30,"lvl":"inf","cat":"combat","ev":"combat.end","d":{"durationMs":1500}}""",
                ]);

                // Run A/B comparison across two strategy presets via /api/replay.
                using var req = new HttpRequestMessage(HttpMethod.Post, "/api/replay")
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(new
                        {
                            moduleKey = "ucob",
                            territoryId = 733u,
                            partyPosition = "D1",
                            strategyPresetId = "game8",
                            compareStrategyPresetId = "moogle",
                            inputKind = "combatlog",
                            inputContent = jsonl,
                            stepMs = 100L,
                            captureFrameTrace = true,
                        }),
                        Encoding.UTF8,
                        "application/json"),
                };
                req.Headers.Add("X-Studio-Token", server.AuthToken);

                using var res = await http.SendAsync(req, ct);
                Assert.Equal(HttpStatusCode.OK, res.StatusCode);
                var replay = JsonSerializer.Deserialize<ReplayApiResponse>(
                    await res.Content.ReadAsStringAsync(ct),
                    JsonOptions);

                Assert.NotNull(replay);
                Assert.True(replay.Ok);
                Assert.Equal("ab", replay.Mode);
                Assert.NotNull(replay.Report);
                Assert.NotNull(replay.Comparison);
                Assert.NotNull(replay.Trace);
                Assert.NotEmpty(replay.Trace.Frames);
                Assert.Equal("ucob", replay.Report.ModuleKey);
            }
        }
        finally
        {
            CleanupTempDir(tempRoot);
        }
    }

    [Fact]
    public async Task WaymarksInspectAndTriReplayEndpointsSupportWithAndWithoutWaymarks()
    {
        var (server, tempRoot) = StartIsolatedServer();
        try
        {
            await using (server)
            {
                server.Start();
                using var http = new HttpClient { BaseAddress = server.BaseUri };
                var ct = TestContext.Current.CancellationToken;

                // 1. GET /api/waymarks resolves built-in UCOB preset
                using var wmRes = await http.GetAsync("/api/waymarks?encounter=ucob&strategy=game8", ct);
                Assert.Equal(HttpStatusCode.OK, wmRes.StatusCode);
                var wmJson = await wmRes.Content.ReadAsStringAsync(ct);
                using (var wmDoc = JsonDocument.Parse(wmJson))
                {
                    Assert.True(wmDoc.RootElement.GetProperty("ok").GetBoolean());
                    Assert.True(wmDoc.RootElement.GetProperty("hasWaymarks").GetBoolean());
                    Assert.Equal("built-in", wmDoc.RootElement.GetProperty("source").GetString());
                }

                // 2. POST /api/waymarks/import accepts Em-Six/FFXIVWaymarkPresets JSON and persists override
                const string presetJson = """
                    {"Name":"Studio Custom","MapID":733,"A":{"X":0,"Y":0,"Z":-14,"ID":0,"Active":true}}
                    """;
                using var impReq = new HttpRequestMessage(HttpMethod.Post, "/api/waymarks/import")
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(new
                        {
                            encounterKey = "ucob",
                            strategyId = "studio-custom",
                            jsonText = presetJson,
                            persist = true,
                        }),
                        Encoding.UTF8,
                        "application/json"),
                };
                impReq.Headers.Add("X-Studio-Token", server.AuthToken);
                using var impRes = await http.SendAsync(impReq, ct);
                Assert.Equal(HttpStatusCode.OK, impRes.StatusCode);

                // 3. Minimal FFLogs JSON for /api/tape/inspect and /api/tri-replay
                const string fflogsJson = """
                    {
                      "reportCode": "STUDIO_T1",
                      "fightId": 1,
                      "encounterId": 1073,
                      "territoryId": 733,
                      "startTime": 0,
                      "endTime": 4000,
                      "kill": true,
                      "actors": [
                        { "id": 1, "gameID": 0, "name": "CleanBlm", "type": "Player", "subType": "BlackMage" },
                        { "id": 2, "gameID": 8159, "name": "Twintania", "type": "Boss", "subType": "Boss" }
                      ],
                      "events": [
                        { "timestamp": 0, "type": "cast", "sourceID": 1, "targetID": 2, "abilityGameID": 141, "sourceResources": { "x": 0, "y": 800, "facing": 0 } },
                        { "timestamp": 3800, "type": "cast", "sourceID": 1, "targetID": 2, "abilityGameID": 141, "sourceResources": { "x": 200, "y": 800, "facing": 0 } }
                      ]
                    }
                    """;

                using var inspectReq = new HttpRequestMessage(HttpMethod.Post, "/api/tape/inspect")
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(new { inputKind = "fflogs", inputContent = fflogsJson, encounterKey = "ucob" }),
                        Encoding.UTF8,
                        "application/json"),
                };
                inspectReq.Headers.Add("X-Studio-Token", server.AuthToken);
                using var inspectRes = await http.SendAsync(inspectReq, ct);
                Assert.Equal(HttpStatusCode.OK, inspectRes.StatusCode);
                using (var inspDoc = JsonDocument.Parse(await inspectRes.Content.ReadAsStringAsync(ct)))
                {
                    Assert.True(inspDoc.RootElement.GetProperty("ok").GetBoolean());
                    Assert.True(inspDoc.RootElement.GetProperty("eligibleTargets").GetArrayLength() >= 1);
                }

                // 4. POST /api/tri-replay with waymarks disabled still succeeds cleanly
                using var triReq = new HttpRequestMessage(HttpMethod.Post, "/api/tri-replay")
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(new
                        {
                            inputKind = "fflogs",
                            inputContent = fflogsJson,
                            encounterKey = "ucob",
                            strategyPresetId = "game8",
                            disableWaymarks = true,
                        }),
                        Encoding.UTF8,
                        "application/json"),
                };
                triReq.Headers.Add("X-Studio-Token", server.AuthToken);
                using var triRes = await http.SendAsync(triReq, ct);
                Assert.Equal(HttpStatusCode.OK, triRes.StatusCode);
                using var triDoc = JsonDocument.Parse(await triRes.Content.ReadAsStringAsync(ct));
                Assert.True(triDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("disabled", triDoc.RootElement.GetProperty("report").GetProperty("waymarkSource").GetString());
            }
        }
        finally
        {
            CleanupTempDir(tempRoot);
        }
    }
}
