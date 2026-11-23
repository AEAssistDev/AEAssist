using System.Reflection;
using System.Text.Json;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;

using AEAssist4.Config;
using AEAssist4.Framework.Log;
using Dalamud.Plugin.Services;
using Xunit;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.Windows;
using AEAssist4.Framework.Services;
using AEAssist4.Simulation;

namespace AEAssist4.CombatRoutine.Tests;

// 作者面板与服务面：配置读写、写入失败可见性、热键与浮层的接线。
//
// 与 `OverlayHotkeyInvocationTests` / `DebugRpcEndToEndTests` / `DebugRpcSettingsTests` 同一个
// collection：本类有几条测试把进程级的 `CoreLogger` Dalamud 双写目标（`SetDalamudLog`，静态字段）
// 换成录制替身来断言写入失败的日志原文，而那几个类也碰同一个字段（各自装录制替身，或者经
// `CoreEntry.Initialize` 换掉它）。不同 collection 的测试类默认并行（本工程没有
// `xunit.runner.json`），撞上就是假红——录制器被换掉、Error 断言落空。同一个 collection 保证不并行。
[Collection("CoreLogger Dalamud sink")]
public sealed class RotationUiTests
{
    [Fact]
    public async Task AtomicStoreRecoversBackupAndRejectsUnknownEnvelopeFields()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "state.json");
        await using var store = new AtomicJsonStore<TestPayload>(path, 1, new("default"));
        await store.SaveAsync(new("one"), 1, TestContext.Current.CancellationToken);
        await store.SaveAsync(new("two"), 2, TestContext.Current.CancellationToken);
        var invalid = "{\"formatVersion\":1,\"revision\":3,\"payload\":{\"value\":\"bad\"},\"extra\":true}";
        await File.WriteAllTextAsync(path, invalid, TestContext.Current.CancellationToken);

        var loaded = await store.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal(AtomicJsonRecoveryKind.Backup, loaded.Recovery);
        Assert.Equal("one", loaded.Payload.Value);
        using var envelope = JsonDocument.Parse(await File.ReadAllTextAsync(path + ".bak", TestContext.Current.CancellationToken));
        Assert.Equal(["formatVersion", "revision", "payload"], envelope.RootElement.EnumerateObject().Select(x => x.Name).ToArray());
    }

    [Fact]
    public void AtomicStoreMigrationIsPureAndStepwise()
    {
        var input = new TestPayload("a");
        IReadOnlyDictionary<int, Func<TestPayload, TestPayload>> migrations = new Dictionary<int, Func<TestPayload, TestPayload>> { [1] = value => value with { Value = value.Value + "b" }, [2] = value => value with { Value = value.Value + "c" } };
        Assert.Equal(new TestPayload("abc"), AtomicJsonStore<TestPayload>.Migrate(input, 1, 3, migrations));
        Assert.Equal(new TestPayload("abc"), AtomicJsonStore<TestPayload>.Migrate(input, 1, 3, migrations));
        Assert.Equal("a", input.Value);
    }

    [Fact]
    public async Task AtomicStoreBoundsFailuresCoalescesUpdatesAndDrainsOnClose()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "state.json");
        await using (var store = new AtomicJsonStore<TestPayload>(path, 1, new("default")))
        {
            for (var revision = 1; revision <= 100; revision++)
                Assert.Equal(AtomicJsonSaveKind.Accepted, store.QueueSave(new(revision.ToString()), revision, TestContext.Current.CancellationToken).Kind);
            Assert.Equal(AtomicJsonSaveKind.RejectedStale, store.QueueSave(new("stale"), 99, TestContext.Current.CancellationToken).Kind);
            await store.DrainAsync();
        }

        await using (var reopened = new AtomicJsonStore<TestPayload>(path, 1, new("default")))
        {
            var loaded = await reopened.LoadAsync(TestContext.Current.CancellationToken);
            Assert.Equal("100", loaded.Payload.Value);
        }

        var rejectedPath = Path.Combine(directory.Path, "blocked");
        Directory.CreateDirectory(rejectedPath);
        await using (var rejected = new AtomicJsonStore<TestPayload>(rejectedPath, 1, new("default")))
        {
            rejected.QueueSave(new("nope"), 1, TestContext.Current.CancellationToken);
            await rejected.DrainAsync();
            Assert.True(rejected.State.HasFailure);
            Assert.Equal(1, rejected.State.LastFailedRevision);
        }
    }

    [Fact]
    public async Task AtomicStoreRejectsWritesRacingWithCloseAndRecoversLater()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "state.json");
        var store = new AtomicJsonStore<TestPayload>(path, 1, new("default"));
        store.QueueSave(new("saved"), 1, TestContext.Current.CancellationToken);
        var close = store.DisposeAsync().AsTask();
        var result = store.QueueSave(new("late"), 2, TestContext.Current.CancellationToken);
        await close;
        Assert.Equal(AtomicJsonSaveKind.RejectedClosed, result.Kind);

        await using var reopened = new AtomicJsonStore<TestPayload>(path, 1, new("default"));
        Assert.Equal("saved", (await reopened.LoadAsync(TestContext.Current.CancellationToken)).Payload.Value);
        reopened.QueueSave(new("recovered"), 2, TestContext.Current.CancellationToken);
        await reopened.DrainAsync();
        Assert.Equal("recovered", (await reopened.LoadAsync(TestContext.Current.CancellationToken)).Payload.Value);
    }

    [Fact]
    public async Task SnapshotIsFrameBoundTypedAndMergedIntoContractSettings()
    {
        using var directory = new TemporaryDirectory();
        var identity = new RotationIdentity(new("package"), new("rotation"));
        var definition = Definition();
        var service = new RotationUiService();
        await using var session = service.CreateSession(identity, PackageSessionKey.Create("rotation"), directory.Path, definition, new HashSet<string> { "command" });
        var frame = session.Snapshot.Controls;
        var contracted = session.ContractSettings;
        Assert.True(session.SetControl("enabled", SettingValue.FromBool(false)));
        Assert.True(frame.Read("enabled", SettingValueKind.Bool).Value.Bool);
        session.PublishFrame();
        Assert.False(session.Snapshot.Controls.Read("enabled", SettingValueKind.Bool).Value.Bool);
        Assert.Equal(SettingReadStatus.WrongKind, session.Snapshot.Controls.Read("enabled", SettingValueKind.OptionKey).Kind);
        // 契约设置也是按帧绑定的：旧引用还停在上一帧，新引用才看得到改动。
        Assert.True(contracted["enabled"].Bool);
        Assert.False(session.ContractSettings["enabled"].Bool);
        // 合并后的契约设置：控件 + 设定共用一个字典。
        Assert.Equal("a", session.ContractSettings["mode"].Text);
    }

    [Fact]
    public async Task SettingsPublishedOnUpdateWithoutAPlayerSnapshot()
    {
        using var directory = new TemporaryDirectory();
        var world = new SimulatedCombatWorld();
        world.SetSourceLoss(true);
        var configuration = new Configuration { Probe = new ProbeSettings { Enabled = false } };
        var actions = CombatRoutineServiceStubs.Action();
        var auras = CombatRoutineServiceStubs.Aura();
        var routine = new CombatRoutineService(actions, auras, CombatRoutineServiceStubs.Client(), world,
            configuration, CombatRoutineServiceStubs.PluginInterface(), new EncounterTimelineLoader(), null,
            new WorldProbe(configuration, actions, auras));
        var rotation = new HarnessRotation([], _ => ResolverResult.NoDecision);
        var identity = new RotationIdentity(new("package"), new("rotation"));
        var ui = new RotationUiService();
        var definition = new RotationUi([], [new("offline", "demo.offline", UiControlKind.Toggle, SettingValue.FromBool(false))], []);
        await using var session = ui.CreateSession(identity, rotation.SessionKey, directory.Path, definition, new HashSet<string>());
        ((ICombatRoutineHost)routine).SetCurrentRotation(new("package", "package.dll", rotation, session, identity, rotation.SessionKey));
        ui.SetCurrent(session);
        var dispatcher = new RecordingDispatcher();
        var input = new RecordingInput
        {
            State = new(IsFocused: true, IsTyping: false, IsPaused: false, InCombat: false,
                PressedKeys: new HashSet<int>(), Control: false, Shift: false, Alt: false),
        };
        var hotkeys = new CombatRoutineHotkeys(ui, dispatcher, input, new HotkeyCapture());

        var previous = session.Snapshot.Settings;
        Assert.True(session.SetSetting("offline", SettingValue.FromBool(true)));
        Assert.False(session.Snapshot.Settings.Read("offline", SettingValueKind.Bool).Value.Bool);

        routine.ProcessFrame(hotkeys, new TimelineInterpreter(), dispatcher);

        Assert.Equal(1, routine.Snapshot.PublishDiagnostics.SkippedNoPlayer);
        Assert.False(previous.Read("offline", SettingValueKind.Bool).Value.Bool);
        Assert.True(session.Snapshot.Settings.Read("offline", SettingValueKind.Bool).Value.Bool);
        Assert.True(Assert.IsAssignableFrom<IReadOnlyDictionary<string, SettingValue>>(rotation.SettingsValues)["offline"].Bool);
    }

    [Fact]
    public void InvalidStandardSchemasAreRejectedAtomically()
    {
        using var directory = new TemporaryDirectory();
        var service = new RotationUiService();
        var commands = new HashSet<string> { "command" };
        Assert.Throws<ArgumentException>(() => service.CreateSession(new(new("p"), new("r")), PackageSessionKey.Create("rotation"), directory.Path, new([new("x", "x", UiControlKind.Slider, SettingValue.FromFiniteDouble(2), Minimum: 3, Maximum: 1)], [], []), commands));
        Assert.Throws<ArgumentException>(() => service.CreateSession(new(new("p"), new("r")), PackageSessionKey.Create("rotation"), directory.Path, new([new("x", "x", UiControlKind.Select, SettingValue.FromOptionKey("missing"), [new("a", "a")])], [], []), commands));
        Assert.Throws<ArgumentException>(() => service.CreateSession(new(new("p"), new("r")), PackageSessionKey.Create("rotation"), directory.Path, Definition() with { Controls = [new("run", "run", UiControlKind.Button, Binding: new(BindingKind.Mutation, "missing"))] }, commands));
    }

    [Fact]
    public async Task HotkeysUseOnlyBindingsAndHostContext()
    {
        using var directory = new TemporaryDirectory();
        var service = new RotationUiService();
        await using var session = service.CreateSession(new(new("package"), new("rotation")), PackageSessionKey.Create("rotation"), directory.Path, Definition(), new HashSet<string> { "command" });
        Assert.Equal(HotkeyDispatchKind.None, session.EvaluateHotkey(Input(65, typing: true, now: 1_000)).Kind);
        session.EvaluateHotkey(Input(0, now: 1_100));
        var dispatch = session.EvaluateHotkey(Input(65, control: true, now: 1_200));
        Assert.Equal(HotkeyDispatchKind.NamedCommand, dispatch.Kind);
        Assert.Equal("command", dispatch.Name);
        Assert.True(session.SetHotkey("command", true, new(66, Shift: true)));
        Assert.Equal(HotkeyDispatchKind.None, session.EvaluateHotkey(Input(65, control: true, now: 1_300)).Kind);
        // 键位换过之后再按要跨过 1 秒保底（同一个热键 key 共用一份计时）。
        Assert.Equal(HotkeyDispatchKind.NamedCommand, session.EvaluateHotkey(Input(66, shift: true, now: 2_300)).Kind);
        Assert.Throws<ArgumentException>(() => service.CreateSession(new(new("package"), new("invalid")), PackageSessionKey.Create("rotation"), directory.Path, Definition() with { Hotkeys = [new("bad", "bad", new(66), new(BindingKind.Command, "missing"))] }, new HashSet<string>()));
    }

    [Fact]
    public async Task HotkeyOverridePersistsAndIsUsedByReloadedSession()
    {
        using var directory = new TemporaryDirectory();
        var identity = new RotationIdentity(new("package"), new("rotation"));
        var service = new RotationUiService();
        var session = service.CreateSession(identity, PackageSessionKey.Create("rotation"), directory.Path, Definition(), new HashSet<string> { "command" });
        Assert.True(session.SetHotkey("command", true, new(66, Shift: true)));
        await session.DisposeAsync();

        await using var reloaded = service.CreateSession(identity, PackageSessionKey.Create("rotation"), directory.Path, Definition(), new HashSet<string> { "command" });
        var dispatch = default(HotkeyDispatch);
        for (var attempt = 0; attempt < 100 && dispatch.Kind == HotkeyDispatchKind.None; attempt++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
            reloaded.PublishFrame();
            dispatch = reloaded.EvaluateHotkey(Input(66, shift: true));
        }

        Assert.Equal(HotkeyDispatchKind.NamedCommand, dispatch.Kind);
        Assert.Equal(HotkeyDispatchKind.None, reloaded.EvaluateHotkey(Input(65, control: true)).Kind);
    }

    // 配置写入失败必须可见。`QueueSave` 若在写入之前就返回 Accepted，真实 I/O 错误就只落到一个
    // 没有读取方的 `HasFailure` 上——用户改了设置、界面没反应、重启后设置回退，而日志一行都没有。
    [Fact]
    public async Task AFailedConfigWriteBecomesObservable()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "rotation-control-panel.json");
        // 让目标路径写不进去：建一个同名目录占住它。临时文件照写，最后的 File.Move 必失败
        // （异常类型见下面断言）。
        Directory.CreateDirectory(path);

        var log = new RecordingPluginLog();
        CoreLogger.SetDalamudLog(log.Log);
        var session = new RotationUiService().CreateSession(new(new("package"), new("rotation")), PackageSessionKey.Create("rotation"), directory.Path, Definition(), new HashSet<string> { "command" });

        // 用户改了一个值：`SetControl` 返回 true 只代表"值合法且已入队"，不代表落盘成功；
        // 内存快照里立刻就是新值。这个语义不要动（它正是"改完看起来一切正常"的来源），
        // 这条只把"其实没写进去"变成看得见的事实。
        Assert.True(session.SetControl("enabled", SettingValue.FromBool(false)));
        session.PublishFrame();
        Assert.False(session.Snapshot.Controls.Read("enabled", SettingValueKind.Bool).Value.Bool);

        // DisposeAsync 是排空已接受写入的边界，跑完之后失败一定已经记进 store 状态。
        await session.DisposeAsync();

        var controls = session.Persistence.Controls;
        Assert.True(controls.HasFailure, "写入失败没有出现在会话暴露的 Persistence 上。");
        Assert.Equal(nameof(IOException), controls.LastFailure);
        Assert.Equal(1, controls.LastFailedRevision);
        // 失败按文件记账：另外三个文件没被牵连，面板也不该说它们失败。
        Assert.False(session.Persistence.Settings.HasFailure);

        // 状态由"无失败"翻成"有失败"时必须打一条 Error，且带文件路径与异常类型：这是用户
        // 唯一的线索（界面上的提示只说"见日志"）。
        var line = Assert.Single(log.ErrorsMatching(path));
        Assert.Contains(nameof(IOException), line, StringComparison.Ordinal);
    }

    // 失败只报一次：同一种失败反复重试不刷屏；但换了一种失败必须再报——用"已经失败过"的
    // 布尔位挡日志，会把第二次不同的失败一起吞掉。
    [Fact]
    public async Task RepeatedFailuresDoNotFloodTheLogButADifferentFailureIsReported()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "state.json");
        Directory.CreateDirectory(path);

        var log = new RecordingPluginLog();
        CoreLogger.SetDalamudLog(log.Log);
        await using var store = new AtomicJsonStore<FlakyPayload>(path, 1, new("default"));

        store.QueueSave(new("one"), 1, TestContext.Current.CancellationToken);
        await store.DrainAsync();
        store.QueueSave(new("two"), 2, TestContext.Current.CancellationToken);
        await store.DrainAsync();
        // 两次同类型失败共一条 Error（第二次只降到 Debug，Release 构建里根本不收）。
        var first = Assert.Single(log.ErrorsMatching(path));
        Assert.Contains(nameof(IOException), first, StringComparison.Ordinal);

        // payload 自引用 → 序列化当场抛 JsonException，它是另一种失败，必须再报一条。
        var cyclic = new FlakyPayload("three");
        cyclic.Self = cyclic;
        store.QueueSave(cyclic, 3, TestContext.Current.CancellationToken);
        await store.DrainAsync();

        var lines = log.ErrorsMatching(path);
        Assert.Equal(2, lines.Length);
        Assert.Contains(nameof(JsonException), lines[1], StringComparison.Ordinal);
        Assert.Equal(nameof(JsonException), store.State.LastFailure);
    }

    // 两个文件各自第一次失败：去重不是"这个进程报过 IOException 了"，而是每个 store 一份状态，
    // 所以两条 Error、一条一个路径。这条钉的是"换了一个文件"也算一次新的失败——把门控做成进程级的
    // 一次性集合（或者哪天把 `_state` 变成共享的）会当场变红。
    [Fact]
    public async Task TwoFilesFailingWithTheSameExceptionEachGetTheirOwnErrorLine()
    {
        using var directory = new TemporaryDirectory();
        var controlPanel = Path.Combine(directory.Path, RotationUiService.ControlPanelFile);
        var privateSettings = Path.Combine(directory.Path, RotationUiService.PrivateSettingsFile);
        Directory.CreateDirectory(controlPanel);
        Directory.CreateDirectory(privateSettings);

        var log = new RecordingPluginLog();
        CoreLogger.SetDalamudLog(log.Log);
        await using var controls = new AtomicJsonStore<TestPayload>(controlPanel, 1, new("default"));
        await using var settings = new AtomicJsonStore<TestPayload>(privateSettings, 1, new("default"));

        controls.QueueSave(new("one"), 1, TestContext.Current.CancellationToken);
        await controls.DrainAsync();
        settings.QueueSave(new("one"), 1, TestContext.Current.CancellationToken);
        await settings.DrainAsync();

        // 两个文件、同一个异常类型、都是各自的第一次失败：两条 Error，一条含一个路径。
        var lines = log.ErrorsMatching(directory.Path);
        Assert.Equal(2, lines.Length);
        Assert.Contains(lines, line => line.Contains(controlPanel, StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains(privateSettings, StringComparison.Ordinal));
        Assert.Equal(nameof(IOException), controls.State.LastFailure);
        Assert.Equal(nameof(IOException), settings.State.LastFailure);
    }

    // 失败状态必须被后续的成功写入复位，否则一条历史失败会永远挂在面板上；复位之后再失败
    // 要重新打 Error（跟着失败状态复位的门控才不是一次性的）。
    [Fact]
    public async Task AFailedConfigWriteClearsAfterASuccessfulWrite()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "state.json");
        Directory.CreateDirectory(path);

        var log = new RecordingPluginLog();
        CoreLogger.SetDalamudLog(log.Log);
        await using var store = new AtomicJsonStore<TestPayload>(path, 1, new("default"));

        store.QueueSave(new("one"), 1, TestContext.Current.CancellationToken);
        await store.DrainAsync();
        Assert.True(store.State.HasFailure);

        // 路径让开之后写循环必须恢复正常：失败不能被钉死在状态里。
        Directory.Delete(path);
        store.QueueSave(new("two"), 2, TestContext.Current.CancellationToken);
        await store.DrainAsync();
        Assert.False(store.State.HasFailure);
        Assert.Equal(2, store.State.LastSavedRevision);
        Assert.Equal("two", (await store.LoadAsync(TestContext.Current.CancellationToken)).Payload.Value);

        // 复位之后再一次失败是新的失败，要重新报一条。
        File.Delete(path);
        Directory.CreateDirectory(path);
        store.QueueSave(new("three"), 3, TestContext.Current.CancellationToken);
        await store.DrainAsync();
        Assert.True(store.State.HasFailure);
        Assert.Equal(2, log.ErrorsMatching(path).Length);
    }

    // 面板那一行的判据。ImGui 在无头测试进程里没有 context（调它是进程级访问违例，连 catch
    // 都走不到），所以断言落在"面板画什么"上：同一个纯函数，正常时返回 null（不画），
    // 失败时带上文件名与异常类型。
    [Fact]
    public async Task TheAuthoringPanelNoticeAppearsOnlyWhenAWriteFailed()
    {
        using var directory = new TemporaryDirectory();
        var identity = new RotationIdentity(new("package"), new("rotation"));
        var service = new RotationUiService();
        Directory.CreateDirectory(Path.Combine(directory.Path, RotationUiService.ControlPanelFile));
        var session = service.CreateSession(identity, PackageSessionKey.Create("rotation"), directory.Path, Definition(), new HashSet<string> { "command" });
        Assert.True(session.SetControl("enabled", SettingValue.FromBool(false)));
        // 写循环的 `File.Move` 在 await 之后跑（池线程），等失败落进 store 状态为止——
        // 面板也是这么读的：每帧直接读 `Persistence`，不做任何缓存。
        for (var attempt = 0; attempt < 200 && !session.Persistence.Controls.HasFailure; attempt++)
            await Task.Delay(10, TestContext.Current.CancellationToken);

        var notice = AcrComponentRenderer.UnsavedSettingsNotice(session);
        Assert.NotNull(notice);
        Assert.Contains(RotationUiService.ControlPanelFile, notice, StringComparison.Ordinal);
        Assert.Contains(nameof(IOException), notice, StringComparison.Ordinal);
        await session.DisposeAsync();

        // 落盘正常时这一行不画：否则一条历史失败会永远挂在界面上。
        using var healthy = new TemporaryDirectory();
        var ok = service.CreateSession(identity, PackageSessionKey.Create("rotation"), healthy.Path, Definition(), new HashSet<string> { "command" });
        Assert.Null(AcrComponentRenderer.UnsavedSettingsNotice(ok));
        Assert.True(ok.SetControl("enabled", SettingValue.FromBool(false)));
        await ok.DisposeAsync();
        Assert.False(ok.Persistence.Controls.HasFailure);
        Assert.Null(AcrComponentRenderer.UnsavedSettingsNotice(ok));
    }

    // 热键被门挡下时必须留一条能回答"为什么"的日志（`hotkey gate:` 那行），而且报的是当前生效
    // 的键位：用户把声明里的 Ctrl+A 改成 Shift+K 之后，日志里出现 Ctrl+A 就等于什么都没回答。
    // 这条钉的是接线（判据函数本身是纯的，单独核对）：会调用它的只有
    // `EvaluateHotkeys`，两处门各一次——这里是第一道（停手）。
    //
    // 键位是**缩写**形态（`HotkeyFormatter.Format` → `S+K`）：日志与角标走同一条规则，
    // 于是"界面上写的"与"日志里写的"永远是同一个字符串，排障时不用做一次心算翻译。
    [Fact]
    public async Task ABlockedHotkeyLogsTheEffectiveChordAndTheBlockingGate()
    {
        using var directory = new TemporaryDirectory();
        var log = new RecordingPluginLog();
        CoreLogger.SetDalamudLog(log.Log);
        await using var session = new RotationUiService().CreateSession(new(new("package"), new("rotation")), PackageSessionKey.Create("rotation"), directory.Path, Definition(), new HashSet<string> { "command" });
        // 声明里的键位是 Ctrl+A，用户改成 Shift+K。
        Assert.True(session.SetHotkey("command", enabled: true, new HotkeyChord(VirtualKeys.VK_K, Shift: true)));

        Assert.False(session.EvaluateHotkeys(Input(VirtualKeys.VK_K, shift: true) with { IsStopped = true }, _ => true));

        var line = Assert.Single(log.InfosMatching("hotkey gate:"));
        Assert.Contains("stopped=True", line, StringComparison.Ordinal);
        Assert.Contains("blocked=S+K", line, StringComparison.Ordinal);
        Assert.DoesNotContain("Ctrl+A", line, StringComparison.Ordinal);
    }

    private static RotationUi Definition() => new([new("enabled", "demo.enabled", UiControlKind.Toggle, SettingValue.FromBool(true)), new("run", "demo.run", UiControlKind.Button, Binding: new(BindingKind.Mutation, "mutation"))], [new("mode", "demo.mode", UiControlKind.Select, SettingValue.FromOptionKey("a"), [new("a", "demo.a")])], [new("command", "demo.command", new(65, Control: true), new(BindingKind.Command, "command"), Priority: 5)], Mutations: [new("mutation", "mode", SettingValue.FromOptionKey("a"))]);
    // now 有默认值只是省事；同一个热键 key 只要被派发过两次，第二次就得让它跨过 1 秒保底。
    private static HostInputState Input(int keyCode, bool typing = false, bool control = false, bool shift = false, long now = 1_000) => new(true, typing, false, true, keyCode > 0 ? new HashSet<int> { keyCode } : new HashSet<int>(), control, shift, false, now);
    private sealed record TestPayload(string Value);
    // 同一个 store 上要能造出两种不同的失败：`Self` 指回自己 → 序列化抛 JsonException，
    // 与"目标路径被占住"的 IOException 是两回事。
    private sealed record FlakyPayload(string Value)
    {
        public FlakyPayload? Self { get; set; }
    }

    // 日志观测点：`CoreLogger` 的 Dalamud 双写目标是唯一能在进程内看到日志原文的缝。
    //
    // 它是静态字段（全进程一份），装上之后别的测试类打进来的行也会落在这里，所以断言只认
    // 本条消息独有的字面量——这里用临时目录的 GUID 路径。装上不还原（`SetDalamudLog` 的形参
    // 不可空，下一个装上它的人会替换掉它），也别指望它带来的那点内存会被回收。
    // `IPluginLog` 成员太多，用 DispatchProxy 只接住几个级别方法（见 `Fixtures/RecordingPluginLog.cs`）。
}
