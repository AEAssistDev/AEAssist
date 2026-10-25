> 归档（非现行）：保留决策与读数出处，不作为当前依据。

# 2026-10-24 时间轴、双目标与死亡恢复规划

状态：**待评审**（2026-10-24 修订：数据源改为 FFLogs v2；攻击目标上限 2；新增死亡/复活恢复；验收回到多 boss top-20）。

## 0. 目标与边界

**北极星**：在多个 boss 的模拟战斗里，让 `AEAssist.ACR.BardAI` 的总伤害达到/超过 FFLogs 前 20 名诗人。判定按 [objective-v2](../../contracts/objective-v2.md)：`TotalPotency` 对 top-20 均值；重放提交率 ≥ 90% 才读比值；`aDPS × 时长` 只做保真度旁证。

边界（2026-10-24 16:21 用户口径）：

- 数据只从 **FFLogs v2（OAuth GraphQL）** 取。v2 没有的事实 = 没有：不建模、不猜、不用 v1 兜底；v1 的下载/导入/草稿链在 P0 删除（只留历史产物）。
- 同一时刻最多 **2 个**可攻击目标；两个目标是对称的，都只做一件事：给另一方续 DoT；>2 时以 1 个主目标 + AoE 技能处理，第 3 个起不单独上 DoT。
- 死亡后**自身 buff/歌/量谱全部消失，目标身上的 DoT 保留，技能复唱照常计时**；按死前爆发相位（刚开/未开/已过）恢复。不假设 ACR 在开打后才被选中。
- **目标预计死亡时间**：策略要估计目标还剩多久死；快死的目标上 DoT 可能亏，DoT 估值按剩余可跳数。
- **DoT 黑名单**：时间轴声明无法被施加 DoT 的单位的 `data_id`；黑名单目标不进入 DoT 候选，也不刷新。
- **删除优先**：能删的旧格式/旧开关/旧分支先删，不保留兼容层；每个工作包先列删除清单，再列新增。
- 队友固定抽象、移动不建模、阻止输出的机制统一成窗口，这三条不变。
- 时间轴必须覆盖四类事实：① 目标能不能打；② 该给哪些目标续 DoT、它还能活多久；③ 哪些时段该开/该关爆发；④ 战斗何时结束。

## 1. 现状

- `BardTimeline` 只有窗口 + `FightEndMs`；没有目标 id、角色、存活期、爆发开关时段（`Ai/BardTimeline.cs:15`）。
- `BardWindowPlanner` 用时间轴避不可选中窗；`BardSequenceSearch` / `BardRollout` 不接收时间轴（`Ai/BardWindowPlanner.cs:108`，`Ai/BardSequenceSearch.cs:196`）。
- 生产 `BardPolicy.Timeline` 是 `Empty`；唯一赋值点在训练器 `BardEpisodeRunner.cs:281`。
- `BardState` 没有目标字段；`BardObservation` 只读当前目标的 DoT（`Ai/BardState.cs:21`，`Ai/BardObservation.cs:190`）；`BardRollout` 只有一对 DoT 计时（`Ai/BardRollout.cs:183`）。
- 动作/搜索没有目标维度：`BardSequenceDecision` 只有 `BardAction`；`BardPolicy` 固定 `ActionTarget.CurrentTarget`（`Ai/BardPolicy.cs:616`）。
- 死亡：`FightWindow.PlayerDead` 只清玩家 buff/歌/量谱、不动复唱（复唱照常计时），目标身上的 DoT 保留（`test/AEAssist4.Simulation/FightSchedule.cs:36`，`SimulatedCombatWorld.Schedule.cs:110`）；`BardPolicy` 没有死亡/复活边，复活后按普通循环重启（没有“刚开爆发/未开/已过”的恢复策略）。
- 目标侧没有“预计死亡时间”估计，也没有 DoT 黑名单；时间轴没有 `data_id` 黑名单，策略会把不可上 DoT 的单位当普通目标。
- 双目标没有专门路径：`BardObservation` 只读当前目标 DoT，另一个目标身上的 DoT 不可见，所以“给另一方续 DoT”现在做不到。
- 数据：`Fflogs/` 已有 v2 fetch/probe；`Dataset/` 的导入与 boss 轴草稿仍走 v1，schedule/import/eval 没有 v2 主链。
- 主搜索 8 槽 / 20 秒；开窗 30 秒；`SecondOgcd` 没有执行通道；跨帧承诺没有计划缓冲（`Ai/BardSequenceSearch.cs:80-89`，`Ai/BardPolicy.cs:787`）。
- `burstCoverage` / `dotRefreshSlots` 还没有实现；现有结构读数是 `rsGcd` / `rsOgcd` / `songOnBurst` / `songCycleMs`。

## 2. 目标形态

```text
L0 时间轴/目标模型（v2 标定）
  目标事件（spawn/despawn/可选中区间/角色 focus|aoe）
  目标预计死亡时间
  DoT 黑名单（不可施加 DoT 的 data_id）
  不可选中 / 锁行动 / 免疫 / 死亡窗口
  爆发允许/禁止时段
  FightEndMs
        ↓
L1 全战斗/2–3 周期调度器（2.5s 网格）
  爆发窗起点、歌轴、目标续 DoT 计划、资源预算
        ↓
L2 中视界序列规划（1–2 周期）
  准确 forward model；两个 focus 目标的 DoT；目标寿命；oGCD 分支
        ↓
L2.5 死亡/复活恢复
  死前爆发相位分类；复活后的歌/DoT/爆发/资源恢复
        ↓
L3 学习件（只在窄区间）
  终端价值 V、近平手裁决、模型常数
        ↓
L4 执行
  计划缓冲/承诺/续期；SecondOgcd 消费；偏差重规划
```

原则：

1. 时间轴已知的部分用算（DP/搜索），不要用 388 维权重去拟合；数据只认 v2。
2. 两个 focus 目标是对称的，都只是给另一方续 DoT；>2 走主目标 + AoE；快死目标与 DoT 黑名单目标不刷。
3. 先有准确 forward model 和执行承诺，再谈“留”和“最优”。
4. 学习只补视界外价值、近平手、模型常数；不恢复完整策略 ES。
5. 死亡恢复是状态机，不是重跑固定起手；恢复策略要按死前相位分支；自身 buff 全没、目标 DoT 还在、复唱照常走。
6. top-20 是唯一北极星；结构读数只是诊断，不单独当验收。
7. 删除优先：能删的旧格式/旧开关/旧分支先删，不保留兼容层。

## 2.1 统一时间轴文档（schema 2）

`FightSchedule` 是**数据**（什么时候不能打、目标活多久），Core 的外部 timeline 是**触发器树**（等条件 → 交动作/改设置）。一个文档、两个 section：

```jsonc
{
  "schemaVersion": 2,
  "acrId": "ai.bard",
  "id": "example-two-target",
  "title": "two-target example",
  "schedule": {
    "lengthMs": 390000,
    "segments": [
      { "startMs": 209900, "endMs": 221500, "window": "untargetable" },
      { "startMs": 330000, "endMs": 332000, "window": "player-dead" }
    ],
    "dotBlacklist": [
      { "dataId": 45678, "name": "DOT-immune add" }
    ],
    "targets": [
      {
        "id": "boss",
        "dataId": 12345,
        "role": "focus",
        "spawnMs": 0,
        "despawnMs": 390000,
        "targetable": [[0, 209900], [221500, 390000]]
      },
      {
        "id": "add-1",
        "dataId": 23456,
        "role": "focus",
        "spawnMs": 120000,
        "despawnMs": 145000,
        "targetable": [[120000, 145000]]
      },
      {
        "id": "add-2",
        "dataId": 34567,
        "role": "aoe",
        "spawnMs": 120000,
        "despawnMs": 145000,
        "targetable": [[120000, 145000]]
      }
    ],
    "burstWindows": [
      { "startMs": 300000, "endMs": 320000, "mode": "forbidden" }
    ]
  },
  "root": { "kind": "sequence", "children": [] },
  "evidence": [],
  "unresolved": []
}
```

- **版本从 2 开始**：旧 `fight-schedule` schema 1 与外部 timeline schema 3 都删，旧文件全部改写；不做双读、不做迁移分支。用 2 是为了让旧文件明确报 `unsupported schemaVersion`，而不是字段缺失。
- **`schedule` 与 `root` 至少一个**：AI 评估/生产要求 `schedule` 存在；纯触发器文档可以只有 `root`，此时 `ICombatTimeline.Current` 为 null。
- **`schedule` 是唯一环境数据源**：`FightSchedule`（模拟世界）、`BardTimeline`（策略）都从它构建；`root` 只服务宿主触发器动作，不能再定义一套窗口。
- **目标角色**：`focus` = 需要保持 DoT 的目标（同一时刻最多 2 个），两个 focus 对称，不区分主/副；`aoe` = 只做 AoE 计数与命中，不单独上 DoT。超过 2 个可攻击目标时，多出来的必须是 `aoe`，否则解析拒绝。
- **目标绑定**：`dataId`/`bnpcNameId` 是稳定键，`name` 只做人读；绑定规则 = spawn 后首个匹配的 live actor，同名按 spawn 顺序。绑定失败写 `unresolved`，策略退回“只有当前目标”的反应式路径，不猜。
- **目标存活期来自 v2**：v2 的主证据是 damage/cast（deaths 用于死亡窗口）；如果 v2 拿不到直接的 spawn/despawn 事件，就用 actor 的首个/最后一个 damage/cast 事件给出观测边界，拿不到就写 `unresolved`，不编造精确值。`despawnMs` 是预计死亡时刻；策略侧再用 HP/伤害速率做动态估计，取更早的那个，不知道就不做短命折扣。
- **目标预计死亡时间**：`BardState` 为每个 focus 目标带 `EstimatedRemainingLifeMs`（`despawnMs - now` 与 HP/伤害速率外推取较早者；都没有 = null）。DoT 估值用 `min(45s, EstimatedRemainingLifeMs)` 作为可跳窗口；快死目标不刷/不上。
- **DoT 黑名单**：`schedule.dotBlacklist[].dataId` 是时间轴声明的“无法被施加 DoT”的单位；策略对黑名单目标不生成 `CausticBite` / `Stormbite` / `IronJaws` 候选，也不刷新。黑名单只认时间轴的 `data_id`，不猜。
- **`PlayerDead` 保留**：它和 `action-locked` 不是一件事——死亡要清玩家状态、歌与量谱，**目标身上的 DoT 保留**，**复唱照常计时**；映射成 action-locked 会丢掉这层语义。
- **可选中优先级**：`effectiveTargetable(t) = 全局没有 untargetable && 不在 action-locked && spawn<=t<despawn && t ∈ targetable`；全局 `invulnerable` 独立生效。不要在两处各写一套“能不能打”。
- **爆发时段**：`allowed` = 整个 `[t, t+20s)` 必须落在 allowed 内才允许开窗；`forbidden` = 与窗重叠即禁止；两者重叠时 forbidden 优先；短于 20 秒的 allowed 窗不产生候选。这是硬约束，不参与打分。
- **校验**：spawn<despawn；targetable 在存活期内且不重叠；同一时刻最多 2 个 `focus`（`aoe` 可多个）；`dotBlacklist.dataId` 唯一且 >0；length 覆盖所有事件；`despawnMs=null` 表示打到战斗结束；`evidence` 至少一条、`unresolved` 必填可空；未知字段拒绝；`acrId` 对 Simulation 轴可选。
- **共享 DTO**：`TimelineSchedule` 放 Contracts（纯值）；Core 的外部 timeline 加载器产出它，Simulation 的 `FightSchedule` 从它构建，ACR 通过宿主服务 `ICombatTimeline` 拿到同一份；`BardTimeline` 只做查询包装，不复制字段。

## 2.2 oGCD 执行通道

先澄清：**不是游戏/调度器插不了第二发**。

- 宿主窗口：常规决策 0–2 发（`MaxWeaves=2`、`AllowTripleWeave=false`）；plan 步骤按 `min(WeavesThatFit, 3)` 最多 3 发。每帧只提交一次动作，所以多发 oGCD 是跨帧完成的。
- 当前 ACR：`BardSequenceSearch` 一个 GCD 槽计划最多 2 发（`OgcdPerSlot=2`），返回 `FirstOgcd` / `SecondOgcd`；但 `BardPolicy.SelectBySequenceSearch` 只把 `FirstOgcd` 交给 oGCD lane，`SecondOgcd` 没有消费者，下一帧重新搜索。第二发**可能**被下一帧重新选中并打出去，但那是重新决策，不是承诺。
- **先测量再实现**：加一个只读诊断，统计“计划了 `SecondOgcd` 的槽里，下一帧是否重新选中并真正提交”。如果比例已经很高，P4 的收益接近 0，直接关闭这一支；如果确实有稳定丢失，再做“按 GCD 周期存活的 oGCD 队列/承诺”。
- 队列语义：第一发提交后，把这一槽剩余的计划（动作、目标、过期时刻）存下来；下一帧若还在同一 GCD 周期、目标/资源仍有效、窗口还有容量，就按队列提交第二发；否则丢弃并重规划。搜索侧 `OgcdPerSlot` 扩到 3 必须用 `ExecutionWindow.AllowedWeaves >= 3` 门控，不能假设每槽都能插三发。
- 不做跨窗“留”（model-first §15/§16 的 D/E 已证伪：缺口在供给，不在留的时机）；P4 只做同周期第二发。

## 2.3 死亡与复活恢复

死亡不是“少打几秒”这么简单：**自身 buff / 歌 / 量谱全部消失；目标身上的 DoT 保留；技能复唱照常计时**。死前可能刚交完爆发、可能还没开、可能爆发已经过去。恢复策略要按相位分支：

| 死前相位 | 判据（死前最后一帧） | 复活后的第一优先 |
|---|---|---|
| `BurstJustOpened` | 猛者/战斗之声/光明神任一刚开（≤ 5 秒）或刚交完爆发开关 | 不重开；先补歌，目标 DoT 掉了才补，按复唱等下一窗；资源留给下一窗 |
| `BurstNotYet` | 爆发开关已就绪/即将就绪，但还没交 | 若窗口仍在且目标可打，下一 GCD 开窗；窗口已过则等下一窗 |
| `BurstPassed` | 三件爆发都已结束，复唱还远 | 正常循环；歌/DoT 优先，不抢开下一窗 |

- **检测**：生产读帧上的 `IsDead` 边沿（不能只靠时间轴，死亡是反应式事实）；模拟器用 `PlayerDead` 窗口。`BardPolicy` 记录 `_wasDead`、`_deathAtMs`、`_resurrectedAtMs`、`_burstPhaseAtDeath`、`_windowAtDeath`。
- **清理**：死亡时清空 oGCD 队列/计划缓冲/承诺；不要让死前计划在复活后继续执行。
- **复活后**：先确认目标 DoT 是否还在（目标身上的 DoT 不随玩家死亡消失，模拟器只清玩家状态；**不要无条件重上**）；歌按 `SongPlan` 重新起；资源（灵魂之声/诗心/尾声）从 0 重建，绝峰箭不在 0 灵魂之声时打；爆发按上表处理。技能的复唱没有暂停，也没有重置，复活后按正常剩余时间继续。
- **评估**：死亡时刻 0/30/60/100/120/130/180/300 秒 × 死前相位 × 1/2 目标 × 每个 boss；指标 = 复活后 30 秒的 `PostResurrectionPotency` / `PostResurrectionGcds`、恢复所需 GCD 数、下一窗 `burstCoverage`、相对无死亡基线的 DPS 损失。
- **探索**：先出“三种相位 × 恢复动作序列”的诊断报告，再定策略；不把恢复写成固定起手重放。

## 3. 工作包

### P0a：契约、格式与 v2 数据管线

- Contracts 新增纯值 `TimelineSchedule`（`LengthMs` / `Segments` / `DotBlacklist` / `Targets` / `BurstWindows`）与 `TimelineTarget` / `TimelineBurstWindow`；`TimelineTarget` 带 `dataId`/`bnpcNameId`/`role`/`spawnMs`/`despawnMs`/`targetable`，`DotBlacklist` 是 `{ dataId, name? }` 列表；不引用 Core/Simulation。
- 统一文档 schema **2**：`schedule` 与 `root` 至少一个；`PlayerDead` 保留；同一时刻最多 2 个 `focus`；校验规则见 §2.1。
- **先做删除提交**：旧 `FightSchedule` schema 1 解析器、旧外部 timeline schema 3 解析器、旧 v1 FFLogs 下载/导入/草稿代码、重复的 `BardTimeline` 字段与旧文件，先删再加新格式；不保留双读。
- shipped `lindwurm`/`m1s`/`m2s` 与测试夹具全部改写成 schema 2；不保留旧格式文件。
- v2 数据管线：`fflogs-v2-import` / `fflogs-v2-schedule` / 评估从 v1 迁到 v2（`Fflogs/` 的 GraphQL 通道）；v2 事件用 damage/cast/deaths；v1 的 schedule 草稿、`fflogs-schedule`、`aligned-downtime` 输入全部删除；v2 schedule 草稿只吃单份缓存数据集，top-20 共识与 target DataId 记为 unresolved。
- `FightSchedule` / `FightScheduleFile` 改为从 `TimelineSchedule` 构建；没有目标事件时退化为“单目标 + 全局窗口”。
- 验收：schema 2 round-trip；旧解析器与旧文件在代码/测试里 0 引用；`PlayerDead`、`focus` 上限、`dotBlacklist`、targetable 优先级、未知字段、重叠/边界都有单测；v2 草稿缺证据时写 `unresolved` 而不是猜。

### P0b：模拟世界的目标生命周期

- `FightSchedule` / `SimulatedCombatWorld` 支持 per-target spawn/despawn/targetable；运行时（`AdvanceSchedule`）落地，不是只在 setup 调 `SetEntities`。
- 当前目标、目标表、每目标 DoT（`Caustic`/`Storm` + 快照倍率）进世界；ACR 的 `BardRollout` 在 P2 改成按目标表。
- 最多 2 个 `focus` 目标；两个 focus 对称，不需要主/副切换规则；>2 时第 3 个起只参与 AoE 命中，不单独上 DoT。
- 目标存活期/预计死亡用 `despawnMs` 与世界声明的 HP；DoT 黑名单同时进世界与策略：世界对该单位的 DoT 状态施加以“不可施加”失败，策略按同一份 `data_id` 提前不选。
- 验收：目标 spawn/despawn 边沿；despawn 后 DoT 不再跳；切走旧目标 DoT 继续跳；2 个 focus 的 DoT 都可见；目标不可选中与玩家死亡窗口不串味。

### P0c：验收指标

- 新增 `burstCoverage`（猛者窗与不可选中/无敌窗的重叠比例）与 `dotRefreshSlots`（窗内第几发刷新），定义、实现、单测。
- 新增 DoT 质量读数：`dotOnBlacklistedCount`（必须 0）、`dotWastedOnShortLived`（按预计剩余寿命算的浪费跳数/发数）、`targetLifeEstimateErrorMs`（模拟里对 `despawnMs` 的误差）。
- 新增死亡恢复读数：`PostResurrectionPotency` / `PostResurrectionGcds` / 恢复所需 GCD / 下一窗 `burstCoverage`。
- 新增逐 boss 的 top-20 对照报告：`TotalPotency` 比值、提交率、结构读数；`Selection` 保持冻结，只做回归。

### P1：生产接线

- Contracts 新增 `ICombatTimeline`（`TimelineSchedule? Current`）；Core 实现并用 `[Service(typeof(ICombatTimeline))]` 注册（源生成器支持接口注册）；返回不可变快照。
- `BardAiRotationEntry.Create` 通过 `ICombatRoutineHostAbilities.Services.Get<ICombatTimeline>()` 取 schedule，构造 `BardTimeline` 赋给 `policy.Timeline`；没有数据时保持 `Empty`，但必须记录一次可见诊断（日志/调试面板），不能静默。
- 时间轴 epoch：时间轴 t=0 = 战斗开始；优先 `Encounter.CombatElapsedMs`，没有就用“进战斗”边沿。**不能拿 `BardState.ElapsedMs` 直接对表**：它目前从倒计时开始起算，会把整段倒计时算进窗口；策略侧新增 `TimelineElapsedMs`（或统一用 `CombatElapsedMs`），`BardTerminalValue` 的剩余秒也读同一个钟。死亡/复活不重置 epoch。
- 时间轴加载/换轴：`Current` 是加载后的不可变快照；战斗中换轴要定义“重建 rotation”还是“下帧生效”，不能只读一次就悄悄过期。
- 验收：装配测试能注入并读到 `FightEndMs`/窗口/目标；缺省时无时间轴路径逐位不变；生产注册能解析到非 null；接线后逐 boss 读数有 A/B。

### P2：目标生命周期、DoT 与双目标

- `BardState` 补目标 id、角色（`focus`/`aoe`）、`EstimatedRemainingLifeMs`、可选中剩余时间；用 `init` 属性 + 默认值，避免破坏现有位置参数构造。
- 目标维度动作：`BardSequenceDecision` 带目标；候选 `(BardAction, TargetRef)`；per-target `Ready`/range；默认路径仍走 current target。
- off-target DoT：每目标剩余 + 快照倍率；两个 `focus` 目标对称，**续 DoT 就是给另一个目标打 `CausticBite` / `Stormbite` / `IronJaws`**，不需要额外的“切换”动作或切换代价模型。
- DoT 定价：`BardDotValuation` 的 15 跳视界改成 `min(15, 目标剩余跳数)`；`TicksLeft`（ceil）与 `TicksLeftForDamage`（floor）的相位差要明确；刷新/重新铺两条账分开。
- 目标寿命：`EstimatedRemainingLifeMs` 取 `despawnMs - now` 与 HP/伤害速率外推的较早者；没有就 null。DoT 的期望跳数按它剪；快死目标不刷/不上。
- 新增 `TargetLifeEstimator`（纯函数）：输入 `despawnMs`、目标 HP%/最大 HP、最近 N 秒 HP 损失；输出 `EstimatedRemainingLifeMs` + confidence；数据不足返回 null，不猜。
- DoT 盈亏线：以 220 填充为机会成本，比较 `DoT 直伤 + min(15, 剩余跳数) × 单跳威力 × 当前/快照倍率` 与同 GCD 数的填充；低于盈亏线不施放/不刷新。先出 5/10/15/20/45 秒的定价表，再定常数。
- DoT 黑名单：从 `TimelineSchedule.DotBlacklist` 建 `dataId` 集合；命中目标的 `CausticBite` / `Stormbite` / `IronJaws` 直接不进候选（不是只靠估值压低），世界侧也拒绝施加。
- 双目标：两个 `focus` 各两条 DoT；>2 时只对一个 `focus` 上 DoT + AoE；候选必须查射程，不能对射程外目标做计划。
- 验收：10s/20s/45s 三档的 DoT 决策有定价表支撑；两个 focus 的 DoT 都能保持；快死目标不刷；黑名单目标 0 次 DoT；切走旧目标 DoT 继续跳；`dotRefreshSlots` 峰值仍在窗内第 6–7 发。

### P2.5：死亡与复活恢复

- 检测 `IsDead`/复活边沿；记录死前爆发相位、窗口、歌、DoT、资源。
- 清理跨帧承诺/计划队列；复活后按 §2.3 的三相位策略恢复歌/DoT/爆发/资源。
- 验收（2026-10-24 用户修订）：**不追求极限读数，只要求能正常工作、复活后 120 秒内回到正常循环**；三种相位 × 8 个死亡时刻 × 1/2 目标 × 每个 boss 的矩阵仍要出，但 `PostResurrectionPotency`/`RecoveryGcds` 只作诊断，不再设 30 秒 85% / ≤6 GCD 的门。主门 = 恢复在 120 秒预算内完成、结束时爆发门已释放、不出现复活后重开已交过的爆发、死亡/复活边沿各 1 次。门可按 boss 调，但不能只报均值。

### P3：时间轴感知的全周期规划

- 新增 `BardSchedulePlanner`：2.5 秒网格，状态 = 时间、最多 2 个 `focus` 目标、每目标预计剩余寿命/DoT（剩余+快照）、DoT 黑名单、歌、buff、资源、充能/复唱、proc；动作 = GCD（含目标）、每槽最多两发 oGCD、歌、爆发开关。
- 先做 **50 秒（20 槽）** 的新状态中间实验；有增益再做 2–3 个爆发周期的滚动规划，全战斗 DP 最后再试。
- 复用 `BardRollout`/`BardDamageModel`，不要另写第二套 forward model；加一致性测试。
- 评估 = `D + L + V`；15 维 V 没有目标特征，多目标场景禁用或先重训。
- 性能：写明 planner 何时跑（加载/窗边界/每帧）、缓存、分配、p99；进 benchmark 门。
- 验收：m2s `burstCoverage = 0`（P1 接线后应达成，P3 只做回归）；双目标/短命目标/黑名单决策正确；`Selection` 不劣于基线 −0.3%；至少一轴相对基线 ≥ +0.5%；无时间轴 `--ai-run` 逐位不变；50 秒中间实验无增益就停。

### P4：执行与承诺

- 先测 `SecondOgcd` 丢失率；只有确认稳定丢失，才做同 GCD 周期的队列/承诺。
- 搜索侧 `OgcdPerSlot` 2 → 3 必须用 `AllowedWeaves >= 3` 门控；默认 `MaxWeaves=2`、`AllowTripleWeave=false` 时行为不变。
- 不做跨窗“留”（D/E 负结果）；`--ai-run` 与默认 `Selection` 不退；重复 seed 逐位一致。
- 若丢失率低于阈值：删除整支（含 `OgcdHold.Auto`、相关开关与读数），不保留 A/B 臂。
- 验收：给出丢失率诊断；若做队列，第二发实际提交率提升且 `Selection` 不退；不设 +3 pp 目标。

### P5：验收、文档与发布

- 多 boss 的 top-20 对照：`lindwurm` / `m1s` / `m2s` + 至少一个真实双目标 boss（v2 标定；v2 数据不可得时用合成双目标轴并标 `synthetic`）；每个 boss 单独报 `TotalPotency` 比值、提交率、结构读数；不允许只报一轴。
- 场景矩阵：死亡、两个 focus 互相续 DoT、短命目标、DoT 黑名单、爆发禁止段、长 downtime 都进评估。
- 文档：`docs/ai-acr.md`、`src/AEAssist.ACR.BardAI/AGENTS.md`、训练器 `AGENTS.md`、`docs/combat-routine-timeline-format.md`、`docs/contracts/fight-schedule.md`、`test/AEAssist4.Simulation/AGENTS.md`、`src/AEAssist4.CombatRoutine.Contracts/AGENTS.md`、`ContractsSurface.txt`、`openspec/specs/combat-routine-trigger-timeline`、`combat-routine-encounter-timeline`、release baseline。
- 真机日志审计：解析 `Output/Release/AEAssist4/Log/Log-*.log` 的 `WORLD use` / `WORLD blocked` / `ACR heartbeat`，至少报 GCD/oGCD 次数、GCD 空档、歌覆盖与切歌间隙、DoT 断档、`timeline=`、死亡边沿；木桩 7 分钟基线见 `artifacts/reports/real-machine/2026-10-24-dummy.md`。
- 真机装配检查：宿主 `Contracts.dll` 必须与 ACR 包同一次构建。错配时 `PrepareFailed` + `TypeLoadException` 是“宿主旧”，不是 ACR 缺陷；发布说明写清“先替换宿主再重载 ACR”。
- 真机时间轴冒烟：把一份带 `schedule` 的 timeline 放进插件配置目录 `Timelines/{territoryId}/`，在真实副本里确认 `ACR heartbeat` 的 `timeline=` 非空、`candidates` 随目标出现；木桩日志不能代替。
- 每次改动同时更新；过时的 v1 开关/读数/历史计划从现行文档删除，不保留“以前”。

## 4. 不做什么

- 不恢复 388 维完整策略 ES；不把 LCS 当门；不做单格 `D−HoldGain`；不再手工扫交互权重。
- 不读真实队友 buff；不模拟移动；不做低等级替换链；不做完整 AoE 循环（>2 目标只做“主目标 + AoE”）。
- 不建 `primary`/`secondary` 的特殊切换规则或切换代价模型：两个 `focus` 只是互续 DoT。
- 不对第 3 个目标单独上 DoT；不对 DoT 黑名单目标尝试 DoT；不猜黑名单或目标存活期。
- 不在没有时间轴的 profile 上声称“时间轴感知”；不用 v1 数据兜底。

**删除清单（P0a 先删，P4/P5 条件删）**：

- v1 FFLogs 下载/导入/草稿链；旧 `fight-schedule` schema 1 与外部 timeline schema 3 解析器/文件。
- 重复的 `BardTimeline` 目标字段（统一到 `TimelineSchedule` 的查询包装）。
- 已证伪且无人使用的 A/B 臂（如 `OgcdHold.Auto`）；P4 测量无丢失时整支删除，不留 Auto。
- 已结论的历史计划与过时读数（结论保留在 `docs/ai-acr.md`；`docs/plans/` 只留当前计划）。

## 5. 预算与顺序

| 包 | 内容 | 墙钟 |
|---|---|---|
| P0a | 删除旧链 + 契约/格式/v2 数据管线（含 DoT 黑名单） | 1–2 天 |
| P0b | 模拟世界目标生命周期 | 1–2 天 |
| P0c | 指标（含 DoT 质量/寿命误差） | 0.5–1 天 |
| P1 | 生产接线 + 无时间轴 profile | 0.5–1 天 |
| P2 | 目标寿命/DoT 定价 + 两个 focus 续 DoT | 2–3 天 |
| P2.5 | 死亡/复活恢复 | 1–2 天 |
| P3 | 50 秒中间实验 → 2–3 周期规划 | 2–3 天 |
| P4 | 执行/承诺（先测量） | 0.5–2 天 |
| P5 | top-20 多 boss 验收 + 文档 | 1–2 天 |

先 P0a/P0b/P0c + P1/P2；P2.5 与 P3 可以并行准备，但 P3 的读数要等 P2 的目标模型；P4 只有测量确认丢失才做。P3 的 50 秒中间实验不明显就停，不在错误的 forward model 上做更深的搜索。

## 6. 验收口径（top-20）

- **主门**：每个 boss 的 `TotalPotency` ≥ FFLogs top-20 均值；提交率 ≥ 90% 才读；未达就出逐 boss 的 gap 分解（GCD 数 / DoT 覆盖率 / 歌轴 / 爆发对齐 / 死亡恢复）。
- **回归门**：`Selection` 不低于当前基线 −0.3%；无时间轴 profile 逐位不变；`--ai-run` 六阶段 + 倒计时全过。
- **结构门**：`rsGcd`/`rsOgcd` 与 top-20 的差 ≤ 3 pp；`burstCoverage = 0`；`songOnBurst` ≥ top-20 − 5 pp；`songCycleMs` 差 ≤ 5 秒。
- **DoT 质量门**：黑名单目标 0 次 DoT；预计剩余 <10s 的目标 DoT 误上率 ≤ 5%；模拟里 `targetLifeEstimateErrorMs` 中位数 ≤ 2 秒；两个 `focus` 的 DoT uptime 都不低于单目标基线的对应值。
- **死亡门**：三种相位 × 死亡矩阵的恢复在 120 秒预算内完成、结束时爆发门已释放；不出现“复活后重开已交过的爆发”；30 秒 `post/baseline` 与恢复 GCD 只作诊断。
- **统计**：默认翻转用配对 seed，95% 下界 > 0；单轴 +0.5% 只作为中间信号，不作为最终结论。

## 7. 执行状态（2026-10-24）

- **已完成**：Contracts 的 `Timeline*` 纯值；schema 2 的 `TimelineScheduleReader`；`FightSchedule.Timeline`；`lindwurm`/`m1s`/`m2s` 迁到 schema 2；v1 `fflogs-import`、`fflogs-schedule`、`FflogsScheduleDraft`、`FflogsAlignedDowntime` 及其测试删除；新增 `fflogs-v2-schedule`（v2 单数据集草稿）；`ContractsSurface.txt` 重生成；`docs/contracts/fight-schedule.md` 与外部 timeline 文档改 schema 2；`openspec` encounter timeline 增补 schedule 规则。
- **P0b 已完成**：`SimulatedCombatWorld` 在 `Advance` 里落地 `Timeline.Targets` 的 spawn/despawn/targetable；按 `dataId` 绑定场景实体或新建；`WorldTimelineTarget` 只读投影；两个 focus 各带 DoT、切走旧目标继续跳、消失点之前的跳仍结算；`Timeline.DotBlacklist` 在提交路径拒绝 DoT；同一时刻 >2 个可选中 focus 在 `SetSchedule` 拒绝。
- **P1 已完成**：Contracts 新增 `ICombatTimeline`；Core 的 `CombatTimelineService` / `CombatTimelineProvider` 发布不可变 `Current`，`CombatRoutineService` 在解析/拒绝/换轴时写入；`BardAiRotationEntry` 从宿主服务构造 `BardTimeline`，缺省 `Empty` + 可见日志，两条 lane 每帧检查换轴；新增 `BardState.TimelineElapsedMs`（战斗开始起算），时间轴查询/开窗/剩余秒统一走 `BardTimeline.NowMs`，无轴时退回 `ElapsedMs`。
- **P2 已落地（核心）**：`BardState` 增 `CurrentTarget` / `FocusTargetA` / `FocusTargetB`（ObjectId、DataId、角色、spawn/despawn、HP%、可选中剩余、DoT 黑名单、预计寿命）；`BardObservation` 按时间轴 `dataId` 绑定 live actor、读每目标 DoT，`TargetLifeEstimator` 用 `despawnMs` 与 HP 损失速率取更早者；DoT 定价、`BardDamageModel` 与束搜索终止存量按 `min(15, floor(预计剩余寿命/3s))` 剪；DoT 黑名单同时进候选 mask 与 `CollectGcdCandidates`；两个焦点各跑一次短视界搜索，rollout 同时推进两边 DoT 与终止存量；另一个焦点只采纳 DoT 首格且必须高于当前目标首格，缺哪条先补哪条；当前目标缺任一条 DoT 或 8 秒内到期时优先当前目标。选中目标写进 `BardSequenceDecision.Target`，执行时用显式 ObjectId；训练器执行宿主也支持 ObjectId。两个焦点对称、无主/副、无切换代价，并检查首格射程。`BardEpisodeRunner.ToTimeline` 同步目标表/黑名单。新增 `TargetLifeEstimatorTests`、`BardTargetModelTests` 与 10/20/45 秒定价表。
- **验证**：`dotnet build AEAssist4.sln` 0 错误；`AEAssist4.CombatRoutine.Tests` 1505 通过 / 0 失败（1 个 explicit 基线测试 not run）；`AEAssist4.Analyzers.Tests` 44/44；`BardTimelineWiringTests` 7/7；`SimulatorEnvironmentTests` 的 `ICombatTimeline` 解析断言通过；`--ai-run` 六阶段 `potency=21265 / burst-off=20325 / dot-off=20955 / banned=18470 / timed=21300`，无轴路径逐位不变；`--bard-smoke`、`--combat-run --schedule=lindwurm` 退出 0。
- **接线 A/B（timeline vs `--no-timeline`，四场景平均）**：`lindwurm` 86 295.63 vs 86 085.86（+0.24%）；`m1s` 118 266.01 vs 117 802.59（+0.39%）；`m2s` 114 253.78 vs 113 816.05（+0.38%）。这三份 shipped 轴的 `targets` 仍为空，所以 A/B 只证明窗口时基/避让，不是双焦点收益；双焦点由 `ProductionSchedulerKeepsBothFocusDotsAlive` 单独验证。
- **DoT 刷新位置（E1 诊断，`lindwurm`）**：`dot-timing` 的 80 个窗里 80 个都有 1 条 DoT（parse 侧 71/80）；自然刷新 offset 均值 6.9 秒；`clip` 强制落在窗内第 7 个 GCD 槽（`fillerSlot=7`）。`move-natural` 是正收益（median +0.753%），`move-force`/`clip` 都是负收益（−0.527%/−0.860%）。
- **P2.5 已完成（按 2026-10-24 用户修订的验收口径）**：`BardState.IsDead` 从帧上的 `Player.IsDead` 读取；`BardPolicy` 记录 `DeathCount` / `ResurrectionCount` / `DeathAtMs` / `ResurrectedAtMs` / `BurstPhaseAtDeath` / `LastDeath`（`BardDeathSnapshot`），死亡边沿清空搜索缓存、开窗计划与爆发窗计数；复活后按相位恢复：`BurstJustOpened` 把三件开关压到下一个 120 秒周期，复活后 10 秒内目标身上已有的 DoT 不重上，缺 DoT 先补。歌按**死前那首歌的下一首**恢复，不跳歌：死在军神时下一首是放浪神，放浪神要等爆发窗，这期间没歌是**预期**（`RecoverySongDeferred`）。模拟世界修正了死亡量谱：`ResetGaugeToStart` 现在把诗人量谱清成零值 `BardGauge`（不是 `CreateDefault()` 的放浪神/80 灵魂之声）。单测 `DeathRecoveryPolicyTests` 11/11。
- **P2.5 矩阵（`death-recovery`，3 boss × 0/30/60/100/120/130/180/300 秒 × 1/2 目标）**：`artifacts/reports/death-recovery/report.md`，**46 格运行 / 2 格跳过 / 0 失败**；跳过的是 `lindwurm t=300s`（390 秒总长不够 300+8+120 秒预算）。恢复耗时均值 2.34 秒、最大 17.7 秒，远在 120 秒预算内；没有 `RecoveryGcds=-1`，结束时没有爆发门仍按着（`burstHeld=false`），`BurstJustOpened` 的 `reopenedBurst` 全部为 0。30 秒 `post/baseline` 只作诊断（0.727–1.62，含死在军神后等放浪神的预期低谷），不再作为门；用户 2026-10-24 明确"死亡恢复不用过于追求极限，能正常工作、120 秒内回到正常循环即可"。
- **真机日志（2026-10-24 23:04–23:16，木桩）**：连续战斗 7 分 15 秒，325 次动作（GCD 186 / oGCD 139），GCD 均值 2.33 秒、无 >4 秒空档；歌轴 120 秒（放浪神 45.7 / 贤者 45.8 / 军神 28.4 秒），切歌处 0.7–0.9 秒无歌；两条 DoT 未断；0 死亡。启动时宿主 `Contracts.dll` 比 ACR 包旧，`BardAI` 报 `PrepareFailed` / `TypeLoadException: TimelineTargetRole`，重构建宿主后 23:06:12 正常加载。175 条 `ACR heartbeat` 全部 `timeline=<none>`、`candidates=0`（木桩无 `Timelines/`）。详见 `artifacts/reports/real-machine/2026-10-24-dummy.md`。
- **P3 决策：停手（2026-10-24）**：把束搜索视野从 8 槽加到 20/24 槽（50–60 秒）的 A/B：`lindwurm` 86 295.63 → 86 250.69（depth20 width8，−0.05%）；`m1s` 119 719.13 → 119 789.30（+0.06%）；`m2s` 115 288.94 → 115 346.23（+0.05%）。**加深视野没有稳定增益**；增益来自束宽：width 8→16 为 +0.44~0.57%，8→24 为 +0.71~0.88%（depth 8）。
- **停手的正式理由**：50 秒代理实验**不能证伪** P3——现有搜索的动作集没有 GCD 目标维、有歌时禁止切歌、爆发只有外部 `t_w` 门、oGCD 每槽贪心 2 发，这些正是 P3 想改的决策变量；叶子分也只有 `Damage + DoT 终止存量(+V)`，20 秒外没有可赚项。但按最小有效实验（rollout 吃未来窗口、`t_w` 作决策、加 DoT 目标维与切歌、120 秒×48 槽、beam 12–16、配对 seed + p99）估算，2–4 天换 0~0.5%，低于当前噪声；而最大结构缺口是 oGCD 供给（`rsOgcd` 19.7% vs 解析 30.2%，10.5pp），不是视野。因此 **P3 全周期规划不做**。重开条件：出现跨 120 秒周期的取舍失误（窗边资源溢出、`burstCoverage > 0`、歌窗错位），且 P4 的 oGCD 供给已处理。
- **束宽 24 保留为 P5 候选杠杆**：默认仍是 8（无轴 `--ai-run` 逐位不变）；只有 P5 的逐 boss 读数证明搜索宽度是主要缺口时，才改默认并重写回归基线。束宽增益目前是单 seed 读数，改默认前要 `--repeats=3` 配对 seed 与 p99 门。真机日志的 0.7–0.9 秒切歌空隙是执行时序问题，加深搜索不会修。
- **top-20 回放口径（m1s）**：`fflogs-benchmark --in=artifacts/fflogs/reference-101 --axis=m1s --allow-research` 的提交率 **78.1%**（GCD 84.9% / oGCD 70.7%，dropped 1572），低于 90% 读数门槛，`ai ratio=1.312` **不可读**；`fidelity` 的分母 `aDPS` 在 reference-101 里是 0（rankings 文件里有真实 aDPS，未回填到 sequence）。P5 必须先解释/修掉这 22% 的丢失、回填 aDPS 做保真校验，否则只报结构读数，不声称超过 top-20。reference-101/102 的 schedule 证据写的是 v2 events，但回放仍未达到可读门槛；`reference/`（lindwurm）是旧 v1 缓存，不能作为最终证据。
- **P4 结论（旧，已被 2026-10-25 的 C1 取代）**：当时 `ogcd-loss` 447 个有第一发提交的周期里剩余插槽 **0/447**，据此把 `OgcdPerSlot` 2→1。那个 0/447 其实是**调度器容量算式**把"从此刻起还能插几发"和"已用插槽"混在一起造成的；C1 修复后双插恢复，`OgcdPerSlot` 回到 2，三轴 objective +1.2~1.8%、oGCD 提交数 +20%。`ogcd-loss` 仍保留为只读探针，`Recovered` 不再恒 0。
- **P5 阻塞（2026-10-24）**：m1s top-20 回放提交率 **78.1%**（6135/7855，dropped 1572），低于 90% 读数门槛；`BARD_TRAINER_TRACE_REPLAY=1` 显示跨 lane 队头死锁——GCD 队头 `RadiantEncore` 等 `RadiantFinale` 的状态 3863，而 RF 排在 oGCD lane；GCD 不出手就没有 weave 窗口，oGCD lane 挨饿，恢复时整批 stale 被一次丢掉，3863/3862 永不到来。空量谱初始化没有改善；把 `DropThresholdMs` 降到 2.5s 并一次只丢一发更差（75.5%），已回退。因此 `ai ratio=1.312` **不可读**，P5 不声称超过 top-20。下一步：修 replay 的跨 lane 窗口（或给 oGCD 通道独立节拍），并回填 `reference-101/102` 的 `aDPS`（当前字段为 0，`fidelity` 没有分母）。
- **P6 真机反馈（2026-10-24）**：
  - **歌轴**：真机 45.7 / 45.8 / 28.4 秒、切歌 0.7–0.9 秒空档；用户给出的最优是 43 / 43 / 34（贤者期望高于军神）。新增 `BardSongSchedule`，搜索在当前歌剩余到切歌提前量时切下一首（放浪神/贤者 2 秒、军神 11 秒，即 43 / 43 / 34），不唱满 45 秒。A/B：`lindwurm` 86 530.58 → 86 674.38（+0.17%）、`m1s` 119 883.87 → 119 489.71（−0.33%）、`m2s` 115 608.45 → 115 603.57（−0.004%）；`--ai-run` 逐位不变。m1s 的负值是单 seed 读数，真机效果要等重测；如仍为负，再把军神/贤者的切点按 boss 调。
  - **双插/九天（已修）**：真机 439 拍里只有 1 拍 `weave=1+0/2`；根因是 `CombatScheduler` 的容量算式把"从此刻起"和"整周期已用"混在一起，第一发之后必判 0。C1 改成 `Remaining = min(weavesThatFit, policyMax − used)`、`Allowed = used + Remaining`，`ExecutionWindowGates` 走 `CanSubmitOgcd`；`OgcdPerSlot` 回到 2。三轴：`lindwurm` 86 530.58 → 88 092.50（+1.81%）、`m1s` 119 883.87 → 121 320.82（+1.20%）、`m2s` 115 608.45 → 117 585.76（+1.71%），oGCD 提交数 124→148 / 171→199 / 169→195；`--ai-run` 基线迁移为 `21 580 / 20 260 / 21 210 / 18 390 / 22 660`。九天覆盖真机 83%，修后模拟 92.6%；碎心/侧风仍看 C4 的溢出读数。
  - **爆发直伤吃 buff**：真机直伤落在 Raging/BV/RF 窗口里的比例 25.2%，碎心只有 16%；起手第一发碎心在 21.9 秒，早于 Raging 25.1 / BV 27.5 / RF 31.6。把 3g100 的碎心挪到三件爆发之后会破坏学习臂的逐位锚点（24672 / 25213 / 22061），且 A/B 没有正收益，已回退。训练器新增 `buffDmg` / `empyreal` / `heartbreak` 三个诊断：当前 lindwurm 为 `buffDmg=27.6%`、`empyreal=85.2%`、`heartbreak=45`；九天目标 ≥95%。下一步用**模型臂专用**的 buff-first 规则，不动共享起手。
- **未完成**：P3 全周期规划按 50 秒门停手（负结果）；P4 的 0/447 已被 C1 推翻，双插已修；P5 的 v2 top-20 多 boss 验收被回放保真度阻塞，真机时间轴/死亡冒烟、文档与发布基线仍未做完。P6 的歌轴已落地；起手 G 语义、歌轴用户配置、九天/碎心溢出与 buff 覆盖验收见 `docs/plans/2026-10-25-bard-detail-tuning.md`。其余遗留：rollout 同时推进两个焦点的 DoT，但动作仍只沿一条选中的序列（两个焦点各跑一次，另一个焦点只采纳 DoT 首格），不在同一条序列里交替目标；另一个焦点的快照倍率未逐目标跟踪；`dotRefreshSlots` 只有 `lindwurm` 的 E1 读数，没有逐 boss 汇总与生产指标；`burstCoverage` 与寿命误差仍没有；三份 shipped 轴的 `targets` 为空，双焦点收益还没有真实 boss 轴；v2 schedule 草稿仍只吃单份数据集（top-20 共识未做）。
