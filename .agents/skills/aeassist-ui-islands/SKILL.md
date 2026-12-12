---
name: aeassist-ui-islands
description: 修改或新增 AEAssist4 宿主界面（浮岛风格）时使用——状态胶囊、热键/开关浮层、快捷面板、设置面板、主窗口与各模块页面，以及 ImGuiEx 里的控件、主题、动效、毛玻璃、滚动。给出该用哪个现成控件、每类改动必须遵守的规则、以及模拟器与游戏内两段验证流程。
---

# AEAssist4 浮岛风格界面改动指导

用途：让一次界面改动和现有风格一致、不重犯已经踩过的坑、并且经过模拟器和游戏两段验证。

先读（硬约束）：

- [AGENTS.md](../../../AGENTS.md)：全仓约定（无中文字面量、一类一文件、中文注释）。
- [`src/AEAssist4.ImGuiEx/AGENTS.md`](../../../src/AEAssist4.ImGuiEx/AGENTS.md)：硬规则 1–17 与「交互与动效守则」1–12，逐条有原因。
- [`docs/ui-islands.md`](../../../docs/ui-islands.md)：界面全貌、关键决策与原因、已知问题。

## 0. 先定范围

- 用户点名要改的先改；自己发现的问题和建议**列出来让用户拍板**，不要顺手加。
- 体验第一，风格第二。状态不能只靠颜色区分；浮层占地要小、默认锁定。
- 涉及视觉取舍（配色、尺寸、布局）而用户没给方案时，先出图或截图让用户选，再写代码。

## 1. 选现成的，不要新造

| 要做的 | 用这个 |
|---|---|
| 一扇新窗口 | `UiWindow.Begin`（自动带主题、毛玻璃、`NoCollapse`）；Dalamud `Window` 子类在 `PreDraw` 推 `IslandTheme.Push()` 并设 `AllowBackgroundBlur = false`，`Draw` 第一句 `UiGlass.WindowBackdrop()` |
| 屏幕上的浮层 | `IslandPanel`（垫底、锁定/解锁、拖动区 `DragSurfaceAt`） |
| 点开的面板（里面的控件会让别的窗口出现或消失） | `IslandFlyout`；`IslandPanel.Popup` 只用于"选一项就关"的下拉 |
| 开关 | 浮层里用 `ChipToggle`，设置行里用 `IslandSwitch` |
| 按钮 | `IslandButton`（图标 / 文字 / 下拉 / 页签；`hoverColor` 给状态色） |
| 分页 | `SegmentedTabs.Draw(id, labels, ref active)` |
| 分块 | `Card` |
| 滚动区 | 带 `UiScroll.Flags`，里面第一句 `using var scroll = UiScroll.Begin();` |
| 颜色 | `UiColors`；强调色只读 `UiColors.Accent()`，不在业务代码里写 `Vector4` |
| 半透明底色 | `UiGlass.SurfaceAlpha(不透明时的值, UiGlass.WindowSurfaceAlpha / PanelSurfaceAlpha / CardSurfaceAlpha)` |
| 点别处收起 | `UiMouse.ClickedAnywhere()`，不用 `ImGui.IsMouseClicked` |
| 可点的自绘控件 | 悬停时 `UiMouse.Hand()` |

## 2. 每类改动的规则

**状态变化必须有过渡**（悬停、选中、展开、显隐、数值变化）：

- 开合 / 悬停 / 淡入：`UiAnim.Toggle`、`UiAnim.Towards`。
- 位置与尺寸变化：`UiAnim.Spring`。**弹簧必须每帧推进**：某一帧没调用，下一帧会被当成"刚出现"直接跳到目标。目标只在部分帧里能算出来时，把上次的目标记下来每帧照样推进（参见 `NavRailLayout.FlushBar`）。
- 首次出现、换页：`UiAnim.Enter`、`UiAnim.Switch`。
- 做完逐项自查：这个控件有几种状态，每两种之间有没有过渡。

**改默认值必须迁移旧存档**：升 `OverlayLayoutLimits.SchemaVersion`，在 `OverlayLayoutReconcile` 里只替换仍停在旧默认值上的参数，加一条用真实旧存档做输入的测试。模拟器是全新存档，看不出老用户没变化。

**交互两个方向都要试**：开/关、显示/隐藏、解锁/锁定、向上/向下、展开/收起。只测一个方向是这套界面出现过最多次的返工原因。

**打开窗口的入口一律是开关**：再点一次关闭，文字或提示跟着变；经 `HostWindowSwitchboard` 走。窗口默认不打开。

**共用的标记最后画**：一栏共用的滑动指示条等整栏画完再画，否则被后面的条目盖住。

**滚轮只归一个地方**：新加能滚的控件后，试一下它和所在页面会不会一起滚。

**文案**：走 `App.Loc("key")` 并在调用点写中文注释；`src/AEAssist4/Config/loc/zh-cn.json` 与 `en.json` 同步增删。

**每帧不分配**：`Draw` 里不 `new`、不拼字符串、不建委托；要传 `Action` 时缓存成字段。

## 3. 验证

```powershell
# 1) 宿主测试
powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host -Fast

# 2) 模拟器界面自动化（截图在 artifacts/ui-tests/zh-cn/screenshots/）
dotnet build test/AEAssist4.Simulator -c Debug -p:Platform=x64
powershell -NoProfile -ExecutionPolicy Bypass -File tools/ui-test/run-ui-tests.ps1 -Configuration Debug -NoBuild

# 3) 进游戏
dotnet build AEAssist4.sln -c Release -p:Platform=x64
```

- 新交互要在 `test/AEAssist4.Simulator/Automation/Suites/` 里加步骤（浮层、胶囊、面板相关的放 `BardThreePopupsSuite`），正反两个方向都断言。
- 纯逻辑（尺寸、钳制、缓动、迁移）抽成纯函数，在 `test/AEAssist4.CombatRoutine.Tests/Ui/` 里测。
- 自动化基线：21 步过 20 步，`LayoutErrors=0`；失败的那 1 步是"开发者页展开树节点"，改动前就失败。多出新的失败或布局错误就是这次改坏的。
- 截图要自己打开看，不要只看通过数。
- **模拟器测不到的，必须进游戏**：毛玻璃与鼠标光、字体清晰度、点游戏画面收起面板、动画手感。游戏加载的是 `Output/Release/AEAssist4/AEAssist4.Loader.dll`，编译后在 Dalamud 里重载插件。
- 用户正在操作鼠标时，注入的输入会被取消；这时不要抢输入，把没能亲手验证的项目如实告诉用户。

## 4. 收尾

- 新规则写进 `src/AEAssist4.ImGuiEx/AGENTS.md` 的对应小节；决策或已知问题有变化时更新 `docs/ui-islands.md`。
- 汇报时分开说：改了什么、每个问题的原因、哪些验证过、哪些没验证、和方案不一致的地方。
- 不要把 `reports/`、`research_notes/`、`artifacts/` 提交进仓库。
- 提交、推送、提 PR 只在用户要求时做。
