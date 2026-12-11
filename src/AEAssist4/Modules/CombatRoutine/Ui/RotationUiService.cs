using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.Windows;
using AEAssist4.Framework.Services;

namespace AEAssist4.CombatRoutine.Ui;

// 会话、生命周期与热键求值的表现层门面。
//
// 按职责分在三个文件里，**三份都是 `partial`**：
//   `RotationUiService.cs`（本文件）—— 值类型、服务门面、`Session` 的构造、快照发布（`PublishFrame`）、
//     关闭与释放、热键求值（`EvaluateHotkeys` / `InvokeHotkey` 与它们共用的门和派发候选）；
//   `RotationUiStore.cs` —— 五个持久化文件（控件/设定/宿主偏好/热键/浮层布局）的读写与恢复；
//   `RotationUiSchema.cs` —— 声明面的校验、冻结、窗格合成、依赖求值与首次 reconcile。
// `partial` 让三份仍是同一个类型声明，`private` 成员跨文件照旧互见；别为了让文件能编过把它们改成 `internal`。
// 设定值读取的结果类别。
public enum SettingReadStatus : byte
{
    /// <summary>找到且 kind 匹配。</summary>
    Found,
    /// <summary>键不存在。</summary>
    UnknownKey,
    /// <summary>键存在但 kind 不匹配。</summary>
    WrongKind
}

// 单次设定值读取的结果（含期望/实际 kind）。
// Kind 是结论；Value 只在 Found 时有意义，Expected/Actual 用来解释 WrongKind。
public readonly record struct SettingRead(
    SettingReadStatus Kind,
    SettingValue Value,
    SettingValueKind Expected,
    SettingValueKind Actual);

// 一个所有者（Owner）+ 发布版本下的设定值不可变快照；Read 做 kind 校验。
public sealed record SettingSnapshot(
    SettingsOwner Owner,
    // 每次 PublishFrame 重发的版本号；同一份快照里控件与设定共用它。
    long PublicationVersion,
    // 设定键 → 值（已按声明 reconcile 过）。
    IReadOnlyDictionary<string, SettingValue> Values)
{
    public SettingRead Read(string key, SettingValueKind kind)
    {
        if (!Values.TryGetValue(key, out var value)) return new(SettingReadStatus.UnknownKey, default, kind, default);
        return value.Kind == kind ? new(SettingReadStatus.Found, value, kind, kind) : new(SettingReadStatus.WrongKind, default, kind, value.Kind);
    }
}

// 作者页面的完整 UI 快照：控件、设定与宿主偏好。
// 控件与设定各带自己的所有者/发布版本；宿主偏好是跨 rotation 的那一份。
public sealed record RotationUiSnapshot(
    SettingSnapshot Controls,
    SettingSnapshot Settings,
    IReadOnlyDictionary<HostPreferenceKey, SettingValue> HostPreferences);

// 作者 UI 四类持久化文件的状态汇总。
public readonly record struct RotationUiPersistence(
    AtomicJsonStoreState Controls,
    AtomicJsonStoreState Settings,
    AtomicJsonStoreState Preferences,
    AtomicJsonStoreState Hotkeys);

// 设定升级诊断：键、期望/实际 kind、是否回退默认。
public readonly record struct AuthoringMigrationDiagnostic(
    string Key,
    SettingValueKind ExpectedKind,
    // 磁盘上存的 kind；键缺失时为 null。
    SettingValueKind? StoredKind,
    bool UsedDefault);

// 热键命中时派发的动作类别。
public enum HotkeyDispatchKind : byte
{
    /// <summary>无派发。</summary>
    None,
    /// <summary>派发命名命令。</summary>
    NamedCommand,
    /// <summary>应用一个命名设置变更（声明式偏好）。</summary>
    Mutation,
    /// <summary>派发优先级请求。</summary>
    PriorityRequest,
    /// <summary>应用一个具名预设（一组固定值）。</summary>
    Preset
}

// 热键派发的纯值结果。
public readonly record struct HotkeyDispatch(
    HotkeyDispatchKind Kind,
    // 目标名（命令名/计划名/请求源键）。
    string Name,
    string HotkeyKey,
    // 是否消费该次输入（不再向下传播）。
    bool Consume,
    PriorityRequestTemplate? PriorityRequest = null);

// 宿主输入状态（焦点/输入/暂停/战斗/按键集），供热键按住判定。
// IsPaused / IsEnabled / IsStopped 同时也是"循环允不允许动作"，点击路径靠 `_lastHostAllowsDispatch` 复用这三条。
public readonly record struct HostInputState(
    bool IsFocused,
    // 聊天框等文本输入中：热键要让位给打字。
    bool IsTyping,
    bool IsPaused,
    bool InCombat,
    // 当前按住的键（虚拟键码）。
    IReadOnlySet<int> PressedKeys,
    bool Control,
    bool Shift,
    bool Alt,
    // 单调毫秒时间（热键的 1 秒保底与按住重复都按它算）。
    long MonotonicMs = 0,
    bool IsEnabled = true,
    bool IsStopped = false)
{
    /// <summary>判断按键是否正被按住。</summary>
    public bool IsKeyHeld(int keyCode) => keyCode > 0 && PressedKeys.Contains(keyCode);
}

// 作者 UI 服务：创建并持有当前会话（设定持久化 + 热键求值）。
[Service(typeof(IRotationUiService))]
public sealed partial class RotationUiService : IRotationUiService
{
    // 同一个热键两次成功派发之间的最小间隔（宿主保底，作者声明只能把它拉长）。
    // 按键是物理输入，人手抖、键位双击都会让"按一下"变成"按两下"，而热键背后往往是消耗资源或打断循环的行为。
    internal const long MinRefireIntervalMs = 1_000;

    private IRotationUiSession? _current;
    public IRotationUiSession? Current => _current;
    public IRotationUiSession CreateSession(RotationIdentity identity, PackageSessionKey sessionKey, string directory, RotationUi definition, IReadOnlySet<string> commands, ActionCatalog? catalog = null, IReadOnlyList<StandalonePanelDescriptor>? standalonePanels = null) => new Session(identity, sessionKey, directory, definition, commands, catalog ?? ActionCatalog.Empty, standalonePanels ?? []);
    public void SetCurrent(IRotationUiSession? session) => _current = session;

    // 内部实现：单个 rotation 的作者 UI 会话。
    private sealed partial class Session : IRotationUiSession
    {
        // 本文件是构造、快照发布、关闭/释放与热键求值；五个持久化文件的读写与恢复那一半在
        // `RotationUiStore.cs` 的同名 partial 里。两边共用的 `private` 成员照旧互见。
        private long _publication;
        private bool _closed;
        private readonly Dictionary<string, HeldHotkey> _held = new(StringComparer.Ordinal);
        // 每个热键上一次"成功派发"的时刻；两次成功派发之间的最小间隔见 MinRefireIntervalMs。
        private readonly Dictionary<string, long> _lastDispatchedMs = new(StringComparer.Ordinal);
        private readonly HashSet<int> _suppressedKeys = [];
        // 点击路径（`InvokeHotkey`）要的"最后已知事实"：帧时间、战斗态、以及三条"循环允不允许动作"。
        // 会话刻意**没有**自己的时钟（那会在调度链上注入第二个时间来源），所以就用每帧
        // `EvaluateHotkeys` 收到的这一个：它在暂停/停手时也照样被调用，永远是最新的一帧。
        private long _lastInputMs;
        private bool _lastInCombat;
        // 六条门里的三条（启用 / 暂停 / 停手）在点击路径上也要成立，而点击路径没有输入帧，
        // 所以每帧记一份。初值 true：还没有过任何输入帧时，没有任何事实说"不许动作"，
        // 而浮层要等会话建好才画得出来（这个窗口短到不值得为它加第三个状态）。
        private bool _lastHostAllowsDispatch = true;
        // 热键被门挡下时的日志门控（1 秒一条）。状态放实例字段、不放静态：xUnit 并行会让静态字段
        // 在用例之间串味，表现成"这条日志有时候没有"，而那正是它唯一要保证的事。
        private LogPeriodicGate _hotkeyGateLogGate;
        // 组给 `HotkeyGateDiagnosis.Describe` 的"当前生效热键"列表。热键求值在每帧路径上，
        // 所以缓冲区是复用字段（`Clear` + `Add`），不在每帧新建集合。
        private readonly List<(string Key, HotkeyChord Chord, bool CombatOnly)> _effectiveHotkeys = [];
        // 候选排序只取决于声明面与生效键位，与每帧输入无关：算一次，声明面变了才重排。
        private HotkeyCandidate[] _hotkeyOrder = [];
        private bool _hotkeyOrderDirty = true;
        // 每帧剪枝与按住仲裁的复用缓冲区：避免每帧分配数组或 HashSet。
        private readonly List<string> _releasedScratch = [];
        private readonly List<int> _suppressedScratch = [];
        private readonly HashSet<string> _heldScratch = new(StringComparer.Ordinal);
        // 声明面版本：控件/设定/偏好/热键任一变化才重建快照里那几份字典。
        private long _declarationVersion = 1;
        private long _viewVersion;
        private IReadOnlyDictionary<string, SettingValue>? _controlView;
        private IReadOnlyDictionary<string, SettingValue>? _settingsView;
        private IReadOnlyDictionary<HostPreferenceKey, SettingValue>? _preferenceView;
        private IReadOnlyDictionary<string, SettingValue>? _contractSettingsView;

        private readonly IReadOnlyList<StandalonePanelDescriptor> _standalonePanels;

        private void MarkDeclarationsChanged() => _declarationVersion++;

        public Session(RotationIdentity identity, PackageSessionKey sessionKey, string directory, RotationUi definition, IReadOnlySet<string> commands, ActionCatalog catalog, IReadOnlyList<StandalonePanelDescriptor>? standalonePanels = null)
        {
            Owner = new(identity); SessionKey = sessionKey;
            Catalog = catalog;
            _standalonePanels = standalonePanels ?? [];
            ValidateDefinition(definition, commands);
            Definition = Freeze(definition);
            // 会话创建时装配一次浮层窗格，布局、设置页与渲染器共用同一份结果。
            Panes = BuildOverlayPanes(Definition);
            _controlStore = new(Path.Combine(directory, ControlPanelFile), 1, new(identity, new()));
            _settingsStore = new(Path.Combine(directory, PrivateSettingsFile), 1, new(identity, new()));
            _preferenceStore = new(Path.Combine(directory, HostPreferencesFile), 1, new(identity, new()));
            _hotkeyStore = new(Path.Combine(directory, HotkeysFile), 1, new(identity, new()));
            _overlayStore = new(Path.Combine(directory, OverlayLayoutFile), 1, new(OverlayLayoutLimits.SchemaVersion, Owner, 0, [], OverlayLayoutLimits.DefaultAccentColor(), false));
            _controls = Reconcile(Definition.Controls, new Dictionary<string, StoredValue>());
            _settings = Reconcile(Definition.Settings, new Dictionary<string, StoredValue>());
            _preferences = Defaults.Preferences();
            _hotkeys = Definition.Hotkeys.ToDictionary(item => item.Key, item => new HotkeyOverride(item.DefaultEnabled, item.DefaultChord), StringComparer.Ordinal);
            // 布局在构造函数里就有值（渲染器可能在加载落地之前就画第一帧）：
            // 先按升级出来的初值摆好，加载落地后再替换成磁盘上那份。
            _overlayLayout = MigrateOverlay();
            _controlLoad = _controlStore.LoadAsync().AsTask();
            _settingsLoad = _settingsStore.LoadAsync().AsTask();
            _preferenceLoad = _preferenceStore.LoadAsync().AsTask();
            _hotkeyLoad = _hotkeyStore.LoadAsync().AsTask();
            _overlayLoad = _overlayStore.LoadAsync().AsTask();
            Snapshot = CreateSnapshot();
        }

        public SettingsOwner Owner { get; }
        public PackageSessionKey SessionKey { get; }
        public RotationUi Definition { get; }
        public ActionCatalog Catalog { get; }
        public IReadOnlyList<OverlayPane> Panes { get; }
        public RotationUiSnapshot Snapshot { get; private set; }
        public IReadOnlyDictionary<string, SettingValue> ContractSettings { get; private set; } = null!;

        public void PublishFrame()
        {
            if (_closed) return;
            ApplyRecoveredValues();
            Snapshot = CreateSnapshot();
        }
        public HotkeyDispatch EvaluateHotkey(HostInputState input)
        {
            HotkeyDispatch result = default;
            EvaluateHotkeys(input, candidate => { result = candidate; return true; });
            return result;
        }
        public bool EvaluateHotkeys(HostInputState input, Func<HotkeyDispatch, bool> dispatch)
        {
            // 先记下"最后已知的帧时间、战斗态与三条宿主门"：点击路径（`InvokeHotkey`）没有自己的输入帧，
            // 它必须用与按键路径**同一个**时间基准与同一份宿主状态，否则两个入口会各算各的。
            _lastInputMs = input.MonotonicMs;
            _lastInCombat = input.InCombat;
            // 这三条不是输入设备的属性（那是 `!IsFocused` / `IsTyping`），而是"循环允不允许动作"：
            // 点一下和按一下在这一点上必须一样，否则浮层上的按钮会在暂停时看起来还能用。
            _lastHostAllowsDispatch = input.IsEnabled && !input.IsPaused && !input.IsStopped;
            if (_closed || !input.IsFocused || input.IsTyping || input.IsPaused || !input.IsEnabled || input.IsStopped)
            {
                // 先解释再挡：这几条门挡下时日志里原本什么都没有，用户看到的就是"按了没反应"。
                // 会话已关闭时不报——`Close` 已经把热键表清空，这里也没有"用户还在按某个生效键位"这回事。
                if (!_closed)
                    LogHotkeyGate(input);
                _suppressedKeys.UnionWith(input.PressedKeys);
                _held.Clear();
                return false;
            }
            if (_suppressedKeys.Count != 0)
            {
                _suppressedScratch.Clear();
                foreach (var key in _suppressedKeys)
                {
                    if (!input.PressedKeys.Contains(key)) _suppressedScratch.Add(key);
                }
                foreach (var key in _suppressedScratch) _suppressedKeys.Remove(key);
            }
            // 战斗不在这一层直接返回：CombatOnly=false 的热键（打日志之类的测试热键）要在战斗外也能按。
            // 但被战斗挡下的那些按键得记进抑制集合，否则战斗一开始，早就按住不放的键会凭空补一次边沿。
            var outOfCombat = !input.InCombat;
            if (outOfCombat)
            {
                foreach (var item in Definition.Hotkeys)
                {
                    var chord = _hotkeys[item.Key].Chord;
                    if (item.CombatOnly && input.IsKeyHeld(chord.KeyCode)) _suppressedKeys.Add(chord.KeyCode);
                }
                // 战斗外挡下 `CombatOnly` 热键是第二道门（它靠 `_suppressedKeys` 生效，不在六条布尔量里），
                // 同样得有一条日志能解释为什么没派发；只有按住的是仅战斗热键时它才会产出文本。
                LogHotkeyGate(input);
            }
            _releasedScratch.Clear();
            foreach (var key in _held.Keys)
            {
                if (!_hotkeys.TryGetValue(key, out var value) || !MatchesHeld(value.Chord, input))
                    _releasedScratch.Add(key);
            }
            foreach (var released in _releasedScratch) _held.Remove(released);

            RebuildHotkeyOrderIfNeeded();
            // "这一帧只能给已按住的那些热键"在开始派发前定一次：`TryDispatch` 会给它试过的热键写 `_held`，
            // 边试边判会把排在后面的候选当成"这一帧已经有人按住了"而跳过（这就是原来的惰性排序天然避开的）。
            var arbitrating = _held.Count != 0;
            if (arbitrating)
            {
                _heldScratch.Clear();
                foreach (var key in _held.Keys)
                    _heldScratch.Add(key);
            }
            foreach (var candidate in _hotkeyOrder)
            {
                var item = candidate.Item;
                if (!_hotkeys.TryGetValue(item.Key, out var value)) continue;
                if (!PassesActivationGates(item, value, input.InCombat)) continue;
                if (_suppressedKeys.Contains(value.Chord.KeyCode) || !MatchesHeld(value.Chord, input)) continue;
                if (arbitrating && !_heldScratch.Contains(item.Key)) continue;
                // "这一次算不算一次新的按下"只有一份实现（`TryDispatch`）：1 秒保底、按住重复、
                // `_held` 的写入、`Consume` 的处理全在里面，点击路径调的是同一个函数。
                // `Skipped` = 这一条候选没被采纳（继续试下一条）；`Accepted` / `Rejected` = 已经消费了这次输入，
                // 停在这里并把它翻译成"派发了没有"。
                var attempt = TryDispatch(item, input.MonotonicMs, dispatch);
                if (attempt != DispatchAttempt.Skipped)
                    return attempt == DispatchAttempt.Accepted;
            }
            return false;
        }

        // 一条热键在"一次新的按下"上必须过的门：启用 / 仅战斗 / 依赖条件。
        // 按键路径与点击路径**都**经过这里——分成两份的那天，同一个热键会按"你是按的还是点的"
        // 给出两种行为，而那种不一致是最难解释的一类缺陷。
        // 键位是否正被按住（`MatchesHeld`）与 `_suppressedKeys` 不在这里：那两条回答的是
        // "键盘这一刻按的是什么"，点击路径没有键盘这回事。
        private bool PassesActivationGates(RotationHotkey item, HotkeyOverride value, bool inCombat)
            => value.Enabled
                && (!item.CombatOnly || inCombat)
                && DependenciesMatch(item.Conditions, _controls, _settings);

        // "这一次算不算一次新的按下，算的话派发什么，派发之后状态怎么记"——**唯一一份实现**。
        //
        // 按键路径的候选循环与点击路径（`InvokeHotkey`）都只调它。三件事写在这里而不是各写一遍：
        // ①1 秒保底（`MinRefireIntervalMs`，只有真派发成功才刷新）；
        // ②`_held` 的写入（被保底吃掉的边沿也要记 "按住不算新边沿"）；
        // ③`Consume`——按键路径靠它决定"停在哪个候选上"，点击路径没有第二个候选，但它读的是同一份语义。
        private DispatchAttempt TryDispatch(RotationHotkey item, long nowMs, Func<HotkeyDispatch, bool> dispatch)
        {
            var repeating = _held.TryGetValue(item.Key, out var held);
            // 按住不放的自动重复：`RepeatIntervalMs <= 0` 表示这个热键不重复，那么"按住"期间
            // 一次都不会再派发（点击路径也会命中这一条：上一次点按写下的 `_held` 还没被剪掉时，
            // 再点一次不该再响一次）。
            if (repeating && (item.RepeatIntervalMs <= 0 || nowMs < held.NextRepeatMs))
                return DispatchAttempt.Skipped;
            // 1 秒保底：距上次成功派发不足这个间隔就吃掉这次边沿。吃掉是真吃掉——不排队、不等到间隔
            // 到期再补，也不让它在按住期间变成 repeat（"按住不算新边沿"），所以必须松手重按。
            if (_lastDispatchedMs.TryGetValue(item.Key, out var lastDispatched) && nowMs - lastDispatched < MinRefireIntervalMs)
            {
                _held[item.Key] = new(nowMs + Math.Max(1, item.RepeatDelayMs));
                return DispatchAttempt.Skipped;
            }

            var candidate = BuildCandidate(item);
            var accepted = dispatch(candidate);
            _held[item.Key] = new(nowMs + (repeating ? Math.Max(1, item.RepeatIntervalMs) : Math.Max(1, item.RepeatDelayMs)));
            // 只有真派发成功才刷新保底计时：`ConsumeOnAccepted` 下被拒绝不算数，否则连续失败会互相推后
            // 等待期，用户猛按时表现为"完全没反应"。
            if (accepted) _lastDispatchedMs[item.Key] = nowMs;
            if (!candidate.Consume && !accepted) return DispatchAttempt.Skipped;
            return accepted ? DispatchAttempt.Accepted : DispatchAttempt.Rejected;
        }

        // 点击路径：把"点浮层上的那个按钮"当成"按一下那个热键"。
        //
        // 它**没有**第二条判定链：门走 `PassesActivationGates`，1 秒保底与 `Consume` 走 `TryDispatch`，
        // 时间与战斗态走 `EvaluateHotkeys` 每帧记下的那一份。这里只补两类点击特有的事：
        //
        // ①**不适用**的两条门：`!IsFocused` 与 `IsTyping`。它们描述的是键盘——后台窗口收不到键盘消息，
        //   所以"键按下了"证明前台；而"正在输入框里打字"与"用鼠标点了一个按钮"是两件互相排斥的事。
        //   在这里照抄它们只会让按钮在明明看得见的时候随机不响应（`IsFocused` 由键盘源报告，
        //   鼠标点击跟它没有因果关系）。
        // ②**不适用**的两条状态：`_suppressedKeys` 与"按住仲裁"。抑制集合的语义是"这个物理键正按着、
        //   这一帧不算新边沿"；一次点击不是那个键的边沿，所以既不读它也不写它——否则"按住热键时点一下"
        //   会变成点了没反应。按住仲裁（`_held.Count == 0 || ...`）回答的是"同一帧有多个按住候选时先给谁"，
        //   点击路径没有候选集。
        //
        // 保留的三条宿主门（启用 / 暂停 / 停手）见 `_lastHostAllowsDispatch`：它们不是输入设备的属性。
        public bool InvokeHotkey(string key, Func<HotkeyDispatch, bool> dispatch)
        {
            if (_closed || dispatch is null)
                return false;
            if (!_lastHostAllowsDispatch)
                return false;

            var item = Definition.Hotkeys.FirstOrDefault(candidate => candidate.Key == key);
            if (item is null || !_hotkeys.TryGetValue(key, out var value))
                return false;
            if (!PassesActivationGates(item, value, _lastInCombat))
                return false;

            return TryDispatch(item, _lastInputMs, dispatch) == DispatchAttempt.Accepted;
        }

        // 候选表按"谁先被采纳"排好序，排序键与逐帧输入无关：
        // 显式优先级 → 依赖条件多的 → 组合键更具体的 → 包/rotation/键名/声明序（末位保证稳定）。
        private void RebuildHotkeyOrderIfNeeded()
        {
            if (!_hotkeyOrderDirty) return;
            _hotkeyOrder = Definition.Hotkeys
                .Select((item, sequence) => new HotkeyCandidate(item, sequence, Specificity(_hotkeys[item.Key].Chord)))
                .OrderByDescending(candidate => Math.Clamp(candidate.Item.Priority, -100, 100))
                .ThenByDescending(candidate => candidate.Item.Conditions.Count)
                .ThenByDescending(candidate => candidate.Specificity)
                .ThenBy(candidate => Owner.Rotation.PackageId.Value, StringComparer.Ordinal)
                .ThenBy(candidate => Owner.Rotation.RotationId.Value, StringComparer.Ordinal)
                .ThenBy(candidate => candidate.Item.Key, StringComparer.Ordinal)
                .ThenBy(candidate => candidate.Sequence)
                .ToArray();
            _hotkeyOrderDirty = false;
        }

        // 一个热键命中之后的派发候选。按键路径与点击路径共用这一份：分成两份的那天，
        // 同一个热键会按"你是按的还是点的"给出两种行为。
        private HotkeyDispatch BuildCandidate(RotationHotkey item)
        {
            // 四档都写出来：预设档落进 `_` 会被当成请求模板去 PriorityRequests 里查，
            // 查不到就抛 InvalidOperationException——按下去不是"没反应"，是把当帧打断。
            var kind = item.Binding.Kind switch
            {
                BindingKind.Command => HotkeyDispatchKind.NamedCommand,
                BindingKind.Mutation => HotkeyDispatchKind.Mutation,
                BindingKind.Preset => HotkeyDispatchKind.Preset,
                BindingKind.PriorityRequest => HotkeyDispatchKind.PriorityRequest,
                _ => HotkeyDispatchKind.None
            };
            var template = kind == HotkeyDispatchKind.PriorityRequest ? Definition.PriorityRequests.First(x => x.SourceKey == item.Binding.Name) : (PriorityRequestTemplate?)null;
            return new HotkeyDispatch(kind, item.Binding.Name, item.Key, item.ConsumePolicy == HotkeyConsumePolicy.ConsumeOnDispatch, template);
        }

        // 热键被挡住时唯一的解释出口：用户"按了热键没反应"必须有一条日志能回答为什么。
        // 只有真的按着某个热键键位时才会产出文本（判据在 `HotkeyGateDiagnosis.Describe`），
        // 所以门关着但没人按键的那些帧只白跑一次遍历，不刷日志——门关着是常态，暂停一下就是十几秒。
        private void LogHotkeyGate(HostInputState input)
        {
            // 一个键都没按住就什么都不用做：战斗外这段每帧都跑，而"没人按键"是它的绝大多数帧。
            // 这不是判据的第二份实现（"没按住任何热键键位"仍由 `Describe` 判），它只是更强的前置条件。
            if (input.PressedKeys.Count == 0)
                return;
            // 生效的键位由会话提供：`Describe` 是纯函数，看不到 `_hotkeys` 里那份覆盖，
            // 拿声明里的 `DefaultChord` 会报出用户早就改掉的旧键位。
            // 禁用的热键不进这份列表：它本来就不派发，算成"被门挡住"是谎报，解释在面板上那个勾选框里。
            _effectiveHotkeys.Clear();
            foreach (var item in Definition.Hotkeys)
            {
                var value = _hotkeys[item.Key];
                if (value.Enabled)
                    _effectiveHotkeys.Add((item.Key, value.Chord, item.CombatOnly));
            }

            var line = HotkeyGateDiagnosis.Describe(input, input.InCombat, _effectiveHotkeys);
            if (line is null)
                return;
            // 门控放在 `Describe` 之后，顺序不能反：没人按键的那一帧如果先把额度用掉，
            // 用户随后那次 0.2 秒的短按就永远不会有日志，而那正是最该有日志的一下。
            if (_hotkeyGateLogGate.ShouldLog(input.MonotonicMs, 1_000))
                CoreLogger.Info(line);
        }
        // Close 拒绝后续变更；DisposeAsync 是排空已接受写入的显式边界。
        public void Close() { _closed = true; MarkDeclarationsChanged(); _hotkeyOrderDirty = true; _controls.Clear(); _settings.Clear(); _hotkeys.Clear(); _held.Clear(); _lastDispatchedMs.Clear(); _suppressedKeys.Clear(); }
        public async ValueTask DisposeAsync()
        {
            Close();
            // 这条链会被 RotationManager 在 ACR 重载时以 GetAwaiter().GetResult() 在框架线程上同步等待
            // （重载时不巧有在途写入，这里就会真让出一次）。它不再死锁靠的是两件结构性的事，而不是
            // “记得逐行写 ConfigureAwait(false)”：
            //   1. 框架线程上没有 ambient SynchronizationContext 可被捕获——FrameworkDispatcher 不安装自己；
            //   2. 被等的链返回 ContextFreeTask，且 Core 全仓由 CA2007 把裸 await 挡成编译错误。
            // 下面照旧写着 ConfigureAwait(false)：它是 CA2007 的硬性要求，不是可有可无的保险。
            await Task.WhenAll(_controlLoad, _settingsLoad, _preferenceLoad, _hotkeyLoad, _overlayLoad).ConfigureAwait(false);
            // 五个 store 各写各的文件，串行 dispose 会把五次落盘排成队（单次 4.8–5.5 ms）；
            // 并发排空再一起等，重载帧的停顿从"五次之和"降到"最慢的一次"。
            await Task.WhenAll(
                _controlStore.DisposeAsync().AsTask(),
                _settingsStore.DisposeAsync().AsTask(),
                _preferenceStore.DisposeAsync().AsTask(),
                _hotkeyStore.DisposeAsync().AsTask(),
                _overlayStore.DisposeAsync().AsTask()).ConfigureAwait(false);
        }

        private RotationUiSnapshot CreateSnapshot()
        {
            // 声明面没变且快照已建好时直接复用同一份不可变快照：每帧 PublishFrame 零分配。
            if (_viewVersion == _declarationVersion && Snapshot is not null)
                return Snapshot;

            var controls = new Dictionary<string, SettingValue>(_controls);
            var settings = new Dictionary<string, SettingValue>(_settings);
            var merged = new Dictionary<string, SettingValue>(controls.Count + settings.Count, StringComparer.Ordinal);
            foreach (var pair in controls) merged[pair.Key] = pair.Value;
            foreach (var pair in settings) merged[pair.Key] = pair.Value;
            _controlView = controls;
            _settingsView = settings;
            _contractSettingsView = merged;
            _preferenceView = new Dictionary<HostPreferenceKey, SettingValue>(_preferences);
            _viewVersion = _declarationVersion;

            var version = ++_publication;
            ContractSettings = _contractSettingsView;
            return new(new(Owner, version, _controlView), new(Owner, version, _settingsView), _preferenceView);
        }

        private static bool MatchesHeld(HotkeyChord chord, HostInputState input) => input.PressedKeys.Contains(chord.KeyCode) && chord.Control == input.Control && chord.Shift == input.Shift && chord.Alt == input.Alt;
        private static int Specificity(HotkeyChord chord) => (chord.Control ? 1 : 0) + (chord.Shift ? 1 : 0) + (chord.Alt ? 1 : 0);
        // 排序后的一条候选：声明项、声明序、组合键具体度（三者都不随帧变化）。
        private readonly record struct HotkeyCandidate(RotationHotkey Item, int Sequence, int Specificity);

        // 内部结构：持续按住的热键及其下次重复时刻。
        private readonly record struct HeldHotkey(
            // 下次自动重复时刻（单调毫秒）。
            long NextRepeatMs);

        // `TryDispatch` 的结果——**不是**"派发成败"，而是"这次输入被怎么处理了"。
        // 两个入口各自只需要其中一部分：按键路径靠 `Skipped` 决定继续试下一条候选，
        // 点击路径把 `Accepted` 翻译成返回值（`Rejected` 与 `Accepted` 都是"这次输入已经消费掉了"）。
        private enum DispatchAttempt : byte
        {
            // 这一条候选没被采纳：继续试下一条（或被保底吃掉、或按住不重复）。
            Skipped,
            // 派发成功。
            Accepted,
            // 派发了但被对方拒绝；`Consume` 语义成立时也停在这里。
            Rejected
        }
    }
}
