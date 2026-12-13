# 浮岛风格界面：设计结论与交接说明

本文给接手界面工作的开发者：这套界面是什么、为什么这样做、代码在哪、怎么验证、还有什么没做完。逐条的写法规则在 [`src/AEAssist4.ImGuiEx/AGENTS.md`](../src/AEAssist4.ImGuiEx/AGENTS.md)（硬规则 14–17 与「交互与动效守则」），本文不重复，只讲全貌和决策。动手改界面时配合 skill `aeassist-ui-islands` 使用。

## 1. 设计目标

顺序固定：**体验第一，风格第二**。四条结论来自前期调研（默认值与预设、状态可读、设置可找可撤、浮层锁定与编辑分离），落到界面上是：

- **状态一眼能看懂，且不只靠颜色**：运行 / 暂停 / 停止同时有文字、图形和动效差异。
- **常用的放外面，细节收进去**：平时屏幕上只有胶囊和两块浮层，设置在面板里按页展开。
- **设置能找到、能撤回**：可搜索，改过的项有标记，可单项恢复，可只看改过的。
- **浮层不打扰战斗**：占地小、默认锁定、半透明暗底保证任何画面上都读得清。
- **动效服务于反馈**：每个状态变化都有过渡，但开销要小（零堆分配，粒子个位数）。

## 2. 界面组成

| 界面 | 作用 | 入口代码 |
|---|---|---|
| 状态胶囊 | 状态点 + 状态文字 + ACR 名 + 暂停/继续 + 停止 + 主动攻击 + 快捷 + 设置；精简模式保留状态、暂停/继续、停止与主动攻击 | `Modules/CombatRoutine/Ui/StatusCapsule.cs` |
| 快捷面板 | 起手、当前时间轴、两块浮层的显隐、"调整位置"开关 | `StatusCapsule.cs`（经 `IslandFlyout`） |
| 设置面板 | 循环 / 热键 / 外观 / 日志四页；搜索、已修改标记、单项恢复；左下角是主界面与宿主设置的开关 | `Modules/CombatRoutine/Ui/SettingsDrawer.cs`、`SettingRows.cs` |
| 热键面板、开关面板 | 战斗浮层：一排 44 像素热键格；4×2 紧凑胶囊开关 | `Modules/CombatRoutine/Ui/RotationOverlayRenderer.cs` |
| 主窗口 | 首页和战斗循环页共用「运行 / 暂停 / 停止 / 主动攻击」胶囊栏，主动攻击独立切换并与状态胶囊同步，不在执行策略和 AI 控制中重复显示。左导航 + 右内容；宿主设置和[更新日志](runtime-auto-update.md#主窗口更新日志)均为内嵌页，升级后首次打开显示增量，手动进入回看全部。版本卡片内按新增功能、功能优化、职业调整、问题修复分组，仅显示有内容的分类 | `Framework/Windows/MainWindow.cs`、`ConfigWindow.cs`、`ReleaseNotesPage.cs` |
| ACR 总览 | 更新日志、设置、热键、样式、独立面板；设置面板内嵌它的页 | `Modules/CombatRoutine/Ui/AcrHubWindow.cs` |

以上路径都在 `src/AEAssist4/` 下。窗口之间"谁开谁关"集中在 `Framework/Windows/HostWindowSwitchboard.cs`。

## 3. 控件库分层（`src/AEAssist4.ImGuiEx/`）

| 目录 | 这次新增或重做的 | 用途 |
|---|---|---|
| `Layout/` | `IslandTheme` | 全局配色、圆角、间距；每扇窗口打开前推入 |
| | `IslandPanel` | 浮层面板：无标题无边框，内容后垫圆角半透明底；解锁时画流动虚线框 |
| | `IslandFlyout` | 自己管开合的浮出面板（普通窗口，不是弹出层） |
| | `NavRailLayout`、`SegmentedTabs`、`Card` | 导航竖条与页签高亮块用弹簧滑动；卡片带间距与淡入 |
| `Controls/` | `ChipToggle`、`IslandSwitch`、`IslandButton`、`IslandSearchBox` | 紧凑胶囊开关、滑动开关、图标/文字按钮、搜索框 |
| `Effects/` | `UiAnim` | 所有过渡：`Toggle` / `Towards`（减速逼近）、`Spring`（位置与尺寸）、`Enter` / `Switch`（淡入、换页） |
| | `UiFx` | 翻转扩散圈与粒子、状态点呼吸、胶囊环绕光、虚线圆角框 |
| | `UiGlass` | 背景模糊与鼠标光；窗口 / 浮层 / 卡片三类不透明度 |
| | `UiScroll` | 平滑滚动与上下边缘渐隐 |
| `Primitives/` | `UiMouse`、`UiFont` | 真实鼠标点击判定与手形光标；按字号选烘焙字体 |
| `Safety/` | `UiColors` | 全部颜色；强调色只读 `UiColors.Accent()` |

## 4. 关键决策与原因

这些是和用户逐轮确认过的，改之前先看原因。

| 决策 | 原因 |
|---|---|
| 浮层默认锁定；"调整位置"是一个开关，开着时内容照常可点，只有空白处能拖 | 用户要随时能挪位置，又不能挡住战斗中的点击 |
| 快捷面板、设置面板是普通窗口，不是 ImGui 弹出层 | 弹出层在别的窗口抢到焦点时会被自动关掉；在面板里显示浮层时面板自己消失 |
| "点别处收起"读系统鼠标键 | Dalamud 只在鼠标压着插件窗口时才把点击交给 ImGui，点游戏画面的那一下 ImGui 收不到 |
| 设置面板贴着胶囊展开，按游戏窗口剩余空间决定上下左右 | 用户明确不要固定从右侧弹出 |
| 宿主设置并入主窗口；所有"打开窗口"的入口都是开关 | 减少窗口数量；原先的按钮只会"设为打开"，窗口开着时再点没有反应 |
| 插件加载后不自动弹出主界面 | 用户要求所有窗口默认不打开 |
| 带标题栏的窗口去掉折叠按钮；主窗口另去掉 Dalamud 的三条杠菜单 | 主题内边距较大，折叠与关闭的点击范围重叠，容易点错 |
| 毛玻璃用 Dalamud 原生模糊回调，不自写着色器 | 用户指定；可在宿主设置的"界面效果"里整体关掉 |
| 模糊调低时同步减轻压暗层 | 原生模糊固定先缩到八分之一再放大，强度再小也很糊；只有 0 是完全不模糊 |
| 滚动区边缘靠改顶点透明度渐隐，大块底不参与 | 半透明底上盖色带会露出来；整张卡片参与渐隐会从头淡到尾 |
| 状态三态除颜色外形态不同（环绕光长短、速度、数量） | 色弱用户与余光都要能分清 |
| 实色底上的文字按底色亮度自动取深色或白色 | 原先运行 / 暂停按钮上的白字对比度只有约 2.9:1 和 2.5:1 |

## 5. 存档与默认值

- 主窗口收起后的悬浮图标默认 48×48，在「设置 → 界面效果」可调至 24–96 逻辑像素，点击与拖动区域同步缩放。主窗口恢复按钮和模拟器共用 Core 内嵌的 `Branding/AE2Logo.png`。热键边框、充能数字分别从游戏的 `IconA_Frame`、`IconA_ChargeIcon` 图集按帧取图；图集不可用时用 ImGui 绘制。无需随插件分发图片目录。
- 状态胶囊的位置、显隐与精简模式由宿主 `Configuration.StatusCapsule` 统一保存。首次使用沿用第一个激活的 ACR 的旧布局；之后切换或重载 ACR 不再改变胶囊位置。热键、开关及独立面板仍按 ACR 保存。
- 浮层布局存档在 `Framework/Windows/OverlayLayout.cs`，当前 `SchemaVersion = 6`。版本 5 换了浮岛默认值（暗底 0.72、图标 44、胶囊高 26、间距 4、热键每行 8），版本 6 引入"默认锁定"。迁移在 `OverlayLayoutReconcile.cs`：只替换仍停在旧默认值上的参数，用户自己调过的值不动。
- **改任何默认值都必须升版本并写迁移**，同时用一份真实旧存档做测试输入。模拟器每次都是全新存档，看不出"老用户没变化"这类问题。
- 界面效果的配置在 `Config/Configuration.cs`：`GlassEffect`、`GlassOpacity`（窗口）、`GlassPanelOpacity`（浮层）、`GlassCardOpacity`（卡片）、`GlassBlur`。由 `CoreEntry` 启动时写进 `UiGlass`。

## 6. 怎么验证

```powershell
# 宿主测试（增量构建 + 相关测试）
powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host -Fast

# 模拟器界面自动化：21 步，截图落在 artifacts/ui-tests/zh-cn/screenshots/
dotnet build test/AEAssist4.Simulator -c Debug -p:Platform=x64
powershell -NoProfile -ExecutionPolicy Bypass -File tools/ui-test/run-ui-tests.ps1 -Configuration Debug -NoBuild

# 进游戏：编译 Release 后在 Dalamud 里重载
dotnet build AEAssist4.sln -c Release -p:Platform=x64
```

- 纯逻辑测试在 `test/AEAssist4.CombatRoutine.Tests/Ui/`（`IslandFxTests`、`SettingsDrawerTests`、`UiAutomationTests`）与 `OverlayLayoutReconcileTests`。
- 自动化步骤在 `test/AEAssist4.Simulator/Automation/Suites/`；浮层、胶囊、快捷面板、设置面板的步骤集中在 `BardThreePopupsSuite`。
- **模拟器不等于游戏**，下面这些只能在游戏里看：毛玻璃与鼠标光（模拟器里底色不透明）、字体清晰度（模拟器没有游戏字体系统）、点游戏画面收起面板（模拟器的点击全部经过 ImGui）、动画手感。

## 7. 已知问题与没做完的

- 界面自动化有 1 步失败（`Expand Developer tree nodes and capture developer tab`），在这套界面改动之前就失败。
- ACR 测试 8 个分片并行跑时，会因多个进程同时访问 `bin/.../ACR/<Job>/<Job>.dll` 报文件占用；逐类串行重跑通过。与界面无关，但会让 `verify.ps1 -Scope all` 报红。
- 游戏内只在诗人上手动体验过，其他职业（设置项更多、选项名更长）没有逐个看。
- 设置面板里的说明提示贴着光标弹出，会盖住同一行右侧的开关。
- 卡片顶到滚动区边缘时仍是一刀切（只有文字和小控件渐隐）。
- 没有真正的粗体（再烘焙一套中文粗体开销太大），强调靠颜色。
- 没有"基础 / 高级"分层：ACR 的设置描述里没有这个标记。
- 插件启动前的更新窗口（`AEAssist4.Loader/Updater/`）没有套这套风格。
- ACR 独立面板和下拉列表没有平滑滚动与边缘渐隐。
- 排查"暂停 / 停止不生效"时先看日志里的 `ACR heartbeat: attempts=+N`：停止后为 0 而技能还在放，说明是别的循环插件在出手（曾遇到与 Rotation Solver Reborn 同时开启）。

## 8. 相关资料

- 写法规则：[`src/AEAssist4.ImGuiEx/AGENTS.md`](../src/AEAssist4.ImGuiEx/AGENTS.md)
- 界面自动化流水线：[imgui-ui-automation.md](imgui-ui-automation.md)
- 改界面的操作步骤：skill `aeassist-ui-islands`（`.agents/skills/aeassist-ui-islands/SKILL.md`）
- 前期调研报告与四套风格效果图不在仓库里，由界面负责人单独保存。
