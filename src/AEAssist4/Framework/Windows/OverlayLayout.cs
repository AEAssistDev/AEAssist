using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Framework.Windows;

// 浮层上一个窗格的布局存档（`overlay-layout.json` 里的一条）。
//
// 它只装"用户摆出来的样子"：位置、显隐、每行个数、透明度、锁定，以及项的顺序与灰名单。
// **尺寸不在这里**：窗格用 ImGui `AlwaysAutoResize` 跟随内容，按钮按自己的文本或图标定尺寸——
// 一份手调出来的宽高只会让"内容变多之后装不下"变成用户的活。窗格的**声明**（装哪一类项、
// 默认每行几个）在契约的 `OverlayPane` 里，两者按 `PaneKey` 对齐。
//
// 位置是 `float`（ImGui 的坐标），数值区间由 `OverlayLayoutLimits` 一处定义：读取时 clamp、
// 不抛也不退回默认——一个被手改坏的文件不该让用户丢掉整份布局。
public sealed record OverlayPaneLayout(
    // 窗格键（与契约 `OverlayPane.Key` 对齐；布局存档按它索引）。
    string PaneKey,
    // 是否显示。
    bool Visible,
    // 左上角 X（ImGui 屏幕坐标）。
    float X,
    // 左上角 Y。
    float Y,
    // 每行几个项。
    int PerRow,
    // 窗格背景不透明度（0.2..1.0）。
    double Alpha,
    // 是否锁定（锁定后不可拖动；窗格本来就不能手动缩放）。
    bool Locked,
    // 项的显示顺序（只含仍被声明的键；用户顺序保留、新键追加到末尾）。
    IReadOnlyList<string> Order,
    // 用户藏起来的项键（与仍被声明的键求交后保存）。
    IReadOnlyList<string> Hidden);

// ACR 独立工具面板的布局存档（记录弹出状态、位置、显隐、透明度与锁定）。
public sealed record StandalonePanelLayout(
    // 面板稳定键（与契约 `IAcrStandalonePanel.PanelKey` 对齐）。
    string PanelKey,
    // 是否已弹出为独立浮动窗口。
    bool PoppedOut,
    // 独立浮动窗口是否可见。
    bool Visible,
    // 独立浮动窗口左上角 X（ImGui 屏幕坐标）。
    float X,
    // 独立浮动窗口左上角 Y。
    float Y,
    // 背景不透明度（0.2..1.0）。
    double Alpha,
    // 是否锁定不可拖动。
    bool Locked);

// 浮层布局文件的载荷（Schema v3）：per-ACR 的全局外观（主色、鼠标穿透、尺寸与标题栏策略、总览窗开关）
// + 每窗格布局 + 独立面板布局。
public sealed record OverlayLayout(
    // 载荷格式版本（由 `AtomicJsonStore` 的信封另有一份格式版本，这里是载荷自己的）。
    int SchemaVersion,
    // 所属 rotation。
    SettingsOwner Owner,
    // 载荷修订号（与写到磁盘上的信封修订号一致，单调递增）。
    long Revision,
    // 每窗格一份布局（顺序即声明序）。
    IReadOnlyList<OverlayPaneLayout> Panes,
    // 主色（RGB 各分量 0..1，长度 3）。
    double[] AccentColor,
    // 是否鼠标穿透（穿透开着时浮层上的按钮点不动）。
    bool Clickthrough)
{
    /// <summary>热键图标边长（逻辑像素，28..64，默认 40）。</summary>
    public float IconSize { get; init; } = OverlayLayoutLimits.DefaultIconSize;

    /// <summary>胶囊开关高度（逻辑像素，22..44，默认 28）。</summary>
    public float PillHeight { get; init; } = OverlayLayoutLimits.DefaultPillHeight;

    /// <summary>浮层项间距（逻辑像素，2..16，默认 6）。</summary>
    public float ItemSpacing { get; init; } = OverlayLayoutLimits.DefaultItemSpacing;

    /// <summary>锁定时是否隐藏浮层标题栏（默认 true）。</summary>
    public bool HideTitleWhenLocked { get; init; } = OverlayLayoutLimits.DefaultHideTitleWhenLocked;

    /// <summary>ACR 总览浮窗是否打开（默认 false）。</summary>
    public bool HubOpen { get; init; } = OverlayLayoutLimits.DefaultHubOpen;

    /// <summary>ACR 声明的独立工具面板布局列表。</summary>
    public IReadOnlyList<StandalonePanelLayout> StandalonePanels { get; init; } = [];
}

// 布局存档的数值区间与默认值。全部集中在这里：clamp 在 reconcile 一处做，
// 渲染器与设置页只读这里的常量——同一个区间写第二遍就必然写歪一次。
internal static class OverlayLayoutLimits
{
    // 载荷格式版本（v3）。读取 v2 存档时在 reconcile 阶段自动迁移升级至 v3。
    internal const int SchemaVersion = 3;

    // 每行个数的区间。
    internal const int MinPerRow = 1;
    internal const int MaxPerRow = 12;

    // 背景不透明度的区间。
    internal const double MinAlpha = 0.2;
    internal const double MaxAlpha = 1.0;

    // 热键图标边长区间与默认值（逻辑像素）。
    internal const float MinIconSize = 28f;
    internal const float MaxIconSize = 64f;
    internal const float DefaultIconSize = 40f;
    internal const float IconButtonSize = DefaultIconSize;

    // 胶囊开关高度区间与默认值（逻辑像素）。
    internal const float MinPillHeight = 22f;
    internal const float MaxPillHeight = 44f;
    internal const float DefaultPillHeight = 28f;

    // 浮层项间距区间与默认值（逻辑像素）。
    internal const float MinItemSpacing = 2f;
    internal const float MaxItemSpacing = 16f;
    internal const float DefaultItemSpacing = 6f;

    internal const bool DefaultHideTitleWhenLocked = true;
    internal const bool DefaultHubOpen = false;

    // 新窗格的第一个落点，以及窗格之间的间距（像素）。
    internal const float DefaultOriginX = 40;
    internal const float DefaultOriginY = 40;
    internal const float PaneGap = 16;

    // 下一个窗格的纵向步长估算。
    internal const float EstimatedTitleHeight = 28;
    internal const float EstimatedRowHeight = 56;
    internal const float EstimatedPanePadding = 16;

    // 新窗格的默认透明度：首次出现不透明。"半透明开局"会让浮层看不见。
    internal const double DefaultPaneAlpha = 1.0;

    // 没存过主色时的默认值。返回新数组而不是共享一个静态数组。
    internal static double[] DefaultAccentColor() => [0.35, 0.65, 0.95];
}
