# AEAssist4

基于 Dalamud 的 FFXIV 插件：Loader 将 Core 装入可回收 `AssemblyLoadContext`；IoC 使用 `Microsoft.Extensions.DependencyInjection`。UI 统一走 `AEAssist4.ImGuiEx`，手写成对 ImGui 调用触发编译错误 `AEAS0009`。

仓库分两半：**宿主**（`AEAssist4.sln`）与 **ACR**（`acr/AEAssist.ACR.sln`）。ACR 以 `ProjectReference` 引用宿主工程（宿主 DLL 设 `Private=false`，不复制进包目录），不直接读宿主源码。ACR 总说明见 `acr/README.md` 与 `acr/AGENTS.md`。

## 宿主工程

| 工程 | 职责 |
|---|---|
| `src/AEAssist4` | 宿主业务逻辑、UI 与配置，不实现 `IDalamudPlugin`；组合根 `Framework/Di/ServiceRegistrar`。 |
| `src/AEAssist4.Loader` | Dalamud 插件入口，零 Core 编译依赖：按类型名 `AEAssist4.CoreEntry` + 签名反射调用 `Initialize`；`OnResolving` 复用宿主共享程序集。 |
| `src/AEAssist4.ImGuiEx` | `Primitives/`（DPI + `ImRaii` 封装）、`Layout/`、`Controls/`、`Safety/`，不引用 Core。 |
| `src/AEAssist4.Analyzers` | 11 条诊断（`AEAS0001`–`AEAS0011`）+ 3 个 `IIncrementalGenerator`（DI 与每帧注册）；测试位于 `test/AEAssist4.CombatRoutine.Tests/Analyzers/`。 |
| `src/AEAssist4.CombatRoutine.Contracts` | 独立 ABI：包入口、身份、`CombatRoutineContractVersion` 握手、作者 UI、宿主能力门面、帧纯值、时间轴数据/查询面与 schema v3 校验器（`Timeline/`）。 |
| `src/AEAssist4.JobPack.Contracts` | 职业包 ABI：`IJobPack` / `IJobWorld`（含可选 `IJobSimulationHooks`、`CustomGaugeFieldMetadata`）/ `IJobClient`（含 `TankStance`）/ `IJobGaugeSource`、世界数据模型、`JobProbeLines`、`JobPackRegistry`。 |
| `test/AEAssist4.Simulation` | 零 Dalamud/Lumina 依赖的模拟战斗世界：唯一持有可变战斗状态，由虚拟时钟推进，经 `ICombatFrameSnapshotSource` 回填帧、`IMemApiAction` 应答动作。 |
| `test/AEAssist4.Simulator.Mocks` | 独立纯库：Dalamud/MemApi 替身、`WorldGameObject` 与 `SimulatorEnvironment`。 |
| `test/AEAssist4.Simulator` | 职业无关的离线模拟器 WinExe 壳，引用 Core、`Simulation` 与 `Simulator.Mocks`，支持 `--smoke` / `--combat-smoke` / `--headless-smoke`。 |
| `test/AEAssist4.HostTestKit` | 跨程序集公开测试面：无头 harness、夹具与测试用职业包，供宿主与 ACR 测试共用。 |
| `test/AEAssist4.CombatRoutine.Tests` | 宿主侧业务回归测试：契约、分析器、调度、线程、生命周期、选敌与 UI。 |

## ACR 半边（`acr/`）

`acr/src/` 包含 4 个入口包（`BardAI` / `MachinistAI` / `WhiteMageAI` / `WarriorAI`）、4 个职业内容包（`AEAssist4.JobPack.Bard` / `Machinist` / `WhiteMage` / `Warrior`，产物 `<目录名>.jobpack.dll`）与共享库 `AEAssist4.ACR.Common`；`acr/test/` 含 `AcrTests`、`Fidelity`、`Benchmarks`；`acr/tools/` 含 `BardAI.Trainer`、`BardAI.Research`、`Training`、`DataPipeline`、`JobFacts.Codegen`、`Timeline.Validator`；数据在 `acr/config/`，文档在 `acr/docs/`，规格在 `acr/openspec/`。

## 构建

输出统一落到 `Output\`（`Directory.Build.props` 关闭 TFM/RID 子目录，纯库不设 `OutputPath`）。`Output/<Config>/` 下含 `AEAssist4/`（Loader，Core 在其 `AEAssist4/` 子目录）、`ACR/`、`Simulator/`，日志在 `Output/<Config>/Log/<AEAssist4|Simulator>/`；工具落 `Output/Tools/`。配置为 `Debug`/`Release`，平台固定 `x64`。

```powershell
.\build-release.bat                   # Release 全量：AEAssist4.sln → acr/AEAssist.ACR.sln（可选 clean / pause）
dotnet build AEAssist4.sln            # 宿主完整构建
dotnet build src/AEAssist4            # 仅 Core
dotnet build acr/AEAssist.ACR.sln     # ACR 半边（依赖同配置宿主产物）
dotnet run --project test/AEAssist4.Simulator
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --headless-smoke
dotnet Output/Tools/JobFacts.Codegen/AEAssist4.JobFacts.Codegen.dll --verify --in=artifacts/codegen/facts.json --out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs
```

CI 门禁定义在 `.github/workflows/gate.yml`；宿主步骤见 `docs/combat-routine-release-baseline.md`，ACR 步骤见 `acr/docs/combat-routine-release-baseline.md`。

## 环境要求

.NET 10 SDK；FFXIV + XIVLauncherCN（dev DLL 位于 `%AppData%\XIVLauncherCN\addon\Hooks\dev\`）；Windows 10+ x64。

## 全仓约定

1. **命名空间**：宿主为 `AEAssist4.{Layer}`，ACR 包为 `AEAssist.ACR.*`；目录不参与命名空间，命名空间段不使用厂商名（如 `Dalamud`）。
2. **DI**：服务标 `[Service]`、模块标 `[Module]`，由源生成器补齐注册；Dalamud 服务由 `IDalamudHost` 提取；ME.DI 仅在 Core 内部使用。
3. **每帧管线**：实现 `IFrameworkUpdate`，`Priority` 取 `Config/UpdatePriorities.cs`；Core 仅 `App` 订阅 `IFramework.Update`（`AEAS0003`）。
4. **MemApi 边界**：接触 FFXIVClientStructs 的代码限定在 `Framework/MemApi/`；业务依赖 `Framework/MemApiInterface/` 的 `IMemApiXxx`。
5. **禁止裸 `await Task`**：`src/AEAssist4/**` 与 `test/AEAssist4.Simulator/**` 将 CA2007 设为 Error；Core 公共异步出口返回 `ContextFreeTask`。
6. **i18n 与中文字面量**：字符串字面量禁含中文（`AEAS0001`）；文案走 `App.Loc("key")`（`Config/loc/{lang}.json`）并在调用点附中文注释，ACR 的 `LabelKey`/`TabNameKey` 同样处理。
7. **文件组织**：一类一文件（紧密相关的纯值/枚举/消息可同文件）；每个顶层类型至少一行中文注释。
8. **Loader 标识**：`AEAssist4.Loader` 的 `InternalName` 不可更改。
9. **配置与日志**：配置经 `IPluginConfiguration` 持久化（集中于 `src/AEAssist4/Config/`）；日志走 `IPluginLog` 与 Serilog `CoreLogger`。
10. **跨半边界**：`src/`、`test/`、`tools/` 不引用 `acr/` 工程；ACR 经 `ProjectReference` 引用宿主工程、不读宿主源码。
11. **职业内容归包**：动作表、量谱模型/钳位上界、职业事实、`WORLD` 职业段与时间轴 `jobGauge` 字段读法均由职业包提供；宿主与 `Simulation` 仅经 `JobPackRegistry` 查表（宿主以可回收 `JobPackAssemblyLoadContext` 按目录装载/卸载职业包）。详见 `docs/contracts/job-pack-v1.md` 与 `docs/simulation-add-a-job.md`。
12. **测试口径**：只写业务行为测试（输入 → 决策/动作/状态/数值/错误），见 `docs/conventions/testing.md`。
13. **生产单线程**：宿主与生产 ACR 受 `AEAS0010`/`AEAS0011`（Error）约束，后台 IO 接缝须用 `[SuppressMessage]` 显式豁免；离线工具与测试（`acr/tools`、`acr/test`）不受此限。

## 文档与代码地图

- 宿主索引：`docs/README.md`；架构：`docs/architecture.md`；ACR 索引：`acr/docs/README.md`；文档规则：`docs/conventions/documentation.md`。
- 代码地图 MCP：`.dsh/codemap-mcp/`（`mcp__codemap__codemap`），调用顺序：`map` → `CODE_MAP.md` → `outline` → `read` → `refs`。

## 目录与命名空间错位

1. `Modules/` 不参与命名空间：`Modules/CombatRoutine` → `AEAssist4.CombatRoutine`，`Modules/Home` → `AEAssist4.Home`，`Modules/Actions` → `AEAssist4.Actions`，`Modules/TargetSelector` → `AEAssist4.TargetSelector`。
2. `AEAssist4.CombatRoutine.Contracts` 命名空间为 `AEAssist4.CombatRoutine.Contracts`，但程序集独立且不引用 Core。
3. `ActionKind` 存在两份：`Contracts.ActionKind`（Gcd/Ogcd/Item/Potion/Virtual）与 `Framework.MemApi.ActionKind`（Action/Item/Potion），同用须加别名。
4. `Framework/MemApiInterface/` 与 `Framework/MemApi/` 共用命名空间 `AEAssist4.Framework.MemApi`，区分接口层与适配层须看类型名。
