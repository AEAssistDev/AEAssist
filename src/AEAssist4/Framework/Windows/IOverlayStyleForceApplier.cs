using AEAssist4.Config;

namespace AEAssist4.Framework.Windows;

// 从源 ACR 复制到目标 ACR 时可勾选的浮层项（位标志，可多选）。
[Flags]
public enum OverlayCopyItems : byte
{
    /// <summary>不复制任何项。</summary>
    None = 0,
    /// <summary>浮层外观样式（主色、尺寸、间距、透明度、标题栏与鼠标穿透）。</summary>
    Appearance = 1 << 0,
    /// <summary>开关浮层（Controls）左上角坐标。</summary>
    ControlsPosition = 1 << 1,
    /// <summary>热键浮层（Hotkeys）左上角坐标。</summary>
    HotkeysPosition = 1 << 2,
}

// 可参与浮层复制的已加载 ACR 描述。
public readonly record struct OverlayCopyTarget(
    // ACR 稳定键（与 LoadedRotation.Key 一致）。
    string Key,
    // 面向玩家的显示名。
    string Label,
    // 是否为当前激活的 ACR。
    bool IsCurrent);

// 「刷新全部 ACR 外观配置」与「复制浮层外观与位置」的接缝：宿主设置只认这个接口，
// 实现放在 CombatRoutine 侧（它能枚举已加载的 ACR 会话），避免 Framework 反向依赖 Modules。
public interface IOverlayStyleForceApplier
{
    /// <summary>把宿主默认外观批量应用到当前已加载的全部 ACR（内存即时生效 + 落盘排队），返回成功应用的会话数。</summary>
    int ForceApplyAll(OverlayStyleDefaults defaults);

    /// <summary>枚举当前已加载、可作为复制来源或目标的 ACR 列表。</summary>
    IReadOnlyList<OverlayCopyTarget> GetCopyTargets();

    /// <summary>
    /// 从 <paramref name="sourceKey"/> 指定的 ACR 复制选中的浮层项到 <paramref name="targetKeys"/> 指定的目标 ACR
    /// （自动跳过源自身，不动显隐、每行个数、锁定与独立面板）；返回成功应用的会话数。
    /// </summary>
    int CopyFromAcr(string sourceKey, IReadOnlyCollection<string> targetKeys, OverlayCopyItems items);
}
