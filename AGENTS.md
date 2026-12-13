# AEAssist4

基于 Dalamud 的 FFXIV 插件：Loader 将 Core 装入可回收 `AssemblyLoadContext`；IoC 使用 `Microsoft.Extensions.DependencyInjection`。UI 统一走 `AEAssist4.ImGuiEx`，手写成对 ImGui 调用触发编译错误 `AEAS0009`。

仓库分两半：**宿主**（`AEAssist4.sln`）与 **ACR**（`acr/AEAssist.ACR.sln`）。ACR 以 `ProjectReference` 引用宿主工程（宿主 DLL 设 `Private=false`，不复制进包目录），不直接读宿主源码。

## 会话启动（先读）

1. 本文件常驻上下文；**子目录 `AGENTS.md` 不会自动加载**。改动或深入分析某处前先取它的整条规则链（根除外），一次调用即可：
   `powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/rules.ps1 <文件或目录> [...]`（`-List` 列出全部目录规则）。
2. 按下方「任务入口」直达文件或 skill，不要从目录树盲扫。
3. 改完用 `.agents/scripts/verify.ps1` 验证（见「验证」），不要默认跑整个 `.sln`。

## 工具规程（Windows PowerShell 5.1）

- **搜索**：`git grep -n -I "<模式>" -- <路径>`；列文件用 `git ls-files <路径>`。禁止从仓库根 `Get-ChildItem -Recurse` / `Select-String -Recurse`（不认 `.gitignore`，会扫进 `Output/`、`bin/obj`、`artifacts/`）。
- **读代码**：先 codemap MCP（`outline` 取符号与起止行、`find` 找定义、`read` 取符号源码、`refs` 找引用；无 MCP 时用 `node .agents/scripts/codemap.mjs <op>`），再 `read_file` 带 `StartLine/EndLine`，单次 ≤200 行；超过 800 行的文件不整读。
- **并发**：互不依赖的读、搜、命令放在同一轮发出。
- **命令写法**：不用 `&&`、`||`、`head`、`grep`、`VAR=x cmd`；运行仓库脚本一律 `powershell -NoProfile -ExecutionPolicy Bypass -File <ps1>`（本机执行策略拒绝未签名脚本）。长输出先 `Select-Object -First/-Last` 或 `Select-String` 过滤。
- **测试进程**：用 `dotnet <测试工程>.dll` 而非 apphost `.exe`（agent 沙箱直接起 exe 报 `0xC0000142`）；`dotnet test`（VSTest）本机可能 `Win32Exception (5)`。
- **子 Agent 与会话**：宽范围调研/审计交给子 Agent，回传 ≤2 KB 结论，详情写 `artifacts/handoff/<主题>.md`。一个任务一个会话；跨会话靠交接文件，阶段边界用 `/compact`。

## 任务入口

| 任务 | 先看 |
|---|---|
| 每帧调度、提交、plan、减伤 | `src/AEAssist4/Modules/CombatRoutine/Scheduling/`（`CombatScheduler`、`CombatRoutineService`） |
| ACR 契约、帧数据、作者 UI | `src/AEAssist4.CombatRoutine.Contracts/`、`docs/combat-routine-package-authoring.md` |
| 游戏内存、动作读写 | `src/AEAssist4/Framework/MemApi/`（唯一接触 ClientStructs 处） |
| 自动选敌 | `src/AEAssist4/Modules/TargetSelector/`、`docs/target-selector.md` |
| 新增职业 / 职业事实 | `docs/simulation-add-a-job.md`、`docs/contracts/jobs.md`、`src/AEAssist4.Jobs/<Job>/` |
| 某职业循环 | `acr/src/AEAssist.ACR.<Job>AI/`、`acr/docs/ai-acr/<job>-baseline.md` |
| 诗人 AI 决策、调参、评估 | `acr/docs/ai-acr/README.md`；skill `bard-eval` |
| 时间轴（副本轴 / 职业轴 schema v4、C# 脚本、L1–L5 校验） | skills `aeassist4-encounter-timeline` / `aeassist4-job-timeline` / `aeassist4-timeline-iterate` / `aeassist4-timeline-verify`；`acr/tools/AEAssist4.Timeline.Validator/`、`src/AEAssist4.Timeline.Scripting/` |
| FFLogs 数据下载与分析 | skill `fflogs-cn-data` |
| 模拟世界、离线模拟器、UI 自动化 | `test/AEAssist4.Simulation/`、`test/AEAssist4.Simulator/`、`docs/combat-routine-simulator-fixtures.md`、`docs/imgui-ui-automation.md` |
| 界面风格、控件、动效（浮岛风格） | skill `aeassist-ui-islands`；`docs/ui-islands.md`、`src/AEAssist4.ImGuiEx/AGENTS.md` |
| 真机排障（Debug RPC、日志） | skill `aeassist-diagnose`、`docs/field-testing.md` |
| 运行时自动更新、版本发布 | `docs/runtime-auto-update.md`、`docs/contracts/auto-update-manifest-v1.md`、`src/AEAssist4.Loader/Updater/`、`tools/AEAssist4.ReleaseTool*/` |
| 分析器、源生成器 | `src/AEAssist4.Analyzers/`（改动会触发全量验证） |
| 删减、重构 | skill `aeassist-refactor` |
| 行为契约（WHEN/THEN） | `openspec/specs/`、`acr/openspec/specs/`；skills `openspec-*` |
| 发布门禁、CI | `docs/combat-routine-release-baseline.md`、`tools/gate/gate-run.ps1`、`.github/workflows/gate.yml` |

## 验证

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1   # 按 git 改动推断：增量构建受影响工程 + 跑覆盖它们的测试
#   -Scope host|acr|all   -Project <目录>   -Class <全限定类名>   -Method <全限定方法名>   -NoTest
#   -Fast                 跳 `[Trait("suite","slow")]`（23 个策略基准类 + Timeline L4/Studio 重例，约省 25% 时长）
#   -AllTests             关掉「只改一个职业定义就只跑 *<Job>*Tests」的收窄
#   -Full                 收尾门禁 = tools/gate/gate-run.ps1（Release、Rebuild、并行套件；默认 -Tier quick，配 -Configuration Release 跑 -Tier std，含 Perf & GC gate 与 Benchmark gate）
```

屏幕输出 ≤40 行，完整构建/测试日志在 `artifacts/agent-logs/`。改到 `Directory.Build.props`、`.editorconfig`、Analyzers 时自动升级为 `all`。

测试由 `.agents/scripts/run-tests.ps1` 分片起多个进程跑（xunit v3 进程内 runner，按类/方法按实测耗时装箱，`artifacts/test-runs/*.timings.json` 缓存耗时；默认 8 分片，ACR 全量 1277 例约 200s，串行约 19 分钟）。并发下偶发失败会自动用空闲进程隔离重试失败方法，只把仍然失败的结果算作失败。单独复跑一类/一片：`powershell -File .agents/scripts/run-tests.ps1 -Dll <测试 dll> -Class <类名> [ -Shards N ]`。

## 宿主工程

| 工程 | 职责 |
|---|---|
| `src/AEAssist4` | 宿主业务逻辑、UI 与配置，不实现 `IDalamudPlugin`；组合根 `Framework/Di/ServiceRegistrar`。 |
| `src/AEAssist4.Loader` | Dalamud 插件入口，零 Core 编译依赖：按类型名 `AEAssist4.CoreEntry` + 签名反射调用 `Initialize`；`OnResolving` 复用宿主共享程序集；`Updater/` 在加载 Core 前提供 COS 版本选择（默认最新，可回退），按所选版本就地更新 OssRelease 与 ACR，失败保留窗口不自动继续。 |
| `src/AEAssist4.ImGuiEx` | `Primitives/`（DPI + `ImRaii` + `UiPopup`）、`Layout/`（`Card`、`SegmentedTabs`、`NavRailLayout`、`IslandPanel`、`IslandFlyout`、全局主题 `IslandTheme`）、`Controls/`（`PillToggle`、`ChipToggle`、`IslandButton`、`IslandSwitch`、`IslandSearchBox`、`SegmentedStateBar`、`MetricGrid` 等）、`Effects/`（`UiFx` 翻转、呼吸与环绕光动效，`UiAnim` 线性过渡）、`Safety/`、`Automation/`，不引用 Core。 |
| `src/AEAssist4.Analyzers` | 11 条诊断（`AEAS0001`–`AEAS0011`）+ 3 个 `IIncrementalGenerator`（DI 与每帧注册）；测试位于 `test/AEAssist4.CombatRoutine.Tests/Analyzers/`。 |
| `src/AEAssist4.CombatRoutine.Contracts` | 独立 ABI：包入口、身份、`CombatRoutineContractVersion` 握手、作者 UI（含 `StandalonePanels` / `Changelog` / `ShortLabelKey`）、参数化 `CommandSpec`、宿主能力门面、帧纯值、时间轴数据/查询面、API 文档模型与 schema 校验器（`Timeline/`）。 |
| `src/AEAssist4.Jobs` | 内置职业事实纯库（静态、与 ACR 无关）：`IJobDefinition` / `JobCatalog` 与每职业目录 `<Job>/{<Job>JobDefinition,<Job>JobWorld,<Job>JobClient,<Job>ActionTable,<Job>GaugeModel,…}`；`IJobWorld`（含可选 `IJobSimulationHooks`、`CustomGaugeFieldMetadata`）/ `IJobClient`（含 `TankStance`、`GaugeBounds`）/ `IJobProbeTracker` / `IJobGaugeSource`、世界数据模型、`JobProbeLines`。 |
| `src/AEAssist4.Timeline.Scripting` | 时间轴 `scripts[]` 的加载期 Roslyn 动态编译：白名单元数据引用、`TimelineScriptSecurityAnalyzer` 沙箱、可回收 `TimelineScriptLoadContext`。 |
| `test/AEAssist4.Simulation` | 零 Dalamud/Lumina 依赖的模拟战斗世界：唯一持有可变战斗状态，由虚拟时钟推进，经 `ICombatFrameSnapshotSource` 回填帧、`IMemApiAction` 应答动作。 |
| `test/AEAssist4.Simulator.Mocks` | 独立纯库：Dalamud/MemApi 替身、`WorldGameObject` 与 `SimulatorEnvironment`。 |
| `test/AEAssist4.Simulator` | 职业无关的离线模拟器 WinExe 壳，引用 Core、`Simulation` 与 `Simulator.Mocks`，支持 `--smoke` / `--combat-smoke` / `--headless-smoke` / `--ui-test`。 |
| `test/AEAssist4.HostTestKit` | 跨程序集公开测试面：无头 harness，供宿主与 ACR 测试共用。 |
| `test/AEAssist4.CombatRoutine.Tests` | 宿主侧业务回归测试：契约、分析器、调度、线程、生命周期、选敌与 UI。 |

## ACR 半边（`acr/`，总说明见 `acr/AGENTS.md`）

`acr/src/` 包含 23 个入口包（`AEAssist.ACR.<Job>AI`，产物 `<目录名>.dll`）与共享库 `AEAssist4.ACR.Common`；职业事实与动作表不再独立成包，统一由宿主 `src/AEAssist4.Jobs/` 提供。`acr/test/` 含 `AcrTests` 与 `Benchmarks`；`acr/tools/` 含 `Timeline.Validator`；数据在 `acr/config/`，文档在 `acr/docs/`，规格在 `acr/openspec/`。

## 构建

输出统一落到 `Output\`（`Directory.Build.props` 关闭 TFM/RID 子目录）。`Output/<Config>/` 下含 `AEAssist4/`（Loader，Core 在其 `Core/` 子目录）、`ACR/`、`TimelineSkills/`、`OssRelease/`（OSS 发布 staging：`manifest.json` + `version.json` 描述同一个全量版本，含 `Core/` + `TimelineSkills/` + `Timelines/`，不含 `ACR/`）、`Simulator/`，日志在 `Output/<Config>/Log/`；工具落 `Output/Tools/`。配置 `Debug`/`Release`，平台固定 `x64`（构建与运行都显式带 `-p:Platform=x64`，否则会命中 `bin/` 下陈旧产物）。

```powershell
.\build-release.bat                                  # Release 全量：AEAssist4.sln → acr/AEAssist.ACR.sln → TimelineSkills → OssRelease 打包 → 本地分发 zip
.\publish-release.bat                              # 读取 version.json → 自增 patch → 全量构建 → 发布到 COS 并滚动保留最近 3 个版本 → 结束弹窗汇报结果（-NoPrompt 关弹窗）；配置 config/local/release.json（模板 tools/AEAssist4.ReleaseTool/release.config.example.json）
dotnet build src/AEAssist4 -c Debug -p:Platform=x64  # 单工程
dotnet build tools/AEAssist4.ReleaseTool -c Debug -p:Platform=x64   # 版本发布工具（WPF），产物 Output/Tools/ReleaseTool/
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --headless-smoke
```

CI 门禁定义在 `.github/workflows/gate.yml`（仅 `workflow_dispatch` 手动触发；日常本机跑 `tools/gate/gate-run.ps1 -Tier quick|perf|std|full -Subset host|acr|all`），宿主步骤见 `docs/combat-routine-release-baseline.md`，ACR 步骤见 `acr/docs/combat-routine-release-baseline.md`。

## 环境要求

.NET 10 SDK；Node ≥ 20（codemap MCP）；FFXIV + XIVLauncherCN（dev DLL 位于 `%AppData%\XIVLauncherCN\addon\Hooks\dev\`）；Windows 10+ x64。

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
10. **跨半边界与开源引用**：`src/`、`test/`、`tools/` 不引用 `acr/` 工程；ACR（含外部源码开发模板 `templates/ExternalAcr/`）经 `ProjectReference`（`Private=false`）按需引用宿主工程，不读宿主 Core 内部源码。外部 ACR 分发遵循 `docs/contracts/external-acr-repo-v1.md`，不进入宿主 OSS 包。
11. **职业事实归宿主**：动作表、量谱模型/钳位上界、职业事实、`WORLD` 职业段与时间轴 `jobGauge` 字段读法均由宿主纯库 `AEAssist4.Jobs` 的静态 `JobCatalog` 提供（一职业一 `IJobDefinition`），宿主与 `Simulation` 直接查表，无目录扫描、无程序集装载。详见 `docs/contracts/jobs.md` 与 `docs/simulation-add-a-job.md`。
12. **测试口径**：只写业务行为测试（输入 → 决策/动作/状态/数值/错误），见 `docs/conventions/testing.md`。
13. **生产单线程**：宿主与生产 ACR 受 `AEAS0010`/`AEAS0011`（Error）约束，后台 IO 接缝须用 `[SuppressMessage]` 显式豁免；离线工具与测试（`acr/tools`、`acr/test`）不受此限。

## 文档与 Agent 资产

- 宿主索引 `docs/README.md`；架构 `docs/architecture.md`；ACR 索引 `acr/docs/README.md`；文档规则 `docs/conventions/documentation.md`。
- `.agents/` 是 agent 资产唯一来源：`skills/`（Antigravity / Codex / Gemini CLI 直接读；Claude Code 经 `.agents/scripts/link-tool-dirs.ps1` 建的 `.claude/skills` 联接读；`aeassist4-*` 时间轴 skill 另由 `tools/package-timeline-skills.ps1` 打包发布）、`plugins/aeassist-dev/`（codemap MCP，缓存在 `.agents/cache/`）、`scripts/`（`rules` / `verify` / `codemap` / `link-tool-dirs` / `transcript-stats`）。仓库根 `.mcp.json` 与 `CLAUDE.md` 提供跨工具兼容入口。
- `artifacts/` 只放可丢弃的产物与日志（已 gitignore）；不要整读其中文件，也不要把源码副本放进去。

## 目录与命名空间错位

1. `Modules/` 不参与命名空间：`Modules/CombatRoutine` → `AEAssist4.CombatRoutine`，`Modules/Home` → `AEAssist4.Home`，`Modules/Actions` → `AEAssist4.Actions`，`Modules/TargetSelector` → `AEAssist4.TargetSelector`。
2. `AEAssist4.CombatRoutine.Contracts` 命名空间为 `AEAssist4.CombatRoutine.Contracts`，但程序集独立且不引用 Core。
3. `Contracts.ActionKind`（Gcd/Ogcd/Item/Potion/Virtual）与 `Framework.MemApi.NativeActionKind`（Action/Item/Potion）已通过重命名消歧，同用时无需再别名 `MemApi.ActionKind`。
4. `Framework/MemApiInterface/` 与 `Framework/MemApi/` 共用命名空间 `AEAssist4.Framework.MemApi`，区分接口层与适配层须看类型名。
