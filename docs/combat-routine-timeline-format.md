# 外部时间轴 JSON 格式（schemaVersion 4）

外部时间轴归宿主管理，由 `RuntimePathLayout.ResolveTimelinesDirectory` 定位：主目录为 `{RuntimeRoot}/Timelines/`（开发布局为 `Output/<Config>/Timelines/`），若主目录与开发同级目录均不存在且旧式 `{pluginConfigDir}/Timelines/` 已存在，则兼容读取该旧目录；新建时间轴默认落入 `{RuntimeRoot}/Timelines/`。`Timelines/` 下按仓库分子目录，官方仓库固定为 `_baseline`，第三方仓库用自己的 id，规范见 [contracts/timeline-repository-v1.md](contracts/timeline-repository-v1.md)。结构与字段由共享校验器 `TimelineDocumentValidator`（`src/AEAssist4.CombatRoutine.Contracts/Timeline/TimelineDocumentValidator.cs`）定义，宿主解析器为 `TimelineJsonReader`，职业轴下沉器为 `TimelineJobLowering`，推进解释器为 `TimelineInterpreter`，行为契约见 `openspec/specs/combat-routine-trigger-timeline/spec.md` 与 `combat-routine-encounter-timeline/spec.md`。

文档为统一 schema 4（直切版本，拒绝 v3 及更早版本），支持纯副本轴（`.encounter.json`）、双文件职业轴（`.job.json`）与单文件统一轴（`.json`）。

## 执行模型

时间轴是阻塞式节点树，宿主每帧从根推进一次；未完成的节点阻塞其后续兄弟节点。六种节点：

| `kind` | 语义 | 约束 |
|---|---|---|
| `sequence` | 按序执行子节点，全部完成即完成 | `children` 非空 |
| `parallel` | 所有子节点同时推进；`mode` 为 `WaitAll`（默认）或 `FirstWins` | `children` 非空 |
| `loop` | 重复执行子节点 `times` 次；`0` 为无限循环 | `times` ∈ `0..1024`，`children` 非空；`times == 0` 时子树必须含 `wait` 或 `delay` |
| `wait` | 阻塞直至 `condition` 为 `True` | 每帧最多完成一次 |
| `delay` | 阻塞至进入节点后经过 `durationMs` 毫秒（帧时钟） | `durationMs` ∈ `0..3600000` |
| `action` | 批量入队动作（同帧按声明顺序入队） | `actions` 非空 |

分支用 `parallel(FirstWins)` 组合多个 `sequence[wait(条件), ...]`（按声明顺序决胜）；边沿触发写为 `sequence[wait(not 条件), wait(条件), action]`。

`wait` 与 `delay` 在循环内的边界差异：
- `wait` 每帧至多完成一次（`loop(0)[wait, action]` 在条件为真期间每帧派发一次）。
- 有限次 `loop` 内 `delay` 按轮重新计时：`delay(0)` 在单帧内跑完所有有限轮次；`delay(50)` 每轮各等 50ms。无限 `loop(0)` 内 `delay` 仍每帧最多一次。

## 目录与选中

- 仓库层：`{TimelinesRoot}/<repo>/`，`_baseline` 为官方仓库，第三方仓库用各自 id；目录与清单规则见 [timeline-repository-v1.md](contracts/timeline-repository-v1.md)。
- 双文件职业轴：`{TimelinesRoot}/<repo>/jobs/{territoryId}/{acrId}/*.job.json`（回退 `jobs/default/{acrId}/`），按 `encounterId` 匹配**同仓库**的 `encounters/{territoryId}/*.encounter.json`（回退 `encounters/default/`），找不到再回退官方 `_baseline/` 与旧式扁平布局，并校验 `encounterHash`。
- 单文件统一轴：`{TimelinesRoot}/<repo>/{territoryId}/*.json`（回退 `<repo>/default/`；扁平布局含根级 `{TimelinesRoot}/{territoryId}/*.json`）。
- 独立副本轴：`{TimelinesRoot}/<repo>/encounters/{territoryId}/*.encounter.json`（回退 `encounters/default/`）。
- 归属由顶层 `acrId` 决定，不依赖文件名；候选展示名官方用文件名、第三方用 `<文件名>@<仓库id>`。同场景多份候选在 rotation 面板下拉临时选择（不落盘），官方候选排最前。
- 加载仅发生在换 rotation、换场景或用户切换候选时。文档的 `schedule` 发布为 `ICombatTimeline.Current`，阶段状态机快照发布为 `ICombatTimeline.PhaseState`，ACR 下一帧读取生效。

## 顶层字段

| 字段 | 必填 | 说明 |
|---|---|---|
| `schemaVersion` | 是 | 必须为 `4` |
| `kind` | 否 | `"encounter"` 或 `"job"` |
| `acrId` | 条件 | 适用 rotation id（如 `"ai.bard"`）；职业轴或单文件统一轴必填 |
| `encounterId` / `encounterHash` | 条件 | 双文件职业轴关联副本轴的 ID 与 16 位小写 SHA-256 指纹 |
| `burstPlan` / `mitigationPlan` / `jobResponse` / `rules` | 否 | 职业轴声明式下沉段（见 `TimelineJobLowering`） |
| `root` | 条件 | 触发器树根节点 |
| `schedule` | 条件 | 副本环境轴（含可选 `phaseGraph` 与 `events`），格式见 [contracts/fight-schedule.md](contracts/fight-schedule.md) |
| `variables` | 否 | 变量声明数组 |
| `scripts` | 否 | 相对路径 `.cs` 脚本数组（须位于时间轴目录内，禁止 `..` 穿越） |
| `id` / `title` / `evidence` / `unresolved` | 否 | 文档元数据（纯副本轴另允许 `territoryId` / `contentId` / `encounter` / `zone` / `patch` / `layout`） |

## condition（按 `kind` 分派）

| `kind` | 字段 | 说明 |
|---|---|---|
| `constant` | `value`（`False` / `True` / `Unknown`） | 三值常量 |
| `not` | `operand` | 单目取反 |
| `all` / `any` | `operands`（非空数组） | 逻辑与 / 或 |
| `compare` | `fact`、`op`、`value`(int64) | `fact`：`SampledAtMs` / `TerritoryId` / `RuntimeSessionId` / `PlayerCurrentHp` / `PlayerMaxHp` |
| `encounter` | `fact`、`op`、`value`(int64) | `fact`：`InCombat` / `CombatElapsedMs` / `CountdownRemainingMs` / `TerritoryId` / `ContentId` / `IsPvp` / `IsHighEndDuty` / `IsLevelSynced` |
| `phase` | `fact`、`op`、`value` | `fact`：`PhaseId`（`Equal`/`NotEqual` + 字符串）或 `PhaseElapsedMs`（整数比较） |
| `entity` | `fact`、`op`、`value`、选择器 | `fact`：`Exists` / `HpPercent` / `HpPermille` / `IsTargetable` / `IsCasting` / `CastActionId` / `CastRemainingMs` / `Count`；须至少含 `dataId`、`bnpcNameId` 或 `bossOnly: true` |
| `jobGauge` | `fact`(string)、`op`、`value`(int64) | `fact` 为职业定义解释的不透明字段名，交给 `IJobClient.TryReadTimelineField` 求值（`bardGauge` 为兼容别名） |
| `action` | `actionKey`、`fact`、`op`、`value`(int64) | `actionKey` 须命中当前 catalog；`fact`：`Available` / `Unlocked` / `Usable` / `CooldownRemainingMs` / `Charges` / `ResolvedId` |
| `statusByDataId` / `sourceStatus` | `statusId`(uint32)、目标作用域 | 支持 `targetScope`（`player` / `currentTarget` / `boss` / `anyParty`）与 `targetDataId` / `targetObjectId`、`sourceObjectId`、`minimumRemainingMs` |
| `target` | `fact`、`op`、`value`(int64)，可选 `objectId`(uint64) | `fact`：`CurrentTargetExists` / `EntityExists` / `HostileCount` / `PartyCount` |
| `event` | `eventKind`(byte 0..255)，可选过滤 | 可选 `dataId`、`actorDataId`、`objectId`、`targetObjectId`、`rejected`；批不完整且未命中时返回 `Unknown` |
| `variable` | `name`、`op`、`value`，可选 `valueKind`（默认 `Bool`） | 读本文件 `variables` 中声明的变量 |
| `fact` | `name`、`op`、`value`，可选 `valueKind`（默认 `Bool`） | 读当前 rotation `Rotation.Facts` 写入的命名事实 |
| `script` | `entry`(非空 string) | 委派给已加载 C# 脚本的 `ITimelineScript.EvaluateCondition`；未加载或已熔断时返回 `Unknown` |

- `op` 取值：`Equal` / `NotEqual` / `Less` / `LessOrEqual` / `Greater` / `GreaterOrEqual`。
- `valueKind` 取值：`Bool` / `Int64` / `FiniteDouble` / `Utf8String` / `DurationMs`（`Bool` / `Int64` / `DurationMs` 之间支持整数比较）。
- **缺失一律为 `Unknown`**，不会令 `wait` 通过。

## action（按 `kind` 分派）

| `kind` | 字段 | 说明 |
|---|---|---|
| `setting` | `mutationKey` | 命中 rotation 声明的 named mutation（含框架全局 `burst.on` / `burst.off`） |
| `command` | `name` | 命中已声明的 named command |
| `hotkey` | `hotkeyKey` | 命中已声明的 hotkey key，强制触发（忽略热键自身条件与开关） |
| `variable` | `name`、`value`，可选 `valueKind`（默认 `Bool`） | 写本文件已声明变量，**下一帧可见** |
| `script` | `entry`(非空 string) | 委派给已加载 C# 脚本的 `ITimelineScript.ExecuteAction` |

不提供 `plan` 类型 action；外部通过 `setting` 或 `hotkey` 影响 ACR 决策。

框架内置爆发设置动作：`burst.off` 暂缓本轮时间轴自动爆发，`burst.on` 解除暂缓，适用于所有 ACR，脱战、换轴或切职时复位；玩家关闭「启用爆发」时时间轴仍遵守该开关。

## 受控 C# 脚本扩展与安全/性能门禁

- `scripts[]` 引用的 `.cs` 文件由 `AEAssist4.Timeline.Scripting` 在加载期动态编译，仅暴露白名单 BCL 与 `Contracts` 元数据引用，并通过 `TimelineScriptSecurityAnalyzer` 禁用 `unsafe`、指针、`DllImport`/`LibraryImport`/`UnmanagedCallersOnly`、`System.IO.*`、`System.Net.*`、`System.Reflection.*`、`System.Threading.*`、`System.Diagnostics.Process`、`System.Runtime.InteropServices.*`、`System.Environment`、`System.AppDomain`、`System.GC`。
- 每个脚本文件集合须声明至少一个带公共无参构造函数的 `public sealed class` 实现 `ITimelineScript`。
- 编译产物按内容 SHA-256 原子缓存至 `{TimelinesRoot}/.cache/{hash}.dll` 与 `.pdb`，以内存流方式装入可回收 `TimelineScriptLoadContext`。
- 运行时熔断器（`TimelineScriptHost`）：连续 3 次回调异常（或 1 次初始化/构造异常）或连续 5 帧单帧总耗时 `> 1.0ms` 自动跳闸停用脚本扩展，声明式时间轴与 ACR 照常执行。

## variables 与加载期校验

每条 `variables` 含 `name`（文件内唯一）、`kind`（上述 5 种 `valueKind`）与同类型 `default`。

加载期一处不匹配即拒绝整份文档：
- `setting.mutationKey` 须命中 `RotationUi` 声明的 mutation（或框架内置爆发 mutation）；
- `command.name` 须命中 named command；
- `hotkey.hotkeyKey` 须命中 `RotationUi.Hotkeys`；
- `variable` 的 `name` 须在本文件 `variables` 中声明；
- `fact.name` 须在 `Rotation.Facts` 中声明；
- `action.actionKey` 须命中当前 action catalog；
- `scripts[]` 须为当前目录内的合法相对 `.cs` 路径，且编译与安全扫描全部通过。

## 容量上限与生命周期

- 上限（`TimelineLimits` / `TimelineDocumentValidator`）：节点总数 ≤ 1024、动作总数 ≤ 1024、变量数 ≤ 64、单帧最多推进 1024 步、节点树最大嵌套深度 64、条件树 ≤ 64 节点 / ≤ 8 层。
- 仅在战斗中或倒计时期间推进；装载、脱战、换场景或换运行时会话时整棵树、变量与本轮 `Rotation.Facts` 全部复位。暂停期间不推进，恢复后继续原位置不补放。

## 离线五级校验工具

```powershell
dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll validate --level=all --encounter <fight.encounter.json> --job <fight.job.json>
dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll --file <path.json>
dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll --dir <directory>
```
