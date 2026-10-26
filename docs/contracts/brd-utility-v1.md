> 回答什么问题 / 读者 / 不回答什么：回答 D4「续期价值 `V(s)`」的**机读形状**——44 个特征的名字与顺序、单位、出处、`utility.json` 的字段、`utilityHash` 规则、拟合方法（拟合值迭代 + 分区岭回归）与装载校验；读者是拿这份文件接叶子、复现拟合、或改特征表的人。不回答职业事实（见 [brd-facts-v1.md](brd-facts-v1.md)）、不回答影子价格（见 [brd-prices-v1.md](brd-prices-v1.md)）、不回答 KPI 门槛（见 [brd-kpi-v1.md](brd-kpi-v1.md)）、不回答读数叙述（见 [ai-acr/readings.md](../ai-acr/readings.md)）与负结果（见 [ai-acr/negative-results.md](../ai-acr/negative-results.md)）。

> 状态（2026-10-26，D4）：**已实现，缩减轮（reduced-round）未过判据①，价值层保持 opt-in**。`eval utility` 按本契约跑通一次缩减轮（**29.1 min / 20 核**：11 场、500 状态 / 3 222 转移 / 3 131 场 MC 续跑、10 轮上限），产物在 `artifacts/utility/`（`utility.json` + `Utility.g.cs` + `fit.json` / `fit.md`）。V_0 对 MC 目标的 r² = **0.972**，留出 Bellman 残差在第 4 轮最低（170 437）后反升；诱导策略在 `free` + `lindwurm` 上 **−5.258 % / −9.324 %**，combined（120 秒折算）**−6.912 %**（判据①门槛 +0.4968 %），`dotUptime` **55.8 % / 34.3 %**（判据③门槛 95 %），配对 seed ci95 **[−1 115.6, −786.4]**（判据②要求下界 > 0）。三条判据全不成立；`utilityHash` 见 `artifacts/utility/fit.json`（本地可重跑，同一组参数应逐字节复现）。失败机制见 [readings.md](../ai-acr/readings.md) 与计划 §D4 的状态行（线性 V 的水平被时间特征吃掉、DoT 剩余系数为负 ⇒ 叶子惩罚补 DoT）。
> **没有接 Codegen**：价值层是 opt-in、`Utility.g.cs` 不参与编译，训练器里的确定性写入器按本文件的规范形状直接生成；`utilityHash` 的规范 JSON 只在 `UtilityDocument` 一处实现。
> 叶子接线只在 `--utility=<path>` 下发生（`BardPolicyOptions.Utility`，默认 `null` ⇒ 与没有价值层逐位相同）。默认路径、`dotUptime`、门槛与 KPI 均未改。
> **诱导策略的读数不是逐位复现承诺**：V 的拟合是近似解，与 D0 的「同一输入逐位相同」不同级（计划 §D4 允许删掉这条承诺）。

# 一句话

`V(s)` 是「从任意状态到战斗结束的期望伤害」，线性模型 `V(s) = Σ β_i · f_i(s)`；44 个特征全部从 `Facts` / `BardRollout` / `BardState` / 量谱 / 状态剩余 / 时间轴推出。它学的是**续期价值**，不是叶子分，也不是影子价格：接进搜索时叶分换成 `Damage + V(s)`（替换 `TerminalStock`，因为 V 的训练目标已包含状态里的 DoT 剩余）。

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

- `coefficients` 的键 = `features` 的名字，顺序固定；44 个都在，值必须是有限数（没有 `null`：线性价值函数没有「未拟合的项」，拟合失败就该整份不出包）。
- `diagnostics` 是**证据**，不进 `utilityHash`；其中不含墙钟（`utility.json` 同输入逐字节相同）。
- `states` / `transitions` / `iterations` 是产生这份系数的数据集规模（计划 §D4「产出」要求记每轮样本数）。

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

**战斗结束**：`fightEndElapsedMs ≤ 0` = 不知道（`free` 这类无 `FightEndMs` 的木桩）。此时整棵树用**同一个假想终点** = 根帧 + `BardUtility.NominalHorizonMs`（120 秒），特征 `fightEndKnown = 0`。搜索在 `Decide` 开头只算一次终点，子节点靠 `roll.NowMs` 扣。

# `factsHash` 与 `utilityHash`

`factsHash`（`BardUtility.FactsHash`，静态计算）：

1. 规范输入 = 字符串 `brd-utility-facts-v1\n` + `GeneratedFacts.FactsHash` + 换行 + 44 个特征名（按顺序，各一行）。
2. 对 UTF-8 取 SHA-256，小写十六进制。
3. 换职业事实表或改特征表（增删/重排/改名）都会换哈希；旧系数随之失效。

`utilityHash`：

1. 覆盖 `{schema, version, factsHash, featureCount, features, coefficients}`（不含 `gameVersion` / `fittedOn` / `iterations` / `states` / `transitions` / `method` / `diagnostics` / `utilityHash`）。
2. 规范 JSON：无空白、键按本文件顺序、浮点写 IEEE **双精度**位模式的 16 位十六进制（`BitConverter.DoubleToInt64Bits` 的 `X16`）、整数按 `InvariantCulture`、字符串最小转义。
3. 对 UTF-8 字节取 SHA-256，小写十六进制。
4. `utilityHash` 只在 `UtilityDocument` 一处实现；装载端重算并逐字比对。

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

# 叶子接线（opt-in）

`BardSequenceSearch` 的叶分：

```
Utility == null:  Damage + TerminalStock        （再叠 D3 的 Σ price·x）
Utility != null:  Damage + V(s)                 （不再加 TerminalStock）
```

`Damage` 是这条序列从根帧到节点已经兑现的伤害；`V(s)` 是「从 s 到战斗结束」的期望伤害，两项相加就是这条序列的期望总伤害。**V 已包含状态里的 DoT 剩余**，所以替换而不是叠加 `TerminalStock`。`Utility` 与 `Prices` 互斥（CLI 同给 → 退出码 2）。

装载：`--utility=<path>`（只 `eval` / `run` / `trace` / `baseline` 收；`eval utility` 生产文件、自己不收它；`eval ceiling` / `eval prices` 明确拒绝）。装载校验 schema / version / featureCount / 特征名顺序 / `factsHash` / `utilityHash` / 系数有限，任一不符抛 `InvalidDataException`（退出码 2），不静默退回「没有价值层」。

# 可复现性与失效

- **`utility.json` 是可复现的**：没有墙钟、没有 `System.Random`；同一组系数 + 同一份 `factsHash` + 同一份特征表 → 逐字节相同。`fit.json` 里的 `wallClockMs` 是证据，不进契约。
- **诱导策略的读数不是逐位复现承诺**：V 的拟合是近似解（岭回归 + 有限轮迭代），换机器 / 换运行时不应改变数值（仍无随机数），但这里**不承诺**与 D0 同级的「同一输入逐位相同」。
- 一份 `utility.json` 只对一份 `factsHash` 有效；职业事实、特征表或机制改动后必须重拟合。
- `gameVersion` / `fittedOn` 只作证据，不进哈希；读的人自己判断是否过期。
- 样本不足 → 拟合整份不出包（退出码 1 / 2），不写 0 冒充「没有价值」。

# 不做什么

- 不定义职业事实（[brd-facts-v1.md](brd-facts-v1.md)）、影子价格（[brd-prices-v1.md](brd-prices-v1.md)）或 KPI 门槛（[brd-kpi-v1.md](brd-kpi-v1.md)）。
- 不作为奖励或验收读数：V 是搜索的叶分，目标值仍是 `ObjectiveValue = ExpectedDamage + PartyBuffDamage`。
- 不跨过 mask：玩家控制、DoT 黑名单、死亡恢复与宿主契约永远是硬约束（计划 §纪律 6）。
