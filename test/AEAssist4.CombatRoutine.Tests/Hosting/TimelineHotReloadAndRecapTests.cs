using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework.Localization;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
using AEAssist4.Framework.Windows;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 时间轴热重载、诊断展示、实测复盘缓冲、<see cref="RotationLoadState.Failed"/> 拒载诊断及本地化键对称性回归测试。
/// </summary>
public sealed class TimelineHotReloadAndRecapTests
{
    private const uint TestTerritoryId = 1228;

    private const string ThrowingScriptSource = """
        using System;
        using AEAssist4.CombatRoutine.Contracts;

        namespace TestHotReloadScripts;

        public sealed class FaultyRecapScript : ITimelineScript
        {
            public void OnFightStart(ITimelineScriptContext context) { }
            public void OnPhaseEnter(string phaseId, ITimelineScriptContext context) { }
            public void OnFrame(in CombatFrame frame, ITimelineScriptContext context)
                => throw new InvalidOperationException("simulated script frame failure");
            public void OnFightEnd(ITimelineScriptContext context) { }
        }
        """;

    [Fact]
    public async Task ReloadTimelineReloadsModifiedFilesAndRecoversFromInvalidJson()
    {
        using var dir = new TemporaryDirectory();
        var (encounterPath, encounterHash) = WriteEncounterFile(dir.Path, "m2s");
        var jobPath = WriteJobFile(
            dir.Path,
            "m2s.job.json",
            $$"""
            {
              "schemaVersion": 4,
              "kind": "job",
              "acrId": "bard",
              "encounterId": "m2s",
              "encounterHash": "{{encounterHash}}",
              "rules": [
                {
                  "when": { "kind": "encounter", "fact": "InCombat", "op": "Equal", "value": 1 },
                  "then": [ { "kind": "command", "name": "cmd1" } ],
                  "repeat": "once"
                }
              ]
            }
            """);

        Assert.True(File.Exists(encounterPath));
        await using var harness = await CreateTimelineServiceHarnessAsync(dir.Path);

        // 首帧加载有效时间轴并派发 cmd1。
        harness.StepFrame(inCombat: true, combatElapsedMs: 100);
        Assert.Equal("m2s.job", harness.Service.TimelineStatus.ActiveName);
        Assert.Equal(jobPath, harness.Service.TimelineStatus.ActiveFilePath);
        Assert.Equal(EncounterTimelineLoadOutcome.Loaded, harness.Service.TimelineStatus.LoadOutcome);
        Assert.Null(harness.Service.TimelineStatus.LastDiagnostic);
        Assert.Contains(harness.Dispatcher.Dispatched, static d => d.Name == "cmd1");

        // 磁盘上改成非法字段/校验错误 JSON：不点重载时仍沿用旧轴；调用 ReloadTimeline 后下一帧暴露 InvalidJson 诊断。
        File.WriteAllText(
            jobPath,
            """
            {
              "schemaVersion": 4,
              "kind": "job",
              "acrId": "bard",
              "encounterId": "m2s",
              "encounterHash": "bad-hash-value",
              "rules": []
            }
            """);
        harness.Dispatcher.Dispatched.Clear();
        harness.StepFrame(inCombat: true, combatElapsedMs: 200);
        Assert.Equal(EncounterTimelineLoadOutcome.Loaded, harness.Service.TimelineStatus.LoadOutcome);

        harness.Service.ReloadTimeline();
        harness.StepFrame(inCombat: true, combatElapsedMs: 300);
        Assert.Null(harness.Service.TimelineStatus.ActiveName);
        Assert.Equal(jobPath, harness.Service.TimelineStatus.ActiveFilePath);
        Assert.Equal(EncounterTimelineLoadOutcome.InvalidJson, harness.Service.TimelineStatus.LoadOutcome);
        Assert.False(string.IsNullOrWhiteSpace(harness.Service.TimelineStatus.LastDiagnostic));

        // 修复为合法 JSON（动作改为 cmd2）并再次 ReloadTimeline：恢复为 Loaded 且 LastDiagnostic 清空。
        WriteJobFile(
            dir.Path,
            "m2s.job.json",
            $$"""
            {
              "schemaVersion": 4,
              "kind": "job",
              "acrId": "bard",
              "encounterId": "m2s",
              "encounterHash": "{{encounterHash}}",
              "rules": [
                {
                  "when": { "kind": "encounter", "fact": "InCombat", "op": "Equal", "value": 1 },
                  "then": [ { "kind": "command", "name": "cmd2" } ],
                  "repeat": "once"
                }
              ]
            }
            """);

        harness.Service.ReloadTimeline();
        harness.StepFrame(inCombat: true, combatElapsedMs: 400);
        Assert.Equal("m2s.job", harness.Service.TimelineStatus.ActiveName);
        Assert.Equal(jobPath, harness.Service.TimelineStatus.ActiveFilePath);
        Assert.Equal(EncounterTimelineLoadOutcome.Loaded, harness.Service.TimelineStatus.LoadOutcome);
        Assert.Null(harness.Service.TimelineStatus.LastDiagnostic);
        Assert.Contains(harness.Dispatcher.Dispatched, static d => d.Name == "cmd2");
    }

    [Fact]
    public async Task InvalidReferenceSetsLoadOutcomeAndNonEmptyDiagnostic()
    {
        using var dir = new TemporaryDirectory();
        var (_, encounterHash) = WriteEncounterFile(dir.Path, "m2s");
        var jobPath = WriteJobFile(
            dir.Path,
            "broken-ref.job.json",
            $$"""
            {
              "schemaVersion": 4,
              "kind": "job",
              "acrId": "bard",
              "encounterId": "m2s",
              "encounterHash": "{{encounterHash}}",
              "rules": [
                {
                  "when": { "kind": "encounter", "fact": "InCombat", "op": "Equal", "value": 1 },
                  "then": [ { "kind": "command", "name": "undeclared.command" } ],
                  "repeat": "once"
                }
              ]
            }
            """);

        await using var harness = await CreateTimelineServiceHarnessAsync(dir.Path);
        harness.StepFrame(inCombat: true, combatElapsedMs: 50);

        var status = harness.Service.TimelineStatus;
        Assert.Null(status.ActiveName);
        Assert.Equal(jobPath, status.ActiveFilePath);
        Assert.Equal(EncounterTimelineLoadOutcome.InvalidReference, status.LoadOutcome);
        Assert.False(string.IsNullOrWhiteSpace(status.LastDiagnostic));
        Assert.Contains("undeclared.command", status.LastDiagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public void FightRecapTrackerPreservesChronologicalOrderWithinCapacityAndBuildsMarkdown()
    {
        var tracker = new TimelineFightRecapTracker(capacity: 3);
        tracker.Reset("m2s.job", "bard", TestTerritoryId);

        tracker.RecordPhaseTransition(0, null, "p1");
        tracker.RecordActionDispatched(100, "p1", "mutation", "burst.on");
        tracker.RecordActionDropped(200, "p1", "hk.missing", "unresolved-request-template");
        tracker.RecordScriptTripped(300, "p2", "consecutive exceptions (3)");

        // 容量 3 挤掉最早的 PhaseTransition(0)，保留后 3 条按时间顺序排列。
        Assert.Equal(3, tracker.Count);
        var status = new TimelineRuntimeStatus(
            "m2s.job",
            "C:\\Timelines\\m2s.job.json",
            EncounterTimelineLoadOutcome.Loaded,
            null,
            "p2",
            100,
            TimelineScriptRuntimeState.Tripped,
            "consecutive exceptions (3)",
            "C:\\Timelines",
            tracker.Count);

        var markdown = tracker.BuildMarkdownSummary(status);
        Assert.Contains("# Timeline Fight Recap", markdown, StringComparison.Ordinal);
        Assert.Contains("- Timeline: m2s.job", markdown, StringComparison.Ordinal);
        Assert.Contains("- ACR: bard", markdown, StringComparison.Ordinal);
        Assert.Contains("- Territory: 1228", markdown, StringComparison.Ordinal);
        Assert.Contains("- ScriptState: Tripped (consecutive exceptions (3))", markdown, StringComparison.Ordinal);

        var i1 = markdown.IndexOf("100 | ActionDispatched | p1 | burst.on | mutation", StringComparison.Ordinal);
        var i2 = markdown.IndexOf("200 | ActionDropped | p1 | hk.missing | unresolved-request-template", StringComparison.Ordinal);
        var i3 = markdown.IndexOf("300 | ScriptTripped | p2 | script | consecutive exceptions (3)", StringComparison.Ordinal);
        Assert.True(i1 >= 0 && i2 > i1 && i3 > i2, markdown);

        tracker.Reset("m2s.job", "bard", TestTerritoryId);
        Assert.Equal(0, tracker.Count);
        Assert.Contains("_No events recorded._", tracker.BuildMarkdownSummary(status with { RecapEventCount = 0 }), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ServiceRecapCapturesPhaseActionDropAndScriptTripAndResetsOnNewFight()
    {
        using var dir = new TemporaryDirectory();
        var (_, encounterHash) = WriteEncounterFile(dir.Path, "m2s");

        var jobDir = Path.Combine(dir.Path, "Timelines", "jobs", "1228", "bard");
        var scriptsDir = Path.Combine(jobDir, "scripts");
        Directory.CreateDirectory(scriptsDir);
        File.WriteAllText(Path.Combine(scriptsDir, "Faulty.cs"), ThrowingScriptSource);

        WriteJobFile(
            dir.Path,
            "m2s.job.json",
            $$"""
            {
              "schemaVersion": 4,
              "kind": "job",
              "acrId": "bard",
              "encounterId": "m2s",
              "encounterHash": "{{encounterHash}}",
              "scripts": [ "scripts/Faulty.cs" ],
              "rules": [
                {
                  "when": { "kind": "encounter", "fact": "InCombat", "op": "Equal", "value": 1 },
                  "then": [
                    { "kind": "setting", "mutationKey": "burst.off" },
                    { "kind": "command", "name": "cmd1" },
                    { "kind": "hotkey", "hotkeyKey": "hk.valid" },
                    { "kind": "hotkey", "hotkeyKey": "hk.broken_req" }
                  ],
                  "repeat": "once"
                }
              ]
            }
            """);

        await using var harness = await CreateTimelineServiceHarnessAsync(dir.Path);

        // 第 1-5 帧推进战斗：记录阶段进入 p1、setting/command/hotkey 派发、unresolved-request-template 丢弃、
        // 第 3 帧转入 p2（OnPhaseEnter 重置连续异常计数），第 3-5 帧连续 3 次 OnFrame 异常触发熔断。
        harness.StepFrame(inCombat: true, combatElapsedMs: 50);
        harness.StepFrame(inCombat: true, combatElapsedMs: 150);
        harness.StepFrame(inCombat: true, combatElapsedMs: 300);
        harness.StepFrame(inCombat: true, combatElapsedMs: 400);
        harness.StepFrame(inCombat: true, combatElapsedMs: 500);

        var status = harness.Service.TimelineStatus;
        Assert.Equal(EncounterTimelineLoadOutcome.Loaded, status.LoadOutcome);
        Assert.Equal("p2", status.CurrentPhaseId);
        Assert.Equal(TimelineScriptRuntimeState.Tripped, status.ScriptState);
        Assert.False(string.IsNullOrWhiteSpace(status.ScriptTripReason));
        Assert.True(status.RecapEventCount >= 7);

        var markdown = harness.Service.BuildTimelineRecapMarkdown();
        Assert.Contains("PhaseTransition | p1 | - | p1", markdown, StringComparison.Ordinal);
        Assert.Contains("ActionDispatched | p1 | burst.off | mutation", markdown, StringComparison.Ordinal);
        Assert.Contains("ActionDispatched | p1 | cmd1 | command", markdown, StringComparison.Ordinal);
        Assert.Contains("ActionDispatched | p1 | hk.valid | hotkey", markdown, StringComparison.Ordinal);
        Assert.Contains("ActionDropped | p1 | hk.broken_req | unresolved-request-template", markdown, StringComparison.Ordinal);
        Assert.Contains("PhaseTransition | p2 | p1 | p2", markdown, StringComparison.Ordinal);
        Assert.Contains("ScriptTripped | p2 | script |", markdown, StringComparison.Ordinal);

        // 脱战（RunGeneration 递增）清空旧场次复盘；再次开战从零开始记录新场次。
        harness.StepFrame(inCombat: false, combatElapsedMs: 0);
        Assert.Equal(0, harness.Service.TimelineStatus.RecapEventCount);

        harness.StepFrame(inCombat: true, combatElapsedMs: 0);
        Assert.True(harness.Service.TimelineStatus.RecapEventCount >= 1);
    }

    [Fact]
    public void RotationManagerSnapshotExposesFailedLoadRecordForBrokenAcrFolder()
    {
        using var dir = new TemporaryDirectory();
        var pluginDir = Path.Combine(dir.Path, "bin", "plugin");
        Directory.CreateDirectory(pluginDir);
        var pluginInterface = CreatePluginInterface(new FileInfo(Path.Combine(pluginDir, "AEAssist4.dll")), Path.Combine(dir.Path, "config"));
        using var manager = CreateRotationManager(pluginInterface);

        // 构造一个缺少入口程序集 DLL 的损坏 ACR 目录。
        var brokenDir = Path.Combine(manager.AcrRootDirectory, "BrokenAcr");
        Directory.CreateDirectory(brokenDir);

        manager.ReloadAll();

        var record = Assert.Single(manager.Snapshot.Records, static r => r.FolderName == "BrokenAcr");
        Assert.Equal(RotationLoadState.Failed, record.State);
        Assert.Equal(PackageResultReason.PrepareFailed, record.Reason);
        Assert.False(string.IsNullOrWhiteSpace(record.Message));
    }

    [Fact]
    public void LocalizationFilesContainAllPhase3TimelineAndDiagnosticKeys()
    {
        var repoRoot = LocateRepoRoot();
        var zhPath = Path.Combine(repoRoot, "src", "AEAssist4", "Config", "loc", "zh-cn.json");
        var enPath = Path.Combine(repoRoot, "src", "AEAssist4", "Config", "loc", "en.json");

        Assert.True(File.Exists(zhPath));
        Assert.True(File.Exists(enPath));

        using var zhDoc = JsonDocument.Parse(File.ReadAllText(zhPath));
        using var enDoc = JsonDocument.Parse(File.ReadAllText(enPath));

        string[] requiredKeys =
        [
            "combat.timeline_reload",
            "combat.timeline_open_dir",
            "combat.timeline_copy_recap",
            "combat.timeline_load_error",
            "combat.timeline_script_tripped",
            "combat.dev_acr_failed",
            "combat.diag_timeline_section"
        ];

        foreach (var key in requiredKeys)
        {
            Assert.True(zhDoc.RootElement.TryGetProperty(key, out var zhVal), $"Missing zh-cn key: {key}");
            Assert.False(string.IsNullOrWhiteSpace(zhVal.GetString()), $"Empty zh-cn key: {key}");

            Assert.True(enDoc.RootElement.TryGetProperty(key, out var enVal), $"Missing en key: {key}");
            Assert.False(string.IsNullOrWhiteSpace(enVal.GetString()), $"Empty en key: {key}");
        }
    }

    [Fact]
    public async Task AsyncScriptCompilationMountsScriptViaDispatcherWithoutBlockingDeclarativeTimeline()
    {
        using var dir = new TemporaryDirectory();
        var (_, encounterHash) = WriteEncounterFile(dir.Path, "m2s");

        var jobDir = Path.Combine(dir.Path, "Timelines", "jobs", TestTerritoryId.ToString(), "bard");
        var scriptsDir = Path.Combine(jobDir, "scripts");
        Directory.CreateDirectory(scriptsDir);

        const string sampleScript = """
            using AEAssist4.CombatRoutine.Contracts;

            namespace TestHotReloadScripts;

            public sealed class DeferredMountScript : ITimelineScript
            {
                private bool _issued;

                public void OnFightStart(ITimelineScriptContext context) { }
                public void OnPhaseEnter(string phaseId, ITimelineScriptContext context) { }
                public void OnFrame(in CombatFrame frame, ITimelineScriptContext context)
                {
                    if (!_issued)
                    {
                        _issued = true;
                        context.InvokeCommand("cmd2");
                    }
                }
                public void OnFightEnd(ITimelineScriptContext context) { }
            }
            """;
        File.WriteAllText(Path.Combine(scriptsDir, "Deferred.cs"), sampleScript);

        WriteJobFile(
            dir.Path,
            "m2s.job.json",
            $$"""
            {
              "schemaVersion": 4,
              "kind": "job",
              "acrId": "bard",
              "encounterId": "m2s",
              "encounterHash": "{{encounterHash}}",
              "scripts": [ "scripts/Deferred.cs" ],
              "rules": [
                {
                  "when": { "kind": "encounter", "fact": "InCombat", "op": "Equal", "value": 1 },
                  "then": [ { "kind": "command", "name": "cmd1" } ],
                  "repeat": "once"
                }
              ]
            }
            """);

        var frameworkDispatcher = new FrameworkDispatcher();
        frameworkDispatcher.MarkFrameworkThread();

        await using var harness = await CreateTimelineServiceHarnessAsync(dir.Path, frameworkDispatcher);

        // 首帧声明式时间轴必须立刻就绪并派发 cmd1，不等待冷 Roslyn 编译；脚本此时尚未挂载。
        harness.StepFrame(inCombat: true, combatElapsedMs: 50);
        Assert.Equal("m2s.job", harness.Service.TimelineStatus.ActiveName);
        Assert.Equal(EncounterTimelineLoadOutcome.Loaded, harness.Service.TimelineStatus.LoadOutcome);
        Assert.Equal(TimelineScriptRuntimeState.None, harness.Service.TimelineStatus.ScriptState);
        Assert.Contains(harness.Dispatcher.Dispatched, static d => d.Name == "cmd1");
        Assert.DoesNotContain(harness.Dispatcher.Dispatched, static d => d.Name == "cmd2");

        // 轮询排空框架线程调度器直至后台编译完成并挂载脚本。
        for (var i = 0; i < 400 && harness.Service.TimelineStatus.ScriptState != TimelineScriptRuntimeState.Active; i++)
        {
            await Task.Delay(25, TestContext.Current.CancellationToken);
            frameworkDispatcher.OnFrameworkUpdate();
        }

        Assert.Equal(TimelineScriptRuntimeState.Active, harness.Service.TimelineStatus.ScriptState);

        harness.Dispatcher.Dispatched.Clear();
        harness.StepFrame(inCombat: true, combatElapsedMs: 150);
        Assert.Contains(harness.Dispatcher.Dispatched, static d => d.Name == "cmd2");
    }

    [Fact]
    public async Task AsyncScriptCompilationCancelsAndDisposesStaleCompileOnReload()
    {
        using var dir = new TemporaryDirectory();
        var (_, encounterHash) = WriteEncounterFile(dir.Path, "m2s");

        var jobDir = Path.Combine(dir.Path, "Timelines", "jobs", TestTerritoryId.ToString(), "bard");
        var scriptsDir = Path.Combine(jobDir, "scripts");
        Directory.CreateDirectory(scriptsDir);

        const string scriptA = """
            using AEAssist4.CombatRoutine.Contracts;

            namespace TestHotReloadScripts;

            public sealed class StaleScriptA : ITimelineScript
            {
                public void OnFightStart(ITimelineScriptContext context) { }
                public void OnPhaseEnter(string phaseId, ITimelineScriptContext context) { }
                public void OnFrame(in CombatFrame frame, ITimelineScriptContext context) => context.InvokeCommand("cmd1");
                public void OnFightEnd(ITimelineScriptContext context) { }
            }
            """;

        const string scriptB = """
            using AEAssist4.CombatRoutine.Contracts;

            namespace TestHotReloadScripts;

            public sealed class FreshScriptB : ITimelineScript
            {
                private bool _issued;

                public void OnFightStart(ITimelineScriptContext context) { }
                public void OnPhaseEnter(string phaseId, ITimelineScriptContext context) { }
                public void OnFrame(in CombatFrame frame, ITimelineScriptContext context)
                {
                    if (!_issued)
                    {
                        _issued = true;
                        context.InvokeCommand("cmd2");
                    }
                }
                public void OnFightEnd(ITimelineScriptContext context) { }
            }
            """;

        File.WriteAllText(Path.Combine(scriptsDir, "ScriptA.cs"), scriptA);
        File.WriteAllText(Path.Combine(scriptsDir, "ScriptB.cs"), scriptB);

        WriteJobFile(
            dir.Path,
            "m2s.job.json",
            $$"""
            {
              "schemaVersion": 4,
              "kind": "job",
              "acrId": "bard",
              "encounterId": "m2s",
              "encounterHash": "{{encounterHash}}",
              "scripts": [ "scripts/ScriptA.cs" ],
              "rules": []
            }
            """);

        var frameworkDispatcher = new FrameworkDispatcher();
        frameworkDispatcher.MarkFrameworkThread();

        await using var harness = await CreateTimelineServiceHarnessAsync(dir.Path, frameworkDispatcher);

        // 首帧触发 ScriptA 后台编译后，不等其完成便切换到 ScriptB 并重载。
        harness.StepFrame(inCombat: true, combatElapsedMs: 50);

        WriteJobFile(
            dir.Path,
            "m2s.job.json",
            $$"""
            {
              "schemaVersion": 4,
              "kind": "job",
              "acrId": "bard",
              "encounterId": "m2s",
              "encounterHash": "{{encounterHash}}",
              "scripts": [ "scripts/ScriptB.cs" ],
              "rules": []
            }
            """);

        harness.Service.ReloadTimeline();
        harness.StepFrame(inCombat: true, combatElapsedMs: 100);

        // 排空后仅允许最新代次的 ScriptB 挂载并执行 cmd2，旧代次 ScriptA 的 cmd1 绝不可出现。
        for (var i = 0; i < 400 && harness.Service.TimelineStatus.ScriptState != TimelineScriptRuntimeState.Active; i++)
        {
            await Task.Delay(25, TestContext.Current.CancellationToken);
            frameworkDispatcher.OnFrameworkUpdate();
        }

        Assert.Equal(TimelineScriptRuntimeState.Active, harness.Service.TimelineStatus.ScriptState);

        // 继续多等一小段以确认即便旧任务晚到入队也被代次守卫丢弃，不会覆盖 ScriptB。
        await Task.Delay(100, TestContext.Current.CancellationToken);
        frameworkDispatcher.OnFrameworkUpdate();

        harness.Dispatcher.Dispatched.Clear();
        harness.StepFrame(inCombat: true, combatElapsedMs: 200);
        Assert.Contains(harness.Dispatcher.Dispatched, static d => d.Name == "cmd2");
        Assert.DoesNotContain(harness.Dispatcher.Dispatched, static d => d.Name == "cmd1");
    }

    // ─────────────────────────── 夹具与辅助 ───────────────────────────

    private static (string EncounterPath, string EncounterHash) WriteEncounterFile(string configRoot, string id)
    {
        const string encounterJson = """
            {
              "schemaVersion": 4,
              "kind": "encounter",
              "id": "m2s",
              "schedule": {
                "lengthMs": 120000,
                "phaseGraph": {
                  "initialPhaseId": "p1",
                  "phases": [
                    {
                      "id": "p1",
                      "transitions": [
                        {
                          "targetPhaseId": "p2",
                          "priority": 10,
                          "trigger": { "kind": "time", "atMs": 200 }
                        }
                      ]
                    },
                    {
                      "id": "p2"
                    }
                  ]
                }
              }
            }
            """;

        var encDir = Path.Combine(configRoot, "Timelines", "encounters", "default");
        Directory.CreateDirectory(encDir);
        var encPath = Path.Combine(encDir, id + ".encounter.json");
        File.WriteAllText(encPath, encounterJson);

        using var doc = JsonDocument.Parse(encounterJson);
        var schedule = TimelineScheduleReader.Read(doc.RootElement.GetProperty("schedule"), encPath);
        return (encPath, TimelineScheduleHash.Of(schedule));
    }

    private static string WriteJobFile(string configRoot, string fileName, string content)
    {
        var jobDir = Path.Combine(configRoot, "Timelines", "jobs", TestTerritoryId.ToString(), "bard");
        Directory.CreateDirectory(jobDir);
        var path = Path.Combine(jobDir, fileName);
        File.WriteAllText(path, content);
        return path;
    }

    private static async Task<TimelineServiceHarness> CreateTimelineServiceHarnessAsync(
        string configDir,
        FrameworkDispatcher? frameworkDispatcher = null)
    {
        var pluginDir = Path.Combine(configDir, "plugin");
        Directory.CreateDirectory(pluginDir);
        var pluginInterface = CreatePluginInterface(
            new FileInfo(Path.Combine(pluginDir, "AEAssist4.dll")),
            configDir);
        var source = new MutableSnapshotSource();
        var config = new Configuration { Probe = new ProbeSettings { Enabled = false } };
        var actions = CombatRoutineServiceStubs.Action();
        var auras = DispatchProxyStub.Create<IMemApiAura>((method, _) =>
            method.Name == "IsInCombat" ? source.InCombat : DispatchProxyStub.Default(method.ReturnType));
        var client = CombatRoutineServiceStubs.Client();

        var service = new CombatRoutineService(
            actions,
            auras,
            client,
            source,
            config,
            pluginInterface,
            new EncounterTimelineLoader(pluginInterface),
            new CombatTimelineService(),
            new WorldProbe(config, actions, auras),
            frameworkDispatcher: frameworkDispatcher);
        service.IsEnabled = true;

        var identity = new RotationIdentity(new("package"), new("bard"));
        var rotation = new TestRotation(
            [new Command("cmd1"), new Command("cmd2")]);
        var uiService = new RotationUiService();
        var uiDefinition = new RotationUi(
            [],
            [],
            [
                new RotationHotkey("hk.valid", "hotkey.valid", new(65), new Binding(BindingKind.Command, "cmd1"))
            ]);
        var uiSession = uiService.CreateSession(
            identity,
            rotation.SessionKey,
            Path.Combine(configDir, "settings"),
            uiDefinition,
            new HashSet<string>(["cmd1", "cmd2"], StringComparer.Ordinal));
        uiService.SetCurrent(uiSession);

        var extendedDefinition = uiDefinition with
        {
            Hotkeys =
            [
                .. uiDefinition.Hotkeys,
                new RotationHotkey("hk.broken_req", "hotkey.broken_req", new(66), new Binding(BindingKind.PriorityRequest, "missing.template"))
            ]
        };
        var wrappedUi = new OverrideDefinitionUiSession(uiSession, extendedDefinition);

        ((ICombatRoutineHost)service).SetCurrentRotation(
            new LoadedRotation("package", "package.dll", rotation, wrappedUi, identity, rotation.SessionKey));

        var dispatcher = new RecordingDispatcher();
        var input = new RecordingInput
        {
            State = new(
                IsFocused: true,
                IsTyping: false,
                IsPaused: false,
                InCombat: false,
                PressedKeys: new HashSet<int>(),
                Control: false,
                Shift: false,
                Alt: false)
        };
        var hotkeys = new CombatRoutineHotkeys(uiService, dispatcher, input, new HotkeyCapture());
        var interpreter = new TimelineInterpreter();

        return new TimelineServiceHarness(service, source, hotkeys, interpreter, dispatcher, uiSession);
    }

    private sealed class TimelineServiceHarness(
        CombatRoutineService service,
        MutableSnapshotSource source,
        CombatRoutineHotkeys hotkeys,
        TimelineInterpreter interpreter,
        RecordingDispatcher dispatcher,
        IRotationUiSession uiSession) : IAsyncDisposable
    {
        public CombatRoutineService Service { get; } = service;
        public RecordingDispatcher Dispatcher { get; } = dispatcher;

        public void StepFrame(bool inCombat, long combatElapsedMs)
        {
            source.NowMs += 100;
            source.InCombat = inCombat;
            source.CombatElapsedMs = inCombat ? combatElapsedMs : null;
            Service.ProcessFrame(hotkeys, interpreter, Dispatcher);
        }

        public async ValueTask DisposeAsync()
        {
            Service.Dispose();
            await uiSession.DisposeAsync();
        }
    }

    private sealed class MutableSnapshotSource : ICombatFrameSnapshotSource
    {
        public long NowMs { get; set; } = 1000;
        public bool InCombat { get; set; }
        public long? CombatElapsedMs { get; set; }
        public uint TerritoryId { get; set; } = TestTerritoryId;

        public long MonotonicTimeMs => NowMs;
        public CombatFrameHeader ReadHeader(long sampledAtMs) => new(sampledAtMs, TerritoryId, 1);
        public PlayerSnapshot? ReadPlayer() => new(1, JobId.Bard, 100, default, 0, 100, 100, 10_000, 10_000, IsDead: false, InCombat: InCombat);
        public bool TryCopyEntities(Span<EntitySnapshot> destination, out int count) { count = 0; return true; }
        public bool TryCopyParty(Span<PartyMemberSnapshot> destination, out int count) { count = 0; return true; }
        public bool TryCopyStatuses(Span<StatusSnapshot> destination, out int count) { count = 0; return true; }
        public int CopyEvents(long startExclusiveMs, long endInclusiveMs, Span<CombatEvent> destination, out EventLoss loss)
        {
            loss = new(EventLossKind.Complete, null);
            return 0;
        }
        public bool TryReadEncounter(out EncounterSnapshot encounter)
        {
            encounter = new(
                InCombat,
                CombatElapsedMs,
                null,
                TerritoryId,
                1,
                DutyState.InProgress,
                1,
                false,
                true,
                false,
                100);
            return true;
        }
    }

    private sealed class OverrideDefinitionUiSession(IRotationUiSession inner, RotationUi definitionOverride) : IRotationUiSession
    {
        public SettingsOwner Owner => inner.Owner;
        public PackageSessionKey SessionKey => inner.SessionKey;
        public RotationUi Definition => definitionOverride;
        public ActionCatalog Catalog => inner.Catalog;
        public RotationUiSnapshot Snapshot => inner.Snapshot;
        public RotationUiPersistence Persistence => inner.Persistence;
        public IReadOnlyList<AuthoringMigrationDiagnostic> MigrationDiagnostics => inner.MigrationDiagnostics;
        public bool SetControl(string key, SettingValue value) => inner.SetControl(key, value);
        public bool SetSetting(string key, SettingValue value) => inner.SetSetting(key, value);
        public bool ApplyMutation(string key) => inner.ApplyMutation(key);
        public bool ApplyPreset(string key) => inner.ApplyPreset(key);
        public bool IsApplicable(string key) => inner.IsApplicable(key);
        public bool SetHotkey(string key, bool enabled, HotkeyChord chord) => inner.SetHotkey(key, enabled, chord);
        public bool ClearHotkey(string key) => inner.ClearHotkey(key);
        public (bool Enabled, HotkeyChord Chord) ReadHotkey(string key) => inner.ReadHotkey(key);
        public HostPreferenceRead ReadPreference(HostPreferenceKey key, SettingValueKind kind) => inner.ReadPreference(key, kind);
        public bool SetPreference(HostPreferenceKey key, SettingValue value) => inner.SetPreference(key, value);
        public void PublishFrame() => inner.PublishFrame();
        public HotkeyDispatch EvaluateHotkey(HostInputState input) => inner.EvaluateHotkey(input);
        public bool EvaluateHotkeys(HostInputState input, Func<HotkeyDispatch, bool> dispatch) => inner.EvaluateHotkeys(input, dispatch);
        public IReadOnlyDictionary<string, SettingValue> ContractSettings => inner.ContractSettings;
        public IReadOnlyList<OverlayPane> Panes => inner.Panes;
        public OverlayLayout OverlayLayout => inner.OverlayLayout;
        public bool ApplyOverlayLayout(OverlayLayout mutated) => inner.ApplyOverlayLayout(mutated);
        public bool InvokeHotkey(string key, Func<HotkeyDispatch, bool> dispatch) => inner.InvokeHotkey(key, dispatch);
        public void Close() => inner.Close();
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    private sealed class TestRotation(IReadOnlyList<Command> namedCommands) : IRotationCallbackHost
    {
        public string Name => "timeline-test";
        public string Author => "test";
        public IReadOnlyList<JobId> SupportedJobs => [JobId.Bard];
        public IReadOnlyList<Command> NamedCommands { get; } = namedCommands;
        public PackageSessionKey SessionKey { get; } = PackageSessionKey.Create("timeline-test");
        public IReadOnlyDictionary<string, SettingValue>? SettingsValues { get; set; }
        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch) => ResolverResult.NoDecision;
        public void Dispose() { }
    }

    private static RotationManager CreateRotationManager(IDalamudPluginInterface pluginInterface)
    {
        var combatRoutine = (CombatRoutineService)RuntimeHelpers.GetUninitializedObject(typeof(CombatRoutineService));
        typeof(CombatRoutineService).GetField("_execution", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(combatRoutine, new CombatScheduler());
        typeof(CombatRoutineService).GetField("_frames", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(combatRoutine, new CombatFramePublisher(new MutableSnapshotSource(), new TargetMemory()));
        typeof(CombatRoutineService).GetField("_rejections", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(combatRoutine, new TargetRejectionMemory());
        typeof(CombatRoutineService).GetField("_targetAdmissionLog", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(combatRoutine, new TargetSelectionLog());

        var client = DispatchProxyStub.Create<IMemApiClient>((method, _) =>
            method.Name == "get_CurrentJob" ? (JobId?)JobId.Bard : DispatchProxyStub.Default(method.ReturnType));
        var commands = DispatchProxyStub.Create<ICommandManager>((method, _) =>
            method.Name is "AddHandler" or "RemoveHandler" ? false : DispatchProxyStub.Default(method.ReturnType));
        var chatGui = DispatchProxyStub.Create<IChatGui>((method, _) => DispatchProxyStub.Default(method.ReturnType));
        var toastGui = DispatchProxyStub.Create<IToastGui>((method, _) => DispatchProxyStub.Default(method.ReturnType));
        var services = new ServiceCollection().AddSingleton<IClock>(new Clock()).BuildServiceProvider();

        return new RotationManager(
            combatRoutine,
            client,
            new RotationUiService(),
            new StubLocalization(),
            pluginInterface,
            commands,
            chatGui,
            toastGui,
            new Configuration(),
            services,
            new TimelineInterpreter());
    }

    private static IDalamudPluginInterface CreatePluginInterface(FileInfo assemblyLocation, string configDir)
    {
        Directory.CreateDirectory(configDir);
        return DispatchProxyStub.Create<IDalamudPluginInterface>((method, _) => method.Name switch
        {
            "get_AssemblyLocation" => assemblyLocation,
            "GetPluginConfigDirectory" => configDir,
            "SavePluginConfig" => null,
            "get_UiLanguage" => "en",
            _ => DispatchProxyStub.Default(method.ReturnType)
        });
    }

    private static string LocateRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AEAssist4.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException($"AEAssist4.sln not found above {AppContext.BaseDirectory}");
    }
}
