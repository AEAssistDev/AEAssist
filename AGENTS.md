# AEAssist4

基于 Dalamud 的 FFXIV 插件：Loader 把 Core 装进可回收的 `AssemblyLoadContext`；IoC 用 `Microsoft.Extensions.DependencyInjection`；游戏数据/状态/动作统一经 `IMemApiXxx`。UI 统一走 `AEAssist4.ImGuiEx`，没有页面框架；手写成对 ImGui 调用即编译错误（`AEAS0009`）。

本仓分成两半：**宿主**（`AEAssist4.sln`，本文件所在的树）与 **ACR 半边**（`acr/AEAssist.ACR.sln`）。单仓形态下 ACR 用 `ProjectReference` 引用宿主工程（对宿主 DLL 一律 `Private=false`，不复制进包目录），不读宿主源码；抽仓时整批换成宿主编译产物。两半可以各自独立成仓。ACR 侧的总说明在 `acr/README.md`。

## 项目结构：宿主

| 工程 | 职责 |
|---|---|
| `src/AEAssist4` | 全部宿主业务逻辑、UI 与配置，不实现 `IDalamudPlugin`。组合根 `Framework/Di/ServiceRegistrar`；游戏数据/状态/动作统一经 `IMemApiXxx`。Loader 与 Simulator 共用。 |
| `src/AEAssist4.Loader` | 实际的 Dalamud 插件，不引用 Core：按类型名 `AEAssist4.CoreEntry` + 签名反射调用 `CoreEntry.Initialize`；`OnResolving` 优先复用已加载的 Dalamud/Lumina/ImGui。 |
| `src/AEAssist4.ImGuiEx` | `Primitives/`（DPI + `ImRaii` 配对的裸调用替换）、`Layout/`、`Controls/`、`Safety/`。不引用 Core。 |
| `src/AEAssist4.Analyzers` | 9 条诊断（`AEAS0001`–`AEAS0009`）+ 3 个 `IIncrementalGenerator`，产出 DI 注册与每帧注册。 |
| `src/AEAssist4.CombatRoutine.Contracts` | 独立 ABI：entry、rotation identity、作者 UI、宿主纯值结果；不引用 Core。**时间轴的数据面与查询面也在这里**（`Timeline/` 下的 `TimelineSchedule`、`TimelineScheduleReader`、`CombatTimeline`）：宿主与 ACR 包要用同一份类型身份，包看不到 Core。兼容性由共享源码、编译期与 `ContractsSurface.txt` 保证。 |
| `src/AEAssist4.JobPack.Contracts` | 职业包 ABI：`IJobPack` / `IJobWorld` / `IJobClient` / `IJobGaugeSource`、世界数据模型、`JobProbeLines`、`JobPackRegistry`。不引用 Core 与 Simulation；兼容性靠共享源码与编译期，没有版本号与快照。 |
| `test/AEAssist4.Simulation` | 模拟战斗世界：唯一持有可变战斗状态；时间由虚拟时钟推进，帧按 `ICombatFrameSnapshotSource` 回填，动作机制按 `IMemApiAction` 回答。 |
| `test/AEAssist4.Simulator` | Mock 全部 Dalamud 服务与撞墙的 MemApi 适配器，直接引用 Core；`SimulatorEnvironment.Apply` 按三张表替换帧来源、`IClock` 与 `IMemApiAction`。 |
| `test/AEAssist4.HostTestKit` | 跨程序集公开的测试面：无头 harness 与夹具，宿主测试直接引用工程，ACR 测试经 `ProjectReference`（抽仓后才拿 DLL）。 |
| `test/AEAssist4.CombatRoutine.Tests` | 宿主侧跨层门禁：契约、调度、线程、生命周期、UI 与文档网。 |
| `test/AEAssist4.Analyzers.Tests` | 分析器/生成器的 behavioral 测试：内存里搭编译，9 条诊断各有会报与不报，3 个生成器各有断言。 |

## 项目结构：ACR 半边（`acr/`）

`acr/AGENTS.md` 有完整目录表。要点：`acr/src/` 是诗人与机工两个入口包、两个职业内容包（`AEAssist4.JobPack.Bard` / `AEAssist4.JobPack.Machinist`，程序集 `BardAI.jobpack` / `MachinistAI.jobpack`）和通用规划内核 `AEAssist4.CombatRoutine.Ai`；`acr/test/` 是 AcrTests、Fidelity、Benchmarks；`acr/tools/` 是 Trainer、Training、DataPipeline、Timeline.Validator；数据在 `acr/config/`，文档在 `acr/docs/`，规格在 `acr/openspec/`。

## 构建

全部输出到根目录 `Output\`，落点在各 csproj 的 `<OutputPath>`；`Directory.Build.props` 关闭 TFM/RID 两级子目录，纯库工程不设 `OutputPath`。布局按构建配置分层：`Output/<配置>/` 下是 `AEAssist4/`（Loader，Core 在它的 `AEAssist4/` 子目录）、`ACR/`（两个包的落点）、`Simulator/`，日志集中在 `Output/<配置>/Log/<AEAssist4|Simulator>/`；工具在 `Output/Tools/`（与配置无关）。宿主提供 `Debug`、`Release` 和 `Experimental`，ACR 提供 `Debug` 和 `Release`，两套方案的平台均为 `x64`；因此 `Output/Experimental/` 只有宿主与模拟器，没有 `ACR/`（实验配置是宿主侧检查，不是可分发的运行组合）。

```powershell
.\build-release.bat                   # Release 全套：宿主 sln → ACR sln（参数：clean / pause）
dotnet build AEAssist4.sln            # 宿主完整构建
dotnet build src/AEAssist4            # 仅 Core（类型检查）
dotnet build acr/AEAssist.ACR.sln     # ACR 半边（必须先有同配置的宿主构建；包落 Output/<配置>/ACR）
dotnet run --project test/AEAssist4.Simulator   # 启动模拟器
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --ai-run   # AI 包无头六阶段验收
dotnet Output/Tools/JobFacts.Codegen/AEAssist4.JobFacts.Codegen.dll --verify --in=artifacts/codegen/facts.json --out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs   # 事实生成物一致性（发布门禁里跑）
```

发布门禁的自动化版本是 `.github/workflows/gate.yml`。**宿主步骤与取舍只以 `docs/combat-routine-release-baseline.md` 的「CI」一节为准**；ACR 步骤见 `acr/docs/combat-routine-release-baseline.md`，命令与阈值也在那里。

## 环境要求

.NET 10 SDK；FFXIV + XIVLauncherCN（DLL 在 `%AppData%\XIVLauncherCN\addon\Hooks\dev\`）；Windows 10+ x64。

## 全仓约定

1. **命名空间** `AEAssist4.{Layer}`；ACR 包为 `AEAssist.ACR.*`。目录不参与命名空间。
2. **DI**：服务用 `[Service]`、模块用 `[Module]`；Dalamud 单服务由 `IDalamudHost` 提取。注册由源生成器补全，不手写 `AddSingleton`。ME.DI 只在 Core 内部使用。
3. **每帧逻辑**实现 `IFrameworkUpdate`，`Priority` 取 `Config/UpdatePriorities.cs`。整个 Core 只有 `App` 一个 `IFramework.Update` 订阅点（AEAS0003）。
4. **MemApi 边界**：碰 FFXIVClientStructs 的代码只写在 `Framework/MemApi/`；业务代码依赖 `Framework/MemApiInterface/` 的 `IMemApiXxx`。
5. **禁止裸 `await Task`**：CA2007 是编译错误（`.editorconfig`，覆盖 `src/AEAssist4/**` 与 `test/AEAssist4.Simulator/**`）。漏写会在 ACR 热重载时死锁；Core 异步出口返回 `ContextFreeTask`。
6. **i18n**：点分 id + 按语言查表，`App.Loc("combat.enabled")`，值在 `Config/loc/{lang}.json`；调用点后跟一行中文注释写出文案。ACR 的 `LabelKey` / `TabNameKey` 同样。
7. **字符串字面量不得含中文**（AEAS0001）；中文文案一律走 i18n。
8. **一个类一个文件**；紧密相关的纯值/枚举/消息可同文件；每个顶层类型至少一行中文注释。
9. **命名空间段不使用厂商名**（如 `...Dalamud`），避免遮蔽 `Dalamud.*`。
10. **Loader 的 `InternalName` 不可更改**。
11. 配置经 `IPluginConfiguration` 持久化；配置类与 i18n 文案集中在 `src/AEAssist4/Config/`。
12. 日志经 `IPluginLog`；Core 内部另有 Serilog `CoreLogger`。
13. **跨半边界**：`src/`、`test/`、`tools/` 下的宿主工程不引用 `acr/` 的任何工程；ACR 工程用 `ProjectReference` 引用宿主工程、不引用宿主源码；抽仓时整批换成宿主编译产物。宿主不引用 ACR。两侧都有测试钉这条（宿主 `JobFactsBoundaryTests`、ACR `AiSharedBoundaryTests`）。
14. **职业内容归包**：动作表、量谱模型与钳位上界、职业事实、`WORLD` 行的职业段、时间轴 `jobGauge` 的字段读法都属于职业包（`acr/src/AEAssist4.JobPack.Bard/`、`acr/src/AEAssist4.JobPack.Machinist/`）。宿主与 `test/AEAssist4.Simulation` 不许出现具体职业的数值或分支，只许经 `JobPackRegistry` 查表（宿主侧只留 19 个非包职业的兜底）。加职业的步骤见 `docs/simulation-add-a-job.md`，ABI 见 `docs/contracts/job-pack-v1.md`。

## 文档与代码地图

`AGENTS.md` 只覆盖重要目录：工程根、Core 的框架机制层与主要业务子系统、测试与工具工程根；其余由父级目录表、代码地图与注释覆盖。规则见 `docs/conventions/documentation.md`。

- 宿主索引入口 `docs/README.md`；架构 `docs/architecture.md`；ACR 索引入口 `acr/docs/README.md`。
- 专题：`docs/combat-routine-package-authoring.md`、`docs/combat-routine-release-baseline.md`、`acr/docs/ai-acr/README.md`、`docs/contracts/` 与 `acr/docs/contracts/`、`openspec/specs/` 与 `acr/openspec/specs/`。

代码地图是 MCP 服务 `.dsh/codemap-mcp/`（`mcp__codemap__codemap`）。顺序：`map` → `CODE_MAP.md` → `outline` → `read` → `refs`。

## 已知的目录 / 命名空间错位

1. `Modules/` 在命名空间里被丢弃：`Modules/CombatRoutine` → `AEAssist4.CombatRoutine`，`Modules/Home` → `AEAssist4.Home`。
2. `Contracts` 的命名空间嵌在 Core 模块命名空间下，但它是独立 ABI 程序集，不引用 Core。
3. `ActionKind` 有两份：`Contracts.ActionKind`（Gcd/Ogcd/Item/Potion/Virtual）与 `Framework.MemApi.ActionKind`（Action/Item/Potion）；同时引用要加别名。
4. `Framework/MemApiInterface/` 与 `Framework/MemApi/` 共用命名空间 `AEAssist4.Framework.MemApi`；“只依赖接口层”只能看类型名，不能看 `using`。

## Agent 改文件的姿势

- 改文件用 `edit` / `write`，不要用 `pwsh` 拼长单行做文本替换：反引号、`|`、`$`、引号与中文混在一起时，JSON 参数与 PowerShell 的引号解析两头都容易坏。
- `pwsh` 只跑短命令（构建、查询）；步骤多就先 `write` 脚本文件，再用一行 `pwsh` 调用。
