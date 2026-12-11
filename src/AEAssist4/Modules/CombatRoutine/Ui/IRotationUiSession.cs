using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Windows;

namespace AEAssist4.CombatRoutine.Ui;

// ACR 作者 UI 运行期会话接口：持有单个 ACR 的配置快照、热键、预设与持久化状态。
public interface IRotationUiSession : IAsyncDisposable
{
    SettingsOwner Owner { get; }
    PackageSessionKey SessionKey { get; }
    RotationUi Definition { get; }
    /// <summary>本 rotation 声明的动作目录：浮层用它把 `PriorityRequest` 热键的 binding 解析成动作图标。</summary>
    ActionCatalog Catalog { get; }
    RotationUiSnapshot Snapshot { get; }
    RotationUiPersistence Persistence { get; }
    IReadOnlyList<AuthoringMigrationDiagnostic> MigrationDiagnostics { get; }
    bool SetControl(string key, SettingValue value);
    bool SetSetting(string key, SettingValue value);
    bool ApplyMutation(string key);
    /// <summary>应用一个具名预设：依次写入它引用的每条 mutation。未知键或已关闭返回 false。</summary>
    bool ApplyPreset(string key);
    bool IsApplicable(string key);
    bool SetHotkey(string key, bool enabled, HotkeyChord chord);
    /// <summary>清除热键绑定（键码清零并停用）；未知键或会话已关闭返回 false。</summary>
    bool ClearHotkey(string key);
    /// <summary>读某个热键**当前生效**的启用状态与键位（override 优先于声明里的默认值）；未知键返回 (false, default)。</summary>
    (bool Enabled, HotkeyChord Chord) ReadHotkey(string key);
    HostPreferenceRead ReadPreference(HostPreferenceKey key, SettingValueKind kind);
    bool SetPreference(HostPreferenceKey key, SettingValue value);
    void PublishFrame();
    HotkeyDispatch EvaluateHotkey(HostInputState input);
    bool EvaluateHotkeys(HostInputState input, Func<HotkeyDispatch, bool> dispatch);
    /// <summary>合并后的「设定键 → 值」，供 ACR callback 读设置。每次 PublishFrame 换新实例。</summary>
    IReadOnlyDictionary<string, SettingValue> ContractSettings { get; }
    /// <summary>浮层窗格声明，包含宿主补充的 Controls 项，会话生命周期内不变。</summary>
    IReadOnlyList<OverlayPane> Panes { get; }
    /// <summary>浮层布局（第五个持久化文件）：与 <see cref="Panes"/> reconcile 之后的每窗格布局 + 全局外观。</summary>
    OverlayLayout OverlayLayout { get; }
    /// <summary>应用一份改过的浮层布局：内存即时生效、落盘排队（与既有四个文件同一条写路径）。</summary>
    bool ApplyOverlayLayout(OverlayLayout mutated);
    /// <summary>
    /// 把"点浮层上的那个按钮"当成"按一下那个热键"：启用 / 条件 / 仅战斗 / 1 秒防抖与按键路径
    /// **共用同一份状态**，命中后交给 <paramref name="dispatch"/>。
    /// </summary>
    bool InvokeHotkey(string key, Func<HotkeyDispatch, bool> dispatch);
    void Close();
}
