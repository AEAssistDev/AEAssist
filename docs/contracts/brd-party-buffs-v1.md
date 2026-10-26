# 队友 buff 相位契约（`brd-party-buffs-v1`）

> 回答什么问题 / 读者 / 不回答什么：回答「怎么从参考集的 v2 缓存重建队友挂在自己身上的 buff 相位、诗人自己的群体 buff 相位、每个 status 的起始/时长分布与逐秒覆盖，哪些源归不了类」；读者是跑 `data buffs`、读 `artifacts/reports/party-buffs/`、接训练侧队友窗相位的人。不回答「团辅该在几分几秒放」（那是策略与训练的事）、不回答 KPI 读数（见 [brd-kpi-v1.md](brd-kpi-v1.md)）、不回答 boss 轴（见 [brd-axes-v1.md](brd-axes-v1.md)）。

> 状态：v1。命令 `data buffs`，单场 schema `brd-party-buffs-v1`，汇总 schema `brd-party-buffs-summary-v1`。产物是**证据与分布**，不是新的时间轴真相源：不写 `Schedules/*.json`，不改世界，不改训练策略。

# 一句话

一场战斗、一个参考集：把 20 份 v2 缓存的 `applybuff` / `refreshbuff` / `removebuff` 按「源是不是队友、目标是不是诗人」折成两个 section，逐 status 给出每份 parse 的首次挂载、全部施放、持续时长与逐秒覆盖，再池化成 `min / p10 / p25 / p50 / p75 / p90 / max / n`。

# 命令

```powershell
dotnet Output/Tools/BardAI.Data/AEAssist4.BardAI.Data.dll data buffs `
  --generated-on=2026-10-26 `
  --out=artifacts/reports/party-buffs
```

| 参数 | 默认 | 说明 |
|---|---|---|
| `--set=` | 三个都跑 | `reference` / `reference-101` / `reference-102`，可逗号分隔；每个集读自己的 `reference-sequences.jsonl`（20 条），按 `reportId/fightId` 连缓存 |
| `--fight=` | 集映射 | `reference`→`lindwurm`、`reference-101`→`m1s`、`reference-102`→`m2s`；显式给出时要求只选一个集，且必须等于该集的默认 fight |
| `--generated-on=` | **必填** | 严格 `YYYY-MM-DD`；命令不读墙钟 |
| `--out=` | `artifacts/reports/party-buffs` | 每场一份 `<fight>.json`，另写 `summary.json` |
| `--corpus=` | `artifacts/fflogs` | v2 缓存根；递归找 `<root>/**/<reportCode>/f<fight>/{meta,actors,events}` |

退出码：正常 **0**；参数 / 语料 / 缓存缺失或格式错误 **2**。本命令没有门：C3 的门是「20 份 parse 的起始时刻分布落盘」，样本不足只打标（见下）。

# 数据来源与身份

- 序列与缓存连接、候选缓存的身份校验（动作序列命中率 ≥ 99 %）与 `data axes` **共用同一份实现**（`BardAxesCorpus`），不另起一套。
- 诗人 actor 用序列的 `bardActorId`；`meta.bardActorId` 只作参考。
- `actors.json` 是**整份报告**的 actor 清单，不是本场的队伍名单。本命令只拿它做两件事：确认源 actor 的子类型、给 source / target 一个显示名；不按「清单里有」推断队友。
- actor id 只在一份报告内唯一。跨 parse 汇总时 source / target 的身份键是 `(actorId, 显示名, 子类型)`，不是单独的 id——否则不同报告里同 id 的两个 actor 会被错误合并。

# 分类规则

只处理目标为诗人（`targetID == bardActorId`）的 buff 事件，按 `sourceID` 分类：

| `section` | 条件 | 说明 |
|---|---|---|
| `teammateBuffs[]` | 源 actor 在 `actors.json` 里，`subType` 是玩家职业 / 基础职业，且 `sourceID != bardActorId` | 真正意义上的「队友给的 buff」 |
| `ownBuffs[]` | `sourceID == bardActorId`，目标是诗人自己或队伍成员 | 诗人自己的 buff；群体 buff 的逐目标事件先折成施放簇（见下） |
| `unknownSources[]` | 其余全部 | 不并进 `teammateBuffs[]`，不猜 |

`unknownSources[].reason` 的取值：

| `reason` | 触发 | 含义 |
|---|---|---|
| `not-in-actors` | 源 id 不在 `actors.json` | 日志与 actor 表对不上 |
| `missing-source` | `sourceID` 缺失 | 事件没有源 |
| `actor-subtype-unknown` | `subType` 为空或 `Unknown` | v2 没说这个 actor 是不是玩家 |
| `pet-source-owner-unknown` | `subType == Pet` | 宠物 buff（仙灵、Seraph、宝石兽…）；v2 不记宠物归属，不能确认是队友的宠物 |
| `non-party-subtype` | `subType` 是 `NPC` / `Boss` / `LimitBreak` 等 | 例如坦克 Limit Break 的群体 buff 记在 `LimitBreak` 伪 actor 上 |
| `same-name-as-bard` | 与诗人同名但 actor id 不同 | 可能是同一玩家在报告里的另一条 actor 记录，不能当作另一个队友 |

`partyWide` 是**推断**，不是日志事实：

- teammate：同一 source、同一 status 在「挂到诗人」的某次前后 **3 秒**内也挂给了另一个队伍成员；
- own：该 status 至少有一次目标不是诗人自己。

# application 与 run

- 一次 **application** = 一条 `applybuff` 或 `refreshbuff`。
- 一段 **run** 从第一次 application 开始：
  - `refreshbuff` 只续期，不重开 run；
  - `applybuff` 在 run 已打开时视为新的一段：先在本条时间点收口上一段，再开新段；
  - `removebuff` 收口当前 run；
  - 战斗结束仍未收口的 run 以 `fightEnd − start` 计，并计入 `durations.missingRemove`（`perParse[].missingRemove` 可追到哪份 parse）。
- 没等到任何 application 的 `removebuff` 被忽略（buff 可能从战斗前带进来，v2 窗口里看不到挂载）。
- 诗人自己的群体 buff（`ownBuffs[]`）在 v2 里是**按目标错开 ~130 ms**逐条记录的：Battle Voice 的 9 个目标要约 1.2 s 才记完。所以 own section 先按 **5 秒**间隔把逐目标 application 折成「施放簇」，相位与时长都以簇为准；否则一次施放会被数成 9 个相位。teammate section 的目标恒为诗人，不需要这一步，`applications` 就是 apply/refresh 条数。

# 分布与分位

- `firstStarts`：**每份 parse 一个样本**——该 status 第一次挂到诗人（teammate）或第一次施放簇（own）的毫秒偏移。`n` 就是「有多少份 parse 出现过这个 status」，最多 20；这是计划 C3 说的「20 份 parse 的起始时刻分布」，也是 `n >= 10` 规则谈的样本数。
- `allStarts`：全部 application（own 为全部施放簇起点）池化后的分布，用于重建整条时间轴。
- `durations`：全部收口 run 的时长分布；`missingRemove` 是其中靠战斗结束收口的 run 数。
- 分位定义是 **nearest-rank**：升序样本 `x[0..n-1]`，`rank = ceil(percent/100 * n)`，取 `x[rank-1]`（1 起）。不插值，分位永远是观测到的真实毫秒。与 `brd-kpi-v1` / `brd-fidelity-v1` 的 p10/p90 同口径。
- `n = 0` 时所有统计量为 `null`，不写 0。
- 样本不足 **10**（`minSamples`）的 status：`sampleWarning = "below-min-samples"`，同时进 `warnings[]` 与 `summary.json` 的 `belowMinSamples[]`。**照报不删**，但它不是分布证据，不能拿来做评测的固定分位。

# 训练读分布，评测读固定分位

计划 C3 的规则原样落在这里：

- **训练侧**读 `firstStarts` 的分布（p10/p25/p50/p75/p90、min/max、n），可以按分布采样队友窗相位，也可以取**固定分位**（当前消费方取 p25/p50/p75 之一，默认 p50）；
- **评测侧**只读**固定分位**（中位 / 四分位）或**固定 seed**，不随机抽样；
- 这样 `trajectory-v1` 的确定性不被破坏：同一份报告、同一分位、同一 seed，两次评测逐位相同。

消费方（训练侧）：`train --party-buffs=<fight>.json [--party-buffs-quantile=p25|p50|p75]`（默认 p50）按**场景名 = 副本 id**（`lindwurm` / `m1s` / `m2s`，允许 `<fight>-<killScale>` 后缀）读 `teammateBuffs[]` 里 `firstStarts.n >= minSamples` 的 status，每份 parse 取最早一次 `firstApplyMs`，nearest-rank 出固定分位后写进世界的 `SimulatedPartySpec.SupportStartMs`；没有匹配副本的场景退回默认 5 000 ms 并在 `train` 日志里逐场列出。**策略的观测常量仍是写死的 5 000 ms**（`BardObservation.PartyBuffStartMs`），这一轮只接世界相位；`eval` / `eval kpi` / `run` / `trace` / `baseline` 拒绝 `--party-buffs`（退出码 2），评测仍走写死的相位。

# overlap

`overlap.counts[s]` 是「第 s 秒内有这个 buff 的 parse 份数」：

- 网格从战斗开始铺 1 秒，`resolutionMs = 1000`；
- 一个 run 与 `[s*1000, (s+1)*1000)` 有交集就算覆盖那一秒；
- 数组长度 = 集内最长战斗的秒数，同一场里所有 status 等长；
- teammate 只有诗人一个目标；own 是「诗人自己 + 队伍成员」的 run 并集，避免 9 个目标把计数抬到 9 倍。

# 产物

- `<out>/<fight>.json`：`brd-party-buffs-v1`，字段见下。
- `<out>/summary.json`：`brd-party-buffs-summary-v1`，每个 set/fight 一行，含低样本清单。

> 下面是**形状示例**（数值不是某次运行的读数；真实读数在 `artifacts/reports/party-buffs/`）。

```json
{
  "schema": "brd-party-buffs-v1",
  "fight": "lindwurm",
  "set": "reference",
  "generatedOn": "2026-10-26",
  "minSamples": 10,
  "parses": {
    "n": 20,
    "ids": ["16wByGTpaPXvb7WH/f1"],
    "sources": [
      { "id": "16wByGTpaPXvb7WH/f1", "rank": 3, "cache": "v2/16wByGTpaPXvb7WH/f1", "bardActorId": 21, "durationMs": 402428, "events": 17116 }
    ]
  },
  "method": {
    "target": "applybuff / refreshbuff whose targetID equals the parse's sequence bardActorId; ...",
    "classification": "teammate = actors.json has the source actor with a player job/class subType ...",
    "starts": "firstStarts = one sample per parse ...",
    "durations": "a run opens at the first application and closes at removebuff ...",
    "overlap": "1 s bins from fight start ...",
    "quantile": "nearest-rank: rank = ceil(percent/100 * n) ...",
    "minSamples": "statuses whose firstStarts.n is below 10 ..."
  },
  "teammateBuffs": [
    {
      "statusId": 1878,
      "name": "Divination",
      "section": "teammate",
      "partyWide": true,
      "sources": [{ "subType": "Astrologian", "actorIds": [22], "applications": 68, "parses": 17 }],
      "targets": [{ "subType": "Bard", "actorIds": [21], "applications": 68, "parses": 17 }],
      "applications": 68,
      "parses": 17,
      "firstStarts": { "n": 17, "min": 4229, "p10": 4323, "p25": 5393, "p50": 6640, "p75": 7089, "p90": 7495, "max": 7673 },
      "allStarts": { "n": 68, "min": 4229, "p10": 5932, "p25": 6500, "p50": 129984, "p75": 250000, "p90": 368605, "max": 372451 },
      "durations": { "n": 68, "min": 19800, "p10": 19900, "p25": 19900, "p50": 19966, "p75": 20000, "p90": 20100, "max": 20200, "missingRemove": 1 },
      "overlap": { "resolutionMs": 1000, "counts": [0, 0, 1, 5, 12, 17] },
      "perParse": [
        { "id": "16wByGTpaPXvb7WH/f1", "rank": 3, "firstApplyMs": 6640, "firstApplyRefresh": false, "applications": 4, "runs": 4, "missingRemove": 0 }
      ],
      "sampleWarning": ""
    }
  ],
  "ownBuffs": [
    {
      "statusId": 141,
      "name": "Battle Voice",
      "section": "own",
      "partyWide": true,
      "sources": [{ "subType": "Bard", "actorIds": [21], "applications": 4, "parses": 20 }],
      "targets": [
        { "subType": "Bard", "actorIds": [21], "applications": 4, "parses": 20 },
        { "subType": "Monk", "actorIds": [7], "applications": 4, "parses": 20 }
      ],
      "applications": 4,
      "parses": 20,
      "firstStarts": { "n": 20, "min": 1873, "p10": 4010, "p25": 4458, "p50": 4854, "p75": 5569, "p90": 7180, "max": 8100 },
      "allStarts": { "n": 80, "min": 1873, "p10": 4680, "p25": 8100, "p50": 128665, "p75": 250839, "p90": 368287, "max": 371644 },
      "durations": { "n": 80, "min": 15772, "p10": 19900, "p25": 19960, "p50": 19967, "p75": 20000, "p90": 20020, "max": 20026, "missingRemove": 3 },
      "overlap": { "resolutionMs": 1000, "counts": [0, 0, 3, 12, 20, 20] },
      "perParse": [
        { "id": "16wByGTpaPXvb7WH/f1", "rank": 3, "firstApplyMs": 4854, "firstApplyRefresh": false, "applications": 4, "runs": 4, "missingRemove": 0 }
      ],
      "sampleWarning": ""
    }
  ],
  "unknownSources": [
    {
      "sourceId": 33,
      "name": "Seraph",
      "subType": "Pet",
      "reason": "pet-source-owner-unknown",
      "applications": 1,
      "statuses": [{ "statusId": 315, "name": "Whispering Dawn", "applications": 1 }],
      "parseIds": ["16wByGTpaPXvb7WH/f1"]
    }
  ],
  "warnings": [
    { "code": "below-min-samples", "section": "teammate", "statusId": 1185, "name": "Brotherhood: Attack", "n": 8, "detail": "first-start samples n=8 < 10; ..." }
  ]
}
```

字段口径：

- `parses.sources[].cache` 是 corpus 相对路径（`/` 分隔），不是绝对路径，避免输出随机器变化。
- `sources[]` / `targets[]` 按**职业**（`subType`）分组，`actorIds` 是出现过的 actor id（升序）；`applications` 是本节内的事件数（own 的目标行是逐目标事件数），`parses` 是涉及该职业的 parse 份数。actor id 只在一份报告内唯一，直接按 id 跨 parse 汇总会把不同报告里的不同玩家错误合并，所以职业才是聚合键。
- `ownBuffs[].applications` 是施放簇数，不是逐目标事件数；`perParse[].applications` 同理。teammate 的 `applications` 是 apply/refresh 条数。
- `firstApplyRefresh = true` 表示窗口里第一次看到的是 `refreshbuff`（buff 可能在战斗前就挂上了）；它仍是该 parse 的相位样本，但要在报告里可追。
- `perParse[]` 按 `rank`、再按 `id` 升序；`sources[]` / `targets[]` 按 `subType` ordinal 升序；status 按 `statusId` 升序。

`summary.json`：

```json
{
  "schema": "brd-party-buffs-summary-v1",
  "generatedOn": "2026-10-26",
  "sets": [
    {
      "set": "reference",
      "fight": "lindwurm",
      "parses": 20,
      "teammateStatuses": 59,
      "ownStatuses": 18,
      "unknownSources": 39,
      "teammateApplications": 1234,
      "ownApplications": 567,
      "belowMinSamples": [
        { "statusId": 1185, "name": "Brotherhood: Attack", "section": "teammate", "n": 8 }
      ]
    }
  ]
}
```

# 确定性

- 无墙钟（`--generated-on` 必填）、无 `Random`、无并行、无 culture 相关格式；所有列表按固定键排序。
- 同一输入两次运行，`<fight>.json` 与 `summary.json` 逐字节相同。
- 事件顺序用 `(timestamp, 文件内序)` 稳定排序，不依赖 `Dictionary` 枚举顺序。

# 数据答不了什么

| 问题 | 为什么答不了 | 报告里怎么写 |
|---|---|---|
| 宠物 buff 是哪个队友的？ | v2 的 `sourceID` 是宠物 actor（仙灵 / Seraph / 宝石兽…），不记 owner | `unknownSources[]`，`reason = pet-source-owner-unknown`；不并进队友 buff |
| 坦克 Limit Break 的群体 buff 是谁放的？ | 事件源是 `LimitBreak` 伪 actor，`actors.json` 里没有对应玩家 | `unknownSources[]`，`reason = non-party-subtype`；不猜 |
| 这个 buff 是单体还是群体？ | 日志只记「谁挂到谁」；群体 buff 在 v2 里也是逐目标一条 | `partyWide` 是 3 秒窗推断，只作筛选提示；不是日志事实 |
| 战斗前挂上的 buff 几点开始？ | 事件窗口从战斗开始，pre-pull 的 apply 不在缓存里 | `firstApplyRefresh = true` 或 `n` 偏小；不反推 pre-pull 时刻 |
| buff 的层数 / 吸收量？ | 本 schema 不读 `stack` / `amount` | 不报，不猜 |
| 为什么没有 `removebuff`？ | 目标死亡、战斗结束、日志截断都可能；v2 不区分 | run 以战斗结束收口，`missingRemove` 计数并在 `perParse` 留痕 |
| `applybuff` 与 `refreshbuff` 的边界可靠吗？ | 少数技能会以 `applybuff` 重挂而不是 `refreshbuff` | 重挂会切 run（时长分布里多一个样本）；契约写死这条规则，不静默合并 |
| 队友在 20 份 parse 里换过职业，分布还有意义吗？ | 每份 parse 是不同队伍；只有出现在该 parse 的 buff 才进样本 | 每个 status 的 `n` 是「出现过它的 parse 数」；`n < 10` 打 `below-min-samples`，不是 20 份都有 |

# 不变式

1. **只读**：不写缓存、不写 `Schedules/*.json`、不建世界、不引用 Simulation / BardAI / Core。
2. **不混**：`teammateBuffs[]` 与 `ownBuffs[]` 严格分开；归不了类的源只进 `unknownSources[]`。
3. **不补**：缺 actor / 未知子类型 / 宠物 / 缺 remove 都显式写原因或计数，不猜、不并、不补零。
4. **样本不足照报**：`n < 10` 只打标，不删除；消费方自己决定是否采信。
5. **分位是观测值**：nearest-rank，不插值；改分位定义 = 升 schema 版本。
6. **同一输入逐字节相同**：无墙钟、无随机、无 culture 相关格式、所有列表有序。
7. **口径变更升版本**：分类规则、run 规则、集群窗口、分位定义、overlap 分辨率任一项变化 = `brd-party-buffs-v2`；旧报告保留。
