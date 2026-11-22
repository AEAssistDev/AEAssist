# boss 时间轴文件契约（schema 3）

`test/AEAssist4.Simulation/Schedules/*.json` 是**实战标定的 boss 时间轴**：一个 boss 一份 JSON，
说"这一场多长、哪几段打不了、目标活多久、哪些单位不能上 DoT、依据是什么、还有什么没确认"。

它**不是运行时真相**：世界照 `FightSchedule` 跑；文件只是把"标定出来的轴"变成随源码走的数据。
与机制 profile（`docs/contracts/mechanics.md`）同一套做法：严格解析、带证据、测试钉住 shipped 文件。

## 类型与文件

| 路径 | 类型 | 作用 |
|---|---|---|
| `src/AEAssist4.CombatRoutine.Contracts/Timeline/TimelineSchedule.cs` | `TimelineSchedule` | 纯值时间轴：长度、全局窗口、DoT 黑名单、目标表；（内存里也装爆发时段，但那份来自应对轴，不是副本轴文件） |
| `src/AEAssist4.CombatRoutine.Contracts/Timeline/TimelineScheduleReader.cs` | `TimelineScheduleReader` | 解析 `schedule` 段（Core、Simulation 与离线校验器共用） |
| `src/AEAssist4.CombatRoutine.Contracts/Timeline/CombatTimeline.cs` | `CombatTimeline` | 通用时间轴查询：窗口、目标表、DoT 黑名单、爆发时段；职业包以 `BardTimeline : CombatTimeline` 扩展 |
| `src/AEAssist4.CombatRoutine.Contracts/Timeline/ICombatTimeline.cs` | `ICombatTimeline` | ACR 只读门面：`TimelineSchedule? Current` |
| `acr/tools/AEAssist4.Timeline.Validator/Program.cs` | `Program` | 离线校验 `--file` / `--dir`；`schedule` 复用同一 `TimelineScheduleReader`，退出码 0/1/2 |
| `src/AEAssist4/Modules/CombatRoutine/Timeline/CombatTimelineService.cs` | `CombatTimelineService` | Core 内当前快照的唯一写入面 |
| `src/AEAssist4/Modules/CombatRoutine/Timeline/CombatTimelineProvider.cs` | `CombatTimelineProvider` | 把内部快照暴露成 ACR 可解析的 `ICombatTimeline` |
| `test/AEAssist4.Simulation/Schedules/FightScheduleFile.cs` | `FightScheduleFile` | 读整份文档（`id`/evidence/unresolved + `schedule`），构建 `FightSchedule` |
| `test/AEAssist4.Simulation/FightSchedule.cs` | `FightSchedule` | 世界侧窗口表 + `Timeline` 本体 |
| `test/AEAssist4.Simulation/FightSchedules.cs` | `FightSchedules` | 注册表：`LoadDirectory` / `Register` / `Resolve` / `TryGetFile` |
| `acr/tools/AEAssist4.BardAI.Trainer/Fflogs/FflogsV2ScheduleDraft.cs` | `FflogsV2ScheduleDraft` | `fflogs-v2-schedule` 单数据集草稿生成器（v2 damage/cast/deaths；目标表留空并记 unresolved） |

`MechanicsEvidence` / `MechanicsUnresolved`（`test/AEAssist4.Simulation/Profiles/`）继续复用在顶层。

## JSON 字段

| 字段 | 类型 | 约束 |
|---|---|---|
| `id` | string | 必填，kebab-case `[a-z0-9]+(-[a-z0-9]+)*`；= 文件名（去 `.json`）= `--schedule=` 的键；撞内置预设名拒绝注册 |
| `schemaVersion` | int | 必须等于 `3`；**不做兼容猜测**，1/2/4 都拒（2 是带 `burstWindows` 的旧版本，迁移提示指向应对轴） |
| `title` | string | 可选，仅人读 |
| `encounter` / `zone` | int | 可选，FFLogs 元数据 |
| `patch` | string | 可选，标定时的游戏版本 |
| `schedule.lengthMs` | long | 必填且 >0；战斗总长 |
| `schedule.segments[]` | object[] | 全局窗口；`startMs ≥ 0`、`endMs > startMs`、`window` 是 `untargetable|invulnerable|action-locked|player-dead` 的 `+` 组合；升序不重叠 |
| `schedule.dotBlacklist[]` | object[] | 可选；`{ dataId, name? }`，`dataId > 0` 且唯一；这些单位不能被施加 DoT |
| `schedule.targets[]` | object[] | 可选；目标表。同一时刻最多 2 个 `focus`；`aoe` 可多个 |
| `schedule.burstWindows[]` | — | **schema 3 起不存在**：什么时候开爆发是角色行为，住在应对轴 `responses/<id>.json`（`bard-response-v1`）。副本轴里出现这个键直接报错，不做静默忽略 |
| `schedule.phases[]` | object[] | 可选；动态阶段图；定义阶段切换触发器与伴随脚本窗口；缺省或空数组时解析为 null（与空图刻意区分） |
| `layout` | object | 可选；站位表（仅 Simulation 侧，不进 Contracts）：`{ dummyHost?, tracks[] }`。`tracks[]` 每条 `{ targetId, keyframes: [[atMs,x,z], ...] }`，`targetId` 必须是 `schedule.targets` 里声明过的 id，`atMs ≥ 0` 且严格升序，阶梯保持（不插值），早于首帧取首帧；`dummyHost` 指定认领训练木桩（dataId 1）的目标，缺省不认领。缺省时目标保持原点 |
| `evidence[]` | object[] | **至少一条**；`kind` ∈ `fflogs|code|probe|external`；v2 日志标定是主证据源 |
| `unresolved[]` | object[] | 必填可为空；每条 `id` 唯一，`question`/`currentDefault`/`probe` 非空 |

### 两份文件：副本轴 + 应对轴

副本轴只管 Boss 与怪物的事实。**什么时候开爆发是角色行为**（取决于歌轴、队伍增益与我们自己的排班），
住在应对轴里——同一目录的 `responses/<id>.json`（契约 `bard-response-v1`，见
`src/AEAssist4.CombatRoutine.Contracts/Timeline/BardResponse.cs`）：

```
Schedules/m1s.json              副本轴（schema 3，无 burstWindows）
Schedules/responses/m1s.json    应对轴（窗口 + 歌轴 + 窗头槽位 + 绝峰门槛 + 两个容差）
```

加载方（`FightScheduleFile.Load`、`EncounterTimelineLoader.Load`、训练器的 `LandscapeSource.FromFile`）
把两份读出来合**一份内存快照**：应对轴里的窗口经 `TimelineResponseWindows.Bind` 贴回
`TimelineSchedule`，指纹是 `BardResponseHash.Of(schedule)`（只算副本轴）。指纹对不上整份拒——
按错的窗开爆发比不爆发更糟；没有应对轴也能跑，只是不认爆发时段。

应对轴本体也留在快照上（`TimelineSchedule.Response`）：宿主读文件、ACR 包不读文件，包靠这份快照
把歌轴/窗头/绝峰门槛翻成 `SchedulePlan`、把两个容差翻成 `BardPolicyParameters`（`BardResponseMapper`）。
包侧再验一次指纹时用 `schedule.WithBurstWindows([])` 还原贴窗之前的副本轴；对不上就保持出厂排班并告警一次
（`BardAiRotationEntry.ApplyResponse`）。

**`Schedules/responses/` 的六份是随树走的「出厂排班迁移拷贝」，不是生产调参结果。** 它们由同一次
`migrated-from-schedule-schema-2` 迁移生成，载荷必须逐项等于 `SchedulePlan.Default` + `BardPolicyParameters.Default`；
其中 `m2s.json` 由 `ResponsePlanSourceTests.AShippedAxisResolvesItsResponsePlan` 与
`ScheduleFingerprint.ProductionDefault` 钉死。**出厂默认一改，六份必须整批同批同步**（不许只改其中一份）——
否则剩下几份只是"看起来还在、其实描述的是旧默认"的陈旧拷贝，而应对轴一旦命中就会真的换排班
（`ScenarioRunner` 的优先级是「显式 plan → 命中应对轴 → 出厂」）。`scheduleHash` 是**副本轴**的哈希，
与六份之间的载荷差异无关，所以同步载荷时六个 hash 一个都不用动。


### `targets[]`

| 字段 | 类型 | 约束 |
|---|---|---|
| `id` | string | 必填，人读/日志用 |
| `dataId` | uint | 必填且 >0；绑定 live actor 的稳定键 |
| `bnpcNameId` | uint? | 可选，辅助绑定 |
| `name` | string? | 可选，仅人读 |
| `role` | string | `focus`（需要续 DoT，最多 2 个）或 `aoe`（只做 AoE，不单独上 DoT） |
| `spawnMs` | long | 必填，≥0 |
| `despawnMs` | long? | 可选；null = 打到战斗结束 |
| `targetable` | `[[startMs,endMs], ...]` | 可选；空 = 整个存活期可选中；升序不重叠 |

可选中判定：`effectiveTargetable(t) = 全局没有 untargetable && spawn<=t<despawn && t ∈ targetable`
（`targetable` 为空时后一项恒真）。`action-locked` 只锁玩家动作，不改变目标的可选中；
全局 `invulnerable` 独立生效。目标存活期与预计死亡时间用于 DoT 估值；`despawnMs` 是时间轴的预计值，
策略侧再用 HP/伤害速率外推取较早者。

### `phases[]`

定义阶段图（`FightPhaseGraph`），按触发事件动态激活阶段并展开脚本窗口（`FightPhaseScript`）。

| 字段 | 类型 | 约束 |
|---|---|---|
| `name` | string | 必填，阶段名 |
| `trigger` | object | 必填；`kind` 区分触发类型，且**只允许出现该类型用到的单一参数键** |
| `scripts[]` | object[] | 必填；伴随该阶段展开的窗口脚本列表 |

`trigger` 的五种形式：
- `{ "kind": "time", "atMs": long }`：时间到达（`atMs ≥ 0`）
- `{ "kind": "hp-below", "hpPercent": float }`：目标血量低于指定百分比（`0 < hpPercent ≤ 100`）
- `{ "kind": "ability-cast", "actionId": uint }`：施放指定技能（`actionId > 0`）
- `{ "kind": "actor-spawn", "nameId": uint }`：生成特定实体（`nameId > 0`）
- `{ "kind": "voice-line", "text": string }`：出现台词（非空文本）

`scripts[]` 每项字段：
- `offsetMs`（long，必填）：相对于阶段触发时刻的起算偏移
- `durationMs`（long，必填）：窗口持续时长（`> 0`）
- `window`（string，必填）：`untargetable|invulnerable|action-locked|player-dead` 的 `+` 组合
- `targetId`（string?，可选）：绑定的特定目标 id；缺省为全局窗口

> **说明**：当前 shipped 轴（`m1s`/`m2s`/`lindwurm`）未启用 `phases`，缺省或空数组解析为 `null`；该字段用于动态阶段图测试与未来复杂机制展开。

## 世界侧消费（P0b）

`SimulatedCombatWorld.SetSchedule` 把 `Timeline` 的 `Targets` / `DotBlacklist` / `Segments` 一起装进世界：

- **目标生命周期**按 `Advance` 落地，不靠 setup 调 `SetEntities`：`spawnMs` 出现，`despawnMs` 消失；
  可选中由 `targetable` 区间与全局 `untargetable` 共同决定。目标消失会移除其全部状态并清空当前目标。
- **绑定**优先按 `dataId` 找场景已铺的敌对实体（位置/名字/血量沿用），找不到才新建；
  `WorldTimelineTarget` 只读投影，不是第二份状态。运行期 object id 从 `0x40000000` 起。
- **每目标 DoT** 本来就在 `_statuses` 里按 `(targetObjectId, statusId)` 存；DoT 快照同在
  `StatusRuntime`。切走旧目标不会移除它的状态，所以旧 DoT 继续跳；目标消失时这些状态才一起删除。
- **DoT 黑名单**按 live 实体的 `dataId` 在 `TryUseAction` 改状态之前拒绝（`TargetResolutionFailed`），
  不是先扣复唱再静默跳过。自身 buff 与纯 debuff 不受影响。
- 同一时刻最多 2 个**可选中** `focus`；`TimelineScheduleReader` 与世界的 `SetSchedule` 各校验一次
  （后者兜住代码直接构造的 `TimelineSchedule`）。两个 focus 对称，世界不建主/副切换规则。
- 目标消失与玩家死亡是两条独立路径：`PlayerDead` 只清玩家状态/量谱、不动目标；目标消失只清该目标
  的状态、不动玩家。时间轴的 `Invulnerable` 仍然只是“伤害不成立”，不改可选中。

## ACR 消费（P1/P2）

`CombatRoutineService` 在每帧解析/拒绝/换轴后，把 `_activeTimeline.Schedule` 写进 `CombatTimelineService`
（同一份不可变对象）；ACR 经 `ICombatTimeline.Current` 读到它。`BardAiRotationEntry` 在 `Create` 与两条
resolver 里检查引用变化，变了才重建 `BardTimeline`（换轴下一帧生效，不重建 rotation），没有轴时打一条日志并
保持 `Empty`。

`BardTimeline` 映射**窗口 + `FightEndMs` + 目标表 + DoT 黑名单**。`BardObservation` 把目标表的
`dataId` 绑定到帧上的 live actor，读该目标的 DoT/HP/可选中，并用 `TargetLifeEstimator` 估计剩余寿命；
DoT 黑名单是硬 mask（三条 DoT 不进候选，世界侧同样拒绝）。两个 `focus` 对称，另一个焦点的 DoT 由策略用
显式 ObjectId 维护；超过两个可攻击目标只做 AoE 命中。运行期细节见 ``acr/docs/ai-acr/README.md``。

## 校验与注册语义

- 任何格式问题当场抛 `InvalidDataException`（含 `origin`），**不返回半份文件**。
- `Parse` 只接受 schema 2；`schedule` 必填；未知字段拒绝；段/目标区间/黑名单/爆发时段越界当场拒。
- `FightSchedules.LoadDirectory(path)`：扫 `*.json`（文件名 ordinal 序），逐份 `Load` + `Register`。
- `Register` 幂等：同 id 且总长/窗口/目标/黑名单/爆发时段逐位相同 → no-op；不同内容 → 抛。
- `Resolve`：内置名 → 文件 id（小写化后查注册表）→ 抛；`TryGetFile` 只查文件注册表，内置名返回 null。
- Simulation 是纯库，不认识仓库布局；目录路径由训练器/模拟器宿主拼。

## 旧格式

`schemaVersion 1`（扁平 `lengthMs` + `segments`）与外部 timeline schema 3 都不再支持：文件为 schema 2，
解析器不保留双读/迁移分支。旧文件遇到本构建会明确报 `unsupported schemaVersion`。

## 测试

- `acr/test/AEAssist4.CombatRoutine.AcrTests/Bard/FightScheduleFileTests.cs` — 解析矩阵、注册表语义、shipped 目录一致性。
- `acr/test/AEAssist4.CombatRoutine.AcrTests/Bard/FightPhaseTests.cs` — 阶段图解析、触发器求值与动态窗口展开。
- `acr/test/AEAssist4.CombatRoutine.AcrTests/Bard/ScheduleCliTests.cs` — `--schedule=` 的 CLI 链。
- `test/AEAssist4.CombatRoutine.Tests/SimulatedCombatWorldTests.cs` — lindwurm 标定数值的世界侧钉住。
- `test/AEAssist4.CombatRoutine.Tests/SimulatedCombatWorldTimelineTests.cs` — 目标出现/消失、逐目标可选中、两个 focus 各带 DoT、DoT 黑名单、`dataId` 绑定。
