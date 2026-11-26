> 回答什么问题 / 读者 / 不回答什么：回答「BardAI 打得算不算好」按什么判、每个判据的指标怎么算、门槛从哪来、哪些指标已经能测；读者是改策略、跑训练、验收版本的人；不回答数值事实（见 [世界机制的外部核对表](../ffxiv-mechanics-crosscheck.md)）、不回答读数（由命令现取）、不回答训练流程（见 [tuning.md](tuning.md)）。

> **判据的优先级：五条原则（纲） > xivanalysis 的诗人裁定（目） > 本仓实现（现值）。** 原则与外部裁定冲突时以原则为准；原则没覆盖的细节以 xivanalysis 同版本裁定为准；三者与代码冲突时当场改代码或改本文，不留第三种说法。

> 外部裁定的版本锚点：xivanalysis 提交 `f532855e635bdfb4211cec8128d582dadfdc6a75`（分支 `dawntrail`，2026-09-25），与 [世界机制的外部核对表](../ffxiv-mechanics-crosscheck.md) 用的是同一棵树；本仓的校验副本在 `artifacts/ref/xivanalysis`（gitignored）。**升级客户端版本时，这份锚点与外部的裁定表要一起重核。**

# 五条原则与指标族

判定一个 ACR 打得好不好，看的是下面五条，不是单个总分。每条对应一组指标；指标只做**审计**，不进训练目标（理由见本文末「为什么不进目标」）。

| # | 原则 | 指标族 | 主要裁定来源 |
|---|---|---|---|
| 1 | 高威力技能对齐队友爆发；自己有 buff 时让更多高威力技能吃到自己的 buff | `burst-window-*`（自己三 buff 交叠窗内的动作与 GCD 数）、`party-align-*`（高威力落在队友支援窗） | xivanalysis `BuffWindows/BurstWindow.tsx`、`MuseBuffWindow.tsx` |
| 2 | 降低独立复唱技能的空转；自由技能累计空转 < 1 个 | `idle-free`、`idle-aligned`、`empyreal-drift` | xivanalysis `OGCDDowntime.ts`、`DriftingEa.tsx` |
| 3 | DoT 的快照机制与覆盖收益计算 | `dot-uptime`、`dot-clip-per-min`、`dot-snapshot-net` | xivanalysis `DoTs.tsx` |
| 4 | 机制细节做到极致，用细项指标而不是全局威力期望 | `burst-window-actions` 的逐动作项、`refulgent-proc-waste`、`aoe-choice`、`resource-waste` | xivanalysis `BurstWindow.tsx`、`RefulgentProcs.tsx`、`MultiHitSkills.ts` |
| 5 | 外部控制（关爆发 / 关某类技能） | `control-violations`、`control-blocked-*` | 本仓 [BardControl](../../src/AEAssist.ACR.BardAI/Runtime/BardControl.cs) |

# 逐指标定义

单位与分母写死在定义里：口径一变，历史读数就不可比，所以每个指标只在这里定义一次。

## 1 爆发与对齐

| 指标 | 定义 | 门槛 | 来源 |
|---|---|---|---|
| `burst-overlap-gcds` | 「三 buff 交叠窗」= 猛者、战斗之声、光明神**同时**在身上的区间；每窗内成功 GCD 数 | 期望 **7**；窗内军神 GCD ≥ 2 时期望 **8** | `BurstWindow.tsx` 的 `requiredGcds: 7` + `adjustMuseGcdCount` |
| `burst-window-actions` | 每个交叠窗内逐动作期望：纷乱箭 1、伶牙俐齿 1、绝峰箭 1、爆破箭 1、返场余音 1、共鸣箭 1、九天连箭 ≥ 1、侧风诱导箭 1、碎心箭或死亡箭雨合计 3 | 逐项按缺 1 / 3 / 5 分档报告 | `BurstWindow.tsx` 的五个 `ExpectedActionsEvaluator` |
| `party-align-share` | 高威力 GCD（威力 ≥ 600：爆破箭、共鸣箭、返场余音）的**威力加权**占比，落在队友支援窗内 | 越高越好；非回归 | 本仓原则 1；窗口相位见 [valuation.md](valuation.md) |
| `own-buff-align-share` | 同上，落在自己 20 秒增伤窗内 | 越高越好；非回归 | 本仓原则 1 |
| `muse-gcds` | 每个军神之 Muse 窗内 GCD 数 | 期望 **5** | `ArmysMuse.tsx` 的 `requiredGcds: 5` |

两条口径必须钉住：

1. **「交叠窗」与「队友支援窗」是两个对象**，不许合并成一个指标。前者是玩家自己三件爆发 buff 的交叠（xivanalysis 用来数 GCD 与逐动作），后者是队友给玩家的 +15 %（本仓 `SimulatedPartySpec` 的相位）。原则 1 两件事都要，所以两个指标都留。
2. **加权用威力，不用发数**。按发数计时，一发 220 的爆发射击与一发 700 的爆破箭权重相同，正好与原则 1 的「更多高威力技能」相反。现值按发数（见下节「现状」）。

## 2 空转

空转的单位是「个」：`累计等待毫秒 ÷ 该技能的有效复唱`。**有效复唱**指世界此刻真的在用的那个值——带充能的技能、被诗心减复唱的碎心箭，都不能用静态表反算（理由见下节）。

| 指标 | 定义 | 门槛 | 来源 |
|---|---|---|---|
| `idle-free` | 自由技能（九天连箭、侧风诱导箭、碎心箭/死亡箭雨）每发之间「满层等待」的累计毫秒 ÷ 有效复唱 | **≤ 同副本 top-20 均值**；没有参考样本时退到 `< 1` | 原则 2 + FFLogs 前 20（见「相对门槛」） |
| `idle-aligned` | 对齐型技能（猛者、战斗之声、纷乱箭、三首歌）的同类读数 | **≤ 同副本 top-20 均值**；没有样本时退到「≤ 到下一个爆发窗起点的等待，光明神额外 10 000 ms」 | 同上 + `OGCDDowntime.ts` |
| `empyreal-drift` | 每次九天连箭相对「上次施放 + 15 000 ms」的超出量 | 单次 **> 2 000 ms** 才计；停手 ≥ 15 000 ms 之后的重开允许 **4 000 ms**。**这是诊断线，不单独判红**——判据随 `idle-free` | `DriftingEa.tsx` |
| `first-use-offset` | 每个被跟踪技能的第一发相对战斗开始的时刻上限 | 九天 4 000；战斗之声/光明神 7 500；猛者 2 500；纷乱箭/侧风 12 000。**诊断线，不判红**；`judge = none`，读数保留（`status = measured`、`r` / CI 照出），覆盖由 `idle-free` / `idle-aligned` 承担 | `OGCDDowntime.ts` |

**训练器侧的同名读数**（`EpisodeResult.ActionCoverage` / `DescribeCoverage`）按「开场层数 + ∫dt/有效复唱，向下取整」算可用次数，并与实际发数取大；充能技能**不能**用 `层数 × 时长 ÷ 复唱`（3 层 15 秒在 150 秒里是 13 发，不是 33 发）。单体场（整场敌人数 ≤ 1）不把 AoE 形态算进表——死亡箭雨与碎心箭共用充能组，单体 0 发是正确的。

**绝对门槛只当参考线，不当放行条件**。xivanalysis 给的数字是「一个人打得好不好」的通用分档，不是「这台机器该达到多少」；玩家侧的实际水平按副本、按版本、按队伍配置差得很远。空转这一类指标的判据因此改成**相对同副本 top-20**（下一节），xivanalysis 的数字留在报告里做对照。

## 相对门槛：以 FFLogs 同副本前 20 为尺

一句话：**定义取 xivanalysis，门槛取数据。**

| 项 | 规则 |
|---|---|
| 参考集 | 同一副本（同一 `fightId` 语义）的 top-20 parse，取自 `artifacts/fflogs/reference-<fight>/`；每份一行 `reference-sequences.jsonl` |
| 参考值 `R` | 该 20 份 parse 在**同一指标、同一公式**上的均值 |
| 判定 | 空转类（越小越好）：`our ≤ R` 通过；对齐类（越大越好）：`our ≥ R` 通过 |
| 单侧 | 只判「不劣于均值」，不判「好多少」；比均值更好不额外加分 |
| 样本下限 | `n ≥ 10` 才出相对门槛；`n < 10` 的副本只报绝对值，不判红 |
| 判定粒度 | 空转类按**动作**比（指标级读数被「本场不该按的技能」占住，见下节）；其余按指标比 |
| 适用面 | 只对**真实副本轴**（来自 FFLogs 的场景）生效；`free` / `burst-locked` / `dot-locked` / `banned` 是合成场景，没有参考集，一律只用绝对门槛或只报读数 |
| 侧向一致性 | 参考侧与线上侧用**同一个公式**算（见下），所以近似误差同向，比值可比 |
| 更新时机 | 每次拉新一批 parse 就重算 `R`；`R` 落盘成 JSON，带副本 id、样本数、日期与公式版本 |

**门槛的落盘形状**：`eval kpi-thresholds --summary=<参考侧汇总 v2> --version=7.5 --generated-on=<日期>` 生成 `brd-thresholds-v1`（工作副本 `artifacts/reports/kpi/thresholds-<version>.json`，镜像 `config/thresholds-<version>.json` 进 git）。每行带 `n`、`r`、`min`/`max`、`ci95Low`/`ci95High`、`judge` 与 `status`；`n < 10` 写 `insufficient-samples` 且读数全 null，参考侧掩码 / 两侧都未测 / 不适用 / 只报各有独立状态（`masked` / `untested` / `not-applicable` / `report-only`），从不补 0。**24 条代理 KPI 的 `judge` 全为 `none`**：读数（`r` / CI）照出，但只做归因诊断、不进 A7 判红——训练目标的判据是 `ObjectiveValue = RatedPotency / max(1, ActiveMs) × 120 000`（**计权威力**，见 [objective-v4.md](../contracts/objective-v4.md)）；KPI 与参考集门槛仍按原始威力比（与 ACT / `fflogs-top20.json` 同口径），两者不可互减。`--against` 只报差异（旧 v2 汇总走两样本 bootstrap，旧 v1 汇总或旧 thresholds 只报点差并标 `no-samples`）。字段与刷新流程见 [brd-thresholds-v1.md](../contracts/brd-thresholds-v1.md)。

**KPI 门（只读）**：`eval kpi --suite=reference --thresholds=config/thresholds-<version>.json` 把每个场景的 KPI 报告逐行对比门槛（只读、恒退出 0）。scenario 名与 `fights[].fight` 同名才比；`--suite=reference` 是三条实战轴 `lindwurm` / `m1s` / `m2s`（各 `n=20`，也是 `BardThresholdsCalculator.DefaultFightMap` 的三个副本）。**相对门槛行全为 `SKIP`**：24 条代理 KPI 的 `judge = none`、阈值行与报告行 `status ≠ measured` 都跳过。判红只剩两条与 `judge` 无关的安全硬项：`control-violations > 0`、`dot-uptime < 0.95`（该场 `DotBlocked` 时不判 DoT 断档），逐副本各判一行；当前读数 `gate rows=260 pass=6 below-mean=0 regression=0 skip=254`（`action-potency` 的指标行与逐动作行都按 `judge = none` 跳过）。`--fail-on-regression` 现在只会被安全硬项触发，属于测试该抓的缺陷。规则唯一出处是 [brd-thresholds-v1.md](../contracts/brd-thresholds-v1.md) 的「A7 怎么消费」。

**偏差 ledger**：`eval kpi` 在门之后跑一遍偏差审计，只检查 `judge ≠ none` 的行；24 条代理 KPI 全为 `judge = none`，因此当前 `deviation-audit=ok rows=0`，无需为代理行登记 verdict。数据文件 `config/kpi-deviation-ledger.json`（`brd-kpi-deviation-v1`）与 `--audit-warn` 仍保留，供将来把某行重新设为可判时使用。

**FFLogs 每 120 秒威力**：`config/fflogs-top20.json`（`brd-fflogs-top20-v1`）把三个副本各 20 份 parse 在同一模拟世界里重放（`fflogs-benchmark` 的 `simPriced`）后的 `meanPotency` / `meanDurationMs` / `potencyPer120s` 落盘，供「我们与同副本 top-20 差多少」按威力直接比较，不再使用自建聚合基线。

参考侧怎么算（与线上同一份实现）：

```
active      = 战斗时长 − 停手（世界记「不可选中 + 锁行动」；参考侧只看得见「不可选中 ∧ 诗人零 GCD」）
idleCasts   = Σ(满层帧的 activeDt ÷ 该动作当时的有效复唱)   // 逐动作，两侧同一公式
```

参考侧的充能与复唱是重放近似（静态复唱表 + 施法序列），报告标 `approximate`；世界侧读实时充能。

两点必须写清：

1. **被诗心加速的技能，两侧的输入不一样，逐动作不可跨侧比**。碎心箭那一组每吃一次贤者的诗心就减 7 500 ms：世界侧用实时充能（复唱真的变短），参考侧只有静态 15 s 表。所以世界侧读得出「该按而没按」，参考侧会把一部分「按不出来」记成满层等待——碎心箭 / 死亡箭雨这一对**只作参考**，A6 判空转时用其余动作的 `perAction`。
2. **停手必须扣**。两侧都扣 `active`；不扣的话「被机制按住」会被算成空转，而机制时长与队伍水平无关，会污染比较。

## 原则 2 的门槛为什么从 `< 1` 改成相对值

`< 1` 来自 xivanalysis 给九天连箭的 `allowedAverageDowntime: 1`——那是「一个周期的平均空转」的通用容忍度，在**没有**参考数据时仍然是最好的兜底。但同一个副本里，top-20 的实际空转可能只有 0.3 个（打得紧）也可能是 0.9 个（机制挤压多）：固定门槛要么太松、要么太严。因此：

- **有参考样本**（`n ≥ 10`）：判 `our ≤ R`，`< 1` 只作对照；
- **没有参考样本**：退到 `< 1`，并在报告里写明「无参考，用兜底门槛」。

## 3 DoT

| 指标 | 定义 | 门槛 | 来源 |
|---|---|---|---|
| `dot-uptime` | 两条 DoT 的覆盖率（按理论满跳数折算） | ≥ 95 % | 现有结构门；`DoTs.tsx` 的 Checklist |
| `dot-clip-per-min` | 两条 DoT 提前刷新造成的裁剪秒数的**均值**，折算到每分钟 | 10 s/分 → 轻微，15 → 中，20 → 重 | `DoTs.tsx` 的 `SEVERITIES.CLIPPING` |
| `dot-snapshot-net` | 刷新净收益 = 新快照下剩余跳数的增量 − 被裁掉的跳数 | ≥ 0；为负即缺陷 | 本仓原则 3；公式见 [valuation.md](valuation.md) 的 ΔDoT |

**裁剪量不是缺陷指标**。xivanalysis 的注释写明「诗人每 120 秒常规裁 ~15 秒」，它的分级从 10 s/分才起算；本仓的估值也承认「往更好的快照里重拍可能是负收益」。所以：`dot-clip-per-min` 只当**异常探测**（突然翻倍说明刷新逻辑坏了），判缺陷用 `dot-snapshot-net`。

## 4 机制细节

| 指标 | 定义 | 门槛 | 来源 |
|---|---|---|---|
| `refulgent-proc-waste` | 鹰眼被「本可以用辉煌箭却打了别的武器技能」覆盖的次数；以及鹰眼过期未用次数 | 0 | `RefulgentProcs.tsx` 的 `overwroteProc` / `droppedProc` |
| `aoe-choice` | 目标数 ≥ 2 时是否改用百首龙牙箭 / 影噬箭 / 死亡箭雨 | 违规次数 0 | `MultiHitSkills.ts` 的 `minTargets: 2` |
| `resource-waste` | 绝峰箭施放时的灵魂之声、完美音调施放时的诗心层数、纷乱箭之后的接续 | 逐项报告，不设单一门槛 | 原则 4 |
| `wasted-burst-ms` | 爆发 buff 时长落在免疫窗里的毫秒数 | 0 | 现有读数 `WastedBurstMs` |

## 5 外部控制

| 指标 | 定义 | 门槛 | 来源 |
|---|---|---|---|
| `control-violations` | 违反本场限制（关爆发 / 关 DoT / 禁用清单）的提交次数 | **0** | 现有结构门 |
| `control-blocked-gcds` | 被关掉的类别在关闭期间「本来会出手」的次数 | 只报告 | 原则 5 |

# 与 xivanalysis 的口径差异（必须记录，别改回去）

1. **GCD 覆盖率的分母不是「总时长」**。xivanalysis 的诗人版 `AlwaysBeCasting` 把军神与军神之 Muse 期间整段排除——因为那段时间的 GCD 速度不可合成。本仓的主口径不整段扣：逐帧积**世界的有效 GCD 复唱**（`Σ activeDt / gcdRecastMs`，见 `brd-kpi-v1.md`），速度变化直接进分母，歌段里的 GCD 也照常进分子；读数可以超过 1，超过是口径或执行的信号，不夹到 100 %。参考侧逐帧取「跨越该帧的那一对相邻 GCD 的间隔」当有效复唱（范围外回落到本场中位数），报告标注近似。
2. **DoT 分档从宽**。见上节：10 s/分才提示。本仓不把「每 120 秒裁 15 秒」当缺陷。
3. **xivanalysis 的爆发窗不检查完美音调**。它的 oGCD 期望只有九天连箭（≥ 1）与侧风诱导箭（1），完美音调只出现在 `Repertoire.tsx` 的量谱里、没有判定。所以「完美音调该在什么时机打」没有外部裁定可抄；本仓的 `PitchPerfectDue` 是候选资格门，不要因为「外部没提」就去掉它（去掉它的读数见 [negative-results.md](negative-results.md) §10）。
4. **两处豁免必须照抄**。开场：`window.start − 60 000 ≤ 战斗开始` 的窗把绝峰箭/爆破箭的期望减 1（初窗没有灵魂之声可花）；收尾：`isRushedEndOfPullWindow` 的窗把伶牙俐齿、纷乱箭、九天/侧风、返场/共鸣的期望整体下调。漏掉这两条，开场窗与收尾窗会被判成缺陷。
5. **伶牙俐齿的期望随目标数上升**。窗内出现过的敌对目标数每多一个，期望 +1（基线 1）；单目标时恒为 1。

# 现状：哪些能测、哪些不能

`eval kpi` 按 [brd-kpi-v1.md](../contracts/brd-kpi-v1.md) 逐帧采 `BardState` + 全部动作行，产出下表读数；JSON 里 `value = null` 的项就是"不能测"。

| 指标 | 现状 | 缺口 |
|---|---|---|
| `dot-uptime` | **已能测**（两侧；世界 ledger / 参考侧 boss 覆盖并集） | 参考侧分子分母都扣「没有任何 boss 可选中」的并集（不是被迫空转：那段时间诗人在打 adds）；剩余缺口是起手、boss 回来后补 DoT、debuff 清除机制 |
| `control-violations`、`wasted-burst-ms` | **已能测**（线上侧） | 参考侧掩码：日志没有合成免疫窗 / 外部控制面 |
| `abc-uptime` | **已能测**（线上侧，逐帧积世界有效 GCD 复唱） | 读数可超过 1；参考侧掩码：日志不带宽度的有效 GCD 复唱，用玩家自己的间隔反推是自指（稳定 3.4 s 一发也读 1.0），要重建得先有技能速度模型 |
| `idle-free` / `idle-aligned` | **已能测**（满层等待 ÷ 有效复唱 ÷ 有效分钟，`brd-kpi-v2` 归一） | `idle-aligned` 的无参考兜底门槛未实现，等参考集的 `R`；`idle-free` 在参考侧被「本场不该按的技能」占住，必须**逐动作**比 |
| `empyreal-drift`、`first-use-offset` | **已能测**（诊断线，不单独判红） | 上限沿用 xivanalysis 的通用分档；`judge = none`（读数保留，不进判红） |
| `burst-window-actions` | **已能测**（两侧；三 buff 交叠窗 + 逐动作期望） | 8 GCD 的军神变体未测（Army's Muse 状态不在采样面）；参考侧的窗边界已按 cast 的时钟平移（`burstLag`） |
| `burst-overlap-gcds` | **已能测**（线上侧） | 参考侧掩码：20 s 完整 buff 段在 2.49 s GCD 下能装 8 发，契约 `expected=7` 且 8 发变体未测，跨侧比是定义差 |
| `party-align-share` | **已能测**（线上侧，威力加权） | 参考侧掩码：世界的队友支援窗是合成相位，日志里是真实团辅 |
| `own-buff-align-share` | **已能测**（两侧；威力加权） | — |
| `dot-clip-per-min` | **已能测**（两侧；按 DoT 剩余抬升判刷新） | 参考侧只跟主目标（多目标场次的当前目标不可知） |
| `dot-snapshot-net` | **已能测**（两侧；`brd-kpi-v2` 按有效分钟归一） | 参考侧的倍率取自 DoT 跳伤事件的 `multiplier`（同段恒定），与世界的快照倍率同类量 |
| `refulgent-proc-waste` | **已能测**（线上侧） | 参考侧掩码：v1 的 `overwrote` 把「延迟消费」算成浪费（鹰眼 30 秒内打任何非辉煌箭 GCD 都记一次），真日志上被记 14–31 次、世界侧恒为 2，两侧不可比；修法见 `brd-kpi-v1.md` 的「v1 已知缺陷」 |
| `aoe-choice`、`resource-waste` | **已能测**（线上侧） | 参考侧掩码：v2 没有目标数 / 量谱字段（`data1..4`）还没解码，cast 时刻的灵魂之声与诗心读不到 |
| `muse-gcds`、`control-blocked-gcds` | **不能测** | 前者缺 Army's Muse 状态（日志里有 1932，世界侧读不到）；后者要反事实通道 |
| `action-potency` | **已能测**（两侧；trace 每个成功提交按动作表基础威力累加，逐动作分列） | 审计行，不是伤害：不含 DoT 跳伤 / 增伤 / 暴击 / 直击 / AoE 溅射，分档动作只按基础档（绝峰箭 140）；累计值随时长增长，`judge = none` |

`eval kpi` 的读数由命令现取，不落文档（三个集都是 20/20）。**已有 `R`**：`eval kpi-thresholds` 把参考侧均值、样本数与 95 % bootstrap 区间落成 `brd-thresholds-v1`，镜像进 `config/thresholds-<version>.json` 供 KPI 门的 CI 只读（契约 [brd-thresholds-v1.md](../contracts/brd-thresholds-v1.md)）；**判红在 KPI 门**，在此之前这些数只做审计，不许写进验收结论。
空转类指标会跳过**本场被控制关掉 / 禁用的动作**（`BlockedActions`）：玩家按不出来的技能不算「本来可以按却没按」，否则 `banned` / `burst-locked` 这类场景会把控制记成操作失误。

**相对门槛按动作比，不只按指标**：`idle-free` 的指标级读数在真副本上被「本场不该按的技能」占住（单体 parse 里的死亡箭雨满层等待），所以 `eval kpi-reference` 的汇总 JSON 带 `perAction`（逐指标 × 逐动作的 n / 均值 / 范围）。判空转时用动作级的 `R`；`dot-clip-per-min` 按动作判；`first-use-offset` 只保留逐动作读数，`judge = none`（诊断线）。

# 三个必须先钉住的口径

这三条都是**定义级**的决定，`eval kpi` 按此实现；改动任何一条都会让历史读数不可比。

1. **空转的分母是有效复唱，读数来自世界**。带充能的技能共用一个复唱组，碎心箭那一组每吃一次贤者的诗心就减 7 500 ms（``AdvanceRecastGroup``）。用静态 15 秒 × 3 层反算，会把一次 378 秒的战斗算成「最多 28 发」，而实际可以打到 46 发——`idle-free` 因此逐帧读世界充能与 `recastMs`。
2. **覆盖率的分母是世界此刻的有效 GCD 复唱，不是总时长**。`abc-uptime` 逐帧积 `activeDt / gcdRecastMs`，军神/Muse 的加速直接进分母，歌段里的 GCD 也照常进分子；读数可以超过 1，超过是信号，不夹到 100 %。`EpisodeResult.EmpyrealCoverage` 那类按总时长推期望的字段仍在，只作口径对照。
3. **对齐按威力加权**。`BuffCoveredDamageRatio` 是「命中发数之比」（`BardEpisodeRunner.cs:385`），对原则 1 不成立；KPI 的 `party-align-share` / `own-buff-align-share` 用「威力 × 窗内 / 威力总和」，且把"队友支援窗"与"自己增伤窗"分开算。

# 尺子的代数

读数不是标量，是「值 × 尺子」这一对。换尺子之后同名指标不再可加、可减、可排序，引用前先确认它属于哪一代。

| 代 | 时间模型 | 帧 | 属于这一代的读数 |
|---|---|---|---|
| **G1** 100ms 固定步 | 世界只按 `Advance(100)` 前进，每步求值两次 | 每步两条 | `negative-results.md` 里的配对复核（2026-11-18 / 11-19）、`policy-values.md` 的 `BurstHeadHold` 配对读数、`tuning.md` 的 0.3 % 实测半宽（只作效应量下限，不作判决线） |
| **G2** 事件停点 + 决策栅格 | `WorldFramePump.RunEventDriven`：事件批 / 提前入队的出手 / 倒计时归零各是一停点，另加一条 100ms 决策栅格 | 每个停点一条 | 当前 `eval scenario --sets=reference,reference-101,reference-102 --copies=20` 的各自中位 `R`、`eval kpi` 的 60 副本读数、`--ai-run` 的六阶段读数 |

- **跨代不可相减**：停点更密、事件时刻更早，两代对同一段战斗积分出的不是同一个量。G1 的中位 / 最小 / 配对 `Δ` 与 G2 的同类量只能当方向参考；要引用 G1 的数就必须写明它属于 G1。
- **换尺子要重测的基线**：三集中位 `R`、`dot-uptime`（20 副本 scenario 与 60 副本 KPI 两套口径各自重测）、`idle-free` / `idle-aligned`、`first-use-offset`、KPI 各集最小值。重测过的换新数，没重测的标「G1 读数」并说明不可与 G2 相减。
- **副本数不是尺子的一部分，但必须跟着数一起写**：scenario 路径每集 20 副本（`--copies=20`，三集 = 60 次重放）；KPI 路径每场景 60 副本（`rows = 60 × 3 场景 = 180`）。同一条 `dot-uptime` 在两条路径上是两套数——20 副本 scenario 的最小值是 `0.961596`，60 副本 KPI 的最小值是 `0.998943`；两个数都对，但不能并排比大小，也不能相减（副本集与指标口径都不同）。

## `stepMs` 的语义：软阈值与零延迟

`stepMs`（= 100ms）不是世界的时间刻度，是宿主侧的一条决策栅格。它对两类量的影响不同，引用读数时必须分开说：

- **连续量是软阈值**：GCD 剩余、资源、DoT 剩余这类读数只在被求值时才有意义，最坏情况下比事件时刻偏晚一格（100ms），且偏置是单侧的——栅格只会把求值推后，不会提前。
- **事件锚定的决策是零延迟**：GCD 就绪、`InputQueueOpen`、DoT 跳伤、buff 到期、计划边界这些时刻本身就是停点，策略在整点被问到，不存在「最多晚 100ms」。
- 因此 `first-use-offset` 与 `own-buff-align-share` 不被 `stepMs` 污染：前者锚在动作的真实提交时刻，后者锚在 buff 窗的边界，两者都是事件时刻。把它们的变动归因于「采样粒度」是错的；反过来，涉及连续量的读数也不能声称零延迟。

# 为什么不进目标

指标只做**门**与审计，不做奖励项。训练目标一旦加入塑形项，优化器会去刷那个项而不是把循环打对——学习版终端价值把 DoT 覆盖率从 98.7 % 拉低到 90.6 % 同时总分掉了 3.01 %；而代理指标本身也可能被"计数"刷高（`buff-covered-ogcds` 多打低层 PP 就涨）或与参考侧不同尺子（`dot-snapshot-net`），拿它们当判据会把真实威力提升判成回归。`ObjectiveValue` 的注释写「没有塑形项」（`EpisodeResult.cs`）。

因此判据的形态是：

```
fitness = RatedPotency / max(1, ActiveMs) × 120000     // 每 120 秒的计权威力（v4；含增伤 × 期望发动率）
gate    = 安全硬项（control-violations / dot-uptime）逐副本判；其余 24 条代理 KPI 全为诊断（judge = none）
```

北极星是世界结算的**计权威力**（`RatedPotency = Σ 威力 × 增伤倍率 × e`，`e` 是暴击/直击的期望发动系数：直伤取结算当帧的率、DoT 每跳取施加时的快照率），不含信念 / DoT 速度（它们留在 `TotalExpectedDamage` 诊断账）；v3（只含增伤）与 v2（原始威力）的口径都与 v4 **不可比**，旧基线全部作废。原始威力仍留在 `fflogs-top20.json` 的对外对照里（与 ACT / FFLogs 同口径），但不再进训练目标。相对门槛与偏差审计不再拿代理指标判红，详见 [objective-v4.md](../contracts/objective-v4.md) 与 [brd-thresholds-v1.md](../contracts/brd-thresholds-v1.md)。

# 单一出处

| 事实 | 唯一定义处 | 其它位置 |
|---|---|---|
| 五条原则与门槛 | 本文 | `AGENTS.md`、README 只给链接 |
| 指标 id、公式、分母、采样时机与未测写法 | [brd-kpi-v1.md](../contracts/brd-kpi-v1.md) | 本文只写人读定义；实现见 `tools/AEAssist4.BardAI.Trainer/Kpi/` |
| 世界机制的数值与外部对照 | [世界机制的外部核对表](../ffxiv-mechanics-crosscheck.md) | 本文只引裁定，不抄数值 |
| 当前读数 | 由 `eval kpi` 等命令现取 | 本文不抄任何分数 |
| 训练门与噪声线 | [tuning.md](tuning.md) | 本文只给指标门槛 |
| 训练目标与计分口径 | [objective-v4.md](../contracts/objective-v4.md) | — |

# 附录：xivanalysis 引用清单

前缀 `https://github.com/xivanalysis/xivanalysis/blob/f532855e635bdfb4211cec8128d582dadfdc6a75/src/parser/jobs/brd/modules/`：

| 模块 | 用途 |
|---|---|
| [BuffWindows/BurstWindow.tsx](https://github.com/xivanalysis/xivanalysis/blob/f532855e635bdfb4211cec8128d582dadfdc6a75/src/parser/jobs/brd/modules/BuffWindows/BurstWindow.tsx) | 三 buff 交叠窗、7/8 GCD、逐动作期望、失败交叠 |
| [BuffWindows/MuseBuffWindow.tsx](https://github.com/xivanalysis/xivanalysis/blob/f532855e635bdfb4211cec8128d582dadfdc6a75/src/parser/jobs/brd/modules/BuffWindows/MuseBuffWindow.tsx) | 单 buff 窗期望 8 GCD（军神交叠 +1） |
| [BuffWindows/ArmysMuse.tsx](https://github.com/xivanalysis/xivanalysis/blob/f532855e635bdfb4211cec8128d582dadfdc6a75/src/parser/jobs/brd/modules/BuffWindows/ArmysMuse.tsx) | 军神之 Muse 期望 5 GCD |
| [OGCDDowntime.ts](https://github.com/xivanalysis/xivanalysis/blob/f532855e635bdfb4211cec8128d582dadfdc6a75/src/parser/jobs/brd/modules/OGCDDowntime.ts) | 六个被跟踪技能的首发时刻与允许空转 |
| [DriftingEa.tsx](https://github.com/xivanalysis/xivanalysis/blob/f532855e635bdfb4211cec8128d582dadfdc6a75/src/parser/jobs/brd/modules/DriftingEa.tsx) | 九天连箭单次偏移的宽容值 |
| [DoTs.tsx](https://github.com/xivanalysis/xivanalysis/blob/f532855e635bdfb4211cec8128d582dadfdc6a75/src/parser/jobs/brd/modules/DoTs.tsx) | 双 DoT 覆盖率与裁剪分档 |
| [RefulgentProcs.tsx](https://github.com/xivanalysis/xivanalysis/blob/f532855e635bdfb4211cec8128d582dadfdc6a75/src/parser/jobs/brd/modules/RefulgentProcs.tsx) | 鹰眼被覆盖 / 过期未用 |
| [MultiHitSkills.ts](https://github.com/xivanalysis/xivanalysis/blob/f532855e635bdfb4211cec8128d582dadfdc6a75/src/parser/jobs/brd/modules/MultiHitSkills.ts) | AoE 与单体替换的目标数门槛 |
| [AlwaysBeCasting.ts](https://github.com/xivanalysis/xivanalysis/blob/f532855e635bdfb4211cec8128d582dadfdc6a75/src/parser/jobs/brd/modules/AlwaysBeCasting.ts) | GCD 覆盖率的分母与军神例外 |
| [Repertoire.tsx](https://github.com/xivanalysis/xivanalysis/blob/f532855e635bdfb4211cec8128d582dadfdc6a75/src/parser/jobs/brd/modules/Repertoire.tsx) / [SoulVoice.tsx](https://github.com/xivanalysis/xivanalysis/blob/f532855e635bdfb4211cec8128d582dadfdc6a75/src/parser/jobs/brd/modules/SoulVoice.tsx) / [Coda.tsx](https://github.com/xivanalysis/xivanalysis/blob/f532855e635bdfb4211cec8128d582dadfdc6a75/src/parser/jobs/brd/modules/Coda.tsx) | 三个量谱的上限与重置语义（只作参考，无判定） |
