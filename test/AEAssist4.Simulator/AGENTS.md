# AEAssist4.Simulator — 离线 ImGui 模拟器

不装 FFXIV 就能运行 Core + ACR 并绘制界面：Dalamud 服务走 `DalamudMock/` 的替身，MemApi 读 `SimulatedCombatWorld`，界面是 OpenTK 4.9.3 + 手写 OpenGL3。`WinExe`、`net10.0-windows`，输出到 `Output/<Config>/Simulator/`，引用 Core 与 Simulation。

## 目录结构

- `DalamudMock/` — 假 Dalamud 服务与假游戏数据：环境面 `Face`、逐适配器归属 `Ledger`、窄口子 `Ports`，唯一替换入口 `SimulatorEnvironment.Apply`；场景控制 `BardScenarioController`。
- `Rendering/` — `ImGuiRenderer`：`Dalamud.Bindings.ImGui` 的手写 OpenGL3 后端。
- 直属类型：`Program`（入口与 `ParseMode`）、`SimulatorMode`、`SimulatorWindow`、`CombatRunCheck`、`BardSmokeCheck`、`CombatSmokeCheck`、`AiRunCheck`、`MockKeyboardPanel`、`ActionNames`。

## 模式与命令

```powershell
dotnet build test/AEAssist4.Simulator
dotnet run --project test/AEAssist4.Simulator -- --smoke
dotnet run --project test/AEAssist4.Simulator -- --bard-smoke
dotnet run --project test/AEAssist4.Simulator -- --combat-smoke
dotnet run --project test/AEAssist4.Simulator -- --combat-run
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --combat-run --schedule=demo
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --ai-run
```

- 模式互斥：`--smoke`/`--bard-smoke`/`--combat-smoke`/`--combat-run`/`--ai-run` 计数 > 1 当场抛；`--level=N`/`--skill-speed=N`/`--spell-speed=N`/`--crit/--dh/--det` 是参数不是模式。
- `--smoke`：初始化 Core，渲染一帧后退出，异常重抛。
- `--bard-smoke`：10 个确定性场景各切场景 + 推一格；缺 ACR 包时 `RequireLoadedPackages` 在 `Attach` 后抛。
- `--combat-smoke`：选中战斗模块、断言面板是真实 ACR 包、重选 rotation 后面板跟上；不模拟鼠标。
- `--combat-run`：120 秒；断两条 lane 提交过、歌切换、灵魂之声 80、诗心非零、零"不在技能表里"、GCD 无整格空转（间隔 2100–2700ms）。`--schedule=` 改走 `DescribeScheduleRun`：跑长取 `FightSchedules.DurationFor`，只断"间隔不短于最短复唱/时钟没在推演外走"，自愿漏拍只报不断。
- `--ai-run`：选中 `AEAssist.ACR.BardAI::ai.bard`，五个 120 秒阶段 + 一个倒计时阶段；阈值与 `Bard/AiBardCombatRunTests` 同一组（GCD ≥48、间隔 2100–2700、总威力 ≥20600、伤害 ≥22950、DoT 威力 ≥1500）。不开窗口，必须用 `dotnet <dll>` 跑（WinExe 直接启动拿不到 stdout），读 `Output/<配置>/ACR/BardAI` 里构建好的包（入口程序集 `BardAI.dll`，文件夹名必须与程序集名一致）。
- 一步推几次只有一处定义：`CombatRunCheck.EvaluationsPerStep = 2`（`CombatRunCheck.cs:72`），窗口与无头都走它。

## 环境面与逐适配器归属

`SimulatorEnvironment.Apply` 的注册顺序：`Face`（Provider 非 null）→ `Ledger` 的 `Substitute` → `Ports` → 每帧槽 `Suppression`。三张表是"容器里该有哪些项"的唯一来源，绕过表手工注册会被 `SimulatorEnvironmentTests` 判红。

`Face` 五项：`ICombatFrameSnapshotSource`、`IMemApiAction`、`IClock` 由世界提供；`IMemApiAura`、`IMemApiClient` 跑真代码，只由世界供给它们读的服务。

三面墙：Lumina 数据表、Dalamud 侧不可构造的 sealed 量谱类型、FFXIVClientStructs 内存。

| 适配器 | 归属 |
|---|---|
| `IMemApiAura` / `IMemApiClient` / `IMemApiTextures` / `IMemApiTexture` | 跑真代码：每处读都是服务接口 + 标量/纯值 |
| `IMemApiTarget` | 开窄口子后跑真代码：17 个成员 3 处撞墙，由 `ITargetFacts`（`MockTargetFacts`）回答 |
| `IMemApiTargetOutline` | 模拟对象无模型地址，原生描边适配器直接跳过 |
| `IMemApiAction` | 整体替换：世界接走接口；24 处 `ActionManager.*` 的每帧槽用 `FrameworkUpdateSuppression` 挡在链外 |
| `IMemApiData` / `IMemApiIcon` / `IMemApiJobGauge` / `IMemApiDuty` | 整体替换（`MockMemApiData` / `MockMemApiIcon` / `MockMemApiJobGauge` / `MockMemApiDuty`） |
| `IMemApiCombat` / `IMemApiCountdown` | 撞内存且没有替身 |

`IKeyState` 同样整体替换：两份键盘 = 按了键没人看见。

## 宿主与渲染

- `Program.Main` → `SimulatorWindow`：`OnLoad` 建世界与 Mock、调 `CoreEntry.Initialize`、把帧/时钟/动作换成世界、`ReplaceSingleton<IWindowHost>`；`OnUpdateFrame` 60Hz 触发 `IFramework.Update`；`OnRenderFrame` 只 `NotifyDraw()` + `DrawSimulatorTools()`。
- 渲染单一路径：`ImGui.NewFrame()` → `MockUiBuilder.NotifyDraw()` → 窗口壳 + 浮层渲染器 → `DrawSimulatorTools()` → `ImGui.Render()`。同帧画两遍会撞 ImGui ID 并让位置互抢。
- `MockWindowHost` 必须换掉生产 `DalamudWindowHost`：`WindowSystem.Draw()` 调 Dalamud 内部 `Service<T>.GetNullable`，进程外永久阻塞。浮层位置来自 `overlay-layout.json`。
- 高 DPI：`io.DisplaySize = Size`、`io.DisplayFramebufferScale = fb/Size`，`GL.Viewport` 用 `FramebufferSize`。字体顺序 NotoSansCJKsc → NotoSansCJK → msyh/simhei → 默认；`TexDesiredWidth = 2048`（图集高度超 4096 会分页成黑块）；`io.IniFilename` 指向 `AppContext.BaseDirectory/simulator_imgui.ini`。
- `--skill-speed=1162` 把 GCD 改成 2415ms 并把 DoT 速度强度设成 1.034（只乘 DoT）；`--crit/--dh/--det` 直接给面板值，默认 420/420/440。

## 约定

1. 只做替身，不做平行实现：界面走生产 `ModuleManager`/`ConfigWindow`/`CombatRoutineModule`/`RotationUiService`。
2. 两层不串：Dalamud Mock 实现 `Dalamud.Plugin.Services.*`，MemApi Mock 实现 `IMemApiXxx`；两者都不持会随战斗变化的状态（那住在 `SimulatedCombatWorld`）。
3. Mock 之间不互相依赖，组装只在 `MockDalamudHost`；`MockFramework.RunOnFrameworkThread` 在框架线程上才内联，否则排队。
4. 改 Core 服务：`MockDalamudHost` 属性 + 构造函数 + 本文件；改 MemApi 适配器：`Face`/`Ledger`/`Ports` 三张表。
5. `NotifyDraw()` 是唯一一帧入口；`RequireLoadedPackages` 只在 `Attach` 后验一次。

## 坑

- Mock 必须跟着 Dalamud dev DLL 版本走；不许用 `dynamic`/反射/空基类绕过。
- `--combat-run` 不再钉持久化的 `mode` 设置（那条是手写包的键，随包删除）：AI 包按目标数自己选单体/AoE，跑道本身就是单目标。三处持久化：`Output/`、`%AppData%` 插件配置、`%TEMP%/AEAssist4Sim`。
- `OnRenderFrame` 的 catch 吞异常（只在 smoke 重抛）：界面空白先看 `OnRenderFrame error`。
- Bard 场景依赖 `Output/<配置>/ACR/BardAI/BardAI.dll`：缺包时 `Attach` 只写 `LastOperation`，`--bard-smoke` 的起手前置会当场抛。
- `MockDataManager`/`MockJobGauges`/`MockTextureProvider` 是空壳，走到就抛 `NotImplementedException`。
- `MemApiAction` 的每帧槽在模拟进程里必抛（`ActionManager.Instance()` 为 null），靠 `Suppression` 挡在链外。
- `DalamudMock/` 里的中文是游戏数据，不受 AEAS0001；UI 文案仍走 `App.Loc`。
