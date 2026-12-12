# AEAssist4.ImGuiEx — ImGui 安全封装层

独立 UI 库（`net10.0-windows`）：不引用 Core、DI、i18n 或 `Configuration`；引用 Dalamud dev DLL（`Dalamud`、`Dalamud.Bindings.ImGui`、`Dalamud.Bindings.ImPlot`），接入 `AEAssist4.Analyzers`。不提供页面框架，本目录无直属 `.cs` 文件。

## 直属子目录

- `Primitives/` — 裸 ImGui 替换（DPI 缩放 + `ImRaii` 作用域）：`UiImage`、`UiInput`、`UiLayout`（含成对 `TreeNode`）、`UiPopup`（右键上下文菜单成对封装）、`UiFont`（按指定字号画小字、两行拆分与缩放适配）、`UiSelect`（含成对 `Combo`）、`UiText`、`UiTooltip`、`UiWindow`、`UiWorldMarker`。
- `Layout/` — `Card`、`CardHeightCache`、`IslandPanel`（浮岛风格浮层面板：窗口不画标题 / 背景 / 描边，内容后垫大圆角半透明底；解锁时加虚线框与下方可拖动的抓手标签；`IslandPanelStyle` 定圆角 / 内边距 / 描边 / 投影；另含 `DragSurface` 整面拖动与成对封装的 `Popup` 弹出面板）、`IslandFlyout`（自己管开合的浮出面板：普通窗口而非弹出层，开合带淡入淡出与位移）、`IslandTheme`（全局浮岛主题：所有窗口打开前推入的整套配色与圆角 / 间距，ImGui 自带控件随之统一；强调色取 `UiColors.Accent()`）、`NavRailLayout`（左导航 + 右内容双栏布局容器）、`SegmentedTabs`。
- `Controls/` — `ConfigCheckbox`、`KeyCap`、`MetricGrid`（键值指标行 / 进度条行 / 决策轨迹行）、`PillToggle`（无圆点胶囊开关）、`ChipToggle`（浮岛风格紧凑胶囊开关：实心圆点 / 空心圆圈 + 翻转动效，战斗浮层开关窗格用）、`IslandButton`（浮岛图标按钮与文字按钮：矢量图形 `IslandGlyph`，样式 `IslandButtonKind`，含下拉 / 页签 / 文字 / 细描边）、`IslandSwitch`（浮岛滑动开关：34×20 轨道，翻转时滑块回弹）、`IslandSearchBox`（带放大镜与提示语的圆角搜索框）、`ScaledButton`、`SegmentedStateBar`（三态胶囊控制条）、`StatusBadge`。
- `Effects/` — `UiFx`（零堆分配的翻转动效：扩散描边 + 粒子，位置每帧由控件矩形算出；在 `IslandPanel` 范围内自动画在全部内容之上；另含虚线圆角描边 `AddDashedRoundedRect`、状态点呼吸光环 `DrawStatusDot` 与沿圆角描边匀速环绕的光 `DrawOrbit`）、`UiAnim`（线性过渡表：按控件 ID 记 0..1 进度，悬停 / 选中 / 展开 / 显隐都走它）、`ToggleFxTracker`（按控件 ID 记翻转时刻，固定容量）、`StadiumShape`（胶囊轮廓取点）、`RoundedRectShape`（圆角矩形按弧长取点）。
- `Safety/` — `UiColors`（集中颜色表，禁止在业务 UI 散落 `Vector4`）。
- `Automation/` — 零生产开销语义化 UI 探针（`UiAutomationProbe` / `UiWidgetNode` / `UiWidgetRole`）与纯托管布局审计器（`UiLayoutAuditor`），默认关闭；仅在模拟器 `--ui-test` 启用。

## 硬规则

1. Begin/End 统一走 `ImRaii` 或 `UiWindow.Scope`；Core 内手写成对调用触发 `AEAS0009`（本库命名空间 `AEAssist4.ImGuiEx.*` 为封装豁免面）。
2. `UiWindow.Begin` 返回 `Scope`：`Visible` 表示内容是否可绘制，`Dispose` 无条件配对 `End`；以 `using var window = ...` 包裹正文、`if (!window.Visible) return;` 提前退出仍保证正确 `End`。
3. 无配对风险的调用直接暴露（`UiTooltip.SetTooltip`、`UiLayout.SameLine`、`Separator`）；有配对风险的封装接收 `Action`（`UiLayout.Child`/`Width`/`Row`）。
4. 字符串字面量禁含中文（`AEAS0001`）：界面文案由调用点本地化后传入，异常消息使用英文。
5. DPI 缩放仅在本库内乘一次 `ImGuiHelpers.GlobalScale`（`UiLayout.Width`、`UiImage.Scaled` 接收逻辑像素），调用方不得重复缩放。
6. `label` 参数为已本地化的显示文本并兼作 ImGui widget ID，同窗同名控件须使用 `"文本##固定id"`。
7. `UiText` 统一使用 `TextUnformatted`，避免 `ImGui.Text` 的 printf 格式化吞掉 `%`。
8. `Card` 子窗口 ID 由 `Card.MakeId(id, label)` 派生，高度缓存于 `CardHeightCache`（容量 64、LRU）；`id` 与 `label` 均空抛 `InvalidOperationException`，同窗同标题卡片须显式提供不同 `id`。
9. `SegmentedTabs.Draw` / `ActiveIndex` 按索引记录选中项，分段集合应在装配期固定；`NavRailLayout.DrawNavigation` 以 `ClampSelectedIndex` 钳制索引并以左右双 `ImRaii.Child` 隔离滚动区。
10. `PillToggle` / `SegmentedStateBar` / `MetricGrid` 均提供纯逻辑尺寸或钳制函数（`Measure` / `ComputePillSize` / `ComputeSegmentWidth` / `ClampFraction`）以便无头测试；真实绘制路径走 `MeasureScreen` 与零堆分配 DrawList 原语。
11. `UiPopup.ContextWindow` / `ContextItem` 用 `try/finally` 保证 `BeginPopupContext*` 与 `EndPopup` 严格成对。
12. 本库不吞异常，异常隔离由调用方负责（如 `RotationOverlayRenderer` / `AcrHubWindow`）。
13. 命名空间固定 `AEAssist4.ImGuiEx.{Sub}`，公开类型须写 XML 注释；不写无真实调用点的封装。
14. 浮岛风格是全局的：每扇窗口在打开前推入 `IslandTheme.Push()`（Dalamud `Window` 子类在 `PreDraw` 推入、`PostDraw` 释放），强调色只读 `UiColors.Accent()`；业务 UI 不自己推窗口 / 按钮配色。
15. 两态切换不许一帧跳变：悬停、选中、展开、显隐一律经 `UiAnim`（匀速，悬停 0.10 秒、状态 0.14 秒）；新控件做完要对照这一条自查。
16. 面板里有"会让别的窗口出现或消失"的控件时，用 `IslandFlyout`，不用 `IslandPanel.Popup`：ImGui 弹出层在别的窗口抢到焦点时会被自动关掉。`Popup` 只用于"选一项就关"的下拉列表。
17. 交互要两个方向都测：开 / 关、显示 / 隐藏、解锁 / 锁定各走一遍，并写进模拟器的界面自动化步骤（参见 `BardThreePopupsSuite` 里快捷面板那一步）。

## 不封装范围

`GetIO`、窗口位置/尺寸、`SetNextWindow*`、`IsKeyPressed`、`ImRaii.PushColor`/`PushId`、OpenGL 后端。

## 验证

```powershell
dotnet build src/AEAssist4.ImGuiEx -c Debug -p:Platform=x64
dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 --filter "FullyQualifiedName~ImGuiExTests"
```

无头测试进程无 ImGui context，直接调用原生 ImGui 会触发访问违例；`ImGuiExTests` 仅覆盖纯逻辑与数据，视觉效果在模拟器中验证。

## 交互与动效守则（游戏内实测得来）

1. **点击不一定到得了 ImGui**：Dalamud 只在鼠标压着插件窗口时才把按键交给 ImGui，点游戏画面的那一下 `ImGui.IsMouseClicked` 恒为假。"点别处收起"一律用 `UiMouse.ClickedAnywhere()`（真机上额外读系统鼠标键；模拟器与界面自动化里不读）。模拟器的点击全部经过 ImGui，测不出这类问题。
2. **`IsItemHovered` 只看矩形**（ImGui 1.88）：盖在按钮上的拖动区要用 `ImGuiP.GetHoveredID() == ImGuiP.GetItemID()` 判断是不是自己被悬停，否则按钮上也会显示移动光标。可点的自绘控件悬停时调 `UiMouse.Hand()`。
3. **动效分三类**：开合 / 悬停 / 淡入用 `UiAnim.Toggle` / `Towards`（减速逼近，`GlideStep`）；位置与尺寸变化（页签高亮块、导航竖条、面板宽高）用 `UiAnim.Spring` / `SpringStep`（有加速、减速与回弹，时长与距离无关）；显式进度用 `Step` 再套 `EaseOutCubic` / `EaseOutBack`。不要用匀速走位置。
4. **列表圆点**用 `UiText.Bullet`（自绘圆点 + 折行），不要 `ImGui.Bullet` + `SameLine(0, 0)`：圆点位置跟着 FramePadding 走，内边距一大就压字。
5. **能收进面板的不要另开窗口**：设置面板（`SettingsDrawer`）用 `SegmentedTabs.Draw(id, labels, ref active)` 切页，内嵌 `AcrHubWindow` 的页；面板宽度按页变化并用 `FitWidth` 收进游戏窗口。
6. **毛玻璃与鼠标背景光**走 `UiGlass`：用 Dalamud 渲染器自带的模糊回调（`ImGuiHelpers.PrependBlurBehind` / `AddBlurBehind`），不自己写着色器。普通窗口经 `UiWindow.Begin` 自动带上；Dalamud `Window` 子类在 `PreDraw` 里设 `AllowBackgroundBlur = false`、`Draw` 第一句调 `UiGlass.WindowBackdrop()`；自己画垫底的面板由 `IslandPanel` 处理。只有真机开（`UiGlass.Supported` 由 `CoreEntry` 置位），模拟器里底色不透明、截图不变。要用底色的地方写 `UiGlass.SurfaceAlpha(原值, 玻璃值)`，不要写死不透明度。
7. **滚动容器**一律带 `UiScroll.Flags` 并在里面第一句写 `using var scroll = UiScroll.Begin();`：滚轮平滑滚动、上下边缘渐隐（不被一刀切断）。`NavRailLayout` 与 `UiLayout.Child` 已经内置；新写的 `ImRaii.Child` 滚动区要自己加。
8. **渐隐是改顶点透明度，不是盖色带**（底色半透明时色带会露出来）。`UiScroll` 只淡出小图元；高度超过渐隐带三倍的大块底不动，否则整块会从头渐变到尾甚至消失。
9. **调整位置不挡点击**：浮层的拖动区（`IslandPanel.DragSurfaceAt`）排在内容之后、矩形取垫底范围，只有空白处能拖；不要再用 `Inert` 把内容变成点不动。
10. **滚轮只归一个地方**：`UiScroll` 只在鼠标真正停在本窗口（或不会自己滚的子窗口）上时才接滚轮；弹出层（下拉列表、菜单）和能自己滚的子窗口（带滚动的表格）由 ImGui 原生处理。新加能滚的控件时两边都试一遍，别出现两处一起滚。
11. **会互相遮挡的共用标记最后画**：一栏共用的滑动指示条（`NavRailLayout.FlushBar`）要等整栏条目画完再画，否则往上滑时被后面的条目底色盖住。
12. **带标题栏的窗口一律 `NoCollapse`**：主题的控件内边距较大，ImGui 标题栏上折叠与关闭按钮的点击范围会重叠。
