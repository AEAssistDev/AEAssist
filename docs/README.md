# AEAssist4 文档索引（宿主）

| 内容 | 位置 |
|---|---|
| 系统在某种输入下应当怎么表现（WHEN/THEN） | `openspec/specs/<capability>/spec.md` |
| 系统由什么组成、谁依赖谁、一帧里谁先谁后 | `docs/architecture.md` |
| 某个目录里有什么、改时的本地约定 | 该目录或最近祖先的 `AGENTS.md` |
| 跨领域现行参考（发布基线、格式、性能、术语、外部研究） | 本目录 |
| 仓库维护规范（文档、注释与 i18n、测试、图） | `docs/conventions/` |
| ACR 半边的全部文档（AI 诗人、诗人契约、ACR 门禁与训练） | `acr/docs/`，入口 `acr/docs/README.md` |

`docs/` 只放现行参考：不设 plans/archive/history/design 子目录，仍然有效的结论并入对应的现行文档。
宿主与 ACR 是同一个仓库里的两半：宿主以 `AEAssist4.sln` 为根，ACR 以 `acr/AEAssist.ACR.sln` 为根。单仓形态下 ACR 用 `ProjectReference` 引用宿主工程（不读宿主源码、不复制宿主 DLL 进包目录）；抽仓时整批换成宿主编译产物。两边可以各自独立成仓，目录形状按这个目标排。

## `AGENTS.md` 索引

`AGENTS.md` 只覆盖重要目录：工程根、Core 的框架机制层与主要业务子系统、测试与工具工程根。其余目录由父级文档的目录表、代码地图 `.dsh/codemap/CODE_MAP.md` 与代码注释覆盖。规则见 [documentation.md](conventions/documentation.md)。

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
| `test/AEAssist4.Simulator/` | [AGENTS.md](../test/AEAssist4.Simulator/AGENTS.md) |
| `test/AEAssist4.CombatRoutine.Tests/` | [AGENTS.md](../test/AEAssist4.CombatRoutine.Tests/AGENTS.md) |
| `test/AEAssist4.HostTestKit/` | [AGENTS.md](../test/AEAssist4.HostTestKit/AGENTS.md) |
| `acr/src/AEAssist4.JobPack.Bard/` | [AGENTS.md](../acr/src/AEAssist4.JobPack.Bard/AGENTS.md) |
| `acr/src/AEAssist4.JobPack.Machinist/` | [AGENTS.md](../acr/src/AEAssist4.JobPack.Machinist/AGENTS.md) |
| `acr/tools/AEAssist4.JobFacts.Codegen/` | [AGENTS.md](../acr/tools/AEAssist4.JobFacts.Codegen/AGENTS.md) |
| ACR 半边（`acr/src/`、`acr/test/`、`acr/tools/`） | [acr/AGENTS.md](../acr/AGENTS.md) 与其父级目录表 |

## 现行参考

- [architecture.md](architecture.md) — 三条接入路径、DI 组合根、每帧管线、游戏数据访问层，以及宿主 / ACR 两半的工程划分。
- [target-selector.md](target-selector.md) — 自动选敌设置、候选来源与副本规则接入。
- [combat-routine-release-baseline.md](combat-routine-release-baseline.md) — 宿主发布门禁命令与 CI、ACR 支持范围。
- [combat-routine-timeline-format.md](combat-routine-timeline-format.md) — 外部时间轴 JSON 格式。
- [combat-routine-capacity-and-overflow.md](combat-routine-capacity-and-overflow.md) — 固定容量 profile 表。
- [combat-routine-package-authoring.md](combat-routine-package-authoring.md) — ACR 作者参考（宿主给包的 ABI 与加载协议）。
- [combat-routine-simulator-fixtures.md](combat-routine-simulator-fixtures.md) — 模拟器的 Bard 场景与替身降级形态。
- [simulation-add-a-job.md](simulation-add-a-job.md) — 加一个职业包的步骤：建包工程、实现三个契约、注册路径、事实来源、要补的测试。
- [world-probe.md](world-probe.md) — 真机世界探针：`WORLD` 日志字段、采集流程与逐字段对照。
- [field-testing.md](field-testing.md) — 真机训练假人测试：装前检查、调试接口自检脚本、开测前清单与测后读数顺序。

## 契约

- [contracts/](contracts/) — 宿主与 ACR 共享的机读契约：
  - [job-pack-v1.md](contracts/job-pack-v1.md) — 职业包 ABI：`IJobPack` / `IJobWorld` / `IJobClient` 的逐成员语义、无状态要求、量谱方向、`WORLD` 行与时间轴条件、加载与降级。
  - [planner-v1.md](contracts/planner-v1.md) — 模型驱动规划器：时间与时钟、状态与置信度、动作与等待、转移与事件、约束与义务、三态结果、收益与标签、样本与产物、随机信息边界、固定团队模板。
  - [mechanics.md](contracts/mechanics.md) — 机制 profile 的 JSON schema、`tableHash` 算法、部署门。
  - [fight-schedule.md](contracts/fight-schedule.md) — boss 轴 JSON 格式与边界规则。
  - 职业事实（`brd-facts-v1`）住在 ACR 侧：契约是 [acr/docs/contracts/brd-facts-v1.md](../acr/docs/contracts/brd-facts-v1.md)，事实本体在两个职业包里。训练目标（`objective-v2`）、轨迹（`trajectory-v1`）、观察（`observation-v1`）与诗人专属的 `brd-*` 契约也在 `acr/docs/contracts/`。

## 规范与图

- `conventions/` — 维护规范：[documentation.md](conventions/documentation.md)、[comments-and-i18n.md](conventions/comments-and-i18n.md)、[testing.md](conventions/testing.md)、[diagrams-and-guides.md](conventions/diagrams-and-guides.md)。
- `diagrams/` — 宿主两张架构图的 Mermaid 图源与 SVG 产物：
  - [framework-architecture.mmd](diagrams/framework-architecture.mmd) / [.svg](diagrams/framework-architecture.svg)
  - [combat-routine-frame.mmd](diagrams/combat-routine-frame.mmd) / [.svg](diagrams/combat-routine-frame.svg)
- ACR 架构图（`acr-architecture.mmd` / `.svg`）随 ACR 文档住在 `acr/docs/diagrams/`。

## 外部资料

- [ffxiv-cn-terminology-sources.md](ffxiv-cn-terminology-sources.md) — 国服译名的核对方法。
- [ffxiv-pve-combat-timing.md](ffxiv-pve-combat-timing.md) — GCD/oGCD/读条、animation lock、输入队列、客户端-服务器、snapshot/application、3 秒周期；带证据分级与来源。
- 诗人技能表、机制交叉核对等 ACR 侧外部资料在 `acr/docs/`。

## 已知的目录 / 命名空间错位

这四处都是当前结构，不是待修的疏漏；改名会引发全仓连锁改动，所以保持现状。

1. **`Modules/` 在命名空间里被丢弃**：`Modules/CombatRoutine` → `AEAssist4.CombatRoutine`，`Modules/Home` → `AEAssist4.Home`。按命名空间反查目录会失效。
2. **`Contracts` 的命名空间字面上嵌在 Core 模块命名空间之下**：`AEAssist4.CombatRoutine.Contracts` 看起来像 Core 模块的子命名空间，但它是独立 ABI 程序集，不引用 Core。
3. **`ActionKind` 在两个命名空间各有一份**：`Contracts.ActionKind`（Gcd/Ogcd/Item/Potion/Virtual）与 `Framework.MemApi.ActionKind`（Action/Item/Potion）。同时引用两边时要加别名区分。
4. **`Framework/MemApiInterface/` 与 `Framework/MemApi/` 共用命名空间** `AEAssist4.Framework.MemApi`。因此“业务代码只依赖接口层”无法用 `using` 判断，只能看实际引用的类型名。
