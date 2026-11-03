> **归档（非现行）**：旧续期价值契约已废弃归档，代码已在 R4.3 彻底删除。
>
> 回答什么问题 / 读者 / 不回答什么：回答 D4「续期价值」的**机读形状**——两种模型（`state` = 44 个状态特征的 `V(s)`；`advantage` = 44 + 21 个动作特征的 `Q(s,a)`）的特征名字与顺序、单位、出处、`utility.json` 的字段、`utilityHash` 规则、拟合方法与装载校验；读者是拿这份文件接叶子、复现拟合、或改特征表的人。不回答职业事实（见 [brd-facts-v1.md](../../contracts/brd-facts-v1.md)）、不回答影子价格（见 [brd-prices-v1.md](brd-prices-v1.md)）、不回答 KPI 门槛（见 [brd-kpi-v1.md](../../contracts/brd-kpi-v1.md)）、不回答读数叙述（见 [ai-acr/readings.md](../../ai-acr/readings.md)）与负结果（见 [ai-acr/negative-results.md](../../ai-acr/negative-results.md)）。

> **D4 已中止，代码已删（R4.3）。** 两轮都没过判据①：第一轮 combined −6.912 %、第二轮 −6.608 %（门槛 +0.4968 %），
> 失败机制见 [negative-results.md §16](../../ai-acr/negative-results.md)。`BardUtility` 一族五个类型、训练器 `Utility/` 与
> `eval utility` 已按边界契约的删除清单移除，**生产装配里没有这条臂，也没有 `--utility` / `--utility-model` 开关**。
> 本文保留为**历史契约**：`artifacts/utility*/` 下的产物仍是那两次实验的复现证据，但现行代码里不会找到实现。
>
> 状态（2026-10-26，D4 round 2）：**动作条件模型已实现（`model = "advantage"`），第一轮（`model = "state"`）的契约与字节保持不变**。第二轮把目标从「学 `V` 的水平」改成「学 `Q(s,a)`」：44 个状态特征之外再加 **21 个动作特征**（7 个动作类别 + 14 个状态×动作交互），拟合目标改成采样器已经产出的**逐动作 Monte-Carlo Q 行**（同一状态内的动作对照，状态主项吸收时间/水平）。诱导策略在**每个决策帧**上取 `argmax_a Q(s,a)`（生产第一槽候选面）并把第一槽 GCD 钉死；叶子用 `Damage + max_a Q(s_leaf, a)` 给 oGCD / 续跑排序。`argmax_a Q(s,a) = argmax_a (Q(s,a) − V(s))`（同一帧上 `V` 与动作无关），所以排序是动作条件的。**缩减轮实测（500 状态 / 3 131 条逐动作 MC，29.6 min）**：free −5.708 %、lindwurm −7.919 %、combined −6.608 %，`dotUptime` **100 % / 100 %**（第一轮的 DoT 崩溃修好了），配对 seed ci95 **[−1 963.3, −1 584.1]**；判据①未过（−6.608 % < +0.4968 %），按 D4 中止保持 opt-in、默认路径逐位不变（29 058.59）。**拟合读数**：整体 r² 0.970 / 0.968，但 **contrast r² = −2.51 / −3.14**——动作条件项没有解释同一状态内不同动作的 Q 差（整体 r² 只是状态水平），这既是本轮掉分的直接原因，也是下一轮必须先修的地方。读数与负结果由 owner 记入 [readings.md](../../ai-acr/readings.md) 与 [negative-results.md](../../ai-acr/negative-results.md)。
>
> 状态（2026-10-26，D4 round 1）：缩减轮（reduced-round）未过判据①，价值层保持 opt-in。`eval utility` 按本契约跑通一次缩减轮（**29.1 min / 20 核**：11 场、500 状态 / 3 222 转移 / 3 131 场 MC 续跑、10 轮上限），产物在 `artifacts/utility/`（`utility.json` + `Utility.g.cs` + `fit.json` / `fit.md`）。V_0 对 MC 目标的 r² = **0.972**，留出 Bellman 残差在第 4 轮最低（170 437）后反升；诱导策略在 `free` + `lindwurm` 上 **−5.258 % / −9.324 %**，combined（120 秒折算）**−6.912 %**（判据①门槛 +0.4968 %），`dotUptime` **55.8 % / 34.3 %**（判据③门槛 95 %），配对 seed ci95 **[−1 115.6, −786.4]**（判据②要求下界 > 0）。失败机制：线性 V 的水平被时间特征吃掉、分区投影后 DoT 剩余系数仍为负 ⇒ 叶子惩罚补 DoT；根因是函数类里没有状态×动作交互。**口径提醒**：`artifacts/utility/fit.json` 当前落盘的是**后一次复跑**的诱导读数（free −4.443 % / lindwurm −5.863 %、combined −5.021 %、dotUptime 76.9 % / 63.3 %，`eval --suite=selection` 27 706.89）；本段上面的 −5.258 / −9.324 / −6.912 %、55.8 / 34.3 % 是**更早一次运行**的读数，两者不要混用。第二轮的空口复现检查用的是落盘那份：`--utility-model=state` 的代码路径与它逐项对上（同一份系数与 `utilityHash`，free 40 909.4 / lindwurm 95 811.0）。
> **没有接 Codegen**：价值层是 opt-in、`Utility.g.cs` 不参与编译，训练器里的确定性写入器按本文件的规范形状直接生成；`utilityHash` 的规范 JSON 只在 `UtilityDocument` 一处实现。
> 叶子接线只在 `--utility=<path>` 下发生（`BardPolicyOptions.Utility`，默认 `null` ⇒ 与没有价值层逐位相同）。默认路径、`dotUptime`、门槛与 KPI 均未改。
> **诱导策略的读数不是逐位复现承诺**：V 的拟合是近似解，与 D0 的「同一输入逐位相同」不同级（计划 §D4 允许删掉这条承诺）。

# 一句话

第一轮：`V(s)` 是「从任意状态到战斗结束的期望伤害」，线性模型 `V(s) = Σ β_i · f_i(s)`；44 个特征全部从 `Facts` / `BardRollout` / `BardState` / 量谱 / 状态剩余 / 时间轴推出。它学的是**续期价值**，不是叶子分，也不是影子价格：接进搜索时叶分换成 `Damage + V(s)`（替换 `TerminalStock`，因为 V 的训练目标已包含状态里的 DoT 剩余）。

第二轮：`Q(s,a) = Σ β_i · f_i(s) + Σ γ_j · g_j(s,a)`，`g` 是动作类别与状态×动作交互（DoT 剩余 × 是不是刷新、灵魂之声 × 是不是 proc 消耗……）。它学的是**动作的相对价值**（`A = Q − V` 的排序），接进搜索时叶分换成 `Damage + max_a Q(s,a)`；`V` 的水平在同一个决策帧上对所有动作相同，所以 `argmax` 只看动作条件项。

# 文件与形状

```json
{
  "schema": "brd-utility-v1",
  "version": 1,
  "gameVersion": "7.5",
  "utilityHash": "0123…（64 位小写十六进制）",
  "factsHash": "（特征表 + 职业事实的哈希；一份系数只对一份 factsHash 有效）",
  "featureCount": 44,
  "features": ["bias", "soulVoiceOf100", "…"],
  "fittedOn": "2026-10-26",
  "iterations": 10,
  "states": 230,
  "transitions": 1520,
  "method": "fitted-value-iteration",
  "coefficients": {
    "bias": 12345.6,
    "soulVoiceOf100": 1545.2,
    "…": 0.0
  },
  "diagnostics": {
    "gates": "off (diagnostic GCD surface from BardPolicy.CopyGcdCandidates)",
    "actionLane": "gcd",
    "lambda": 0.01,
    "holdoutEvery": 5,
    "iterationsRun": 10,
    "stoppedAtIteration": 0,
    "v0": { "target": "…", "states": 230, "monteCarloStates": 230, "searchStates": 0, "v0R2": 0.93 },
    "iterations": [ { "iteration": 1, "trainResidual": 123.4, "holdoutResidual": 567.8 } ],
    "monteCarlo": { "states": 230, "rows": 1520, "searchMean": 83100.3, "mcMean": 83100.3 },
    "dataset": { "scenarios": ["free", "…"], "episodes": 11, "states": 230, "transitions": 1520 }
  }
}
```

- `coefficients` 的键 = `features` 的名字，顺序固定；该模型的特征全都在，值必须是有限数（没有 `null`：线性价值函数没有「未拟合的项」，拟合失败就该整份不出包）。
- **`model`（第二轮新增，可选）**：`"state"` = 第一轮的 `V(s)`；`"advantage"` = 第二轮的 `Q(s,a)`。**缺省 = `state`**——第一轮的 `utility.json`（没有这个字段）逐字节有效，装载端不要求补写。`advantage` 文档的 `featureCount` = **65**（44 状态 + 21 动作），`features` 末尾追加动作特征名，`method` = `action-conditioned-ridge`。
- `diagnostics` 是**证据**，不进 `utilityHash`；其中不含墙钟（`utility.json` 同输入逐字节相同）。
- `states` / `transitions` / `iterations` 是产生这份系数的数据集规模（计划 §D4「产出」要求记每轮样本数）。优势模型的 `iterations` = 1（一次岭回归，不做 FVI 迭代），逐动作 MC 行数记在 `diagnostics.advantage.rows`。

# 特征（44 个，v1 固定）

名字即下标、即 `coefficients` 的键序；**只能追加，不能重排**（重排会换 `factsHash`，旧 `utility.json` 会被装载端拒绝——这是有意的）。

| # | 特征 | 来源 | 单位（系数的单位 = 伤害 / 这个归一化单位） |
|---:|---|---|---|
| 0 | `bias` | 常数 | damage（截距） |
| 1 | `soulVoiceOf100` | `BardRollout.SoulVoice` | damage / 100 灵魂之声 |
| 2 | `repertoireOf3` | `BardRollout.Repertoire` | damage / 3 层诗心 |
| 3 | `repertoireCapOf4` | `BardRollout.MaxRepertoire`（按歌） | damage / (上限/4) |
| 4 | `codaOf3` | `BardRollout.CodaCount` | damage / 3 尾声 |
| 5–8 | `songWanderers` / `songMages` / `songArmys` / `songNone` | `BardRollout.Song` | damage（在唱时为 1） |
| 9 | `songRemainingOf45s` | `SongRemainingMs` | damage / 45 秒剩余 |
| 10–11 | `causticRemainingOf45s` / `stormRemainingOf45s` | `CausticRemainingMs` / `StormRemainingMs` | damage / 45 秒剩余 |
| 12–13 | `dotBothPresent` / `dotMissing` | 两条 DoT 的在场组合 | damage（布尔） |
| 14–15 | `offCausticRemainingOf45s` / `offStormRemainingOf45s` | 第二焦点的 DoT 剩余（单目标恒 0） | damage / 45 秒剩余 |
| 16–17 | `causticSnapshotDelta` / `stormSnapshotDelta` | 快照倍率 − 1（钳在 [−1, 1]） | damage / +1.0 倍率 |
| 18 | `blastReady` | `BlastReadyRemainingMs > 0` | damage（布尔） |
| 19 | `apexChargeOver80` | `SoulVoice` 超过 80 的部分 / 20 | damage / 20 点 |
| 20–23 | `hawksEyeRemainingOf30s` / `barrageRemainingOf10s` / `resonantReadyOf30s` / `encoreReadyOf30s` | 四条 proc 的剩余（`BardRolloutRules` 的满值） | damage / 满时长 |
| 24 | `encoreStacksOf3` | `EncoreStacks` | damage / 3 层 |
| 25–27 | `ragingRemainingOf20s` / `battleVoiceRemainingOf20s` / `radiantFinaleRemainingOf20s` | 三件爆发 buff 剩余 | damage / 20 秒 |
| 28 | `radiantFinaleStacksOf3` | `RadiantFinaleStacks` | damage / 3 层 |
| 29 | `partyBuffActive` | `BardRolloutRules.PartyBuffPhase`（与观察层同一相位式） | damage（窗口内为 1） |
| 30 | `nextPartyBuffOf30s` | 同上，距下一个支援窗 | damage / 30 秒 |
| 31–32 | `museRemainingOf10s` / `museStacksOf4` | Army's Muse | damage / 满值 |
| 33 | `gcdRemainingOf2500ms` | 共享 GCD 复唱（决策帧上通常 0） | damage / 2 500 ms |
| 34 | `nextDotTickOf3000ms` | `BardRollout.MsToNextDotTick()` | damage / 3 000 ms |
| 35 | `songPhaseOf45s` | `SongElapsedMs` / 45 秒 | damage / 45 秒相位 |
| 36 | `procPhaseOf5` | `ProcTickPhase` | damage / 5 步 |
| 37 | `elapsedOf600s` | `BardState.ElapsedMs + roll.NowMs` | damage / 600 秒 |
| 38 | `fightRemainingOf600s` | 战斗结束 − 当前（未知时用假想视界） | damage / 600 秒 |
| 39 | `fightEndKnown` | `BardTimeline.FightEndMs != null` | damage（布尔） |
| 40–41 | `targetLifeOf45s` / `offTargetLifeOf45s` | `TargetRemainingLifeMs`（−1 = 未知：当前目标按满、副焦点按 0） | damage / 45 秒 |
| 42 | `hostileCountOf3` | `BardState.HostileCount` | damage / 3 个 |
| 43 | `potionBuff` | `BardState.HasPotionBuff` | damage（布尔） |

**归一口径**：比例量钳在 [0, 1]；剩余时长按各自满值归一；未知的当前目标寿命按满处理（与 `TerminalStock` 同一条保守口径），未知的副焦点寿命按 0（没有焦点与「还有很久」必须分开）。全部是确定算术，不读时钟、不用随机数。

# 动作特征（21 个，`model = "advantage"`）

追加在 44 个状态特征之后，名字即下标、即 `coefficients` 的键序；只能追加、不能重排。全部从**已经算好的状态特征**派生（乘一个动作类别指示量或取 `max`/`min`），不另读 rollout、不另读时钟——拟合端与热路径读同一份 `BardUtilityActionFeatures`。

| # | 特征 | 类别 / 交互 | 单位 |
|---:|---|---|---|
| 0 | `isCausticRefresh` | 类别：焦煞箭 | damage（布尔） |
| 1 | `isStormRefresh` | 类别：暴风箭 | damage（布尔） |
| 2 | `isIronJawsRefresh` | 类别：伶牙俐齿 | damage（布尔） |
| 3 | `isFiller` | 类别：填充（爆发射击 / 侧风诱导箭） | damage（布尔） |
| 4 | `isProcSpender` | 类别：proc 消耗（辉煌箭 / 影噬箭 / 共鸣箭 / 返场余音） | damage（布尔） |
| 5 | `isApexOrBlast` | 类别：绝峰箭 / 爆破箭 | damage（布尔） |
| 6 | `isSong` | 类别：歌（GCD lane 采不到，系数恒 0；保留以补全编码） | damage（布尔） |
| 7 | `causticRemainingXIsCausticRefresh` | 焦煞箭剩余 × 焦煞箭 | damage / 45 s 剩余 |
| 8 | `stormRemainingXIsStormRefresh` | 暴风箭剩余 × 暴风箭 | damage / 45 s 剩余 |
| 9 | `minDotRemainingXIsIronJaws` | 两条 DoT 里较短的一条 × 伶牙俐齿 | damage / 45 s 剩余 |
| 10 | `dotMissingOrLowXIsDotRefresh` | 任一 DoT 缺失或 < 6 s × 任一刷新 | damage（布尔交互） |
| 11 | `nextDotTickXIsDotRefresh` | 距下一跳 × 任一刷新 | damage / 3 000 ms |
| 12 | `targetLifeXIsDotRefresh` | 目标寿命 × 任一刷新 | damage / 45 s 寿命 |
| 13 | `soulVoiceXIsProcSpender` | 灵魂之声 / 100 × proc 消耗 | damage / 100 点 |
| 14 | `soulVoiceXIsApexOrBlast` | 灵魂之声 / 100 × 绝峰/爆破 | damage / 100 点 |
| 15 | `repertoireXIsApexOrBlast` | 诗心 / 3 × 绝峰/爆破 | damage / 3 层 |
| 16 | `blastReadyXIsApexOrBlast` | 爆破箭就绪 × 绝峰/爆破 | damage（布尔交互） |
| 17 | `burstRemainingXIsApexOrBlast` | 最长爆发 buff 剩余 / 20 s × 绝峰/爆破 | damage / 20 s |
| 18 | `partyBuffActiveXIsApexOrBlast` | 队友支援窗 × 绝峰/爆破 | damage（布尔交互） |
| 19 | `hawksEyeXIsProcSpender` | 鹰眼剩余 / 30 s × proc 消耗 | damage / 30 s |
| 20 | `barrageRemainingXIsProcSpender` | 纷乱箭剩余 / 10 s × proc 消耗 | damage / 10 s |

**"other" 是参考类别**（不单列）：7 个类别指示量对每个候选 GCD 恰好一个为 1；若把"other"也列出来会与状态里的 `bias` 完全共线。

**为什么这些交互能修第一轮的病**：状态主项在同一个决策帧上对所有动作相同，`argmax_a` 只看动作特征与交互——`causticRemainingXIsCausticRefresh` 的系数因此可以表达「DoT 还剩很多时刷新不值钱」（负号），`dotMissingOrLowXIsDotRefresh` 表达「DoT 快没了时刷新值钱」（正号）。第一轮只有一个 `causticRemainingOf45s` 状态主项，它的负系数会让**所有**动作在 DoT 剩余高时都更差，叶子因此惩罚刷新。

**候选面**：动作特征只对 **GCD lane** 的候选定义（与采样器一致：`BardRollout.CanUse` + DoT 黑名单 + 伶牙俐齿的"至少一条 DoT 在场"前提；三道资格门不开）。`isSong` 在 GCD lane 恒 0，保留它是为了动作类别编码完整；换到含歌的动作面时契约不用改。

**战斗结束**：`fightEndElapsedMs ≤ 0` = 不知道（`free` 这类无 `FightEndMs` 的木桩）。此时整棵树用**同一个假想终点** = 根帧 + `BardUtility.NominalHorizonMs`（120 秒），特征 `fightEndKnown = 0`。搜索在 `Decide` 开头只算一次终点，子节点靠 `roll.NowMs` 扣。

# `factsHash` 与 `utilityHash`

`factsHash`（`BardUtility.FactsHash` / `BardUtility.AdvantageFactsHash`，静态计算）：

1. 规范输入 = 字符串 `brd-utility-facts-v1\n` + `GeneratedFacts.FactsHash` + 换行 + 该模型的全部特征名（按顺序，各一行）。`state` = 44 个状态特征名；`advantage` = 44 个状态特征名 + 21 个动作特征名。
2. 对 UTF-8 取 SHA-256，小写十六进制。
3. 换职业事实表或改特征表（增删/重排/改名）都会换哈希；旧系数随之失效。
4. **`state` 的输入逐字不变**（第一轮的 `factsHash` 与 `utilityHash` 仍能复算）；优势模型是另一份哈希，两份系数不能互相冒充。

`utilityHash`：

1. 覆盖 `{schema, version, factsHash, featureCount, features, coefficients}`；**优势模型在 `version` 之后多一个 `"model":"advantage"`**，`state` 不写 `model`（第一轮规范输入逐字不变）。
2. 规范 JSON：无空白、键按本文件顺序、浮点写 IEEE **双精度**位模式的 16 位十六进制（`BitConverter.DoubleToInt64Bits` 的 `X16`）、整数按 `InvariantCulture`、字符串最小转义。
3. 对 UTF-8 字节取 SHA-256，小写十六进制。
4. `utilityHash` 只在 `UtilityDocument` 一处实现；装载端按 `model` 选特征表、`factsHash`、`utilityHash` 三重校验，任一不符抛 `InvalidDataException`（退出码 2）。

# 拟合方法（拟合值迭代，v1）

- **数据**：训练族 11 场（`EpisodeScenarios.Training(0, 0)`，含 `free` 与 `lindwurm` 1.00 / 0.93 / 0.88）。状态 = 生产轨迹上**策略真的交了 GCD** 的决策帧，按 `--utility-stride` 等距抽样，`--utility-max-states` 封顶（每场均分配额，保证长场次也有样本）。
- **探索面（三道候选资格门关掉）**：候选 = `BardPolicy.CopyGcdCandidates`（诊断面）——只含 `view.Ready` + 玩家控制 + DoT 黑名单，**不**经过 `CollectGcdCandidates` 的伶牙俐齿到期/绝峰箭 80 点与压窗/完美音调切歌相位。数据里因此会出现生产搜索不会考虑的动作，避开「采到的状态恰好是门已经拦好的状态」的自证循环。动作 lane = **GCD**（与 D0 的候选面同一条）；oGCD 仍归生产策略（包不暴露逐帧 oGCD 选项表，硬造一份会让探索与线上分叉）。
- **转移**：`s'` = 包自己的前向模型（`BardRollout.SubmitGcd` + `Advance` 一个 GCD 槽，2 500 ms），`r` = 这一格的直伤 + 团辅 + DoT 跳伤；`done` = 推进到假想/真实战斗结束。**oGCD 伤害不进 `r`**，它的后果（buff / proc / DoT 剩余）由 `V(s')` 的特征吃进。
- **V_0**：采样状态上 `max_a Q^π(s,a)`（D0 式 ceiling 续跑，强制这一发后按生产策略跑到收场）——`V0Source = "mc"`；没被 Monte-Carlo 抽到的状态退回现行搜索的 8 槽最优序列分（`BardSequenceDecision.Score`，不是原始 `LeafScore`）——`V0Source = "search"`。这就是计划 §D4「初始化」与「一步替代」。
- **迭代**：`V_{k+1}(s) = max_a [r + V_k(s')]`，γ = 1、episodic；函数类 = 44 特征的线性函数；**分区岭回归**（下条）；最多 `--utility-iterations` 轮，留出状态的备份残差第一次不降就停，保留残差最低的那一版。
- **分区岭回归（Frisch–Waugh–Lovell）**：先投影掉四个纯时间趋势列（`bias` / `elapsedOf600s` / `fightRemainingOf600s` / `fightEndKnown`），再用岭回归拟合剩下的 40 个特征，最后把趋势列还原。**理由**：V 的水平主要由「还剩多少战斗时间」解释，资源 / DoT 特征与时间强相关；联合拟合会把 DoT 剩余学成**负**系数（「DoT 在场时离结束更近，所以 V 更低」），接进叶子后策略不再补 DoT。分区拟合让非时间系数只吃**同一时刻附近**的变异。函数类不变（仍是 44 特征的线性函数）。
- **留出**：每 `--utility-holdout-every` 个状态等距取 1 个（默认 5），只算残差、不参与拟合。残差 = 留出状态上 `V_{k+1}(s)` 对 `max_a [r + V_k(s')]` 的 MSE（伤害单位的平方）。
- **超参**：`--utility-lambda`（岭惩罚，按 `mean(diag(XᵀX))` 缩放；0 = 普通最小二乘）、`--utility-iterations`（默认 10，计划要求 ~10）。
- **不做**：不做 MLP / 非线性 / model-free 回报回归；不把 V 的水平当奖励；不把 mask、玩家控制、DoT 黑名单、死亡恢复写进特征（它们不进训练空间）。

## 第二轮：动作条件 `Q(s,a)`（`model = "advantage"`）

- **目标**：**逐动作**的 Monte-Carlo 续跑值。采样器在同一个决策状态上对候选面里的**每个 GCD** 各跑一场 ceiling 式续跑（`UtilityMonteCarloRow`，`Q = 收场 ExpectedDamage + PartyBuffDamage`）；第一轮只把这些行折成 `max_a Q` 当 `V_0`，这一轮直接拿每一行当回归目标 `y = Q(s,a)`。
- **特征**：44 个状态特征 + 21 个动作特征（见上表）。设计矩阵 = `[f(s) | g(s,a)]`。
- **为什么这等价于学 `A = Q − V`**：`V(s)` 与动作无关，`argmax_a Q(s,a) = argmax_a (Q(s,a) − V(s))`；同一状态内的动作对照只由动作列与交互列识别，状态主项（含时间趋势）在对照中被消掉。这是第一轮失败的直接修法——第一轮学的是 `V` 的**水平**，DoT 剩余与时间强共线，符号被时间吃掉。
- **拟合**：与第一轮同一条**分区岭回归**（先投影掉 `bias` / `elapsedOf600s` / `fightRemainingOf600s` / `fightEndKnown` 四个纯时间列，再岭回归、最后还原），一次解出 65 个系数；无外部求解器、无随机数。
- **留出**：按**状态**等距取（同一个状态的全部动作行进同一侧），否则同一状态的动作对照会跨训练/留出泄漏。报告给出整体 r²/rmse 与 **contrast** r²/rmse（先减掉每个状态自己的均值，只剩动作差异）；诊断动作条件学没学到看后者。
- **诱导策略**：**决策帧上的 `argmax_a Q(s,a)`**。搜索仍负责 oGCD 与歌轴，但第一槽的 GCD 被钉在
  `argmax` 上（候选面 = 生产的第一槽候选面：Ready / 控制 / DoT 黑名单 / 绝峰箭与伶牙俐齿的到期门照旧）；
  叶子（`Damage + max_a Q(s_leaf, a)`）只用来给 oGCD 集合与续跑排序。这样状态主项（含 DoT 剩余）
  在同一个决策帧上对所有动作相同、被 `argmax` 消掉——第一轮用 afterstate 的 `V` 比较、DoT 剩余负系数
  惩罚刷新的机制因此不再出现。`Damage + max_a Q` 替换 `TerminalStock`。
- **不做**：不做 FVI 迭代（`Q` 的 MC 目标已经是 γ = 1 的收场值，没有下一版 `Q` 的 max 需要用未见过的动作特征再估）；不把动作特征写进状态特征表（状态表仍是 44 个，`state` 模型完全不受影响）。

# 叶子接线（opt-in）

`BardSequenceSearch` 的叶分：

```
Utility == null:  Damage + TerminalStock        （再叠 D3 的 Σ price·x）
Utility != null:  Damage + V(s)                 （不再加 TerminalStock；model = state）
Utility != null:  Damage + max_a Q(s, a)        （不再加 TerminalStock；model = advantage）
```

`Damage` 是这条序列从根帧到节点已经兑现的伤害；`V(s)` / `max_a Q(s,a)` 是「从 s 到战斗结束」的期望伤害，两项相加就是这条序列的期望总伤害。**两种模型都已包含状态里的 DoT 剩余**，所以替换而不是叠加 `TerminalStock`。优势模型的 `max` 只遍历诊断 GCD 面（`BardRollout.CanUse` + DoT 黑名单 + 伶牙俐齿前提），每帧额外 11 次 `Q` 求值；**第一槽的 GCD 另由决策帧上的 `argmax_a Q(s,a)` 钉死**（生产候选面，见上节「诱导策略」），叶子只负责 oGCD 与续跑的排序。`Utility == null` 的默认路径仍然一次空判都不多。`Utility` 与 `Prices` 互斥（CLI 同给 → 退出码 2）。

装载：`--utility=<path>`（只 `eval` / `run` / `trace` / `baseline` 收；`eval utility` 生产文件、自己不收它；`eval ceiling` / `eval prices` 明确拒绝）。装载校验 schema / version / featureCount / 特征名顺序 / `factsHash` / `utilityHash` / 系数有限，任一不符抛 `InvalidDataException`（退出码 2），不静默退回「没有价值层」。

# 可复现性与失效

- **`utility.json` 是可复现的**：没有墙钟、没有 `System.Random`；同一组系数 + 同一份 `factsHash` + 同一份特征表 → 逐字节相同。`fit.json` 里的 `wallClockMs` 是证据，不进契约。**`state` 的规范输入与落盘键序在第二轮里逐字未改**（缺省不写 `model`），第一轮的 `utility.json` 仍按原哈希装载；`advantage` 是另一份规范输入（多 `model` 字段、65 个特征）。
- **诱导策略的读数不是逐位复现承诺**：拟合是近似解（岭回归 / 有限轮迭代），换机器 / 换运行时不应改变数值（仍无随机数），但这里**不承诺**与 D0 同级的「同一输入逐位相同」。
- 一份 `utility.json` 只对一份 `factsHash` 有效；职业事实、特征表或机制改动后必须重拟合。`model` 不参与自动推断：装载端按字段值选特征表，未知值直接拒绝。
- `gameVersion` / `fittedOn` 只作证据，不进哈希；读的人自己判断是否过期。
- 样本不足 → 拟合整份不出包（退出码 1 / 2），不写 0 冒充「没有价值」。

# 不做什么

- 不定义职业事实（[brd-facts-v1.md](../../contracts/brd-facts-v1.md)）、影子价格（[brd-prices-v1.md](brd-prices-v1.md)）或 KPI 门槛（[brd-kpi-v1.md](../../contracts/brd-kpi-v1.md)）。
- 不作为奖励或验收读数：V 是搜索的叶分，目标值仍是 `ObjectiveValue = ExpectedDamage + PartyBuffDamage`。
- 不跨过 mask：玩家控制、DoT 黑名单、死亡恢复与宿主契约永远是硬约束（计划 §纪律 6）。
