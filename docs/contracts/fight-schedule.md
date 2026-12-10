# Boss 时间轴文件契约（schema 4）

`test/AEAssist4.Simulation/Schedules/*.json` 描述实战标定的 Boss 时间轴数据：战斗总长、不可攻击/机制窗口、目标生命周期、DoT 黑名单、可选阶段图与站位轨迹、标定证据及未确认项。运行时战斗世界按 `FightSchedule` 执行，JSON 文件是其持久化输入格式，采用严格解析与全量校验。

## 类型与文件

| 路径 | 类型 | 职责 |
|---|---|---|
| `src/AEAssist4.CombatRoutine.Contracts/Timeline/TimelineSchedule.cs` | `TimelineSchedule` | 纯值时间轴：总长、全局窗口、DoT 黑名单、目标表、爆发时段与可选 `ResponsePayload` |
| `src/AEAssist4.CombatRoutine.Contracts/Timeline/TimelineScheduleReader.cs` | `TimelineScheduleReader` | 解析 `schedule` 段（Core、Simulation 与离线校验器共用） |
| `src/AEAssist4.CombatRoutine.Contracts/Timeline/TimelineResponsePayload.cs` | `TimelineResponsePayload` | 职业无关原始应对轴载荷（`RawJson` / `ScheduleHash` / `Origin`） |
| `src/AEAssist4.CombatRoutine.Contracts/Timeline/TimelineResponseWindows.cs` | `TimelineResponseWindows` | 核对副本轴哈希、提取通用 `burstWindows` 并挂载 `ResponsePayload`（`SchemaVersion = 1`） |
| `src/AEAssist4.CombatRoutine.Contracts/Timeline/TimelineScheduleHash.cs` | `TimelineScheduleHash` | 计算副本轴内容指纹（16 位小写十六进制 SHA-256 前缀） |
| `src/AEAssist4.CombatRoutine.Contracts/Timeline/CombatTimeline.cs` | `CombatTimeline` | 通用时间轴查询面；职业包可继承扩展（如 `BardTimeline`） |
| `src/AEAssist4.CombatRoutine.Contracts/Timeline/ICombatTimeline.cs` | `ICombatTimeline` | ACR 只读门面：`TimelineSchedule? Current` |
| `src/AEAssist4/Modules/CombatRoutine/Timeline/EncounterTimelineLoader.cs` | `EncounterTimelineLoader` | 宿主侧加载副本轴并经 `TimelineResponseWindows.Bind` 绑定同目录应对轴 |
| `src/AEAssist4/Modules/CombatRoutine/Timeline/CombatTimelineService.cs` | `CombatTimelineService` | Core 内当前快照的唯一写入面 |
| `src/AEAssist4/Modules/CombatRoutine/Timeline/CombatTimelineProvider.cs` | `CombatTimelineProvider` | 向 ACR 暴露 `ICombatTimeline` |
| `test/AEAssist4.Simulation/Schedules/FightScheduleFile.cs` | `FightScheduleFile` | 解析整份文档（含 `layout`、`phases`、`evidence`、`unresolved`）并构建 `FightSchedule` |
| `test/AEAssist4.Simulation/FightSchedule.cs` | `FightSchedule` | 模拟世界窗口表与 `Timeline` 本体 |
| `test/AEAssist4.Simulation/FightSchedules.cs` | `FightSchedules` | 注册表：`LoadDirectory` / `Register` / `Resolve` / `TryGetFile` |
| `acr/tools/AEAssist4.Timeline.Validator/Program.cs` | `Program` | 离线校验 `--file` / `--dir`，退出码 0/1/2 |
| `acr/tools/AEAssist4.BardAI.Trainer/Fflogs/FflogsV2ScheduleDraft.cs` | `FflogsV2ScheduleDraft` | FFLogs v2 单数据集草稿生成器 |

顶层 `evidence` 与 `unresolved` 复用 `test/AEAssist4.Simulation/Profiles/` 下的 `MechanicsEvidence` 与 `MechanicsUnresolved`。

## 顶层与 `schedule` 字段

| 字段 | 类型 | 约束 |
|---|---|---|
| `id` | string | 必填，kebab-case `[a-z0-9]+(-[a-z0-9]+)*`；等于去扩展名后的文件名及 `--schedule=` 键；不得与内置预设重名 |
| `schemaVersion` | int | 必填，必须等于 `4`（其他版本直接拒绝，不做兼容猜测） |
| `title` | string | 可选，人类可读说明 |
| `encounter` / `zone` | int | 可选，FFLogs 元数据 |
| `patch` | string | 可选，标定游戏版本 |
| `schedule.lengthMs` | long | 必填，`> 0`，战斗总长（毫秒） |
| `schedule.segments[]` | object[] | 可选，全局窗口；`startMs ≥ 0`、`endMs > startMs`、`endMs ≤ lengthMs`，升序不重叠；`window` 为 `untargetable\|invulnerable\|action-locked\|player-dead` 的 `+` 组合 |
| `schedule.dotBlacklist[]` | object[] | 可选，`{ dataId, name? }`，`dataId > 0` 且唯一；禁止施加 DoT 的单位 |
| `schedule.targets[]` | object[] | 可选，目标生命周期表；任意时刻最多 2 个可选中的 `focus` 目标，`aoe` 不限 |
| `schedule.burstWindows` | — | **禁止出现**；爆发时段属于应对轴，副本轴声明该字段直接报错 |
| `schedule.phases[]` / `schedule.phaseGraph` | object / object[] | 可选，阶段图定义（运行时由 `EncounterPhaseTracker` 推进并校准时钟）；缺省解析为 `null` |
| `layout` | object | 可选，仅 Simulation 侧使用：`{ dummyHost?, tracks[] }`。每条 track 为 `{ targetId, keyframes: [[atMs, x, z], ...] }`，`targetId` 与 `dummyHost` 必须在 `schedule.targets` 中声明，`atMs ≥ 0` 严格升序，阶梯保持（早于首帧取首帧）；缺省保持原点 |
| `evidence[]` | object[] | 必填且至少 1 条；`kind` ∈ `fflogs\|code\|probe\|external` |
| `unresolved[]` | object[] | 必填（可为空数组）；每条 `id` 唯一，`question`/`currentDefault`/`probe` 非空 |

### `targets[]`

| 字段 | 类型 | 约束 |
|---|---|---|
| `id` | string | 必填，非空标识 |
| `dataId` | uint | 必填，`> 0`，绑定实时实体的稳定键 |
| `bnpcNameId` | uint? | 可选，辅助绑定键 |
| `name` | string? | 可选，仅人读 |
| `role` | string | `focus`（需维护 DoT，同刻可选中上限 2 个）或 `aoe`（仅 AoE 覆盖） |
| `spawnMs` | long | 必填，`0 ≤ spawnMs < lengthMs` |
| `despawnMs` | long? | 可选，`≤ lengthMs`；`null` 表示持续至战斗结束 |
| `targetable` | `[[startMs, endMs], ...]` | 可选，须落在 `[spawnMs, despawnMs ?? lengthMs]` 内且升序不重叠；空表示整个存活期可选中 |

有效可选中判定：`!全局 untargetable && spawnMs ≤ t < despawnMs && (targetable 为空 || t ∈ targetable)`。`action-locked` 只限制玩家行动，不改变目标可选中；`invulnerable` 仅使伤害不结算，不改变可选中。

### `phases[]`

阶段图（`FightPhaseGraph`）按触发事件激活阶段并展开脚本窗口（`FightPhaseScript`）：

- `name`（string，必填）：阶段名。
- `trigger`（object，必填）：按 `kind` 仅允许对应的单一参数键：
  - `time`：`atMs`（long，`≥ 0`）
  - `hp-below`：`hpPercent`（float，`0 < hpPercent ≤ 100`）
  - `ability-cast`：`actionId`（uint，`> 0`）
  - `actor-spawn`：`nameId`（uint，`> 0`）
  - `voice-line`：`text`（string，非空）
- `scripts[]`（object[]，必填）：每项含 `offsetMs`（long）、`durationMs`（long，`> 0`）、`window`（`+` 组合标志）、可选 `targetId`（string?，缺省为全局窗口）。

## 副本轴与应对轴分离

副本轴只描述 Boss 与怪物事实；爆发时段与职业专属排班存放在同目录 `responses/<id>.json`（通用信封 `schemaVersion = 1`）。

```text
Schedules/m1s.json                       副本轴（schema 4，不含 burstWindows）
Schedules/responses/m1s.json             应对轴（通用信封 burstWindows/scheduleHash + 职业专属字段）
Timelines/encounters/{territoryId}/      独立副本轴（*.encounter.json）
Timelines/jobs/{territoryId}/{acrId}/    双文件职业轴（*.job.json，通过 encounterId + encounterHash 绑定）+ 可选 scripts/*.cs
```

1. **宿主与加载方（职业无关）**：`FightScheduleFile.Load`、`EncounterTimelineLoader.Load` 等调用 `TimelineResponseWindows.Bind(schedule, json, origin)`：
   - 校验 `schemaVersion == 1`、`lengthMs > 0`、`burstWindows` 升序不重叠且不越界；
   - 校验 `scheduleHash == TimelineScheduleHash.Of(schedule)`（仅基于副本轴本体计算），不匹配当场抛 `FormatException`；
   - 将 `burstWindows` 写入 `TimelineSchedule.BurstWindows`，原始 JSON 与哈希封装为 `TimelineResponsePayload` 挂到 `TimelineSchedule.ResponsePayload`。
   - 无对应应对轴文件时正常加载，仅爆发时段为空且 `ResponsePayload == null`。
2. **职业包消费**：宿主负责读文件，ACR 包只读内存快照 `ICombatTimeline.Current`。以诗人包为例，`BardAiRotationEntry` 读取 `schedule.ResponsePayload`，先对 `schedule.WithBurstWindows([])` 复核副本轴哈希，再由 `BardResponseReader.Read` 与 `BardResponseMapper.TryMap` 解析职业专属排班与参数；不匹配时回退默认排班并告警。
3. **随库应对轴同步**：`test/AEAssist4.Simulation/Schedules/responses/` 下六份文件为出厂默认排班，与 `SchedulePlan.Default` + `BardPolicyParameters.Default` 保持一致（`ResponsePlanSourceTests` 与 `ScheduleFingerprint.ProductionDefault` 锁定）；修改出厂默认时六份须同步更新，副本轴未变时 `scheduleHash` 保持不变。

## 运行时消费

- **模拟世界（`SimulatedCombatWorld.SetSchedule`）**：
  - 目标按 `Advance` 在 `spawnMs` 出现、`despawnMs` 消失；绑定优先复用场景中相同 `dataId` 实体，未命中则新建（对象 ID 自 `0x40000000` 起）。
  - 每目标 DoT 按 `(targetObjectId, statusId)` 存储，切目标不清除状态，目标消失时清理该目标状态并清空当前目标；`PlayerDead` 只清玩家状态与量谱，不影响目标。
  - DoT 黑名单在 `TryUseAction` 修改状态前按实体 `dataId` 拒绝（`TargetResolutionFailed`），不影响自身 buff 与纯 debuff。
  - `TimelineScheduleReader` 与 `SetSchedule` 双重校验同刻可选中 `focus` 数量不超过 2。
- **宿主与 ACR**：`CombatRoutineService` 在帧中换轴后将不可变 `TimelineSchedule` 写入 `CombatTimelineService`，ACR 通过 `ICombatTimeline.Current` 按引用变化惰性重建职业时间轴包装（如 `BardTimeline`），下一帧生效，不重建 rotation。

## 校验与注册规则

- 格式、schema 版本、字段越界或未知字段均抛出 `InvalidDataException` / `FormatException`（带 `origin`），不返回部分解析结果；非 `4` 版本直接拒绝。
- `FightSchedules.LoadDirectory(path)` 按文件名 ordinal 顺序加载 `*.json` 并注册。
- `FightSchedules.Register` 幂等：同 `id` 且总长、窗口、目标、黑名单、爆发时段完全一致为 no-op，内容不同或与内置预设名（`free`/`none`/`demo`/`immune`/`mix1..mix8`/`death-burst`/`death-song`/`death-empty`）冲突时抛异常。
- `FightSchedules.Resolve` 优先匹配内置名，再查小写化后的文件注册表；`TryGetFile` 仅查文件注册表。

## 相关测试

- `acr/test/AEAssist4.CombatRoutine.AcrTests/Bard/FightScheduleFileTests.cs` — 解析矩阵、注册表语义与随库文件校验。
- `acr/test/AEAssist4.CombatRoutine.AcrTests/Bard/FightPhaseTests.cs` — 阶段图解析、触发器与动态窗口展开。
- `acr/test/AEAssist4.CombatRoutine.AcrTests/Bard/ScheduleCliTests.cs` — `--schedule=` 参数链路。
- `test/AEAssist4.CombatRoutine.Tests/SimulatedCombatWorldTimelineTests.cs` — 目标生命周期、逐目标可选中、双 `focus` DoT、DoT 黑名单与 `dataId` 绑定。
- `test/AEAssist4.CombatRoutine.Tests/SimulatedAoeSplashAndLayoutTests.cs` — 站位轨迹 `layout` 与 AoE 命中几何。
