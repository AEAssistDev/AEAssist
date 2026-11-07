# 机器共识轴契约（`brd-axes-v1`）

> 回答什么问题 / 读者 / 不回答什么：回答「如何从参考集的 v2 缓存逐秒投票出一场 boss 轴、怎么和人工复核轴 / 单 parse 草稿对比、门怎么判」；读者是跑 `data axes`、读 `artifacts/reports/axes/`、改时间轴或接 CI 的人。不回答「窗口类型为什么是 untargetable 而不是 invulnerable」（见 [fight-schedule.md](fight-schedule.md) 与本文最后一节）、不回答 KPI 读数（见 [brd-kpi-v1.md](brd-kpi-v1.md)）。

> 状态：v1。命令 `data axes`，schema `brd-axes-v1`，汇总 schema `brd-axes-summary-v1`。**人工轴仍是权威**：本契约产出的是证据，不是替换 `test/AEAssist4.Simulation/Schedules/*.json` 的第二真相源。

# 一句话

一场战斗、一个参考集：把 20 份 v2 缓存的 `targetabilityupdate` 与诗人活动折成逐秒事实，按票数成窗，再与人工复核轴逐窗对齐；起止各 1000 ms 内视为复现，差异逐条分类。

# 命令

```powershell
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data axes `
  --generated-on=2026-10-25 `
  --out=artifacts/reports/axes
```

| 参数 | 默认 | 说明 |
|---|---|---|
| `--set=` | 三个都跑 | `reference` / `reference-101` / `reference-102`，可逗号分隔；每个集读自己的 `reference-sequences.jsonl`（20 条），按 `reportId/fightId` 连到缓存 |
| `--fight=` | 集映射 | `reference`→`lindwurm`、`reference-101`→`m1s`、`reference-102`→`m2s`；显式给出时要求只选一个集，且必须等于该集的默认 fight（防止拿 A 场的缓存去对 B 场的人工轴） |
| `--generated-on=` | **必填** | 严格 `YYYY-MM-DD`；命令不读墙钟 |
| `--out=` | `artifacts/reports/axes` | 每场一份 `<fight>.json`，另写 `summary.json` |
| `--confidence=` | `0.8` | 每秒胜方得票率阈值；低于它进 `unresolved[]` |
| `--corpus=` | `artifacts/fflogs` | v2 缓存根；草稿读 `<corpus>/schedules/<fight>-draft.json` |
| `--schedules=` | `test/AEAssist4.Simulation/Schedules` | 人工轴目录；**只读** |

退出码：正常 **0**；参数/语料/缓存/人工轴文件缺失或格式错误 **2**；门失败 **1**。`gate.status = "no-baseline"` 仍退出 **0**。

# 数据来源

- 序列：`artifacts/fflogs/<set>/reference-sequences.jsonl`，一行一份 parse，字段至少 `rank` / `reportId` / `fightId` / `bardActorId` / `actions[]`。
- 缓存：递归扫 `<corpus>/**/<reportCode>/f<fightId>/{meta.json,actors.json,events.jsonl}`，按 `(reportCode, fightId)` 去重。
- **目录名不可信**：同一场可能有多份缓存（`v2/`、`v2-www/`、`v2-101-a<actor>/`），选哪份由**动作序列身份校验**决定：把候选诗人 actor 的 `cast` 做成 `(floor((timestamp − meta.startTime)/100), ability.guid)` 集合，数序列里 `gcd`/`ogcd` 且 `mapped` 的行命中多少；命中率 **≥ 99 %** 才收，多个候选按命中率降序、`meta.bardActorId` 是否等于序列 actor、相对路径 ordinal 取第一个。命中不了任何缓存 = 坏输入（退出 2）。
- 诗人 actor 用**序列的** `bardActorId`，不是 `meta.bardActorId`；已知 rank 18 的 `meta` actor 没有 cast，真正在打的是序列里的另一个 id。
- boss actor：`actors.json` 里 `subType == "Boss"` 且在本场事件里出现过的 actor（`actors.json` 是整份报告的，必须按“出现过”再筛）。一个都没有时回退到“诗人用敌对动作伤害过的目标”，并把实际口径写进 `method.bossActorSource` 与 `method`。

# 逐秒事实

网格：从战斗开始（`meta.startTime`）起，1 秒一格，`resolutionMs = 1000`。第 `s` 格覆盖 `[s*1000, (s+1)*1000)`，在 **`s*1000 + 500`** 处采样（夹到战斗结束），即「格内多数时间的那一侧」。事件在秒中间发生时，边界量化到最近的秒；窗口的 `startMs` / `endMs` 永远落在网格边上。

### `targetable`

- 每个 boss actor 一个布尔状态。**该 actor 的第一条 `targetabilityupdate` 是一次切换，切换之前的状态取它的反面**：首条 `targetable: 0` ⇒ 之前可选中；首条 `targetable: 1` ⇒ 之前不可选中。没有 `targetabilityupdate` 的 actor 视为可选中。
- 事件里的 actor 取 `targetID`，缺省取 `sourceID`；只认 boss 集合内的 actor。
- `targetable` = 该秒至少一个 boss actor 可选中；`targetCount` = 可选中 boss actor 的个数。
- 只数 **Boss** 子类型，不数 add / NPC。add 阶段 boss 不可选中时 `targetable=false`、`targetCount=0`，即使 add 还能打；这是刻意的，因为人工轴管的是 boss。

### `targetCount`

- 每份 parse 在该秒的 boss 可选中数；共识取**票数最多的值**（并列取较小值），`targetCountVotes` 是该值的票数。
- `targetCountWindows[]` 只收共识 `targetCount ≥ 2` 且已解析的秒；`targetCount` 取窗内最大值。

### `stop`

- 该秒没有诗人的 `cast`、`begincast` 或 `damage`（`calculateddamage` 不算）。`sourceID` 必须等于序列诗人 actor。
- 只覆盖日志可见面：诗人死亡、被控制、纯粹发呆都表现为 `stop`；不读死亡事件，不猜原因。

# 投票、置信度与未解析

- 覆盖该秒的 parse 数记 `voters`。某事实的**胜方**是票数最多的值；`confidence = 胜方票数 / voters`。
- 一个秒只有在 `voters ≥ ceil(n/2)`（`n` 是集内 parse 数，至少 2）**且** `confidence ≥ --confidence` 时才算已解析。覆盖不足是独立的未解析理由，避免拿 1 份 parse 冒充共识。
- `seconds[]` 仍保留多数派的值和票数，但 `*Resolved = false`；窗口与门不采信。
- `unresolved[]` 每条 `{ startMs, fact, value, votes, otherVotes, voters, confidence, reason }`：
  - `fact` ∈ `targetable` / `targetCount` / `stop` / `coverage`；
  - `votes` 是写成 `value` 的票，`otherVotes` 是其余票（`coverage` 时 `votes` 是覆盖数、`otherVotes` 是缺的份数，`value` 恒 0）；
  - `reason` ∈ `below-confidence` / `insufficient-coverage`。
- 每个未解析的秒至少一条；同一秒可能同时有 `targetable`、`targetCount`、`stop` 三条。

# 窗口

- 对每个事实取 `Resolved = true` 且值满足条件的秒：`untargetableWindows` 取 `targetable = false`，`stopWindows` 取 `stop = true`，`targetCountWindows` 取 `targetCount ≥ 2`。
- 连续秒合并；两段之间只隔 **1 秒**时桥接（低置信度或 1 秒抖动不切窗），隔 2 秒及以上不桥接。窗口 `seconds` 是桥接后的秒数。
- 布尔窗的 `confidence` 取窗内最低的该事实胜方得票率，`minVoters` 取窗内最低覆盖；多目标窗的 `targetCount` 取窗内最大共识值。

# 与人工轴对比（C1 门）

人工轴读 `test/AEAssist4.Simulation/Schedules/<fight>.json`（schema 2，`schedule.segments[]`）；兼容草稿的 schema 1（顶层 `segments[]`）。只取 `window` 含 `untargetable` 的段；`schedule.targets[].targetable` 区间原样写进 `manualTargetableWindows`，不参与门。

配对规则：

1. 人工窗按 `startMs` 升序；对每个窗，在**未使用**的机器窗里找 `|machineStart − manualStart| ≤ 1000` 的候选；
2. 候选按 `(|dStart|, |dEnd|, machineStart)` 取最小；
3. 配上后 `matched = |dStart| ≤ 1000 && |dEnd| ≤ 1000`；不满足写 `category = "boundary-mismatch"`；
4. 配不上的人工窗写 `matched = false`（实现名 `manual-only`）与 `unmatched[]` 的 `side = "manual"`、`category = "manual-from-cast-gaps"`、`explained = false`；
5. 剩下的机器窗进 `unmatched[]` 的 `side = "machine"`，按下表分类。

| `category` | 触发 | `explained` | 含义 |
|---|---|---|---|
| `phase-change-actor-swap` | 窗宽 ≤ 5 s，且起止各 2 s 内有 boss 的 targetability 切换 | true | 两个 boss 形态交接的短空档；人工轴只收玩家停手窗，不收演员换班 |
| `add-phase-boss-away` | 诗人多数秒仍在打，且窗内有非 boss actor 可选中 / 诗人伤害过非 boss | true | boss 撤走、add 还能打；人工轴记的是玩家停手，不是 boss 不在 |
| `machine-untargetable-bard-active` | 诗人多数秒仍在打，但没有任何非 boss 可选中证据 | **false** | 可能是 invulnerable，也可能 add 没进 targetability 流；没有探针不猜 |
| `machine-only-stop-confirmed` | 多数秒 `stop = true` | false | 机器与停手都指向一段空窗，人工轴漏了；需人工复核后补 |
| `machine-only-window` | 以上都不满足 | false | 无解释的机器独有窗 |

门：

- 人工轴有 untargetable 窗时：**所有**配对窗 `matched = true` 且**没有** `explained = false` 的未配对窗 ⇒ `gate.status = "pass"`；否则 `"fail"`、退出码 1。
- 人工轴没有 untargetable 窗：机器也没有 ⇒ `pass`（empty-vs-empty）；机器有 ⇒ `gate.status = "no-baseline"`、退出码 0，机器窗仍逐条列在 `comparison.unmatched[]`。这是“没有基线可复现”，不是失败。
- `gate` 同时保留 `matchedWindows` / `matchedWithinTolerance` / `unexplainedUnmatched` / `explainedUnmatched`，CI 不必再解析 `matched[]`。

# 与单 parse 草稿对比（C2 门）

草稿读 `<corpus>/schedules/<fight>-draft.json`（存在才比）。同样按 `start` 1000 ms 内配对，写 `comparison.draft.diffs[]`：

| `category` | 含义 | `explained` |
|---|---|---|
| `within-tolerance` | 起止都在 1000 ms 内 | true |
| `draft-boundary-outside-consensus` | 草稿边界与 20 份共识差 > 1000 ms；草稿来自单次 aligned-downtime，共识多数派胜 | true |
| `draft-only-window` | 草稿有、共识没有；单 parse 离群窗 | true |
| `consensus-only-window` | 共识有、草稿没有；人工轴也确认该窗（或该机器窗的 unmatched 分类可解释）才 true | 视人工确认 / 分类 |

`comparison.draft.status` ∈ `absent` / `explained` / `unexplained`。**C2 门**只要求差异清单可解释：`unexplained` 时 `gate.draftStatus = "unexplained"`，主门 `status = "fail"`、退出码 1（C1 的边界条件仍单独记在 `gate.c1Status`）。

# 人工轴仍然是权威

- `data axes` **只读** `test/AEAssist4.Simulation/Schedules/*.json`，从不覆盖它；机器轴写到 `artifacts/reports/axes/`。
- 机器轴是证据：它能把差异分成“边界量化 / 演员换班 / add 阶段 / 人工漏窗 / invulnerable 未知”。**只有人能改人工轴**：复核 `unmatched[]`、补 evidence、再改 JSON。
- 规则：人工轴必须先被机器轴复现（或差异逐条可解释）；反过来不成立——机器轴不能因为“它自己这么算”就去改人工轴。

# 确定性

- 无墙钟（`--generated-on` 必填）、无 `Random`、无并行、无 culture 相关格式；所有列表按 `startMs` / id ordinal 排序。
- 同一输入两次运行，`<fight>.json` 与 `summary.json` 逐字节相同。
- `comparison.manualSource` / `draft.source` 是命令行给的路径；缓存路径是 corpus 相对路径（`/` 分隔）。给出绝对路径会让输出随机器变化，这是调用方的选择。

# 数据答不了什么

| 问题 | 为什么答不了 | 报告里怎么写 |
|---|---|---|
| untargetable 还是 invulnerable？ | `targetabilityupdate` 的 `targetable: 0` 只说不可选中；伤害是否落地但被免伤要另看 `damage`/`calculateddamage` 的落点与减伤，或真机探针 | `machine-untargetable-bard-active`，`explained = false`，`detail` 明说“v2 不能区分”；不猜 |
| boss 不在时 add 还能打吗？ | 只看 Boss 子类型的可选中，不看 add 的存活；但 `targetabilityupdate` 里非 boss actor 的 1 与诗人伤害目标可以佐证 | `add-phase-boss-away`，`detail` 列非 boss actor id 与伤害事件数 |
| actor 是新生还是从不可选中回来？ | 第一条事件是切换，之前的状态按反面推；没有 spawn 事件 | `method.initialTargetability` 写明规则；短窗 + 切换分类为 `phase-change-actor-swap` |
| 诗人是死了、被控还是发呆？ | `stop` 只看到没有 cast/begincast/damage | `stopWindows` 只报事实；不把 `stop` 当死亡 |
| 多目标到底是几个 add？ | `targetCount` 只数 Boss 子类型 | 契约与 `method` 写明“boss actors”；add 数不在本 schema |

# 产物

- `<out>/<fight>.json`：`brd-axes-v1`，字段见下。
- `<out>/summary.json`：`brd-axes-summary-v1`，每 set/fight 一行；CI 只读这个也能判红。

```json
{
  "schema": "brd-axes-v1",
  "fight": "lindwurm",
  "set": "reference",
  "generatedOn": "2026-10-25",
  "resolutionMs": 1000,
  "confidence": 0.8,
  "parses": {
    "n": 20,
    "ids": ["GMVC9JRTn4Ndj2vW/f5"],
    "sources": [
      {
        "id": "GMVC9JRTn4Ndj2vW/f5",
        "rank": 1,
        "cache": "v2-www/GMVC9JRTn4Ndj2vW/f5",
        "bardActorId": 9,
        "bossActorIds": [46],
        "durationMs": 384023,
        "identityHitRate": 1.0,
        "targetabilityEvents": 2,
        "openEndedTargetability": 0
      }
    ]
  },
  "method": {
    "bossActorSource": "actors.json subType == Boss filtered to actors that appear in this fight's events",
    "grid": "1 s bins from fight start; each bin is sampled at startMs + 500 ms (clamped to fight end); windows are reported on the bin grid.",
    "initialTargetability": "the first targetabilityupdate for an actor is a transition, so the state before it is the opposite; an actor with no event is targetable.",
    "stop": "no bard cast, begincast or damage event in the bin; the bard actor is the sequence bardActorId, validated against the sequence actions (identity hit rate >= 0.99).",
    "voting": "consensus is the value with the most votes; confidence is winning votes / parses covering that second; a second is unresolved below --confidence or below majority coverage.",
    "windows": "consecutive resolved seconds merge; a single 1 s hole is bridged; boundaries are the first/last bin edges."
  },
  "seconds": [
    {
      "startMs": 0,
      "voters": 20,
      "targetable": true,
      "targetableVotes": 20,
      "targetableConfidence": 1.0,
      "targetableResolved": true,
      "targetCount": 1,
      "targetCountVotes": 20,
      "targetCountConfidence": 1.0,
      "targetCountResolved": true,
      "stop": false,
      "stopVotes": 20,
      "stopConfidence": 1.0,
      "stopResolved": true,
      "resolved": true
    }
  ],
  "consensus": {
    "untargetableWindows": [
      { "startMs": 210000, "endMs": 222000, "seconds": 12, "minVoters": 20, "confidence": 1.0 }
    ],
    "targetCountWindows": [],
    "stopWindows": [
      { "startMs": 211000, "endMs": 222000, "seconds": 11, "minVoters": 20, "confidence": 0.95 }
    ]
  },
  "unresolved": [
    {
      "startMs": 210000,
      "fact": "stop",
      "value": 1,
      "votes": 15,
      "otherVotes": 5,
      "voters": 20,
      "confidence": 0.75,
      "reason": "below-confidence"
    }
  ],
  "comparison": {
    "manualSource": "test/AEAssist4.Simulation/Schedules/lindwurm.json",
    "manualStatus": "present",
    "manualLengthMs": 390000,
    "manualUntargetableWindows": [{ "startMs": 209900, "endMs": 221500 }],
    "manualTargetableWindows": [],
    "matched": [
      {
        "manualStart": 209900,
        "manualEnd": 221500,
        "machineStart": 210000,
        "machineEnd": 222000,
        "dStart": 100,
        "dEnd": 500,
        "matched": true,
        "category": "within-tolerance"
      }
    ],
    "unmatched": [
      {
        "side": "machine",
        "startMs": 90000,
        "endMs": 91000,
        "category": "phase-change-actor-swap",
        "explained": true,
        "detail": "short boss-absent gap bounded by targetability transitions ..."
      }
    ],
    "draft": {
      "source": "artifacts/fflogs/schedules/lindwurm-draft.json",
      "status": "explained",
      "windows": [{ "startMs": 209700, "endMs": 222000 }],
      "diffs": [
        {
          "draftStart": 209700,
          "draftEnd": 222000,
          "consensusStart": 210000,
          "consensusEnd": 222000,
          "dStart": 300,
          "dEnd": 0,
          "category": "within-tolerance",
          "explained": true,
          "detail": "both edges are within the 1000 ms gate; no explanation is needed."
        }
      ]
    }
  },
  "gate": {
    "status": "pass",
    "exitCode": 0,
    "c1Status": "pass",
    "draftStatus": "explained",
    "reason": "all 1 manual window(s) matched within 1000 ms on both edges; 0 unmatched machine window(s) classified as explained. draft=explained.",
    "matchedWindows": 1,
    "matchedWithinTolerance": 1,
    "unexplainedUnmatched": 0,
    "explainedUnmatched": 0
  }
}
```

# 不变式

1. **人工轴权威**：机器轴只写 `artifacts/reports/axes/`，不写 `Schedules/`；改轴必须经人复核。
2. **不补零**：拿不到 / 覆盖不足 / 置信度不足都写 `unresolved[]`，不把低置信度秒硬塞进窗口。
3. **边界只落在 1 秒网格上**：`startMs`/`endMs` 是 `1000` 的整数倍；对比容差是 1000 ms。
4. **同一输入逐字节相同**：无墙钟、无随机、无 culture 相关格式、所有列表有序。
5. **口径变更升版本**：网格、初始状态、投票、窗口合并、门的任一项变化 = `brd-axes-v2`；旧报告保留。
