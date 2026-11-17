# AEAssist4

基于 Dalamud 的 FFXIV 插件。IoC（`Microsoft.Extensions.DependencyInjection`）+ MemApi 封装层：Loader 把 Core 装进可回收的 `AssemblyLoadContext`，Core 承载框架与业务模块，ImGui 安全封装库、ACR 契约与诗人包各自独立工程。UI 统一走 `AEAssist4.ImGuiEx`，没有页面框架；手写成对 ImGui 调用是编译错误（`AEAS0009`）。

## 项目结构

| 工程 | 职责 |
|---|---|
| `src/AEAssist4` | 全部业务逻辑、UI 与配置，不实现 `IDalamudPlugin`。组合根 `Framework/Di/ServiceRegistrar`；游戏数据/状态/动作统一经 `IMemApiXxx`。Loader（线上）与 Simulator（离线）共用。 |
| `src/AEAssist4.Loader` | 实际的 Dalamud 插件，不引用 Core：按类型名 `AEAssist4.CoreEntry` + Dalamud 签名反射调用 `CoreEntry.Initialize`；`OnResolving` 优先复用已加载的 Dalamud/Lumina/ImGui。 |
| `src/AEAssist4.ImGuiEx` | `Primitives/`（DPI + `ImRaii` 配对的裸调用替换）、`Layout/`、`Controls/`、`Safety/`。不引用 Core。 |
| `src/AEAssist4.Analyzers` | 9 条诊断（`AEAS0001`–`AEAS0009`）+ 3 个 `IIncrementalGenerator`，产出 DI 注册与每帧注册。 |
| `src/AEAssist4.BardAI.Codegen` | 构建期生成：`--verify` 空输入门；只认 JSON，不引用业务程序集。 |
| `src/AEAssist4.CombatRoutine.Contracts` | 独立 ABI：entry、rotation identity、作者 UI、宿主纯值结果；不引用 Core。**时间轴的数据面与查询面也在这里**（`Timeline/` 下的 `TimelineSchedule`、`TimelineScheduleReader`、`CombatTimeline`）：宿主与 ACR 包都要用同一份类型身份，而包看不到 Core。没有 ABI 版本号与校验，兼容性由共享源码、编译期与 `ContractsSurface.txt` 保证。 |
| `src/AEAssist4.CombatRoutine.Ai` | 公共 AI 工程：通用规划内核 `Planning/`，以及 `BardJobFacts`、`Generated/Facts.g.cs` 与 `MachinistJobFacts`。Core 随插件发布，包 ALC 共享。 |
| `src/AEAssist.ACR.BardAI` | 默认诗人包：候选由约束集生成 + 可替换的 `IPolicyProvider`（默认 `GreedyPolicy`）；策略数据是 `Policy/SchedulePlan` 的排班项，`BardPolicyParameters` 只剩两个排班容差；职业共用源码在 `Bard/`。手动控制层走标准控件与 mutation。 |
| `src/AEAssist.ACR.MachinistAI` | 1–100 级 PvE 机工士包：单体与群攻手写循环，经两条 resolver 和宿主的动作确认工作；机工训练以前用它作基线。 |
| `test/AEAssist4.Simulation` | 模拟战斗世界：唯一持有可变战斗状态；时间由虚拟时钟推进，帧按 `ICombatFrameSnapshotSource` 回填，动作机制按 `IMemApiAction` 回答。 |
| `test/AEAssist4.Simulator` | Mock 全部 Dalamud 服务与撞墙的 MemApi 适配器，直接引用 Core；`SimulatorEnvironment.Apply` 按三张表替换帧来源、`IClock` 与 `IMemApiAction`。 |
| `test/AEAssist4.CombatRoutine.Tests` | 契约、调度、生命周期、Bard 场景与文档网的跨层门禁；引用真实 BardAI DLL、Simulator、Simulation 与 Trainer。 |
| `test/AEAssist4.Analyzers.Tests` | 分析器/生成器的 behavioral 测试：内存里搭编译，9 条诊断各有“会报 + 不报”，3 个生成器各有断言。 |
| `test/AEAssist4.CombatRoutine.Benchmarks` | 发布门禁的每帧分配基准。 |
| `tools/AEAssist4.BardAI.Trainer` | 离线训练与评估，复用 `CombatScheduler` + `CombatFramePublisher` + `SimulatedCombatWorld`；不引用 Simulator。 |
| `tools/AEAssist4.CombatRoutine.DataPipeline` | 数据管道：`axes`（逐秒共识轴 + 1 秒边界比对）、`buffs`（队友 buff 起始分布）、`facts`（Dot 全局时钟复核）、`ingest`（v2 缓存 → 参考序列）、`reference`（序列 → 参考集清单）。职业 id/时长/门槛读 `profiles/{id}.json`；只 BCL，不引用世界。 |
| `tools/AEAssist4.CombatRoutine.Training` | 通用训练库：保真测量 / 对齐 / 认证与职业 profile（职业 id 由 `FidelityProfile` 注入），以及 `Host/` 下职业无关的训练宿主（`IActionExecutionHost`、世界+调度器帧推进、仓库根）；Fidelity 与 Trainer 共用。新职业训练器只自备包、场景、KPI 与 CLI。 |
| `tools/AEAssist4.Timeline.Validator` | 时间轴离线校验 CLI：`--file` / `--dir` 校验 schema 2 与触发器树，退出码 0/1/2；复用 `TimelineScheduleReader`，供外部生成工具在落盘前自查。 |
| `test/AEAssist4.CombatRoutine.Fidelity` | 事件级保真度与数据管道门禁：`fidelity` 报告契约、`data axes` / `data buffs` 的合成夹具与逐字节确定性、Data 引用边界 + Codegen 空输入 smoke。 |

## 构建

插件、ACR 包、训练器与 Simulator 统一输出到根目录 `Output\`；落点写在各 csproj 的 `<OutputPath>`。根 `Directory.Build.props` 关闭 TFM/RID 两级子目录；纯库工程不设 `OutputPath`。解决方案只保留 `Debug|Release|Experimental` × `x64` 三个配置。

```powershell
dotnet build AEAssist4.sln            # 完整构建（Loader 不构建 Core，必须整体构建保证 Core.dll 就位）
dotnet build src/AEAssist4            # 仅 Core（类型检查）
dotnet run --project test/AEAssist4.Simulator   # 启动模拟器
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --ai-run   # AI 包无头六阶段验收
```

发布门禁的自动化版本是 `.github/workflows/gate.yml`。**步骤清单与取舍只以 `docs/combat-routine-release-baseline.md` 的「CI」一节为准**（本节不重复那份表，重复过的两份已经对不上过一次），命令与阈值也在那里。

## 环境要求

.NET 10 SDK；FFXIV + XIVLauncherCN（DLL 在 `%AppData%\XIVLauncherCN\addon\Hooks\dev\`）；Windows 10+ x64。

## 全仓约定

1. **命名空间** `AEAssist4.{Layer}`；ACR 包为 `AEAssist.ACR.*`。目录不参与命名空间。
2. **DI**：服务用 `[Service]`、模块用 `[Module]`；Dalamud 单服务由 `IDalamudHost` 提取。注册由源生成器补全，不手写 `AddSingleton`。ME.DI 只在 Core 内部使用。
3. **每帧逻辑**实现 `IFrameworkUpdate`，`Priority` 取 `Config/UpdatePriorities.cs`。整个 Core 只有 `App` 一个 `IFramework.Update` 订阅点（AEAS0003）。
4. **MemApi 边界**：碰 FFXIVClientStructs 的代码只写在 `Framework/MemApi/`；业务代码依赖 `Framework/MemApiInterface/` 的 `IMemApiXxx`。
5. **禁止裸 `await Task`**：CA2007 是编译错误（`.editorconfig`，覆盖 `src/AEAssist4/**` 与 `test/AEAssist4.Simulator/**`）。漏写 `ConfigureAwait(false)` 会在 ACR 热重载时死锁；Core 异步出口返回 `ContextFreeTask`。
6. **i18n**：点分 id + 按语言查表，`App.Loc("combat.enabled")`，值在 `Config/loc/{lang}.json`；每个调用点后跟一行中文注释写出文案。ACR 的 `LabelKey` / `TabNameKey` 同样。
7. **字符串字面量不得含中文**（AEAS0001）；中文文案一律走 i18n。
8. **一个类一个文件**；紧密相关的纯值/枚举/消息可同文件；每个顶层类型至少一行中文注释。
9. **命名空间段不使用厂商名**（如 `...Dalamud`），避免遮蔽 `Dalamud.*`。
10. **Loader 的 `InternalName` 不可更改**。
11. 配置经 `IPluginConfiguration` 持久化；配置类与 i18n 文案集中在 `src/AEAssist4/Config/`。
12. 日志经 `IPluginLog`；Core 内部另有 Serilog `CoreLogger`。

## 文档与代码地图

`AGENTS.md` 只覆盖重要目录：工程根、Core 的框架机制层与主要业务子系统、测试与工具工程根；其余目录由父级目录表、代码地图与代码注释覆盖。规则见 `docs/conventions/documentation.md`。

- `docs/README.md` — 文档索引
- `docs/architecture.md` — 三条接入路径、DI 组合根、每帧管线、游戏数据访问层
- `docs/combat-routine-package-authoring.md` — ACR 作者参考
- `docs/combat-routine-release-baseline.md` — 发布门禁与支持范围
- `docs/ai-acr/README.md` — AI 诗人包索引
- `docs/ai-acr/machinist-baseline.md` — 机工士单体与群攻基线、验证与现有边界
- `docs/contracts/` — 训练与模拟的跨层机读契约
- `openspec/specs/` — 行为契约

代码地图是 MCP stdio 服务 `.dsh/codemap-mcp/`（工具名 `mcp__codemap__codemap`，索引在 `.dsh/codemap/`，已 gitignore）。顺序：`map` → `CODE_MAP.md` → `outline` → `read` → `refs`。

## 已知的目录 / 命名空间错位

1. `Modules/` 在命名空间里被丢弃：`Modules/CombatRoutine` → `AEAssist4.CombatRoutine`，`Modules/Home` → `AEAssist4.Home`。
2. `Contracts` 的命名空间字面上嵌在 Core 模块命名空间下，但它是独立 ABI 程序集，不引用 Core。
3. `ActionKind` 有两份：`Contracts.ActionKind`（Gcd/Ogcd/Item/Potion/Virtual）与 `Framework.MemApi.ActionKind`（Action/Item/Potion）；同时引用要加别名。
4. `Framework/MemApiInterface/` 与 `Framework/MemApi/` 共用命名空间 `AEAssist4.Framework.MemApi`；“只依赖接口层”只能看类型名，不能看 `using`。

## Agent 改文件的姿势

- 改文件用 `edit` / `write`，不要用 `pwsh` 拼长单行做文本替换。整段 PowerShell 混着反引号、`|`、`$`、引号和中文时，它既是工具调用参数 JSON 里最容易被截断的形状，也还要再过一遍 PowerShell 自己的引号解析——两头都可能坏，而坏掉时命令根本没执行、文件也没动。
- `pwsh` 只跑短命令（构建、查询、一次性脚本）；步骤多就先 `write` 一个脚本文件，再用一行 `pwsh` 调用它。

