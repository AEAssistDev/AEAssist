# 机器共识轴契约（brd-axes-v1）

`data axes` 从参考集 FFLogs v2 缓存逐秒投票生成机器共识轴（单场 `brd-axes-v1`，汇总 `brd-axes-summary-v1`），并与人工轴及单 parse 草稿对齐判门。实现位于 `acr/tools/AEAssist4.CombatRoutine.DataPipeline/Axes/`。

人工轴（`test/AEAssist4.Simulation/Schedules/*.json`）是唯一权威；`data axes` 只读人工轴，仅向 `--out` 写出只读证据报告。

## CLI 与退出码

```powershell
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data axes `
  --generated-on=YYYY-MM-DD --out=artifacts/reports/axes
```

| 选项 | 默认值 | 说明 |
|---|---|---|
| `--set` | 全部三集 | `reference` / `reference-101` / `reference-102`（逗号分隔） |
| `--fight` | 按集映射 | `reference→lindwurm`、`reference-101→m1s`、`reference-102→m2s`；显式给出时限单集且须匹配默认映射 |
| `--generated-on` | 必填 | `YYYY-MM-DD`（不读取系统时钟） |
| `--out` | `artifacts/reports/axes` | 写出 `<fight>.json` 与 `summary.json` |
| `--confidence` | `0.8` | 每秒胜方得票率阈值；低于阈值进入 `unresolved[]` |
| `--corpus` | `artifacts/fflogs` | v2 缓存根；草稿读 `<corpus>/schedules/<fight>-draft.json` |
| `--schedules` | `<AppContext.BaseDirectory>/host-fixtures/Schedules` | 人工轴只读目录 |

退出码：`0` = 通过或 `no-baseline`；`1` = 门失败；`2` = 参数、语料、缓存或人工轴文件错误。

## 输入与身份校验

- 序列读 `artifacts/fflogs/<set>/reference-sequences.jsonl`；缓存递归扫描 `<corpus>/**/<reportCode>/f<fightId>/{meta.json,actors.json,events.jsonl}`。
- 候选缓存按动作序列身份命中率（`(floor((timestamp − meta.startTime)/100), ability.guid)` 命中率 `≥ 0.99`）降序 → `meta.bardActorId == sequence.bardActorId` 优先 → 相对路径升序选取；命中不足 99% 视为坏输入（退出 2）。
- 诗人 actor 取序列 `bardActorId`；boss actor 取 `actors.json` 中 `subType == "Boss"` 且本场事件出现过的 actor（若为空，回退至诗人伤害过的敌对目标并写入 `method.bossActorSource`）。

## 逐秒事实与窗口

网格：`resolutionMs = 1000`，第 `s` 格覆盖 `[s*1000, (s+1)*1000)`，在 `min(s*1000 + 500, fightEnd)` 采样。窗口起止始终落在 1000 ms 网格边上。

- **`targetable` / `targetCount`**：仅统计 Boss 子类型 actor。某 actor 首条 `targetabilityupdate` 前的状态取其反面；无事件视为可选中。`targetable` 为至少一个 Boss 可选中；`targetCount` 取共识票数最多的值（并列取较小值）。
- **`stop`**：该秒无诗人 `cast`、`begincast` 或 `damage`（不含 `calculateddamage`）。
- **投票解析**：每秒需同时满足 `voters >= max(2, ceil(n/2))` 与 `confidence >= --confidence` 才为 `resolved`；否则写入 `unresolved[]`（`reason ∈ { below-confidence, insufficient-coverage }`）。
- **窗口合并**：仅采信 `resolved` 秒（`untargetableWindows`: `targetable == false`，`stopWindows`: `stop == true`，`targetCountWindows`: `targetCount >= 2`）；连续秒合并，间隔恰好 1 秒时桥接，间隔 ≥ 2 秒不桥接。

## 对比与判门

### 与人工轴对比

读取人工轴 `schedule.segments[]`（兼容 schema 1 顶层 `segments[]`）中含 `untargetable` 的段：

1. 人工窗按 `startMs` 升序在未使用机器窗中找 `|machineStart − manualStart| <= 1000` 候选，按 `(|dStart|, |dEnd|, machineStart)` 最小配对。
2. 配对成功且 `|dEnd| <= 1000` 记 `matched = true`（`within-tolerance`），否则 `boundary-mismatch`。
3. 未配对人工窗记 `side = "manual"`、`category = "manual-from-cast-gaps"`、`explained = false`。
4. 未配对机器窗按序分类：

| `category` | 触发条件 | `explained` |
|---|---|---|
| `phase-change-actor-swap` | 窗宽 ≤ 5s 且起止各 2s 内有 Boss targetability 切换 | `true` |
| `add-phase-boss-away` | 诗人多数秒活跃且有非 Boss 可选中或受损证据 | `true` |
| `machine-untargetable-bard-active` | 诗人多数秒活跃但无非 Boss 证据 | `false` |
| `machine-only-stop-confirmed` | 多数秒 `stop == true` | `false` |
| `machine-only-window` | 其余 | `false` |

人工轴含 untargetable 窗时：全部配对 `matched == true` 且无 `explained == false` 未配对窗 → `c1Status = "pass"`，否则 `"fail"`。人工轴无窗且机器也无窗 → `"pass"`；人工轴无窗但机器有窗 → `gate.status = "no-baseline"`（退出码 `0`）。

### 与单 parse 草稿对比

若 `<corpus>/schedules/<fight>-draft.json` 存在，按同样 1000 ms 容差比对并分类为 `within-tolerance` / `draft-boundary-outside-consensus` / `draft-only-window` / `consensus-only-window`。若存在未解释项（`draft.status == "unexplained"`），主门 `gate.status = "fail"`（退出码 `1`）。

## 输出结构与不变量

- `<out>/<fight>.json`（`brd-axes-v1`）：`schema`、`fight`、`set`、`generatedOn`、`resolutionMs`、`confidence`、`parses`、`method`、`seconds[]`、`consensus{ untargetableWindows[], targetCountWindows[], stopWindows[] }`、`unresolved[]`、`comparison{ manualSource, manualStatus, manualLengthMs, manualUntargetableWindows[], manualTargetableWindows[], matched[], unmatched[], draft }`、`gate`。
- `<out>/summary.json`（`brd-axes-summary-v1`）：逐集/副本门禁摘要。
- 不变量：只读缓存与人工轴；不读墙钟与随机数；所有列表按确定顺序排列，同输入两次输出逐字节一致。
