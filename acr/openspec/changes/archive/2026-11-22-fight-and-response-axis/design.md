# 设计：副本轴 / 应对轴分离

## 1. 两份数据的边界

| 事实 | 归谁 | 依据 |
|---|---|---|
| 战斗总长、不可选中 / 免疫 / 锁行动 / 死亡段 | 副本轴 | 日志标定（damage / cast / deaths），与职业无关 |
| 目标表（刷怪、消失、可选中段、focus / aoe） | 副本轴 | 同上 |
| DoT 黑名单（单位维度） | 副本轴 | 机制决定"这个单位挂不上 DoT"，不是打法选择 |
| 阶段图（`phases`） | 副本轴 | Boss 行为 |
| **爆发窗口** | **应对轴** | 取决于队伍增益与歌轴，是打法 |
| 歌轴顺序与切歌提前量 | 应对轴 | 打法 |
| 窗头槽位（`burstHead` 的 GCD 偏移） | 应对轴 | 打法 |
| 绝峰箭 / 碎心箭暂缓门槛 | 应对轴 | 打法 |
| **DoT 相位禁刷**（"这 8 秒别刷 DoT"） | 应对轴 | 打法；注意与副本轴的**单位**黑名单不是一回事 |
| 两个容差（`songCutWeaveLeadMs` / `burstStepSkipGraceMs`） | 应对轴 | 打法 |
| 站位表（`layout`） | 模拟器专用，不进两份轴 | 只服务投影与 AoE 命中 |

判据一句话：**"换个队伍、换个打法会不会变"** —— 会变的是应对轴。

## 2. 契约

### 2.1 副本轴 schema 3

```jsonc
{
  "id": "lindwurm",
  "schemaVersion": 3,
  "schedule": {
    "lengthMs": 384023,
    "segments": [{ "startMs": 120000, "endMs": 126000, "window": "untargetable" }],
    "dotBlacklist": [{ "dataId": 1234, "name": "…" }],
    "targets": [{ "id": "boss", "dataId": 4321, "role": "focus", "spawnMs": 0 }],
    "phases": []
  },
  "evidence": [{ "kind": "fflogs", "ref": "…" }],
  "unresolved": []
}
```

`burstWindows` 从 `schedule` 里删除。`TimelineScheduleReader` 遇到 schema 3 文件里出现 `burstWindows` 直接报错（错在"写在错的轴里"，不是"字段未知"），schema 2 文件报"请迁移到 schema 3"。

### 2.2 应对轴 `bard-response-v1`

位置：**与副本轴同目录的 `responses/<fight-id>.json`**（`Schedules/responses/` 随测试夹具走；生产侧另有 `acr/config/responses/<fight-id>.json` 作回退位置，加载方先找同目录再退这一处）。
类型放 `src/AEAssist4.CombatRoutine.Contracts/Timeline/BardResponse.cs`（与 `TimelineSchedule` 同一 ABI，宿主与包共享类型身份）。

```jsonc
{
  "schemaVersion": 1,
  "fightId": "lindwurm",
  "scheduleHash": "6b1f…",            // 副本轴内容哈希（id+schedule 段），不匹配拒绝加载
  "lengthMs": 384023,
  "burstWindows": [{ "startMs": 5200, "endMs": 25100 }],   // 自主求解，不再来自副本轴
  "songAxis": [{ "action": "mages-ballad", "cutLeadMs": 1800 }],
  "burstHead": [{ "action": "raging-strikes", "gcdOffset": 0 }],
  "apexHold": { "ragingRemainingAtLeastMs": 8000, "ragingCooldownBelowMs": 12000 },
  "burstHeadHold": [16496],
  "dotPhaseBlacklist": [{ "startMs": 118000, "endMs": 126000, "reason": "untargetable" }],
  "parameters": { "songCutWeaveLeadMs": 800, "burstStepSkipGraceMs": 5000 },
  "solver": { "name": "bard-response-solve-v1", "generatedOn": "2026-11-19", "budget": 240, "fitSet": "reference", "selectSet": "reference-101", "verifySet": "reference-102" }
}
```

解析器 `BardResponseReader`：严格解析、未知字段报错、`burstWindows` 必须落在 `lengthMs` 内且不重叠、`scheduleHash` 必填。加载时与当前副本轴的哈希比对，不等则拒绝并返回原因枚举（`Missing / HashMismatch / SchemaMismatch / ParseError`）。

## 3. 求解器

命令：`BardAI.Trainer solve response --schedule=<id> --out=acr/config/responses/<id>.json [--budget=240] [--threads=8]`

三段，全部复用现有机器（`ReplicaReplay` / `PairedEvaluator` / `ScenarioEvalCommand`）：

1. **窗口落位（离散，粗）**：候选窗起点按 5 s 网格扫过整场，约束是"整窗落在可攻击时段内、相邻窗起点间隔在 `MinBurstCycleMs..MaxBurstCycleMs` 内"。每个候选生成一份临时应对轴，跑同一批 parse，按 `TotalPotency / ActiveMs` 评分。取前 N 名进入下一段。
2. **歌轴与窗头（坐标下降，细）**：直接复用 `search run` 的 `ChampionLoop`，旋钮换成应对轴字段（歌轴三项切歌提前量、窗头四槽偏移、绝峰箭两门槛、碎心箭暂缓开关、两个容差）。每点仍然"fit 集显著 + select 集不劣"两道闸。
3. **确认（只读）**：`--verify` 轴只报告不选优；跨轴不一致的候选不写入文件，理由记进 `artifacts/search/response-<fight>.jsonl`。

**自洽假设**：队友爆发默认跟随解出的窗口（`TimelineBurstMode.Allowed` 的世界侧消费方按应对轴重建）。同一份应对轴必须在两种世界下各测一遍：

| 世界 | 队友相位 | 用来回答 |
|---|---|---|
| `party-default` | `SimulatedPartySpec.Default`（每 120 s `[5s,25s)` 固定） | 我们改了打法，在别人不变时还成不成立 |
| `party-follow` | 队友窗口 = 应对轴窗口 | 自洽时能到多高（上界，不当验收） |

只有在 `party-default` 下不劣、且 `party-follow` 下为正，才写入。

## 4. 运行时接线

```
宿主 CombatTimelineService ──ICombatTimeline──▶ BardAiRotationEntry.RefreshTimeline
                                                     │
                                    BardResponseStore.TryGet(schedule)
                                                     │  命中 → ToSchedulePlan(response)
                                                     │  未命中 → SchedulePlan.Default + 一次性可见日志
                                                     ▼
                                             BardPolicyParameters / BardScheduler
```

- `BardResponseStore`：按 `fightId` 建索引，加载时校验哈希；缓存解析结果；`TryGet` 返回 `(plan, reason)`，让旋转入口能区分"没有应对轴"（信息级）与"应对轴过期"（警告级）。
- `BardSongCycle.TryCycleFromBurstWindows` 的入参从 `TimelineSchedule.BurstWindows` 换成应对轴的窗口；副本轴上不再有窗口可读。
- 训练器侧：`ScenarioConstants` 与 `RoutineHost` 现在用的 `SchedulePlan.Default` 改成"从应对轴文件读，读不到才用 Default"，这样仿真与实战走同一条路径。
- `BardTimeline.BurstAllowanceAt` 保留（策略仍要问"现在能不能开爆发"），数据源换成应对轴窗口。

## 5. 迁移顺序（每步都能单独合并）

1. **加类型**：`BardResponse` + `BardResponseReader` + 单测（哈希、版本、未知字段、窗口越界各一条）。副本轴不动。
2. **加接线**：`BardResponseStore` + 旋转入口改吃它；没有文件时行为与现在逐位相同（有测试钉住）。
3. **加求解器**：`solve response` 先只做第 1 段（窗口落位），对三个开发副本各出一份；三集配对验收 A3/A4。
4. **删字段**：副本轴 schema 3，`FightScheduleFile` / `TimelineScheduleReader` / `Timeline.Validator` / Simulation 三份 shipped 文件同步；`BardResponseStore` 成为唯一窗口来源。
5. **封存集一次性验收**（`artifacts/analysis/heldout-acceptance.md` 追加一行）。

## 6. 风险与对策

| 风险 | 对策 |
|---|---|
| 自洽假设把收益算高 | 两个世界都测（§3 表），验收只看 `party-default` |
| 应对轴沦为按副本 ID 特判 | 契约里只有时间与动作字段；没有分支表达式；`fightId` 只用于索引，不参与判据 |
| 求解过拟合 20 份 parse | fit / select / verify 三段 + 预算记账；verify 轴只读，写入前不参与选优 |
| 求解太慢 | Release + 并行；单副本单候选 ~3.3 s（Debug），Release 约 1/3；窗口落位段用粗网格 5 s，候选数控制在 ~50 |
| 旧时间轴文件失效 | 明确报错并给迁移命令；不做静默兼容（存量文件只有三份，迁移一次即可） |
