# AEAssist4.ImGuiEx — ImGui 安全封装层

独立 UI 库（`net10.0-windows`）：不引用 Core、DI、i18n 或 `Configuration`；引用 Dalamud dev DLL（`Dalamud`、`Dalamud.Bindings.ImGui`、`Dalamud.Bindings.ImPlot`），接入 `AEAssist4.Analyzers`。不提供页面框架，本目录无直属 `.cs` 文件。

## 直属子目录

- `Primitives/` — 裸 ImGui 替换（DPI 缩放 + `ImRaii` 作用域）：`UiImage`、`UiInput`、`UiLayout`（含成对 `TreeNode`）、`UiPopup`（右键上下文菜单成对封装）、`UiSelect`（含成对 `Combo`）、`UiText`、`UiTooltip`、`UiWindow`、`UiWorldMarker`。
- `Layout/` — `Card`、`CardHeightCache`、`NavRailLayout`（左导航 + 右内容双栏布局容器）、`SegmentedTabs`。
- `Controls/` — `ConfigCheckbox`、`KeyCap`、`MetricGrid`（键值指标行 / 进度条行 / 决策轨迹行）、`PillToggle`（无圆点胶囊开关）、`ScaledButton`、`SegmentedStateBar`（三态胶囊控制条）、`StatusBadge`。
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

## 不封装范围

`GetIO`、窗口位置/尺寸、`SetNextWindow*`、`IsKeyPressed`、`ImRaii.PushColor`/`PushId`、OpenGL 后端。

## 验证

```powershell
dotnet build src/AEAssist4.ImGuiEx -c Debug -p:Platform=x64
dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 --filter "FullyQualifiedName~ImGuiExTests"
```

无头测试进程无 ImGui context，直接调用原生 ImGui 会触发访问违例；`ImGuiExTests` 仅覆盖纯逻辑与数据，视觉效果在模拟器中验证。
