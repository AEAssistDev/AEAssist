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

// 浮层布局文件的载荷：per-ACR 的全局外观（主色、鼠标穿透）+ 每窗格一份布局。
//
// 主色与鼠标穿透是**顶层**字段而不是每窗格一份：穿透作用于所有窗格，主色也是整套浮层的配色；
// 拆进窗格里会让"改一次颜色"变成"改 N 次"，并且必然出现 N 个窗格颜色不一致的状态。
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
    bool Clickthrough);

// 布局存档的数值区间与默认值。全部集中在这里：clamp 在 reconcile 一处做，
// 渲染器与设置页只读这里的常量——同一个区间写第二遍就必然写歪一次。
internal static class OverlayLayoutLimits
{
    // 载荷格式版本。v2：删掉 width/height/buttonWidth/buttonHeight/fontScale——窗格改自适应，
    // 旧文件里多出来的那五个字段读的时候被忽略，其余值（位置、显隐、alpha、顺序）原样保留。
    internal const int SchemaVersion = 2;

    // 每行个数的区间。
    internal const int MinPerRow = 1;
    internal const int MaxPerRow = 12;

    // 背景不透明度的区间。
    internal const double MinAlpha = 0.2;
    internal const double MaxAlpha = 1.0;

    // 热键图标按钮的边长（逻辑像素）。窗格自适应之后这是唯一的"尺寸"常量：
    // 图标本身是游戏给的方形贴图，再大只是占地方；再小键位文字就压住画面了。
    internal const float IconButtonSize = 40;

    // 新窗格的第一个落点，以及窗格之间的间距（像素）。
    internal const float DefaultOriginX = 40;
    internal const float DefaultOriginY = 40;
    internal const float PaneGap = 16;

    // 下一个窗格的纵向步长估算。窗格尺寸由内容决定，宿主在**摆放新窗格**那一刻拿不到它这一帧的高度
    // （reconcile 是纯函数，跑在 ImGui 之外），所以按"标题栏 + 行数 × 行高 + 留边"估一个值往下排；
    // 用户拖动之后存档里就有真实坐标，这三个值只影响"第一次出现 / 点重置位置"。
    internal const float EstimatedTitleHeight = 28;
    internal const float EstimatedRowHeight = 56;
    internal const float EstimatedPanePadding = 16;

    // 新窗格的默认透明度：首次出现不透明。旧版默认 0.9 那种"半透明开局"正是"浮层看不见"的一半原因。
    internal const double DefaultPaneAlpha = 1.0;

    // 没存过主色时的默认值。返回新数组而不是共享一个静态数组：`AccentColor` 是可变数组，
    // 共享它等于让一次 `AccentColor[0] = …` 改掉所有会话的默认色。
    internal static double[] DefaultAccentColor() => [0.35, 0.65, 0.95];
}
