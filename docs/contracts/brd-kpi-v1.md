> 回答什么问题 / 读者 / 不回答什么：回答五原则 KPI 的**机读形状**——指标 id、公式、分母、采样时机、未测怎么写、JSON 字段；读者是改采集器、写报告、接相对门槛的人。不回答「为什么这么判」（见 [ai-acr/evaluation.md](../ai-acr/evaluation.md)）、不回答分数与读数（见 [ai-acr/readings.md](../ai-acr/readings.md)）、不回答目标函数（见 [objective-v2.md](objective-v2.md)）。

> 状态：v1。`schemaVersion = 1`，`formulaVersion = "brd-kpi-v1"`。人读定义与外部裁定在 [ai-acr/evaluation.md](../ai-acr/evaluation.md)；本文只把同一批指标钉成可解析的字段。公式版本只随**定义**（分母、窗口、加权方式）变，不随实现重构变。

# 一句话

一场 episode 一份 KPI 记录：逐帧采到策略当时看到的事实，再由**同一个计算器**折成五原则读数。记录只做门与审计，**不进训练目标**（`fitness = ExpectedDamage + PartyBuffDamage` 不变）。

# 采样面与时机

- **采样单位是 episode，不是帧**：每一场产出一条记录；帧只是它的输入。
- **采样点在调度器执行之后、每个发布的帧上**：这一帧的动作已经提交；帧行由一份**只读的 KPI 观测层**从同一个 `ICombatFrame` 重建（估值口径与时间轴取策略的那一份），因此与策略在同一帧会看到的事实同源。它不复用策略的观测缓存——策略只在 GCD/oGCD lane 开放时刷新，动画锁与排队窗口之间会停住，直接读它会得到重复或跳变的时刻。
- **一帧一行，按 `SampledAtMs` 去重（先到先得）**：`EpisodeOptions.EvaluationsPerStep = 2` 时同一时刻求值两次，第二次不产生新行。
- **帧时刻严格递增**：倒退说明这是新的一场，采样器必须重建（当场抛）。
- **覆盖不变式**：相邻帧间隔等于发布步长（100 ms；发布器整帧跳过时按实际帧时间，报告记 `gapCount` / `maxGapMs`）；每两个相邻 GCD 提交之间（含第一发之前）至少有一帧；一场 10 分钟以内不截断。
- **容量**：预分配 8 192 帧（100 ms 一帧约 13.6 分钟）；满了停止记录并置 `truncated = true`，**不回绕、不覆盖第 0 帧**。
- **采样器只在 `EpisodeOptions.CollectKpi` 打开时存在**（训练器 `--kpi`）；关掉时 episode 的读数与没有这段代码逐位相同。手写/重放臂没有策略估值口径，采样集为 `null`。

## 帧行（`BardKpiFrame`）

| 字段 | 类型 | 含义 |
|---|---|---|
| `atMs` | long | 帧时刻（`CombatFrame.Header.SampledAtMs`） |
| `song` | enum | `None` / `MagesBallad` / `ArmysPaeon` / `WanderersMinuet` |
| `songRemainingMs` | long | 当前歌剩余；没在唱为 0 |
| `repertoire` / `soulVoice` / `codaCount` | int | 三个量谱读数 |
| `causticRemainingMs` / `stormRemainingMs` | long | 两条 DoT 在当前目标上的剩余；不在为 0 |
| `causticSnapshotMultiplier` / `stormSnapshotMultiplier` | float | 该 DoT 剩余抬升那一帧记下的增伤倍率（施加/刷新时的快照，KPI 观测层跨帧记录） |
| `ragingRemainingMs` / `battleVoiceRemainingMs` / `radiantFinaleRemainingMs` | long | 三件爆发 buff 剩余 |
| `radiantFinaleStacks` | int | 光明神层数（尾声消耗档） |
| `hasHawksEye` / `hasBarrage` | bool | 两种 proc 在身 |
| `hasBlastReady` / `hasResonantReady` / `hasEncoreReady` | bool | 三种武器技能 proc 就绪 |
| `encoreStacks` | int | 返场余音层数 |
| `hostileCount` | int | 目标附近敌对单位数 |
| `partyBuffActive` / `nextPartyBuffMs` | bool / long | 队友支援窗此刻是否开着 / 还有多久进下一个 |
| `gcdRemainingMs` | long | 决策期 GCD 剩余 |
| `remainingWeaveCapacity` | int | 决策期这一格还能插几发 oGCD |
| `inCombat` / `isDead` | bool | 战斗/死亡状态 |
| `hasGcd` / `hasOgcd` | bool | **最近一次决策**两条 lane 有没有给出候选（lane 没跑的帧沿用上一次；不是这一帧的实时事实） |
| `gcdCandidate` / `ogcdCandidate` | enum? | 最高分候选；没有为 `null` |
| `gcdScore` / `ogcdScore` | float | 最高分 |
| `forcedIdleMs` / `invulnerableMs` | long | 世界累计的被迫空转 / 伤害作废毫秒 |

## 动作行（`BardKpiActionSample`）

**每个 `BardActions` 条目每帧一行**（28 行），不只采被选中的那一发；行序 = `BardAction` 枚举序。

| 字段 | 类型 | 含义 |
|---|---|---|
| `ready` | bool | 决策期这一发是否就绪（复唱/资源/等级/动画锁/前提全过） |
| `cooldownRemainingMs` | float | 决策期单层剩余复唱 |
| `charges` / `maxCharges` | int | 世界此刻的充能层数 / 表声明上限 |
| `recastMs` | float | 世界的**有效单层复唱**（含动作速度/诗心加速，不从静态表反算） |

# 计算器的输入

| 输入 | 来源 | 缺了怎么办 |
|---|---|---|
| `scenario` / `schedule` / `durationMs` | 这一场的场景与时间轴 | 永远有 |
| `activeMs` / `forcedIdleMs` / `invulnerableMs` | 世界累计账 | 永远有 |
| `dotUptime` | 世界 DoT ledger（[EpisodeResult](../../tools/AEAssist4.BardAI.Trainer/EpisodeResult.cs) 的 `DotUptime`） | 永远有 |
| `wastedBurstMs` / `controlViolations` | 同一份 episode 结果 | 永远有 |
| `trace` | 成功提交（时刻 / 动作 id / 是否 GCD） | 永远有；空场次合法 |
| `blockedActions` | 本场被控制关掉的动作位图（序号 = `BardAction`） | 空 = 没有外部控制；空转类与首发类指标必须跳过这些动作 |
| `frames` / `actions` | 采样集 | 手写/重放臂不产出采样，装配处直接拒绝（`eval kpi` 只跑 AI 策略）；采样不足 2 帧时所有本来可测的指标写 `untested` |
| `truncated` / `gapCount` / `maxGapMs` | 采样集 | `truncated` = 只在截断点之前计算；后两项是发布器整帧跳过的次数与最大间隔，报告标出 |

**帧下标与 `dt`**：`dt(f) = frames[f+1].atMs − frames[f].atMs`，最后一帧 `dt = 0`。积分类指标只用 `dt`，不使用名义步长。

**有效时长与被迫空转**：`forced(f) = max(0, frames[f+1].forcedIdleMs − frames[f].forcedIdleMs)`，`activeDt(f) = dt(f) − forced(f)`。空转类指标只在 `activeDt` 上积（与 `activeMs` 同口径，被时间轴按住的时间不算空转）。

**按时刻取帧**：给定 trace 时刻 `t`，取「最后一个 `frame.atMs ≤ t` 的帧」；`t` 早于第一帧时取第 0 帧。窗口边界按采样分辨率 100 ms 取整，报告里标 `resolutionMs = 100`。

# 指标定义（v1）

方向 `higher` = 越大越好，`lower` = 越小越好，`report` = 只报读数不判优。单位与分母写死在下面；**同一指标不许在别处另立分母**。

## 原则 1：爆发与对齐

| id | 方向 | 单位 | 公式 / 分母 | v1 状态 |
|---|---|---|---|---|
| `burst-overlap-gcds` | higher | count | 三 buff 交叠窗内成功 GCD 数；每窗一条，报均值与 `shortfall = Σ max(0, expected − gcds)`，`expected = 7` | measured |
| `burst-window-actions` | lower | count | 每窗逐动作短缺合计（见下） | measured |
| `party-align-share` | higher | ratio | `Σ 威力(高威力 GCD ∧ partyBuffActive) / Σ 威力(高威力 GCD)`；高威力 = 基础威力 ≥ 600（爆破箭、共鸣箭、返场余音） | measured |
| `own-buff-align-share` | higher | ratio | 同上，条件换成 `ragingRemainingMs > 0` | measured |
| `muse-gcds` | higher | count | 每段 Army's Muse（10 秒状态）内的 GCD 数，期望 5 | **untested** |

- **交叠窗**：`ragingRemainingMs > 0 ∧ battleVoiceRemainingMs > 0 ∧ radiantFinaleRemainingMs > 0` 的极大连续帧段。窗起点 = 首帧 `atMs`，终点 = 末帧 `atMs + dt`。GCD 计入按 trace 的 `atMs ∈ [start, end)`。
- **8 GCD 变体**：xivanalysis 在窗内 Army's Muse 覆盖 ≥ 2 个 GCD 时期望 8；v1 **不判**（`muse-gcds` 未测的同一个缺口），`expected` 恒 7，报告单列这条未测项。
- **`burst-window-actions` 期望**：纷乱箭 1、伶牙俐齿 1、绝峰箭 1、爆破箭 1、返场余音 1、共鸣箭 1、九天连箭 ≥ 1、侧风诱导箭 1、碎心箭+死亡箭雨合计 3。**不跟踪辉煌箭**（它不在这一项的外部裁定里）。
- **两条豁免**（照 `evaluation.md` 与 xivanalysis 的 `BurstWindow.tsx`）：
  1. **开场窗**：`window.start ≤ 60 000 ms` 时，绝峰箭与爆破箭的期望各减 1（初窗没有量谱可花），下限 0；
  2. **收尾窗**：`durationMs − window.start ≤ 20 000 ms` 时，伶牙俐齿、纷乱箭、九天连箭、侧风诱导箭、共鸣箭、返场余音的期望各减 1，下限 0。爆破箭不在收尾豁免里。
- **GCD 计数口径**：`burst-overlap-gcds` 只数 GCD；`burst-window-actions` 的逐动作计数不分 lane（oGCD 也数）。

## 原则 2：空转

单位是「个」：累计等待毫秒 ÷ 该技能此刻的有效复唱。**有效复唱取世界读数**（动作行里的 `recastMs`），不用静态表反算。

| id | 方向 | 单位 | 公式 / 分母 | v1 状态 |
|---|---|---|---|---|
| `abc-uptime` | higher | ratio | `gcdSubmissions / Σ(activeDt / gcdRecastMs)`；`gcdRecastMs` = 该帧世界的有效 GCD 复唱（动作行里 Burst Shot 的 `recastMs`，含军神/Muse/诗心加速） | measured |
| `idle-free` | lower | casts | 四个自由技能 + 合计：`Σ activeDt / recastMs`，只在 `charges == maxCharges` 的帧上积 | measured |
| `idle-aligned` | lower | casts | 七个对齐技能 + 合计，公式同上；阈值只在有参考集时判，v1 不判 | measured（阈值 untested） |
| `empyreal-drift` | lower | count / ms | 相邻九天连箭的 `gap − 15000`，中间被迫空转 ≥ 15000 ms 时允许 4000；计 `> 2000 ms` 的次数与超出量合计 | measured（诊断） |
| `first-use-offset` | lower | count | 首发时刻超过上限的**被跟踪技能数**；逐技能的 `firstUseMs` 放 `perAction` | measured（诊断） |

- **`abc-uptime` 的分母**：逐帧积世界有效 GCD 复唱，不用静态 2500 ms，也不整段扣除歌/Muse 时长（那样会把歌段内的 GCD 从分子漏掉或把速度变化算成漏拍）。读数可以超过 1——超过是口径或执行的信号，不夹到 100 %。参考侧在 A5 用重放的 GCD 间隔推有效复唱，报告标 `approximate`。
- **自由技能**：九天连箭、侧风诱导箭、碎心箭、死亡箭雨。**对齐技能**：猛者、战斗之声、光明神、纷乱箭、三首歌。被本场控制关掉 / 禁用的动作**不计空转**（玩家按不出来，不是"本来可以按"）；它们也不进首发类指标。
- **`idle-free` 兜底门槛**：无参考集（`n < 10`）时退回合计 `< 1`；有参考集时判 `our ≤ R`。`idle-aligned` 的无参考兜底（「≤ 到下一个爆发窗起点的等待」）**v1 不实现**，只报读数。
- **`first-use-offset` 的上限**：九天连箭 4 000 ms、战斗之声/光明神 7 500 ms、猛者 2 500 ms、纷乱箭/侧风诱导箭 12 000 ms。没出手过的技能**不出逐动作行**（`perAction` 没有状态字段），也不计入违规数。
- **`empyreal-drift` 与 `first-use-offset` 是诊断线**，不单独判红；它们的读数随 `idle-free` 一起看。

## 原则 3：DoT

| id | 方向 | 单位 | 公式 / 分母 | v1 状态 |
|---|---|---|---|---|
| `dot-uptime` | higher | ratio | 世界 ledger：两条 DoT 的实际跳伤威力 / 理论满跳威力（分母扣免疫段） | measured |
| `dot-clip-per-min` | lower | seconds/min | 每次刷新时被裁掉的旧剩余之和 ÷ `activeMs / 60 000`；分档 10 / 15 / 20 s/min | measured |
| `dot-snapshot-net` | higher | potency | 逐次刷新、逐条在场的 DoT：`tickPotency × [15·M_new − n·M_old − (15 − n)] / M_new`，求和；`n = TicksLeft(oldRemaining)` | measured |

- **刷新的判定**：某条 DoT 的 `remainingMs` 在相邻两帧之间**抬升到满档附近**（新剩余 ≥ 44 000 ms；跳数只减不增，抬升就是施加/刷新，低于这一档的是换目标那类未满档跳升）。旧剩余取抬升前一帧的 `remainingMs`；两条 DoT 各自判，伶牙俐齿会同时抬升两条。
- **倍率**：`M_old` 取抬升前一帧的快照倍率，`M_new` 取抬升那一帧的快照倍率。快照由采样器在同一帧用 `BardDamageModel.CurrentMultiplier` 记下（剩余抬升 = 施加/刷新发生的帧），不读策略的延迟记录。跳过旧剩余为 0 的那条（那是「重新铺」，不是刷新）。
- **`dot-clip-per-min` 只当异常探测**：裁剪本身是常规操作，缺陷判据是 `dot-snapshot-net < 0`。
- **多目标边界**：帧行只带当前目标的 DoT 剩余；换目标会让剩余抬升，v1 会把它当成一次刷新。单目标轴（`eval kpi` 的四个默认场景）不受影响；多目标轴要等 C 阶段给帧行加目标身份后再用这两个指标。

## 原则 4：机制细节

| id | 方向 | 单位 | 公式 / 分母 | v1 状态 |
|---|---|---|---|---|
| `refulgent-proc-waste` | lower | count | `overwroteProc` + `droppedProc`（见下），各自门槛 0 | measured |
| `aoe-choice` | lower | count | `Targets ≥ 2` 且百首龙牙箭就绪时仍打爆发射击/辉煌箭的次数，门槛 0 | measured |
| `resource-waste` | report | count | 三项分报：绝峰箭时灵魂之声 < 80、完美音调时诗心 < 2、纷乱箭的 proc 没有被三种武器技能之一吃掉 | measured |
| `wasted-burst-ms` | lower | ms | 爆发开关的 buff 时长落在免疫窗里的毫秒（episode 结果） | measured |

- **`overwroteProc`**：`hasHawksEye` 为真时提交了一个**武器技能 GCD**，且不是辉煌箭。
- **`droppedProc`**：`hasHawksEye` 由真变假，且这期间没有辉煌箭提交。
- **`resource-waste` 不设单一门槛**，三项各自计数；完美音调按层数分桶报告。
- **纷乱箭的接续**：proc 持续 10 秒（xivanalysis `BARRAGE` duration 10 000）；下一格 GCD 必须是辉煌箭、影噬箭或爆破箭，否则记一次。10 秒内没有下一格且战斗在这 10 秒内结束 = 没有机会，不判。

## 原则 5：外部控制

| id | 方向 | 单位 | 公式 / 分母 | v1 状态 |
|---|---|---|---|---|
| `control-violations` | lower | count | 违反本场限制的提交次数，门槛 0（episode 结果） | measured |
| `control-blocked-gcds` | lower | count | 被关掉的类别在关闭期间「本来会出手」的次数 | **untested** |

- **为什么 `control-blocked-gcds` 未测**：它要求同一状态下的反事实（关掉时策略会选什么），采样集里没有第二条决策通道；v1 不虚构 0。

# 未测与近似（必须显式写出）

| 项 | 状态 | 原因 |
|---|---|---|
| `muse-gcds` | untested | Army's Muse 是 10 秒状态（id 1932），`BardState` 与 `SimulatedGaugeFieldId` 都没有它；用歌段或诗心层数代替会把 34 秒歌段当成 10 秒窗 |
| `burst-overlap-gcds` 的 8 GCD 变体 | untested | 同上 |
| `control-blocked-gcds` | untested | 需要反事实通道 |
| `idle-aligned` 的无参考兜底 | untested（阈值） | 「到下一个爆发窗起点的等待」不在采样面里；A6 有参考集后改用 `R` |
| `abc-uptime` 的参考侧 | approximate | 线上取世界的有效 GCD 复唱；参考侧在 A5 由重放的 GCD 间隔推，报告标注 |
| 多目标轴的 DoT 刷新判定 | approximate | 帧行只带**当前目标**的两条 DoT 剩余，不带目标身份；换当前目标造成的剩余抬升会被当成刷新。v1 的 `eval kpi` 默认四场都是单目标；多目标轴（C 阶段）之前不拿它判红 |
| 参考侧（FFLogs）读数 | 未接 | A5 用同一 `KpiInput` 形状重建；在它落地之前只报线上侧 |

**未测的写法**：`status = "untested"`，`value = null`，`detail` 写原因。**不许写 0**，也不许把近似值标成 measured。

# JSON 形状

`eval kpi --json=<path>` 落盘；同一份输入重复运行逐位相同（不含墙钟、路径、随机数）。

```json
{
  "schemaVersion": 1,
  "formulaVersion": "brd-kpi-v1",
  "tag": "a1",
  "episodes": [
    {
      "scenario": "free",
      "schedule": "free (no windows)",
      "durationMs": 150000,
      "activeMs": 150000,
      "forcedIdleMs": 0,
      "invulnerableMs": 0,
      "sampling": { "resolutionMs": 100, "frames": 1499, "truncated": false, "gapCount": 0, "maxGapMs": 100, "approximate": [] },
      "metrics": [
        { "id": "dot-uptime", "status": "measured", "value": 1.0, "unit": "ratio", "detail": "world DoT ledger" },
        { "id": "idle-free", "status": "measured", "value": 0.41, "unit": "casts", "detail": "actions=4 idleCasts=0.41" },
        { "id": "muse-gcds", "status": "untested", "value": null, "unit": "count", "detail": "Army's Muse is not exposed by BardState or the gauge fields." }
      ],
      "perAction": [
        { "metric": "idle-free", "action": "empyreal-arrow", "value": 0.12, "unit": "casts" },
        { "metric": "first-use-offset", "action": "empyreal-arrow", "value": 0, "unit": "ms" }
      ],
      "windows": [
        {
          "kind": "burst-overlap",
          "startMs": 5200,
          "endMs": 25200,
          "opening": true,
          "rushed": false,
          "gcds": 7,
          "expectedGcds": 7,
          "actions": { "blast-arrow": 1, "apex-arrow": 1, "heartbreak-shot+rain-of-death": 3 }
        }
      ],
      "untested": [
        { "id": "muse-gcds", "reason": "Army's Muse is not exposed by BardState or the gauge fields." }
      ]
    }
  ]
}
```

- `metrics[]` 每项必须有 `id / status / value / unit / detail`；`value` 仅当 `status = "measured"` 时非 `null`，`detail` 写这个数的分子分母或未测 / 不适用原因。
- `perAction[]` 的 `metric` 指它在 `metrics` 里的父指标（`idle-free` / `idle-aligned` / `first-use-offset` / `resource-waste`）。
- `windows[]` 只由爆发类指标产出；没有窗的场次是空数组，不是缺失。
- 打印表只在**显示层**取整；JSON 保留全精度。

# 不变式

1. **不进目标**：任何 KPI 值都不参与 `ObjectiveValue`、搜索、候选门或训练。KPI 只做门与审计。
2. **未测不补零**：`untested` 的价值在于它说「这条现在不能判」；补 0 会让门静默放行。
3. **同 seed 两次采样逐位相同**：世界无随机、采样无墙钟、帧按时间排序。
4. **参考侧同一计算器**：A5 从 FFLogs v2 事件 + 重放重建同一个 `KpiInput`，调用同一个 `BardKpiCalculator`；参考侧的复唱/充能是重放近似，报告里标 `approximate`，不用线上值顶替。
5. **门槛不在这里**：相对门槛 `R`（每副本、每指标、样本数、日期）由 A6 落 `artifacts/fflogs/reference*/thresholds-<version>.json` 并镜像进 `config/thresholds-<version>.json`；本文只定义指标与方向。
6. **口径改动要升版本**：分母、窗口、加权方式任一项变化 = `brd-kpi-v2`，旧读数保留并标旧版本。

# 不做什么

- 不在 JSON 里存逐帧原始采样（帧是训练器内存里的采样环；报告只存聚合与逐窗/逐技能行）。
- 不把 KPI 表做成第二条排序通道。
- 不用「我们自己的世界」当参考侧：参考侧必须来自日志事件或重放。
