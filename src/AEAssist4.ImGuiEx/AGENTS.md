# AEAssist4.ImGuiEx — ImGui 安全封装层

独立 UI 库（`net10.0-windows`）：不引用 Core、DI、i18n、Configuration；引用 Dalamud dev DLL（`Dalamud`、`Dalamud.Bindings.ImGui`、`Dalamud.Bindings.ImPlot`），同样挂 AEAS 分析器。**没有页面框架**。

## 四层

- `Primitives/` — 裸 ImGui 替换（DPI + ImRaii）：`UiText`、`UiLayout`、`UiSelect`、`UiInput`、`UiTooltip`、`UiImage`、`UiWindow`、`UiWorldMarker`。
- `Layout/` — `Card`、`CardHeightCache`、`Section`、`SegmentedTabs`。
- `Controls/` — `ComboSelector`、`ConfigCheckbox`、`KeyCap`、`ScaledButton`、`StatusBadge`。
- `Safety/` — `UiColors`：颜色值集中在这里，不散落 `Vector4`。

本目录没有直属 `.cs`。

## 硬规则

1. Begin/End 一律走 `ImRaii` 或 `UiWindow.Scope`；手写成对调用是编译错误（`AEAS0009`）。
2. `UiWindow.Begin` 返回 `Scope`，`Visible` 为窗口是否可画（被裁剪/折叠时为 false）；`Dispose` 无条件 `End`。用 `using var window = ...` 包住整个正文，`if (window.Visible)` 决定画不画——提前 `return` 也会正常 `End`。
3. 无配对可漏的调用直接调、不套作用域：`UiTooltip.SetTooltip`、`UiLayout.SameLine`、`Separator`。有配对风险的收 `Action`（`UiLayout.Child`/`Width`/`Row`），配对在内部。
4. 字符串字面量不得含中文（`AEAS0001` 编译错误）：面向用户的文案由调用点本地化，异常消息写英文。
5. DPI 换算只在本库内部做一次：`UiLayout.Width`、`UiImage.Scaled` 收**逻辑像素**，内部乘 `ImGuiHelpers.GlobalScale`；调用方不要再乘。
6. 带 `label` 的参数是**显示文本**，不是 i18n key（调用点 `App.Loc(...)` 后传入）；它同时是 widget ID，同名控件会串值，用 `"文本##固定id"`。
7. `UiText` 一律 `TextUnformatted`：`ImGui.Text` 的 printf 格式串会吃掉 `%`。
8. `Card` 的子窗口 ID 由 `Card.MakeId(id, label)` 派生（`id` 缺省取 `label`），高度存 `CardHeightCache`（上限 64、LRU）；两者都不进实例字段。`id` 与 `label` 都空时 `MakeId` 抛 `InvalidOperationException`：同一窗口里**标题相同的卡片必须显式给不同 `id`**。
9. `SegmentedTabs.Draw` / `ActiveIndex` **按索引**记选中：运行期增删分段会让选中项平移，分段集合应在装配期定下。
10. 异常隔离由调用方做：本库不 try/catch 调用点的异常；作者 tab 的 try/catch 在 Core 的 `RotationPanel.DrawUser`（`CoreLogger.Error`）。
11. 命名空间统一 `AEAssist4.ImGuiEx.{Sub}`，公开类型写 XML doc。
12. 每个新建入口先有真实调用点；没有调用点的入口不写。

## 用法

```csharp
using var window = UiWindow.Begin("My Pane###my-pane", ImGuiWindowFlags.NoCollapse);
if (!window.Visible)
    return;
var active = SegmentedTabs.Draw("my-tabs", ["A", "B"]);
```

## 故意不封装

`GetIO`、窗口位置/尺寸、`SetNextWindow*`、`IsKeyPressed`、`ImRaii.PushColor`/`PushId`、OpenGL 后端。窗口位置与尺寸属于窗格布局，不属于作用域。

## 验证

```powershell
dotnet build src/AEAssist4.ImGuiEx
dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 --filter "FullyQualifiedName~ImGuiExTests"
```

**画出来的样子没有自动测试**：无头进程没有 ImGui context，任何真 ImGui 调用都是进程级访问违例。`ImGuiExTests` 只覆盖纯函数与纯数据，视觉效果在模拟器里对照。
