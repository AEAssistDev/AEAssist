> 回答什么问题 / 读者 / 不回答什么：回答五原则 KPI 的**机读形状**——指标 id、公式、分母、采样时机、未测怎么写、JSON 字段；读者是改采集器、写报告、接相对门槛的人。不回答「为什么这么判」（见 [ai-acr/evaluation.md](../ai-acr/evaluation.md)）、不回答分数与读数（由命令现取）、不回答目标函数（见 [objective-v3.md](objective-v3.md)）。

> 状态：**v2**。`schemaVersion = 2`，`formulaVersion = "brd-kpi-v2"`。文件名保留 `brd-kpi-v1.md` 只因为它是被代码注释与跨文档引用的稳定链接；正文以 v2 为准。人读定义与外部裁定在 [ai-acr/evaluation.md](../ai-acr/evaluation.md)；本文只把同一批指标钉成可解析的字段。公式版本只随**定义**（分母、窗口、加权方式）变，不随实现重构变；`schemaVersion` 随 JSON 字段形状变（v2 起顶层带 `formulaHash`）。

# v2 变更（2026-11-09）

- **`idle-free` / `idle-aligned` / `dot-snapshot-net` 改成按有效分钟归一**（单位 `casts/min`、`potency/min`）。v1 是整场积分：读数与 episode 的有效时长一起涨，长场景天然更差。参考侧的 20 份 parse 时长散在 384–573 秒，同一公式下 `R` 是混合时长的均值；把我们的固定场景与它比，长短差被当成了执行差（m2s 573 s 对参考均值 466–549 s）。归一后 m2s `idle-aligned[armys-paeon]` 从 1.004 降到 0.105（CI 上界 0.1092），与本轮其他长场景读数可比。
- 归一用**有效时长**（`activeMs`，已扣不可选中段），分母 `activeMs / 60 000`；`activeMs <= 0` 时整条指标 `NotApplicable`，不补 0。
- `cd-skill-coverage` 不受影响：它的分子（实际施放）与分母（实际施放 + 满层空转）同量纲，继续用未归一的空转积分。
- 定义变了，`formulaHash` 随之下变（unit 是三元组的一部分）：v2 时为 `fb242ff7e92c00c044adb13f4d981b30254f02ca77af54ab58681b8d6cd99d93`（v2.1 追加 `action-potency` 后现为 `283c8a1d…`，见上节）；`config/thresholds-7.5.json` 已按 `brd-kpi-v2` 重生成（`eval kpi-reference` → `eval kpi-thresholds`），旧读数保留为旧版本。

# v2.1 追加（2026-11-20）

- **新增 `action-potency`**（`report` / `potency`）：执行侧把 trace 里每个成功提交的动作按 `BardActions.Of(action).BasePotency` 累加，逐动作行分列。它补的是「KPI 读数转正、但世界结算威力没涨」时缺的那一问——这一场到底按了多少有效输出，还是只换了结算口径。
- 指标面变了，`formulaHash` 从 `fb242ff7…` 变为 `283c8a1d9ffb3139186c63a95543c19409d29a06839730e44d2d8858c4ae454f`；`reference-summary.json` 与 `config/thresholds-7.5.json` 已同批按 `brd-kpi-v2` 重生成（2026-11-20）。分母、窗口、加权方式都没动，所以 `formulaVersion` 不升版；只追加一条报告类读数，不改已有算术。
- **行为不变已核**：重跑 `eval scenario --sets=reference,reference-101,reference-102 --copies=20`，`R` 中位 1.0313307604260062 / 1.087501772913659 / 1.0786600518783054（`PolicyPotency` 1 656 505 / 2 313 530 / 2 134 555），与 `f849d9a9` 后的现行三轴一致——只加观测，执行面逐位不变。`after-p21.json` 是 `f849d9a9` 之前的旧基线，不与本行并排比。**历史记录**：本行的三轴 R 中位是 2026-11-20 的行为不变核对读数；2026-11-23 S1 状态落地换代（`negative-results.md`「S7」）改了世界时序，这条绝对读数整体作废、不与换代后并排比，换代后现取的三轴 R 中位见 `artifacts/reports/scenario/landing-delay.json`（1.0493 / 1.1041 / 1.083）。

# 一句话

一场 episode 一份 KPI 记录：逐帧采到策略当时看到的事实，再由**同一个计算器**折成五原则读数 + 一条执行侧审计行。记录只做门与审计，**不进训练目标**（`fitness = WeightedPotency / max(1, ActiveMs) × 120_000`，见 [objective-v3.md](objective-v3.md)）；24 条代理 KPI 全为 `judge = none`，不判红。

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
| `buff-covered-gcds` | higher | count | 基础威力 ≥ 200 的 GCD 中，施放帧处于自身任一爆发 buff（猛者 / 战斗之声 / 光明神任一在身）内的次数；不计队伍支援窗（世界的窗口是合成相位，日志是真团辅，两侧不同源） | measured（基线：自身 buff 口径，两侧可比，判据 higher 按指标比） |
| `buff-covered-ogcds` | higher | count | 同上，只数 oGCD | measured（判据 higher 按指标比） |

- **对齐比是集中度，不是覆盖率**：`party-align-share` 与 `own-buff-align-share` 的分母是整场所有高威力 GCD 的威力之和，不受窗数与窗内格数约束。少打一枚高威力 GCD（分母变小）或把它挪进窗内（分子变大）都会抬高读数，两者不等价。判读时必须连同 `casts`、分子分母绝对值一起看，单看比值会把"少打"误读成"对齐变好"。
- **交叠窗**：`ragingRemainingMs > 0 ∧ battleVoiceRemainingMs > 0 ∧ radiantFinaleRemainingMs > 0` 的极大连续帧段。窗起点 = 首帧 `atMs`，终点 = 末帧 `atMs + dt`。GCD 计入按 trace 的 `atMs ∈ [start, end)`。
- **8 GCD 变体**：xivanalysis 在窗内 Army's Muse 覆盖 ≥ 2 个 GCD 时期望 8；v1 **不判**（`muse-gcds` 未测的同一个缺口），`expected` 恒 7，报告单列这条未测项。
- **`burst-window-actions` 期望**：纷乱箭 1、伶牙俐齿 1、绝峰箭 1、爆破箭 1、返场余音 1、共鸣箭 1、九天连箭 ≥ 1、侧风诱导箭 1、碎心箭+死亡箭雨合计 3。**不跟踪辉煌箭**（它不在这一项的外部裁定里）。
- **两条豁免**（照 `evaluation.md` 与 xivanalysis 的 `BurstWindow.tsx`）：
  1. **开场窗**：`window.start ≤ 60 000 ms` 时，绝峰箭与爆破箭的期望各减 1（初窗没有量谱可花），下限 0；
  2. **收尾窗**：`durationMs − window.start ≤ 20 000 ms` 时，伶牙俐齿、纷乱箭、九天连箭、侧风诱导箭、共鸣箭、返场余音的期望各减 1，下限 0。爆破箭不在收尾豁免里。
- **GCD 计数口径**：`burst-overlap-gcds` 只数 GCD；`burst-window-actions` 的逐动作计数不分 lane（oGCD 也数）。

## 原则 2：空转

单位是「次/分」：累计等待毫秒 ÷ 该技能此刻的有效复唱，再 ÷ 有效分钟。**有效复唱取世界读数**（动作行里的 `recastMs`），不用静态表反算。

| id | 方向 | 单位 | 公式 / 分母 | v2 状态 |
|---|---|---|---|---|
| `abc-uptime` | higher | ratio | `gcdSubmissions / Σ(activeDt / gcdRecastMs)`；`gcdRecastMs` = 该帧世界的有效 GCD 复唱（动作行里 Burst Shot 的 `recastMs`，含军神/Muse/诗心加速） | measured |
| `idle-free` | lower | casts/min | 四个自由技能 + 合计：`(Σ activeDt / recastMs) / (activeMs / 60 000)`，只在 `charges == maxCharges` 且**手上还有可打目标**（`hostileCount > 0`）的帧上积 | measured |
| `idle-aligned` | lower | casts/min | 七个对齐技能 + 合计，公式同上（对齐技能都是自施，不看目标数）；阈值只在有参考集时判，v1 不判 | measured（阈值 untested） |
| `cd-skill-coverage` | higher | ratio | 独立 CD 技能（自由 4 + 对齐 7，见下）的覆盖率 = `Σ 实际施放 / (Σ 实际施放 + Σ 满层空转)`；满层空转与 `idle-free` / `idle-aligned` 同一积分（**不归一**，分子分母同量纲）；逐动作行 = 该技能自己的覆盖率，分母为 0 不出行 | measured |
| `empyreal-drift` | lower | count / ms | 相邻九天连箭的 `gap − 15000`，中间被迫空转 ≥ 15000 ms 时允许 4000；计 `> 2000 ms` 的次数与超出量合计 | measured（诊断） |
| `first-use-offset` | lower | count | 首发时刻超过上限的**被跟踪技能数**；逐技能的 `firstUseMs` 放 `perAction` | measured（诊断） |

- **`abc-uptime` 的分母**：逐帧积世界有效 GCD 复唱，不用静态 2500 ms，也不整段扣除歌/Muse 时长（那样会把歌段内的 GCD 从分子漏掉或把速度变化算成漏拍）。读数可以超过 1——超过是口径或执行的信号，不夹到 100 %。参考侧在 A5 用重放的 GCD 间隔推有效复唱，报告标 `approximate`。
- **自由技能**：九天连箭、侧风诱导箭、碎心箭、死亡箭雨。**对齐技能**：猛者、战斗之声、光明神、纷乱箭、三首歌。被本场控制关掉 / 禁用的动作**不计空转**（玩家按不出来，不是"本来可以按"）；它们也不进首发类指标。
- **没有可打目标时不算空转**：自由四项都要敌对目标，`hostileCount == 0` 的帧按不出去，不计 `idle-free`；对齐七项都是自施，照常记。这条与「被时间轴按住不算」同义：m2s 的两个焦点目标各有自己的可选中区间（`Schedules/m2s.json` 的 `targets[].targetable`），并集里有 53 秒 + 11 秒空档，而时间轴的 `segments` 只标了其中 27.4 秒；不排掉这三段，`idle-free[empyreal]` 会把"按不出去"记成"转好了没按"（5.29 vs 参考 1.371）。参考侧 FFLogs 不发布目标数，除被迫空转外一律按"有目标"重放（`BardReferenceKpiInputBuilder`）。

- **`idle-free` 兜底门槛**：无参考集（`n < 10`）时退回合计 `< 1`；有参考集时判 `our ≤ R`。`idle-aligned` 的无参考兜底（「≤ 到下一个爆发窗起点的等待」）**v1 不实现**，只报读数。
- **`first-use-offset` 的上限**：九天连箭 4 000 ms、战斗之声/光明神 7 500 ms、猛者 2 500 ms、纷乱箭/侧风诱导箭 12 000 ms。没出手过的技能**不出逐动作行**（`perAction` 没有状态字段），也不计入违规数。
- **`empyreal-drift` 与 `first-use-offset` 是诊断线**，不单独判红；它们的读数随 `idle-free` 一起看。

## 原则 3：DoT

| id | 方向 | 单位 | 公式 / 分母 | v1 状态 |
|---|---|---|---|---|
| `dot-uptime` | higher | ratio | 世界 ledger：两条 DoT 的实际跳伤威力 / 理论满跳威力（分母扣免疫段与**不可选中**段） | measured |
| `dot-clip-per-min` | lower | seconds/min | 每次刷新时被裁掉的旧剩余之和 ÷ `activeMs / 60 000`；分档 10 / 15 / 20 s/min | measured |
| `dot-snapshot-net` | higher | potency/min | 逐次刷新、逐条在场的 DoT：`tickPotency × [15·M_new − n·M_old − (15 − n)] / M_new`，求和后 ÷ `activeMs / 60 000`；`n = TicksLeft(oldRemaining)` | measured |
| `dot-casts` | report | count | 三个 DoT 动作（烈毒咬箭 / 狂风蚀箭 / 伶牙俐齿）的施放次数；detail 拆出落在增益内的次数；逐动作行分列三者 | measured（只报，不判） |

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

## 审计面：执行侧累积

| id | 方向 | 单位 | 公式 / 分母 | v2 状态 |
|---|---|---|---|---|
| `action-potency` | report | potency | trace 里每个**成功提交**的动作按 `BardActions.Of(action).BasePotency` 累加；逐动作行分列各动作的累计值 | measured（只报，不判） |

- **口径**：这是「按出去的动作表基础威力」，不是伤害。不含 DoT 跳伤、自身 / 团队增伤、暴击 / 直击、AoE 溅射；分档动作只按基础档（绝峰箭恒 140，不按灵魂之声线性放大），因此不能拿它当 `TotalPotency` 的替代或分解。
- **映射**：按 `TryFindByCanonicalId` 把 trace 的动作 id 映到 `BardAction`；表外动作（药水 / 道具）只计入 detail 的 `unknown`，不进总值。两侧 trace 都能映射，所以这一行是跨侧可比的。
- **累计值随战斗时长增长**：`direction = report`，KPI 门不判；参考集的 `R` 只作读数，不单独比长短。要跨场比就先除以有效分钟（与 `dot-snapshot-net` 同一思路），但本行保留原始累计，便于对明细。
- **分工**：世界结算侧看 `EpisodeResult.TotalPotency` / `DirectPotency`；这一行看执行量。两行一起读，才能区分「多按了动作」与「同样的动作结算得更多」。
- **容量**：trace 上限 2048 次提交（`BardEpisodeRunner.TraceCapacity`）；超过后不再记录，本行会低估，与其余依赖 trace 的指标同一边界。

# 参考侧输入（A5）

同一份计算器、同一个 `BardKpiInput` 形状，输入改由**FFLogs v2 事件 + 重放**铺出来：不建世界、不跑 KPI 采样器、不读 `Output/`。命令 `eval kpi-reference`。

## 数据与定位

- 序列：`artifacts/fflogs/<set>/reference-sequences.jsonl`（一行一条 parse，按 `rank`）。三个集：`reference`（lindwurm 老集）、`reference-101`、`reference-102`。
- 缓存：`artifacts/fflogs/**/<reportCode>/f<fightId>/{meta.json,actors.json,events.jsonl}`。三个根都在用（纯 `v2`、`v2-101-a<actor>.<code>`、`v2-102-a<actor>.<code>`），所以定位器**递归枚举** `<reportCode>/f<fightId>`，不假设只有一层。
- **目录名不可信**：`v2-101-a<actor>` 里的 actor 只是下载参数，同一份报告同一场可能有多份缓存，其中有的诗人 actor 是错的（0 条 cast）。定位器对每个 meta 对得上的候选做**序列身份校验**：把候选诗人 actor 的 `cast` 建成 `(floor((timestamp − startTime)/100), ability.guid)` 集合，数序列里 `gcd`/`ogcd` 行命中多少，命中率 **≥ 99 %** 才算同一份数据；多个候选都过时按命中率降序、相对路径升序取第一个。
- **诗人 actor 不止 `meta.bardActorId` 一个候选**：同一份报告里可能有两个诗人，`meta` 那个可能没有 cast（`reference` 的 rank 18 就是：`meta.bardActorId=9` 一条 cast 都没有，真正在打的是 `actors.json` 里的 241）。定位器遍历 `meta.bardActorId` 与 `actors.json` 中所有 `subType == "Bard"` 的 id，各自做一次身份校验，取命中率最高的那个（并列时 meta 优先），并把 `bardActorId` 与 `pickedFrom=meta|actors` 记进读数与控制台行。
- 跳过原因分三种，逐条落在汇总 JSON 的 `skipped[]`：`no v2 cache under the data root`（没有 meta 对得上的目录）、`cached dataset has no cast events for bardActorId=<n>`（缓存里所有候选诗人都没有 cast）、`no cached v2 dataset matches the reference sequence`（有 cast 但动作序列对不上）。
- 其余跳过条件：非击杀（`kill=false`）、诗人在战斗中死过、没有能映射到 `BardAction` 的 GCD、GCD 间隔样本 < 10（估不出复唱）。

## 帧网格与输入面

- 帧时刻 `0, 100, 200, …, DurationMs`；**末帧必须落在 `DurationMs`**（不整除 100 时它是额外一帧）。`truncated = false`、`gapCount = 0`、`maxGapMs = 100`。
- `ForcedIdleMs` 是**累计值**（计算器用相邻帧差分）。**被迫空转 = 没有任何 boss 可选中 ∧ 这段时间诗人一个 GCD 都没打**：只满足前者的是"boss 撤退、adds 可打"，玩家照常输出，不算停手（与 [evaluation.md](../ai-acr/evaluation.md) 的"停手 = 不可选中 + 锁行动"同口径；参考侧只有"不可选中"可观测，所以再加"零 GCD"这个必要条件）。逐帧网格取 100 ms 对齐、合并相邻段。
- `ActiveMs = DurationMs − Σ forcedIdleMs`。
- 爆发三 buff 的 `*RemainingMs`：落在对应 span 内时 = `span.EndMs − AtMs`，否则 0；`HasHawksEye` = 落在鹰眼 span 内。span 由 `targetID == 诗人` 的 `applybuff`/`refreshbuff` 开、`removebuff` 关；没有 `removebuff` 时用事件带的 `duration`（缺字段才回落到常量，并记 `readings`）。
- **爆发 buff 的投影差校正**：FFLogs 的 `applybuff` 比触发它的 `cast` 晚 0.5–1.3 s，而 GCD 用的是 `cast` 时刻——不校正整窗后移、窗内多算一发。每个 buff 用 `median(apply 时刻 − 最近一次对应 cast 的时刻)`（只取 |lag| ≤ 1500 ms 的样本；样本 < 3 时取 0 并记 `readings` 的 `burstLag … samples=`）把 span 的起止一起平移；三个触发动作是猛者 101 / 战斗之声 118 / 光明神 25785。
- 两条 DoT 的 `*RemainingMs`：span 由诗人对**本场 boss** 的 `applydebuff`/`refreshdebuff`（`时刻 + duration`，缺失 45 000）开、`removedebuff` 提前关。**段的终点不夹到战斗结束**（覆盖率那边自己夹）：最后 45 s 里的刷新若被夹到 `DurationMs`，帧上剩余会掉到 44 000 以下，计算器就认不出这是一次刷新。帧上的剩余只跟**主目标**（本场施加次数最多的那个 boss，并列取 id 小的）：双目标场次里两个 boss 交替续 DoT，两边都摊进帧会把另一边的施加算成"提前刷新"。
- **DoT 快照倍率**：每段施加从它自己的跳伤事件里取 `multiplier`——优先取 `[施加, 施加 + 3 s]` 内的中位数，其次整段中位数，都没有则 1.0 并计一次回落（`readings` 的 `snapshotFallbacks`）。实测同一段内恒定、切段点与 `applydebuff` 对齐，与世界的 `BardDamageModel.CurrentMultiplier` 是同类量（都含猛者 / 团辅 / 药）。
- 拿不到或不该用的字段一律中性值并**掩码**：歌 / 量谱 / 尾声 / proc / 目标数 / 团队窗 / 决策面（`HasGcd` 等）填 0 或 false，`Song` = `None`，`InCombat = true`、`IsDead = false`、两个候选 = `null`。`PartyBuffActive` 恒 false、`HostileCount` 恒 0、`SoulVoice`/`Repertoire` 恒 0。
- 动作行（每帧 28 行）：`MaxCharges` 与 oGCD 的 `RecastMs` 取 `BardActions` 的静态表；**所有 GCD 行的 `RecastMs` 用逐帧的局部复唱**——取跨越该帧的那一对相邻 GCD 的间隔（1500–3500 ms 之外回落到本场正常间隔的中位数，中位数再夹到 1800–2800）。充能按施法序列逐帧重放：每帧先补 `AtMs` 前完成的充能，再消耗 `castAt ≤ AtMs` 的施法；`Ready = Charges > 0 && CooldownRemainingMs ≤ 0`。
- **施法永远要消耗**：`charges == 0` 时按"这一发确实打了"处理（层数保持 0、复唱从这一发起算），不把这一发丢掉——丢掉会让这段一直停在满层、凭空记出整段空转。这类到达会记 `castReplayDropped`：静态复唱表**没有**建模"诗心对碎心箭 / 死亡箭雨复唱 −7.5 s"，所以它在这批数据上不是 0（101 平均每份 ~40 次，绝大多数是碎心箭），命令逐份打一行 stderr、并进 `readings`；它**不再**影响层数（丢发作废的旧行为已删）。

## 掩码（拿不到就 untested，不补 0）

| 指标 | 原因 |
|---|---|
| `abc-uptime` | `the log does not carry the game's effective GCD recast; inferring it from the player's own GCD intervals makes abc self-referential (a steady 3.4 s cadence reads 1.0). Reconstructing it needs the skill-speed / haste model (C stage)` |
| `burst-overlap-gcds` | `the reference buff span measures 13.5-18.6 s in these parses (not a fixed 20 s) and holds up to 8 GCDs at 2.49 s, while the contract's expected=7 (the 8-GCD variant is untested) and the world's 17.5 s effective window make a cross-side comparison a definition gap, not a reading (B-stage window faithfulness owns this)` |
| `party-align-share` | `the world's party-support window is one uniform synthetic window (player damage x1.15 over [5 s, 25 s) every 120 s, SimulatedPartySpec.Default); v2 logs carry real party buffs, so the two are not the same quantity (negative-results.md section 18)` |
| `aoe-choice` | `HostileCount is not in the v2 event stream; target counting is C1/C2 work` |
| `resource-waste` | `the gauge fields (data1..4 of the gaugeupdate stream) are not decoded yet, so Soul Voice and Repertoire at cast time are unavailable (B2 owns the decode)` |
| `wasted-burst-ms` | `the world's ledger counts the scenario's synthetic immune windows; v2 exposes targetability, not immunity` |
| `control-violations` | `v2 events have no external-control surface` |
| `refulgent-proc-waste` | `the v1 overwrote rule counts any non-consuming GCD cast while Hawk's Eye is up, which is not waste; this metric needs a definition fix before it can be thresholded` |

`muse-gcds` 不掩码（本来两侧都 `untested`），但参考侧的未测清单补一句：日志里其实有 Army's Muse（1932），世界侧读不到，单侧读数不能当门槛。合计：24 条指标里 **14 条 measured**（`burst-window-actions` / `own-buff-align-share` / `buff-covered-gcds` / `buff-covered-ogcds` / `idle-free` / `idle-aligned` / `cd-skill-coverage` / `empyreal-drift` / `first-use-offset` / `dot-uptime` / `dot-clip-per-min` / `dot-snapshot-net` / `dot-casts` / `action-potency`）、**8 条掩码**（与 v3 相同的 8 条）、`muse-gcds` 与 `control-blocked-gcds` 本来就 untested。掩码只改状态与 detail，**不动 id / direction / unit**，所以两侧的 `formulaHash` 仍然相等（见「产物」）。

## 近似（逐字进报告的 `sampling.approximate`）

- `reference gcd recast is the observed GCD interval that spans each frame (clamped to 1500-3500 ms), with the fight's median as fallback; the world integrates the effective recast per frame`
- `reference action charges are replayed from the cast sequence with the static recast table; the world reads live charges`
- `reference DoT remaining comes from applydebuff/refreshdebuff/removedebuff spans; the world reads the live aura clock`
- `reference forced idle is "no boss targetable" windows; the world also counts timeline action locks and deaths`

## 读数怎么用

- **`idle-free` 的指标级读数在真副本上被"本场不该按的技能"占住**：`rain-of-death`（117，3 充能 / 15 s）在 `reference-101` 那批**单体** parse 里几乎不按（与碎心箭同格、威力更低），它的"满层等待"占 `idle-free` 总量的大头（30.0 / 32.1）。这不是失误——**指标级 `R` 不可比，要判空转必须逐动作比**（汇总 JSON 的 `perAction` 就是为此留的）。`reference-102` 是 20/20 双 boss，死亡箭雨每份 12–34 发，这项在那边正常。
- **动作行是逐动作独立重放的，不模拟复唱组共享**：世界里 `heartbreak-shot`（36975）与 `rain-of-death`（117）共用一组充能（`RecastGroup = 9`），而且碎心箭那一组每吃一次诗心就减 7 500 ms 复唱；参考侧各算各的、且只用静态 15 s。所以这一对（以及任何受 proc 加速的动作）的逐动作读数**不可跨侧比**，参考侧把它们记成偏高的满层等待。其余被跟踪动作各有自己的复唱组，逐动作可比。
- `dot-uptime` 的分子是两条 DoT 在**任意 boss** 身上的并集覆盖，分子与分母都扣**不可选中**的并集（boss 不在时 DoT 也不可能跳）；**不能用被迫空转当排除集**——"boss 撤退、诗人在打 adds" 的那几十秒会被算成漏挂。adds 身上的 DoT 不算覆盖，多目标场次读数偏低。剩余缺口是真实损失：起手前 2 s、boss 回来后重新上 DoT 的 0–6 s、以及战斗中 `removedebuff` 把两条 DoT 一起清掉（debuff 清除机制）后 8–10 s 才补。
- `dot-clip-per-min` 的"刷新"判据是帧上剩余抬升（同 [原则 3](#原则-3dot)）；参考侧的剩余只跟主目标，所以它是"主目标上的裁剪"。**末段的刷新也算**（DoT 段不夹到战斗结束，见上节）。
- `dot-snapshot-net` 的倍率来自跳伤事件的 `multiplier`（同段恒定），所以它和世界侧是同类量；`drop` 的判定同 [原则 3](#原则-3dot)。
- `burst-window-actions` 的窗边界已按 cast 的时钟平移（见上节 `burstLag`）；`burst-overlap-gcds` 在参考侧仍被掩码：实测 buff 段 13.5–18.6 s（不是固定 20 s），在 2.49 s GCD 下最长能装 8 发，契约的 `expected=7` 与世界的 17.5 s 有效窗让"跨侧比"变成定义差而不是读数。
- `abc-uptime` 在参考侧被掩码：用玩家自己的 GCD 间隔反推"有效复唱"是**自指**（稳定 3.4 s 一发的节奏也会读成 1.0，实测 46/46 落在 0.9794–1.0049、17 份 > 1）。控制台行仍打印这个值（诊断用），但它不进 `metrics` 的 measured。
- `action-potency` **两侧都 measured**：trace 只含映射到 `BardAction` 的 GCD / oGCD 提交，参考侧与线上侧走同一张动作表。参考集的 `R` 只作读数（`direction = report`）；比较执行量时看逐动作行，不要拿累计总值直接比不同时长的副本。

## 产物

- 逐份：`<root>/<set>/kpi-<reportCode>-f<fightId>.json`（`BardKpiJson`，`schemaVersion = 2`，tag = `a5-<set>`）。只落 measured 的 parse。
- 汇总：`--json`（默认 `artifacts/reports/kpi/reference-summary.json`，schema `brd-kpi-reference-summary`、version 2）。字段：`schema / version / formulaVersion / formulaHash / resolutionMs / sets[]`；每个集 `name / parses / considered / measured / missing / skipped[] / metrics[] / perAction[]`。`parses` 是序列总条数、`considered` 是 `--limit` 之后实际跑过的条数、`missing = parses − measured`（**含没跑的**，所以 `--require-full --limit=1` 不会假绿）、`skipped[]` 只列跑过且跳过的。`metrics[]` 按契约顺序，每行 `id / unit / direction / n / measured / untested / notApplicable / mean / min / max / median / p10 / p90 / values[]`（`n` 只数 measured；`n = 0` 时统计量是 null、`values` 是空数组；浮点按 6 位取整；`p10/p90` 用 nearest-rank）。`perAction[]` 先按指标顺序、再按动作键 ordinal，每行 `metric / action / unit / n / mean / min / max / median / p10 / p90 / values[]`。**version 2 起带 `values`**：逐份 measured 值（升序、6 位取整），是相对门槛 bootstrap 的**唯一**样本来源——不许从均值或分位数反推假样本。
- **`formulaHash`**：`sha256(formulaVersion + 每个指标的 "\n" + id + "|" + direction + "|" + unit)`（direction 取枚举名 `Higher`/`Lower`/`Report`，按报告顺序）的小写十六进制。它证明的是**行集一致**（同 id / direction / unit 三元组），**不证明算术同源**——算术同源由"两侧都调同一个 `BardKpiCalculator`"保证。同一批 parse 之间出现两个哈希 = 装配 bug，命令当场抛。
- **证据（readings）只在内存里**：`BardReferenceKpiFacts.Readings` 逐条记录证据等级（哪个缓存、命中率、采信的诗人 actor、burstLag、DoT 覆盖 / 跳数 / 快照回落、不可选中窗），**不写进 JSON**；其中身份三项与 `droppedCasts` 同时打进控制台行 / stderr，A3 的"每个数可追到哪一场"靠 `report`+`f`+`cache`+`hitRate`+`bard` 这一行。
- 退出码：任何集 `measured = 0` → 2；`--require-full` 且 `missing > 0` → 1；否则 0。
- **base 集（`reference`，lindwurm）20/20**：20 条序列都有 v2 缓存（rank 1 在 `v2-www/`，其余 19 条在 `v2/`），身份校验命中率都是 1；rank 18 的诗人 actor 取自 `actors.json` 的 241（`meta.bardActorId=9` 没有 cast）。命令报 `set=reference parses=20 measured=20 missing=0`、`skipped[]` 为空，`--require-full` 的退出码 0。


# 未测与近似（必须显式写出）

| 项 | 状态 | 原因 |
|---|---|---|
| `muse-gcds` | untested | Army's Muse 是 10 秒状态（id 1932），`BardState` 与 `SimulatedGaugeFieldId` 都没有它；用歌段或诗心层数代替会把 34 秒歌段当成 10 秒窗 |
| `burst-overlap-gcds` 的 8 GCD 变体 | untested | 同上 |
| `control-blocked-gcds` | untested | 需要反事实通道 |
| `idle-aligned` 的无参考兜底 | untested（阈值） | 「到下一个爆发窗起点的等待」不在采样面里；A6 有参考集后改用 `R` |
| `abc-uptime` 的参考侧 | untested（掩码） | 用玩家自己的 GCD 间隔反推有效复唱是自指（稳定 3.4 s 一发也读 1.0）；要重建得先有技能速度 / 加速模型（C 阶段）。线上侧不受影响 |
| 多目标轴的 DoT 刷新判定 | approximate | 帧行只带**当前目标**的两条 DoT 剩余，不带目标身份；换当前目标造成的剩余抬升会被当成刷新。v1 的 `eval kpi` 默认四场都是单目标；多目标轴（C 阶段）之前不拿它判红。参考侧的帧只跟"施加次数最多的那个 boss"（主目标），见「参考侧输入（A5）」 |
| 参考侧（FFLogs）读数 | 已接 | A5：v2 事件 + 重放铺同一 `BardKpiInput` 形状、调同一个计算器。参考侧拿不到的事实逐条掩码成 `untested`（见下节），不补 0 |

**未测的写法**：`status = "untested"`，`value = null`，`detail` 写原因。**不许写 0**，也不许把近似值标成 measured。

# JSON 形状

`eval kpi --json=<path>` 落盘（参考侧是 `eval kpi-reference --json=<path>`，逐份报告同一形状）；同一份输入重复运行逐位相同（不含墙钟、路径、随机数）。

```json
{
  "schemaVersion": 2,
  "formulaVersion": "brd-kpi-v1",
  "formulaHash": "39ed2a07dbe6c4aae74c85e8696b1c945e7008716b4e3fe254fe91407af7bc06",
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
- `formulaHash` 只在顶层：`sha256(formulaVersion + 每个指标的 "\n" + id + "|" + direction + "|" + unit)`（按报告顺序）的小写十六进制；参考侧与线上侧必须相等（见「参考侧输入（A5）」）。
- `perAction[]` 的 `metric` 指它在 `metrics` 里的父指标（`idle-free` / `idle-aligned` / `first-use-offset` / `resource-waste` / `dot-*` / `cd-skill-coverage` / `action-potency`）。
- `windows[]` 只由爆发类指标产出；没有窗的场次是空数组，不是缺失。
- 打印表只在**显示层**取整；JSON 保留全精度。

# 不变式

1. **不进目标**：任何 KPI 值都不参与 `ObjectiveValue`、搜索、候选门或训练。KPI 只做门与审计。
2. **未测不补零**：`untested` 的价值在于它说「这条现在不能判」；补 0 会让门静默放行。
3. **同 seed 两次采样逐位相同**：世界无随机、采样无墙钟、帧按时间排序。
4. **参考侧同一计算器**：参考侧从 FFLogs v2 事件 + 重放重建同一个 `BardKpiInput`，调用同一个 `BardKpiCalculator`；参考侧的复唱/充能是重放近似，报告里标 `approximate`，不用线上值顶替。拿不到的事实掩码成 `untested`（见「参考侧输入（A5）」），不补 0。
5. **门槛不在这里**：相对门槛 `R`（每副本、每指标、样本数、日期）由 A6 落 `artifacts/reports/kpi/thresholds-<version>.json`（一份文件含三个副本）并镜像进 `config/thresholds-<version>.json`，字段与规则见 [brd-thresholds-v1.md](brd-thresholds-v1.md)；本文只定义指标与方向。
6. **口径改动要升版本**：分母、窗口、加权方式任一项变化 = `brd-kpi-v2`，旧读数保留并标旧版本。

# 不做什么

- 不在 JSON 里存逐帧原始采样（帧是训练器内存里的采样环；报告只存聚合与逐窗/逐技能行）。
- 不把 KPI 表做成第二条排序通道。
- 不用「我们自己的世界」当参考侧：参考侧必须来自日志事件或重放。

# v1 已知缺陷（v2 未处理，待下一版）

- `refulgent-proc-waste` 的 `overwrote` 口径把"延迟消费"算成浪费（鹰眼 30 秒内打任何非辉煌箭 GCD 都记一次）。真日志上 top parse 因此被记 14–31 次，世界侧恒为 2（我们的策略总是立刻消费），两侧不可比。修法：`overwrote` 应改为"新 proc 落在旧 proc 还活着的时候"，需要帧面新增一条 `HawksEyeGrantedThisFrame` 或 proc 授予事件；`dropped` 保持现状。这条在下次公式版本（`brd-kpi-v2`）处理，A6 不出 `R`。