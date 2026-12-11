using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Windows;
using AEAssist4.Framework.Services;

using System.Diagnostics.CodeAnalysis;
namespace AEAssist4.CombatRoutine.Ui;

// 持久化。本文件是 `RotationUiService` 的 `partial`，装着两类东西：
//   ① `Session` 的那一半：五个 `AtomicJsonStore` 的持有、落盘排队、异步加载落地后的恢复回填；
//   ② 文件本身：五个文件名常量、五个载荷 record、`StoredValue` 的值编解码、宿主偏好的默认值与校验。
// 另两份是 `RotationUiService.cs`（值类型、服务门面、会话构造/生命周期/热键求值）与
// `RotationUiSchema.cs`（声明面校验/冻结/合成/依赖求值）。三份都是 `partial`——拆的是文件不是类型。
public sealed partial class RotationUiService
{
    // 五个持久化文件名。它们不只在建 store 时用：写入失败时面板要说出**哪个**文件没写进去，
    // 所以名字只放这一处，`CombatRoutineModule` 的"设置未能保存"提示引用同一批常量——
    // 两处各写一份字面量的话，改掉文件名不会有人发现面板在指一个不存在的文件。
    internal const string ControlPanelFile = "rotation-control-panel.json";
    internal const string PrivateSettingsFile = "acr-private-settings.json";
    internal const string HostPreferencesFile = "host-preferences.json";
    internal const string HotkeysFile = "rotation-hotkeys.json";
    // 第五个：浮层布局。它与前四个同目录、同机制（`AtomicJsonStore`），
    // 但**不**进 `RotationUiPersistence`——那个汇总的是"设定未能保存"提示的判据面，
    // 而布局的落盘失败由渲染器自己的节流路径承担（拖动时每 500ms 一次，不是用户改设置那一下）。
    internal const string OverlayLayoutFile = "overlay-layout.json";

    // 持久化那一半：构造、快照发布、关闭/释放与热键求值在 `RotationUiService.cs` 的同名 partial 里。
    private sealed partial class Session
    {
        private readonly Dictionary<string, SettingValue> _controls;
        private readonly Dictionary<string, SettingValue> _settings;
        private readonly Dictionary<HostPreferenceKey, SettingValue> _preferences;
        private readonly Dictionary<string, HotkeyOverride> _hotkeys;
        private readonly AtomicJsonStore<ValueFile> _controlStore;
        private readonly AtomicJsonStore<ValueFile> _settingsStore;
        private readonly AtomicJsonStore<PreferenceFile> _preferenceStore;
        private readonly AtomicJsonStore<HotkeyFile> _hotkeyStore;
        // 第五个 store：浮层布局。载荷里有自己的 `Revision`（与信封同步），因为它要跟着
        // reconcile 的产物一起落到磁盘上——渲染器读的是"存档里那份布局"，不是别处再算一遍。
        private readonly AtomicJsonStore<OverlayLayout> _overlayStore;
        private readonly Task<AtomicJsonLoadResult<ValueFile>> _controlLoad;
        private readonly Task<AtomicJsonLoadResult<ValueFile>> _settingsLoad;
        private readonly Task<AtomicJsonLoadResult<PreferenceFile>> _preferenceLoad;
        private readonly Task<AtomicJsonLoadResult<HotkeyFile>> _hotkeyLoad;
        private readonly Task<AtomicJsonLoadResult<OverlayLayout>> _overlayLoad;
        private OverlayLayout _overlayLayout;
        private long _controlRevision;
        private long _settingsRevision;
        private long _preferenceRevision;
        private long _hotkeyRevision;
        private long _overlayRevision;
        private bool _controlDirty;
        private bool _settingsDirty;
        private bool _preferencesDirty;
        private bool _hotkeysDirty;
        private bool _overlayDirty;
        private bool _controlRecovered;
        private bool _settingsRecovered;
        private bool _preferencesRecovered;
        private bool _hotkeysRecovered;
        private bool _overlayRecovered;
        private readonly List<AuthoringMigrationDiagnostic> _migrationDiagnostics = [];

        public OverlayLayout OverlayLayout => _overlayLayout;
        public RotationUiPersistence Persistence => new(_controlStore.State, _settingsStore.State, _preferenceStore.State, _hotkeyStore.State);
        public IReadOnlyList<AuthoringMigrationDiagnostic> MigrationDiagnostics => _migrationDiagnostics;
        public bool SetControl(string key, SettingValue value) => SetValue(Definition.Controls, _controls, key, value, () => { _controlDirty = true; _controlStore.QueueSave(new(Owner.Rotation, Store(_controls)), ++_controlRevision); });
        public bool SetSetting(string key, SettingValue value) => SetValue(Definition.Settings, _settings, key, value, () => { _settingsDirty = true; _settingsStore.QueueSave(new(Owner.Rotation, Store(_settings)), ++_settingsRevision); });
        public bool ApplyMutation(string key)
        {
            var mutation = Definition.Mutations.FirstOrDefault(x => x.Key == key);
            return !_closed && mutation is not null && (SetControl(mutation.SettingKey, mutation.Value) || SetSetting(mutation.SettingKey, mutation.Value));
        }
        // 逐条应用声明里的 mutation。每条都走 SetControl/SetSetting（校验 + 排队落盘），
        // 所以这里不需要第二套写入路径；声明期已经保证每个 mutation 的值对它的控件是合法的。
        public bool ApplyPreset(string key)
        {
            var preset = Definition.Presets.FirstOrDefault(x => x.Key == key);
            if (_closed || preset is null)
                return false;

            var applied = false;
            foreach (var mutationKey in preset.MutationKeys)
            {
                var mutation = Definition.Mutations.FirstOrDefault(x => x.Key == mutationKey);
                if (mutation is null)
                    continue;
                applied |= SetControl(mutation.SettingKey, mutation.Value) || SetSetting(mutation.SettingKey, mutation.Value);
            }
            return applied;
        }
        public bool IsApplicable(string key)
        {
            var definition = Definition.Controls.Concat(Definition.Settings).FirstOrDefault(x => x.Key == key);
            return definition is not null && DependenciesMatch(definition.Dependencies, _controls, _settings);
        }
        public bool SetHotkey(string key, bool enabled, HotkeyChord chord)
        {
            if (_closed || chord.KeyCode <= 0 || !Definition.Hotkeys.Any(item => item.Key == key))
                return false;

            _hotkeys[key] = new(enabled, chord);
            // 生效键位参与候选排序（组合键具体度），所以热键变更也要重排。
            _hotkeyOrderDirty = true;
            _hotkeysDirty = true;
            MarkDeclarationsChanged();
            _hotkeyStore.QueueSave(new(Owner.Rotation, new(_hotkeys, StringComparer.Ordinal)), ++_hotkeyRevision);
            return true;
        }
        public (bool Enabled, HotkeyChord Chord) ReadHotkey(string key)
            => _hotkeys.TryGetValue(key, out var value) ? (value.Enabled, value.Chord) : (false, default);
        public HostPreferenceRead ReadPreference(HostPreferenceKey key, SettingValueKind kind) => !_preferences.TryGetValue(key, out var value) ? new(HostPreferenceReadKind.UnknownPreference, default) : value.Kind != kind ? new(HostPreferenceReadKind.WrongKind, default) : new(HostPreferenceReadKind.Found, value);
        public bool SetPreference(HostPreferenceKey key, SettingValue value)
        {
            if (_closed || !Defaults.Validate(key, value, out var normalized)) return false;
            _preferences[key] = normalized;
            MarkDeclarationsChanged();
            _preferencesDirty = true;
            _preferenceStore.QueueSave(new(Owner.Rotation, _preferences.ToDictionary(x => x.Key.ToString(), x => StoredValue.From(x.Value), StringComparer.Ordinal)), ++_preferenceRevision);
            return true;
        }
        // 布局的写入与其余四个文件同一条路：内存即时换新实例、落盘只入队。
        // 载荷里的 `Revision` 与信封同步——渲染器读回来时要能说出"这是第几版布局"。
        //
        // **调用方必须是框架线程**：`QueueSave` 的同步前段会建目录、开 FileStream
        // （`AtomicJsonStore.cs` 的 `QueueSave` → `WriteLoopAsync` → `CommitAsync`），
        // 所以渲染器不在 `Draw()` 里调它，而是在自己的 `IFrameworkUpdate` 里节流后调。
        public bool ApplyOverlayLayout(OverlayLayout mutated)
        {
            if (_closed || mutated is null) return false;
            var revision = ++_overlayRevision;
            _overlayLayout = mutated with { Revision = revision };
            _overlayDirty = true;
            _overlayStore.QueueSave(_overlayLayout, revision);
            return true;
        }
        // 首次 reconcile 收敛到这一处：`Panes` 与 `_standalonePanels` 是声明面，存档为 null 时各自拿到默认值。
        private OverlayLayout MigrateOverlay()
            => OverlayLayoutReconcile.Apply(null, Panes, Owner, _standalonePanels);

        [SuppressMessage("AEAssist4", "AEAS0010",
    Justification = "Result is read only after IsCompletedSuccessfully, so the call never blocks.")]
private void ApplyRecoveredValues()
        {
            if (!_controlRecovered && _controlLoad.IsCompletedSuccessfully && !_controlDirty)
            {
                var loaded = _controlLoad.Result;
                _controlRevision = loaded.Revision;
                RecordMigrations(Definition.Controls, loaded.Payload.Values);
                Replace(_controls, Reconcile(Definition.Controls, loaded.Payload.Owner == Owner.Rotation ? loaded.Payload.Values : new Dictionary<string, StoredValue>()));
                MarkDeclarationsChanged();
                _controlRecovered = true;
            }
            if (!_settingsRecovered && _settingsLoad.IsCompletedSuccessfully && !_settingsDirty)
            {
                var loaded = _settingsLoad.Result;
                _settingsRevision = loaded.Revision;
                RecordMigrations(Definition.Settings, loaded.Payload.Values);
                Replace(_settings, Reconcile(Definition.Settings, loaded.Payload.Owner == Owner.Rotation ? loaded.Payload.Values : new Dictionary<string, StoredValue>()));
                MarkDeclarationsChanged();
                _settingsRecovered = true;
            }
            if (!_preferencesRecovered && _preferenceLoad.IsCompletedSuccessfully && !_preferencesDirty)
            {
                var loaded = _preferenceLoad.Result;
                _preferenceRevision = loaded.Revision;
                if (loaded.Payload.Owner == Owner.Rotation) foreach (var pair in loaded.Payload.Values) if (TryPreference(pair.Key, pair.Value, out var key, out var value)) _preferences[key] = value;
                MarkDeclarationsChanged();
                _preferencesRecovered = true;
            }
            if (!_hotkeysRecovered && _hotkeyLoad.IsCompletedSuccessfully && !_hotkeysDirty)
            {
                var loaded = _hotkeyLoad.Result;
                _hotkeyRevision = loaded.Revision;
                if (loaded.Payload.Owner == Owner.Rotation) foreach (var item in Definition.Hotkeys) _hotkeys[item.Key] = loaded.Payload.Values.GetValueOrDefault(item.Key, new(item.DefaultEnabled, item.DefaultChord));
                _hotkeyOrderDirty = true;
                MarkDeclarationsChanged();
                _hotkeysRecovered = true;
            }
            // 布局这一支的判据多一格：**只有真从磁盘读到**才用那份，否则当默认布局处理。
            // `Recovery == Defaults` 表示文件不存在或读坏了，此时"默认载荷"只是 `AtomicJsonStore`
            // 的占位，它没有窗格；拿它去 reconcile 会把所有窗格按新窗格重建——用户升级第一次进游戏
            // 恰好遇上读盘失败时，他看到的是"布局全丢了"而不是"退回默认布局"。
            if (!_overlayRecovered && _overlayLoad.IsCompletedSuccessfully && !_overlayDirty)
            {
                var loaded = _overlayLoad.Result;
                _overlayRevision = loaded.Revision;
                _overlayLayout = loaded.Recovery == AtomicJsonRecoveryKind.Defaults || loaded.Payload.Owner.Rotation != Owner.Rotation
                    ? MigrateOverlay()
                    : OverlayLayoutReconcile.Apply(loaded.Payload, Panes, Owner, _standalonePanels);
                _overlayRecovered = true;
            }
        }
        private static void Replace<TKey, TValue>(Dictionary<TKey, TValue> destination, Dictionary<TKey, TValue> source) where TKey : notnull { destination.Clear(); foreach (var pair in source) destination.Add(pair.Key, pair.Value); }
        private bool SetValue(IReadOnlyList<UiControl> schema, Dictionary<string, SettingValue> values, string key, SettingValue value, Action save)
        {
            if (_closed || schema.FirstOrDefault(x => x.Key == key) is not { } definition || !ValidateValue(definition, value)) return false;
            values[key] = value;
            MarkDeclarationsChanged();
            save();
            return true;
        }
        private void RecordMigrations(IReadOnlyList<UiControl> schema, IReadOnlyDictionary<string, StoredValue> stored)
        {
            foreach (var definition in schema.Where(x => x.Kind != UiControlKind.Button))
            {
                var expected = ExpectedKind(definition.Kind);
                var value = stored.GetValueOrDefault(definition.Key);
                if (!TryRestoreValue(definition, value, out _))
                    _migrationDiagnostics.Add(new(definition.Key, expected, value?.Kind, true));
            }
        }
        private static Dictionary<string, StoredValue> Store(Dictionary<string, SettingValue> values) => values.ToDictionary(x => x.Key, x => StoredValue.From(x.Value), StringComparer.Ordinal);
    }

    private static bool TryPreference(string name, StoredValue stored, out HostPreferenceKey key, out SettingValue value) { value = default; return Enum.TryParse(name, false, out key) && stored.TryValue(out value) && Defaults.Validate(key, value, out value); }
    // 内部结构：控件/设定的持久化文件。
    public sealed record ValueFile(
        RotationIdentity Owner,
        // 设定键 → 落盘值。
        Dictionary<string, StoredValue> Values);

    // 内部结构：宿主偏好的持久化文件。
    public sealed record PreferenceFile(
        RotationIdentity Owner,
        // 偏好键 → 落盘值。
        Dictionary<string, StoredValue> Values);

    // 内部结构：热键持久化文件。
    public sealed record HotkeyFile(
        RotationIdentity Owner,
        // 热键 key → 覆盖项。
        Dictionary<string, HotkeyOverride> Values);

    // 内部结构：热键覆盖（启用 + 键位）。
    public sealed record HotkeyOverride(
        bool Enabled,
        HotkeyChord Chord);

    // 内部结构：设定值的落盘表示与类型化还原。
    public sealed record StoredValue(
        SettingValueKind Kind,
        // Bool 分量。
        bool Bool = false,
        // OptionKey/Text 分量。
        string? Text = null,
        // FiniteDouble 分量。
        double Number = 0,
        // Int64 分量。
        long Integer = 0,
        // OrderedUniqueList 分量。
        string[]? Items = null,
        // CustomOpenerSteps 分量。
        CustomOpenerStep[]? OpenerSteps = null)
    {
        public static StoredValue From(SettingValue value) => new(value.Kind, value.Bool, value.Text, value.Number, value.Integer, value.Items?.ToArray(), value.OpenerSteps?.ToArray());
        public bool TryValue(out SettingValue value) { try { value = Kind switch { SettingValueKind.Bool => SettingValue.FromBool(Bool), SettingValueKind.OptionKey => SettingValue.FromOptionKey(Text!), SettingValueKind.FiniteDouble => SettingValue.FromFiniteDouble(Number), SettingValueKind.Text => SettingValue.FromText(Text!), SettingValueKind.Int64 => SettingValue.FromInt64(Integer), SettingValueKind.OrderedUniqueList when Items is not null => SettingValue.FromOrderedUniqueList(Items), SettingValueKind.CustomOpenerSteps when OpenerSteps is not null => SettingValue.FromCustomOpenerSteps(OpenerSteps), _ => default }; return Enum.IsDefined(Kind) && (Kind is SettingValueKind.Bool or SettingValueKind.FiniteDouble or SettingValueKind.Int64 || Text is not null || Items is not null || OpenerSteps is not null); } catch (ArgumentException) { value = default; return false; } }
    }
    // 内部结构：宿主偏好的默认值与校验。
    private static class Defaults
    {
        public static Dictionary<HostPreferenceKey, SettingValue> Preferences() => new() { [HostPreferenceKey.WeaveSafetyMarginMs] = SettingValue.FromFiniteDouble(100), [HostPreferenceKey.TargetSwitchDelayMs] = SettingValue.FromFiniteDouble(150), [HostPreferenceKey.AllowMovementActions] = SettingValue.FromBool(true) };
        public static bool Validate(HostPreferenceKey key, SettingValue value, out SettingValue normalized) { normalized = value; if (key == HostPreferenceKey.AllowMovementActions) return value.Kind == SettingValueKind.Bool; if (value.Kind != SettingValueKind.FiniteDouble) return false; normalized = SettingValue.FromFiniteDouble(Math.Clamp(value.Number, 0, key == HostPreferenceKey.WeaveSafetyMarginMs ? 500 : 1000)); return true; }
    }
}
