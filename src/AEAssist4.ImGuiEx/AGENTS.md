# AEAssist4.ImGuiEx — ImGui 安全封装层

独立 UI 库（`net10.0-windows`）：不引用 Core、DI、i18n 或 `Configuration`；引用 Dalamud dev DLL（`Dalamud`、`Dalamud.Bindings.ImGui`、`Dalamud.Bindings.ImPlot`），接入 `AEAssist4.Analyzers`。不提供页面框架，本目录无直属 `.cs` 文件。

## 直属子目录

- `Primitives/` — DPI 缩放 + `ImRaii`/值类型 `using` 作用域：`ClipRectScope`（`ImDrawListPtr` 裁剪 RAII）、`UiFont`（小字烘焙渲染、折行与缩放）、`UiImage`、`UiInput`、`UiLayout`（含 `TreeNode` 与 `Child`）、`UiMouse`（`ClickedAnywhere` 与手型光标）、`UiPopup`（右键菜单）、`UiSelect`（`Combo`）、`UiText`（`TextUnformatted`、`VisibleSpan` 与 `Bullet`）、`UiTooltip`、`UiWindow`、`UiWorldMarker`。
- `Layout/` — `Card`、`CardHeightCache`、`IslandPanel`（无原生框浮岛面板：大圆角半透明垫底、解锁流动虚线框、`DragSurfaceAt` 空白拖动与 `Popup`）、`IslandFlyout`（自管开合与淡入位移的普通浮出窗）、`IslandTheme`（全局浮岛主题，强调色取 `UiColors.Accent()`）、`NavRailLayout`（双栏隔离滚动容器）、`SegmentedTabs`。
- `Controls/` — `ConfigCheckbox`、`KeyCap`、`MetricGrid`、`PillToggle`、`ChipToggle`、`IslandButton`（矢量图标 `IslandGlyph` 与多样式文字按钮 `IslandButtonKind`）、`IslandSwitch`、`IslandSearchBox`、`ScaledButton`、`SegmentedStateBar`、`StatusBadge`、`UiBanner`、`UiDangerButton`（`UiDangerButtonState`）、`UiEmptyState`、`UiSearchInput`、`UiSectionHeader`、`UiToast`。
- `Effects/` — `UiFx`（零分配翻转动效、`AddDashedRoundedRect`、`DrawStatusDot`、`DrawOrbit`）、`UiAnim`（固定容量过渡与弹簧表）、`UiGlass`（毛玻璃回调与鼠标柔光）、`UiScroll`（平滑滚轮与顶点边缘渐隐）、`ToggleFxTracker`、`StadiumShape`、`RoundedRectShape`。
- `Safety/` — `UiColors`（集中颜色表，禁止在业务 UI 散落 `Vector4`）。
- `Automation/` — 零生产开销语义化 UI 探针（`UiAutomationProbe` / `UiWidgetNode` / `UiWidgetRole`）与布局审计器（`UiLayoutAuditor`），默认关闭；仅 `--ui-test` 启用并在 `EndFrame()` 发布不可变快照。

## 硬规则

1. 成对 `ImGui`/`ImGuiP`/`ImDrawListPtr`/`ImPlot` 调用统一走 `ImRaii`、`UiWindow.Scope` 或 `ClipRectScope`；外部手写成对调用触发 `AEAS0009`（`AEAssist4.ImGuiEx.*` 为封装豁免面）。
2. `UiWindow.Begin` 返回 `Scope`：`Visible` 表示是否绘制正文，`Dispose` 无条件配对 `End`（`Backdrop` 异常时亦先 `End` 再抛出）；调用方以 `using var window = ...` 包裹正文。
3. 无配对风险的调用直接暴露（`UiTooltip.SetTooltip`、`UiLayout.SameLine`、`Divider`）；有配对风险的封装接收 `Action` 或返回 `IDisposable` 值类型作用域。
4. 字符串字面量禁含中文（`AEAS0001`）：界面文案由调用点本地化后传入，异常消息使用英文。
5. DPI 缩放仅在本库内乘一次 `ImGuiHelpers.GlobalScale`（`UiLayout.Width`、`UiImage.Scaled` 接收逻辑像素），调用方不得重复缩放。
6. `label` 参数兼作显示文本与 ImGui widget ID，同窗同名控件须使用 `"文本##固定id"`；自绘文本统一用 `UiText.VisibleSpan(label)` 剥离 `##` 后缀再测量与绘制。
7. `UiText` 统一使用 `TextUnformatted`，避免 `ImGui.Text` 的 printf 格式化吞掉 `%`。
8. `Card` 子窗口 ID 由 `Card.MakeId(id, label)` 派生，高度缓存于 `CardHeightCache`（容量 64、LRU）；`id` 与 `label` 均空抛 `InvalidOperationException`，同窗同标题卡片须显式提供不同 `id`。
9. `SegmentedTabs.Draw` / `ActiveIndex` 按索引记录选中项，分段集合在装配期固定；`NavRailLayout.DrawNavigation` 以 `ClampSelectedIndex` 钳制索引并以左右双 `ImRaii.Child` 隔离滚动区，稳态零闭包/零字符串分配。
10. `PillToggle` / `SegmentedStateBar` / `MetricGrid` 均提供纯逻辑尺寸或钳制函数以便无头测试；真实绘制路径走 `MeasureScreen` 与零堆分配 DrawList 原语。
11. `UiPopup.ContextWindow` / `ContextItem` 与 `IslandPanel.EndCore` 用 `try/finally` 保证原生栈与通道拆分严格成对。
12. 本库不吞业务异常，异常隔离由调用方负责（如 `RotationOverlayRenderer` / `AcrHubWindow`）。
13. 命名空间固定 `AEAssist4.ImGuiEx.{Sub}`，公开类型须写 XML 注释；不写无真实调用点的封装。
14. 浮岛风格全局生效：每扇窗口打开前推入 `IslandTheme.Push()`（Dalamud `Window` 子类在 `PreDraw` 推入、`PostDraw` 释放），强调色只读 `UiColors.Accent()`；业务 UI 不自行推窗口或按钮配色。
15. 两态切换禁一帧跳变：悬停、选中、展开、显隐一律经 `UiAnim`（悬停 0.10 秒、状态 0.14 秒）。
16. 会触发其他窗口显隐的面板用 `IslandFlyout`，不用 `IslandPanel.Popup`（弹出层失焦即自动关闭，仅用于单选即关的下拉列表）。
17. 交互须双向验证（开/关、显/隐、解锁/锁定），并纳入模拟器界面自动化套件（如 `BardThreePopupsSuite`）。

## 不封装范围

`GetIO`、窗口位置/尺寸、`SetNextWindow*`、`IsKeyPressed`、`ImRaii.PushColor`/`PushId`、OpenGL 后端。

## 验证

```powershell
dotnet build src/AEAssist4.ImGuiEx -c Debug -p:Platform=x64
dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 --filter "FullyQualifiedName~ImGuiExTests"
```

无头测试进程无 ImGui context，直接调用原生 ImGui 会触发访问违例；`ImGuiExTests` 仅覆盖纯逻辑与数据，视觉效果在模拟器中验证。

## 交互与动效守则（真机约束）

1. **画面外点击走 `UiMouse.ClickedAnywhere()`**：Dalamud 仅在鼠标悬停插件窗口时向 ImGui 投递点击，点游戏世界时 `ImGui.IsMouseClicked` 恒为假；点击外部收起或取消二次确认一律用 `UiMouse.ClickedAnywhere()`（或 `UiDangerButtonState`）。
2. **`IsItemHovered` 只看矩形**：盖在按钮上的拖动区须用 `ImGuiP.GetHoveredID() == ImGuiP.GetItemID()` 判定自身悬停；可点击自绘控件悬停时调 `UiMouse.Hand()`。
3. **动效分类**：开合/悬停/淡入用 `UiAnim.Toggle` / `Towards`（`GlideStep`）；位置与尺寸变化（页签高亮块、导航竖条、面板宽高）用 `UiAnim.Spring` / `SpringStep`；显式进度用 `Step` 套 `EaseOutCubic` / `EaseOutBack`。
4. **列表圆点**用 `UiText.Bullet`（自绘圆点 + 缩进折行），不用 `ImGui.Bullet`。
5. **内嵌优先于另开窗口**：`SettingsDrawer` 用 `SegmentedTabs.Draw(id, labels, ref active)` 切页并内嵌 `AcrHubWindow` 页，按页宽调 `FitWidth` 收进视口。
6. **毛玻璃与鼠标光**走 `UiGlass`（`PrependBlurBehind` / `AddBlurBehind`）：普通窗口经 `UiWindow.Begin` 自动挂载；Dalamud `Window` 子类设 `AllowBackgroundBlur = false` 并在 `Draw` 首句调 `UiGlass.WindowBackdrop()`；自绘垫底面板归 `IslandPanel`。仅真机开启（`UiGlass.Supported`），底色透明度统一走 `UiGlass.SurfaceAlpha(原值, 玻璃值)`，右键转视角期间复用最近一次合法鼠标坐标平滑淡出。
7. **滚动容器**一律带 `UiScroll.Flags` 并在首句写 `using var scroll = UiScroll.Begin();`（`NavRailLayout`、`UiLayout.Child` 与滚动 `Card` 已内置）。
8. **边缘渐隐改顶点透明度**：`UiScroll` 仅淡出小图元，高度超过渐隐带三倍的大块底色保持不变。
9. **调整位置不挡点击**：浮层拖动区（`IslandPanel.DragSurfaceAt`）排在内容之后、矩形取垫底范围，仅空白处可拖，不用 `Inert` 锁死内部开关与热键。
10. **滚轮归属唯一**：`UiScroll` 仅在鼠标停在本窗口（或无独立滚动的子窗口）时接管滚轮；弹出层与自带滚动的表格归 ImGui 原生处理。
11. **共用滑动指示条最后画**：`NavRailLayout.FlushBar` 须在整栏条目画完后调用，避免上移时被后画条目的底色遮盖。
12. **带标题栏窗口一律 `NoCollapse`**：避免大内边距下折叠与关闭按钮点击区重叠。
