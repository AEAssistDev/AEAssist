# 外部时间轴 JSON 格式（schemaVersion 3）

外部时间轴归宿主管理，存放于插件配置目录 `Timelines/`。结构与字段由共享校验器 `TimelineDocumentValidator`（`src/AEAssist4.CombatRoutine.Contracts/Timeline/TimelineDocumentValidator.cs`）定义，宿主解析器为 `TimelineJsonReader`，推进解释器为 `TimelineInterpreter`，行为契约见 `openspec/specs/combat-routine-trigger-timeline/spec.md` 与 `combat-routine-encounter-timeline/spec.md`。

文档为统一 schema 3：`root`（触发器树）与 `schedule`（副本环境轴，见 [contracts/fight-schedule.md](contracts/fight-schedule.md)）至少存在一个。非 schema 3 文档一律拒绝。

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

- 搜索路径：`<插件配置目录>/Timelines/{territoryId}/*.json`，目录不存在时回退 `Timelines/default/`。
- 归属由顶层 `acrId` 决定，不依赖文件名。同场景多份候选在 rotation 面板下拉临时选择（不落盘）。
- 加载仅发生在换 rotation、换场景或用户切换候选时。文档的 `schedule` 发布为 `ICombatTimeline.Current`，ACR 下一帧读取生效。

## 顶层字段

| 字段 | 必填 | 说明 |
|---|---|---|
| `schemaVersion` | 是 | 必须为 `3` |
| `acrId` | 条件 | 适用 rotation id（如 `"ai.bard"`）；宿主 encounter timeline 或含 `root` 时必填 |
| `root` | 条件 | 触发器树根节点（与 `schedule` 至少一个） |
| `schedule` | 条件 | 副本环境轴（与 `root` 至少一个），格式见 [contracts/fight-schedule.md](contracts/fight-schedule.md) |
| `variables` | 否 | 变量声明数组 |
| `id` / `title` / `evidence` / `unresolved` | 否 | 文档元数据（纯副本轴另允许 `encounter` / `zone` / `patch` / `layout`） |

## condition（按 `kind` 分派）

| `kind` | 字段 | 说明 |
|---|---|---|
| `constant` | `value`（`False` / `True` / `Unknown`） | 三值常量 |
| `not` | `operand` | 单目取反 |
| `all` / `any` | `operands`（非空数组） | 逻辑与 / 或 |
| `compare` | `fact`、`op`、`value`(int64) | `fact`：`SampledAtMs` / `TerritoryId` / `RuntimeSessionId` / `PlayerCurrentHp` / `PlayerMaxHp` |
| `encounter` | `fact`、`op`、`value`(int64) | `fact`：`InCombat` / `CombatElapsedMs` / `CountdownRemainingMs` / `TerritoryId` / `ContentId` / `IsPvp` / `IsHighEndDuty` / `IsLevelSynced` |
| `jobGauge` | `fact`(string)、`op`、`value`(int64) | `fact` 为职业包解释的不透明字段名，交给 `IJobClient.TryReadTimelineField` 求值（`bardGauge` 为兼容别名，解析为同一 `TimelineJobGaugeCondition`） |
| `action` | `actionKey`、`fact`、`op`、`value`(int64) | `actionKey` 须命中当前 catalog；`fact`：`Available` / `Unlocked` / `Usable` / `CooldownRemainingMs` / `Charges` / `ResolvedId` |
| `sourceStatus` | `statusId`(uint32)、`targetObjectId`(uint64)，可选 `sourceObjectId`、`minimumRemainingMs` | 缺 `sourceObjectId` 匹配任意来源 |
| `target` | `fact`、`op`、`value`(int64)，可选 `objectId`(uint64) | `fact`：`CurrentTargetExists` / `EntityExists` / `HostileCount` / `PartyCount` |
| `event` | `eventKind`(byte 0..255)，可选 `dataId`、`objectId`、`targetObjectId`、`rejected` | 匹配当前帧事件批；批不完整且未命中时返回 `Unknown` |
| `variable` | `name`、`op`、`value`，可选 `valueKind`（默认 `Bool`） | 读本文件 `variables` 中声明的变量 |
| `fact` | `name`、`op`、`value`，可选 `valueKind`（默认 `Bool`） | 读当前 rotation `Rotation.Facts` 写入的命名事实 |

- `op` 取值：`Equal` / `NotEqual` / `Less` / `LessOrEqual` / `Greater` / `GreaterOrEqual`。
- `valueKind` 取值：`Bool` / `Int64` / `FiniteDouble` / `Utf8String` / `DurationMs`（`Bool` / `Int64` / `DurationMs` 之间支持整数比较）。
- **缺失一律为 `Unknown`**，不会令 `wait` 通过。
- 各职业包当前支持的 `jobGauge.fact` 字段名：
  - 诗人：`ActiveSong` / `SongRemainingMs` / `Repertoire` / `SoulVoice` / `CodaCount`
  - 白魔法师：`lily` / `bloodLily` / `lilyRemainingMs`
  - 战士：`beast`
  - 机工士：暂未暴露字段（均返回 `Unknown`）

## action（按 `kind` 分派）

| `kind` | 字段 | 说明 |
|---|---|---|
| `setting` | `mutationKey` | 命中 rotation 声明的 named mutation（含框架全局 `burst.on` / `burst.off`） |
| `command` | `name` | 命中已声明的 named command |
| `hotkey` | `hotkeyKey` | 命中已声明的 hotkey key，强制触发（忽略热键自身条件与开关） |
| `variable` | `name`、`value`，可选 `valueKind`（默认 `Bool`） | 写本文件已声明变量，**下一帧可见** |

不提供 `plan` 类型 action；外部通过 `setting` 或 `hotkey` 影响 ACR 决策。

框架内置爆发设置动作：`burst.off` 暂缓本轮时间轴自动爆发，`burst.on` 解除暂缓，适用于所有 ACR，脱战、换轴或切职时复位；玩家关闭「启用爆发」时时间轴仍遵守该开关。

## variables 与加载期校验

每条 `variables` 含 `name`（文件内唯一）、`kind`（上述 5 种 `valueKind`）与同类型 `default`。

加载期一处不匹配即拒绝整份文档：
- `setting.mutationKey` 须命中 `RotationUi` 声明的 mutation（或框架内置爆发 mutation）；
- `command.name` 须命中 named command；
- `hotkey.hotkeyKey` 须命中 `RotationUi.Hotkeys`；
- `variable` 的 `name` 须在本文件 `variables` 中声明；
- `fact.name` 须在 `Rotation.Facts` 中声明；
- `action.actionKey` 须命中当前 action catalog。

## 容量上限与生命周期

- 上限（`TimelineLimits` / `TimelineDocumentValidator`）：节点总数 ≤ 256、动作总数 ≤ 256、变量数 ≤ 32、单帧最多推进 512 步、节点树最大嵌套深度 64、条件树 ≤ 64 节点 / ≤ 8 层。
- 仅在战斗中或倒计时期间推进；装载、脱战、换场景或换运行时会话时整棵树、变量与本轮 `Rotation.Facts` 全部复位。暂停期间不推进，恢复后继续原位置不补放。

## 日志排查

日志中搜 `Timeline`：
- `was skipped while listing candidates`：未进入候选（schema 非 3、缺 `acrId`、JSON 语法错）。
- `failed to load`：`InvalidJson` 或 `InvalidReference`（附具体失败引用）。
- `was rejected by the runtime`：超容量或结构非法，宿主以无时间轴继续运行。
- `acrId` 指向其他 rotation 时静默跳过。

离线校验工具：

```powershell
dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll --file <path.json>
dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll --dir <directory>
```
