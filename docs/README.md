# AEAssist4 文档索引（宿主）

| 内容 | 位置 |
|---|---|
| 行为契约（WHEN/THEN） | `openspec/specs/<capability>/spec.md` |
| 系统组成、依赖方向与每帧管线 | [architecture.md](architecture.md) |
| 目录内容与本地约定 | 该目录或最近祖先的 `AGENTS.md` |
| 跨领域现行参考 | 本目录 |
| 仓库维护规范 | `docs/conventions/` |
| ACR 半边文档 | [acr/docs/README.md](../acr/docs/README.md) |

`docs/` 只放现行参考，不设 plans/archive/history/design 子目录。
仓库分两半：宿主以 `AEAssist4.sln` 为根，ACR 以 `acr/AEAssist.ACR.sln` 为根。开源模式下，外部 ACR 直接拉取仓库源码以 `ProjectReference` 引用宿主工程（`Private=false`，不向包目录复制宿主 DLL；起步模板见 `templates/ExternalAcr/`），并通过外部仓库规范（[contracts/external-acr-repo-v1.md](contracts/external-acr-repo-v1.md)）在运行时按需下载安装。
发布构建（`build-release.bat`）将插件本体 `Core/`、`Resources/` 与外部时间轴工具包 `Output/<Config>/TimelineSkills/`（含 CLI、Studio Web 编辑器与时间轴技能）一起打包进 `Output/<Config>/OssRelease/`（不再包含 `ACR/` 与二进制 `AcrSdk`）。

## `AGENTS.md` 索引

`AGENTS.md` 覆盖工程根、Core 框架机制层与主要业务子系统、测试与工具工程根；其余目录由父级目录表、代码地图（codemap MCP，`.agents/plugins/aeassist-dev/`） 与源码注释覆盖。规则见 [documentation.md](conventions/documentation.md)。

| 目录 | 文档 |
|---|---|
| 仓库根 | [AGENTS.md](../AGENTS.md) |
| `src/AEAssist4/` | [AGENTS.md](../src/AEAssist4/AGENTS.md) |
| ↳ `Framework/` | [AGENTS.md](../src/AEAssist4/Framework/AGENTS.md) |
| ↳↳ `MemApi/` | [AGENTS.md](../src/AEAssist4/Framework/MemApi/AGENTS.md) |
| ↳ `Modules/CombatRoutine/` | [AGENTS.md](../src/AEAssist4/Modules/CombatRoutine/AGENTS.md) |
| ↳↳ `Scheduling/` | [AGENTS.md](../src/AEAssist4/Modules/CombatRoutine/Scheduling/AGENTS.md) |
| `src/AEAssist4.CombatRoutine.Contracts/` | [AGENTS.md](../src/AEAssist4.CombatRoutine.Contracts/AGENTS.md) |
| `src/AEAssist4.JobPack.Contracts/` | [AGENTS.md](../src/AEAssist4.JobPack.Contracts/AGENTS.md) |
| `src/AEAssist4.ImGuiEx/` | [AGENTS.md](../src/AEAssist4.ImGuiEx/AGENTS.md) |
| `src/AEAssist4.Analyzers/` | [AGENTS.md](../src/AEAssist4.Analyzers/AGENTS.md) |
| `src/AEAssist4.Loader/` | [AGENTS.md](../src/AEAssist4.Loader/AGENTS.md) |
| `test/AEAssist4.Simulation/` | [AGENTS.md](../test/AEAssist4.Simulation/AGENTS.md) |
| `test/AEAssist4.Simulator.Mocks/` | [AGENTS.md](../test/AEAssist4.Simulator.Mocks/AGENTS.md) |
| `test/AEAssist4.Simulator/` | [AGENTS.md](../test/AEAssist4.Simulator/AGENTS.md) |
| `test/AEAssist4.CombatRoutine.Tests/` | [AGENTS.md](../test/AEAssist4.CombatRoutine.Tests/AGENTS.md) |
| `test/AEAssist4.HostTestKit/` | [AGENTS.md](../test/AEAssist4.HostTestKit/AGENTS.md) |
| ACR 半边（`acr/src/`、`acr/test/`、`acr/tools/`） | [acr/AGENTS.md](../acr/AGENTS.md) |

## 现行参考

- [architecture.md](architecture.md) — 工程组成、依赖方向、三条接入路径、DI 组合根、每帧管线与游戏数据访问层。
- [target-selector.md](target-selector.md) — 自动选敌设置、场景策略、候选来源与副本规则接入。
- [combat-routine-release-baseline.md](combat-routine-release-baseline.md) — 发布门禁命令、CI 流水线、目录约束与客户端基线。
- [combat-routine-timeline-format.md](combat-routine-timeline-format.md) — 外部时间轴 JSON 格式（schemaVersion 3）。
- [combat-routine-capacity-and-overflow.md](combat-routine-capacity-and-overflow.md) — 固定容量 profile 表与溢出规则。
- [combat-routine-package-authoring.md](combat-routine-package-authoring.md) — ACR 作者指南：宿主 ABI、加载协议、执行窗口、帧数据与作者 UI。
- [combat-routine-simulator-fixtures.md](combat-routine-simulator-fixtures.md) — 宿主侧模拟世界、Simulator.Mocks 替身降级形态与模拟器运行模式。
- [simulation-add-a-job.md](simulation-add-a-job.md) — 新增职业包操作清单：包工程、契约实现、事实来源、装载与测试。
- [world-probe.md](world-probe.md) — 真机世界探针：`WORLD` 日志字段、采集流程与逐字段对照。
- [field-testing.md](field-testing.md) — 真机训练假人测试：构建核对、调试接口预检脚本与读数顺序。

## 契约

- [contracts/job-pack-v1.md](contracts/job-pack-v1.md) — 职业包 ABI：`IJobPack` / `IJobWorld` / `IJobClient` / `IJobGaugeSource` / `IJobSimulationHooks`、无状态要求、量谱方向、`WORLD` 行、时间轴条件与装载降级。
- [contracts/external-acr-repo-v1.md](contracts/external-acr-repo-v1.md) — 外部 ACR 仓库规范（`acr-repo.json` v1）：GitHub/Gitee 探测顺序、Release/zip/散文件下载回退、安全准入与打包脚本。
- [contracts/planner-v1.md](contracts/planner-v1.md) — 模型驱动规划内核（`acr/src/AEAssist.ACR.BardAI/Planning/`）契约：时间、状态、约束/许可/义务、结果三态、收益与标签、随机边界与团队模板。
- [contracts/mechanics.md](contracts/mechanics.md) — 机制 profile JSON schema（v3）、`tableHash` 算法、证据等级与部署门。
- [contracts/fight-schedule.md](contracts/fight-schedule.md) — 副本轴 JSON 格式（schema 3）、应对轴信封与边界规则。
- ACR 侧契约（`brd-facts-v1`、`objective-v4`、`trajectory-v1`、`observation-v1` 等）见 [acr/docs/README.md](../acr/docs/README.md)。

## 规范与图

- `conventions/`：[documentation.md](conventions/documentation.md)、[comments-and-i18n.md](conventions/comments-and-i18n.md)、[testing.md](conventions/testing.md)、[diagrams-and-guides.md](conventions/diagrams-and-guides.md)。
- `diagrams/`：
  - [framework-architecture.mmd](diagrams/framework-architecture.mmd) / [.svg](diagrams/framework-architecture.svg)
  - [combat-routine-frame.mmd](diagrams/combat-routine-frame.mmd) / [.svg](diagrams/combat-routine-frame.svg)
- ACR 架构图见 [acr/docs/diagrams/acr-architecture.mmd](../acr/docs/diagrams/acr-architecture.mmd) / [.svg](../acr/docs/diagrams/acr-architecture.svg)。

## 外部资料

- [ffxiv-cn-terminology-sources.md](ffxiv-cn-terminology-sources.md) — 国服官方译名核对方法与对照表。
- [ffxiv-pve-combat-timing.md](ffxiv-pve-combat-timing.md) — FFXIV PvE 战斗时序外部研究资料（带证据分级与来源）。

## 目录 / 命名空间错位

1. **`Modules/` 不参与命名空间**：`Modules/CombatRoutine` → `AEAssist4.CombatRoutine`，`Modules/Home` → `AEAssist4.Home`。
2. **`Contracts` 命名空间位于 Core 模块命名空间下**：`AEAssist4.CombatRoutine.Contracts` 是独立 ABI 程序集，不引用 Core。
3. **`ActionKind` 有两份**：`Contracts.ActionKind`（Gcd/Ogcd/Item/Potion/Virtual）与 `Framework.MemApi.ActionKind`（Action/Item/Potion），同时引用需加别名。
4. **`Framework/MemApiInterface/` 与 `Framework/MemApi/` 共用命名空间** `AEAssist4.Framework.MemApi`，是否只依赖接口层需按类型名判断。
