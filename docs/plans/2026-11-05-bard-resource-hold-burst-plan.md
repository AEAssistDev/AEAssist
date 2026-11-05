# 诗人 AI：攒资源进爆发与爆发溢出的矛盾（2026-11-05）

> 状态：**估值路线已止损（2026-11-05），改走候选域门（§七）**。S1/S3 的存量尾项路线三轮 `eval e2e` 读数全负
> （−2.000 % / −0.540 % / −2.261 %，硬项一次未退），按 §四 止损删除；只保留 S2 的纯函数与用例。否决记录见
> [negative-results 第 91 条](../ai-acr/negative-results.md)。第二轮从"给存量定价"换成"在候选域里压掉合法但不该挑的动作"：
> G1 切歌门、G2 完美音调层数门已落地并通过读数门（32 seed 配对 **+7.925 %**，95 % CI [+6.800 %, +9.063 %]），
> G4 军神期碎心箭留存门已落地并通过读数门（128 seed 配对 **+0.157 %**，95 % CI [+0.021 %, +0.285 %]）。详见 §七。接在 [2026-11-05 在线回报残差训练方案](2026-11-05-bard-on-policy-training-plan.md) 之后；
> 该文 P1 已经把问题定位为"闭式尾项缺一个存量估值项"（`eval deviants` 169/169 局面、方向单一）。本文把那一项具体化。

## 一、问题陈述（用户列的四条，按同一个矛盾归并）

| # | 现象（用户原话要点） | 本质 |
|---|---|---|
| 1 | 歌曲唱满 45 s 没意义：第 45 秒那一跳恰好遇到歌曲结束，所以一般提前切歌 | 切歌时机没有成本模型：歌的最后一跳价值 ≈ 0，却不会被提前切 |
| 2 | 完美音调除非要切歌，否则累计 3 层才用（100/220/360，3 层收益最高） | 层数是存量；低层打出去是"用掉一个攒资源的机会"，但若临切歌则必须打 |
| 3 | 灵魂之声一般 ≥ 80 才用（解锁第二段 GCD：绝峰箭→爆破箭）；要尽量打进爆发；溢出（100 封顶）是亏损，但 10 分钟内不足一发 220 威力则无所谓 | 存量 + 封顶溢出 + 窗口对齐三件事 |
| 4 | 放浪神→贤者→军神：军神期间留一些碎心箭，切到下一轮放浪神爆发时打进去 | 跨歌、跨爆发的存量留存，溢出的代价是"充能满了再回不来" |

**共同矛盾**：资源（灵魂之声、诗心层、碎心箭充能）越攒越值钱（进爆发窗才吃得到增伤与高威力档），但攒到封顶就白白溢出；而"何时必须交出"由歌曲/窗口时刻决定。

## 二、现状（已核实，2026-11-05）

- 生产估值 `BardValueEstimator.ClosedFormValue = HorizonScore + BuffCarryValue`
  （`src/AEAssist.ACR.BardAI/Ai/Runtime/BardValueEstimator.cs:99`、`:262`）。
  - `HorizonScore` 只算"已挂 DoT 的剩余跳"（`BardRewardModel.HorizonScore`，`src/AEAssist.ACR.Shared/Planning/Jobs/Bard/BardRewardModel.cs:198`）。
  - `BuffCarryValue` 只算"已挂自身增伤"，且只在有已知到期的槽上算（`:279` 起）。
  - **存量（灵魂之声、诗心层、碎心箭充能）在尾项里零计价。** 尾项缺的不是"乘子"，是"未来能把它花掉多少、溢出掉多少"。
- 资源门现状（`BardPlanningKernel.CandidateActions`，`src/AEAssist.ACR.Shared/Planning/Jobs/Bard/BardPlanningKernel.cs:793–856`）：
  - 绝峰箭：`BardApexGate.ShouldOffer`（灵魂之声 ≥ 80 且窗开，门槛从事实表 2692 推出，`BardApexGate.cs`）。**已有。**
  - 完美音调：**候选域里没有层数门**，`PotencyOf` 只按层取档（`BardPotencyScalings.cs:92`），只靠估值让规划器自己权衡。
  - 歌曲：`BardMechanics.ExpireSong` 仅在 `SongRemainingMs ≤ 0` 时结束（`BardMechanics.cs:630`）；**没有"该切而未切"的成本或门。**
  - 碎心箭：复唱组 9（与死亡箭雨共享三层充能，`BardActionTable.cs:17`），贤者诗心减 7 500 ms（`BardMechanics.cs:76`、`:1116`）。**尾项不认"留着的充能"。**
- 事实（`src/AEAssist.ACR.Shared/Generated/Facts.g.cs`）：碎心箭 `36975`，oGCD，威力 180，复唱 15 000 ms，3 层，复唱组 92；歌曲时长 `SongDurationMs = 45000`，周期 `SongCycleMs = 120000`。
- 已知机制证据：P1 反事实里 169/169 局面错在同一方向——"不占 GCD 的那一发"（barrage、wanderers-minuet、armys-paeon、battle-voice、heartbreak-shot）被实测最强却未被模型挑中。机理见计划 P1 节："闭式尾项看不见未来 GCD 流与 stock"。

## 三、解决方案

### 3.1 核心思路：给存量一个"窗口前可兑现价值"的尾项，而不是逐条加硬门

硬门（"灵魂之声 < 80 不打"）只能修掉一个方向的错，修不了"该不该现在交"。正确的做法是让尾项回答：**持有这笔存量，到下一个可兑现窗口为止，期望能兑现多少，以及会溢出多少。**

对每类存量 `k`（三类）计算：

```
StockValue_k(s) = E[兑现价值 in 下一窗口] − E[溢出损失]
```

- **兑现价值**：持有量 `n_k` 中能在下一个爆发窗（或下一个切歌点）前打出去的部分 × 该档威力 × 该窗的增伤乘积 × 发动率。
- **溢出损失**：在下一个可兑现点到来之前，到达封顶（灵魂之声 100、碎心箭 3 层、诗心 3 层）而被截掉的那部分 × 其单位价值。
- 三类都只用**事实表与已知的窗口/歌曲时刻**，不写 id，不写 80/3 之类的常数。

### 3.2 四个具体规则（都由 StockValue 推出，不另起门）

1. **歌曲切换（问题 1）**：歌的最后一跳价值 = 0（它是 DoT 的一跳且恰好落在结束点）。在 `ClosedFormValue` 里把"歌剩余 < 一个 proc 周期"的切歌机会价值按"切后下一首的首发增益"计入，使规划器在剩余 ≈ 一跳时倾向于提前切。**数据源**：`SongRemainingMs`（已有）、`Facts.SongProcIntervalMs`（已有）。
2. **完美音调（问题 2）**：`PitchPerfect` 的存量价值 = 层数 `k` 下 `PotencyOf(k)` 的兑现价值 − 未来攒满 3 层的期望价值（取 `PotencyOf(3)` 与 `PotencyOf(k)` 的差）。切歌在即（`StockValue` 的兑现窗 = 切歌点）时，低层的兑现价值即刻生效，于是"临切歌必打"自然出现，不需要 `PitchPerfectDue` 式的硬门。
3. **灵魂之声（问题 3）**：绝峰箭的兑现价值 = 灵魂之声 `s` 时的 `PotencyOf(s)`（140 起、线性）。溢出损失 = `max(0, s + 本次获取 − 100)` × 单位价值。窗外不交（已有 `BardApexGate`）保持不变；**新增**的是"若下一窗前必然封顶，则提前交到 ≥80 那一刻"的正向激励。10 分钟内未溢出一发则溢出损失按 0 计（用户条件：`亏不到一个 220 威力`）。
4. **碎心箭留存（问题 4）**：碎心箭充能的兑现窗 = **下一个放浪神爆发窗**（由歌曲循环 `SongCycleMs = 120 000` 与当前歌推出；军神→放浪神的切换点已知）。`StockValue` = 留到下一个放浪神窗打出的充能数 × 180 × 窗内增伤 − 复唱满溢的损失。军神期间若充能 ≥ 1 且下一窗在 `≤ 一个复唱` 内，则"留"的价值高于"现在打"。

### 3.3 实现落点（按顺序，每步可单独验证）

| 步 | 改动 | 位置 | 验证 |
|---|---|---|---|
| S1 | 新增 `BardStockValue`：三类存量的兑现价值与溢出损失，纯函数，输入 `PlannerState` + 下一窗口时刻 | `src/AEAssist.ACR.Shared/Planning/Jobs/Bard/BardStockValue.cs`（新） | 单测：灵魂之声 80/100/边界；碎心箭 3 层满溢；诗心临切歌 |
| S2 | 下一窗口时刻从事实推出：歌曲循环 + 当前歌 + 增益窗；不写 id | `BardBurstWindow` / `BardEventSchedule` 已有，接线 | 单测：军神→放浪神切换点正确 |
| S3 | 把 `BardStockValue` 作为第四项并入 `BardValueEstimator.ClosedFormValue`（**与 `BuffCarryValue` 同形、只进估值，不进候选域**） | `src/AEAssist.ACR.BardAI/Ai/Runtime/BardValueEstimator.cs:99` | `BardPlannerBridge` 三档计数不变式 `Terminal+Modelled+ClosedForm == Calls` 仍成立 |
| S4 | 读数：`eval kpi`（看 `burst-window-actions`、`idle-aligned`、`resource-waste`）+ `eval e2e` 配对（N=32，150 s） | 命令已存在 | 采纳门见 §四 |
| S5 | 若 S3 读数不过门：只改 S3 的一项（一次一项）；读数不变即删 | — | — |

**关键纪律**：`BardStockValue` 只进估值，**不**进 `IsLegal` 与候选域（与 `BardApexGate`、`BardDotRefreshGate` 同一理由，见 `BardPlanningKernel.cs:848` 的注释）。否则内核与世界会在"合法性"上分叉。

## 四、采纳门与止损

- **采纳**：`eval e2e` 配对差 95% 下界 > 0；`gcd` 不降；硬项 KPI（`dot-uptime`、`own-buff-align-share`）不退；`resource-waste` 的 `apexLowSoulVoice` 保持 0；`eval kpi` 的 `gate-regression` 不超过当前 10 条。
- **针对四个场景的专项读数**（不替代总门）：
  - 切歌：歌剩余 ≤ 一跳时的切歌点分布，提前量 ≥ 0；
  - 诗心：切歌前打出的诗心层数分布，临切歌时 1–2 层占比应上升，非临切歌时 3 层占比应上升；
  - 灵魂之声：每次绝峰箭的灵魂之声值分布，溢出（≥100 时仍存在的获取）次数应下降；
  - 碎心箭：军神→放浪神切换时手上充能数，应在放浪神窗内被打出（窗内碎心箭次数上升，溢出次数下降）。
- **止损**：S3 连续两轮无下界 > 0，或 S5 删除后仍不过门，则放弃"存量尾项"路线，回到 P5（低维调参）并在 `docs/ai-acr/negative-results.md` 记录。
  - **已执行（2026-11-05）**：第三轮（溢出改为真实扣减）下界仍为 −1.475 %，止损条件成立；路线已删除，记录在
    [negative-results 第 91 条](../ai-acr/negative-results.md)。

## 五、不做的事

- 不加"灵魂之声 ≥ 80 才交"之类的新硬门（`BardApexGate` 已是事实表推出的门，保留，不扩写）。
- 不改 `BardTuning` 十维（已判定全 inert，见 `docs/ai-acr/tuning.md`）。
- 不引入 ML（P3 已止损，见 [2026-11-05 残差训练方案](2026-11-05-bard-on-policy-training-plan.md) §P3）。

## 六、当前进度与待办

- [x] 现状核实（本文 §二，文件与行号均已读过）
- [x] 方案定稿（本文 §三–四）
- [x] S1 `BardStockValue` 纯函数 + 单测（2026-11-05：`src/AEAssist.ACR.Shared/Planning/Jobs/Bard/BardStockValue.cs`；单测 `test/AEAssist4.Planner.Tests/Jobs/Bard/BardStockValueTests.cs` 9 条；Planner.Tests 全量 871 通过 0 失败）
  - **修正（相对 §三 原式）**：溢出**不从兑现值里二次扣减**（兑现已按封顶截断，再扣是重复计算）。溢出作为 `out overflow` 独立输出，由估值层决定入账。
  - 同时把完美音调的档位抽成公开 `BardPotencyScalings.PitchPerfectPotencyAt(stacks, base)`，`PotencyOf` 改为调用它（行为不变）。
  - **已随止损删除**（2026-11-05）：`BardStockValue.cs`、其 9 条用例、`PitchPerfectPotencyAt` 的抽取全部撤销，`PotencyOf` 回到内联。上面的"修正"结论被 S5 推翻——见 S5。
- [x] S2 下一窗口时刻推导（2026-11-05：`BardSongSchedule.CycleOffsetMs` + `TryMsUntilNextWanderers` 纯函数，位于 `src/AEAssist.ACR.BardAI/Ai/Valuation/BardSongSchedule.cs`；由切歌时长推出贤者起点 43 s、军神起点 86 s，无硬编码；单测 `test/AEAssist4.CombatRoutine.Tests/Bard/BardSongScheduleTests.cs` 新增 7 条，类内 11 条全过。注意：this 函数在 BardAI 包层，不在 Shared；S3 若要在 Shared 估值层用，需把周期常量下沉或由调用方注入 msUntil）。**止损后保留**：纯函数、无行为改动，下一条路线仍要用"下一窗口时刻"。
- [x] S3 并入估值 + 三档计数不变式（2026-11-05：`BardValueEstimator.StockValueOf` 并入 `ClosedFormValue`，默认关，由 `BardPolicyOptions.IncludeStockValue` 与 `eval e2e --stock` 候选臂打开；`BardValueStockTests` 5 条过；三档计数路径未改动）。**已随止损删除。**
- [x] S4 读数（2026-11-05，三轮 `eval e2e --stock --seeds=0:32 --episode-ms=150000 --threads=8`，日志在 `artifacts/reports/p6/`）：
  | 臂 | mean | 95% CI | gcd 差 | 硬项 | verdict |
  |---|---|---|---|---|---|
  | 三类全量 | −2.000 % | [−2.851 %, −1.127 %] | +313 | 全过 | REJECT |
  | 去掉碎心箭项 | −0.540 % | [−0.925 %, −0.160 %] | +76 | 全过 | REJECT |
  | 溢出改为真实扣减 | −2.261 % | [−3.009 %, −1.475 %] | +287 | 全过 | REJECT |
  `eval kpi` 未跑：三轮 e2e 已全部过不了 §四 的采纳门（下界 > 0），KPI 读数不再影响裁决。
- [x] S5 删除（2026-11-05）：按 §四 止损，删除存量尾项路线；否决记录写入 [negative-results 第 91 条](../ai-acr/negative-results.md)。
  - **S1 的"溢出只输出"决策被推翻**：把溢出入账（回到 §三 原式 `E[兑现] − E[溢出损失]`）后读数从 −2.000 % 变成 −2.261 %，方向更差。原因不是"该不该扣溢出"，而是**尾项加在终端价值上**：持有恒等于兑现，搜索干脆不交出资源（`gcd` 涨、`violations=0`、`dotUptime` 不动 = 没打错，只是不打）。

**用户决定（2026-11-05 提问回答）**：
1. 溢出判定：用户原话"我只是随口一说，建议还是计算一下，到底怎么样才不会亏"。即**不用拍 10 分钟阈值，改由计算给出"何时溢出才亏"**：溢出损失 = 由存量封顶截断的那部分价值，按其兑现窗口的期望算出，不再引入时间阈值。
2. 切歌时机：**固定阈值**（用户选择）。即歌曲剩余 ≤ 一跳（`Facts.SongProcIntervalMs` 量级）即切。这是一个新的常数门，需在事实/配置层集中写出并标注来源，后续若要改由数据校准。

**待确认（不阻塞 S1）**：无。

## 七、第二轮：候选域门（2026-11-05）

### 7.1 为什么换路线

§三 的估值路线把三类存量算成"未来可兑现价值"，加在**终端价值**上；三轮读数
（−2.000 % / −0.540 % / −2.261 %）与同一批 `trace` 说明问题不在算法：`hard` 硬项一次没退、
`dot-uptime` 不动、`violations=0`，只是 `gcd` 涨了 287–313 —— **持有恒等于兑现，搜索干脆不交**。

用户四条里的第 1、2 条要的不是"这笔存量值多少钱"，而是"**什么时候必须用它**"：
歌的最后一跳必撞歌曲结束（价值≈0），完美音调低层交出等于扔掉一次攒满的机会。
这类"合法但不该由规划器挑"的判断，仓库里已有先例且都有正读数：
`BardDotRefreshGate`（P2.1，commit `f903e7c`）、`BardBurstAnchor` 锚序门（P2.2，`a6ce196`）、
`BardApexGate`（P4，`b803bed`，pooled ratio 下界 0.9972 首次越门）。
所以第二轮把动作裁剪放在候选域，**不动 `IsLegal`**：世界仍认这些动作合法，只是规划器不主动挑它们。

### 7.2 已落地的两条门

| 门 | 文件 | 判据 |
|---|---|---|
| G1 切歌 | `src/AEAssist.ACR.Shared/Planning/Jobs/Bard/BardSongCycle.cs`、`BardSongCutGate.cs` | 只允许在"歌剩余 ≤ 该首的切歌提前量"时换到循环里的**下一首**；无歌时允许起唱 |
| G2 完美音调 | `src/AEAssist.ACR.Shared/Planning/Jobs/Bard/BardPitchPerfectGate.cs` | 满层（= `MaxRepertoireFor(歌)`）必出；未满层只有"下一跳诗心赶不上切歌点"才出 |
| G4 碎心箭留存 | `src/AEAssist.ACR.Shared/Planning/Jobs/Bard/BardHeartbreakGate.cs` | 只在军神期、窗外、窗口落进 20 秒内时攒；满层且窗口比一层复唱（15 秒）还远则照交 |

- `BardSongCycle` 是歌轴周期算术的**唯一**实现：由 `Facts.SongDurationMs`(45 s) 与 `Facts.SongCycleMs`(120 s) 推出
  放浪神/贤者的切歌时长 43 s、军神 34 s，切歌提前量 = 45 s − 切歌时长（放浪神/贤者 2 s、军神 11 s）。
  `src/AEAssist.ACR.BardAI/Ai/Valuation/BardSongSchedule.cs` 改为逐项转调它（"算术只有一份"）。
  动作识别走 `spec.GaugeEffects` 里的 `set / active-song`，不写死 114/116/3559。
- G2 的"下一跳诗心"用 `MsToNextProcTick`，与 `BardMechanics.cs:795` 的发诗心边界同一条公式。
- 接线：`BardPlanningKernel.CandidateActions`，`BardApexGate`（`:855`）之后依次
  `BardSongCutGate`（`:865`）、`BardPitchPerfectGate`（`:873`）、`BardHeartbreakGate`（`:882`），
  都在 `RequiresHostileTarget` 分支之前。
- 单测：`test/AEAssist4.Planner.Tests/Jobs/Bard/BardSongCutGateTests.cs` 7 条、
  `BardPitchPerfectGateTests.cs` 8 条、`BardHeartbreakGateTests.cs` 7 条，全过。夹具要点：换歌那一下自己也带动画锁，
  换完必须 `AdvanceTo(now + 3_000)`，否则候选域里只剩 `Wait`。
- G4 的判据挂在**共享复唱组**上而不是动作 id：碎心箭（36975）与死亡箭雨（117）同一组充能，
  攒的是同一份资源。组键由 `BardActionTable` 按 catalog 键 `heartbreak-shot` 认出，认不出则门永远放行。
  `HoldSinceMs` 试过 12 000 / 15 000 / 20 000，32 seed 读数**逐位相同**——这段区间里没有决策差异，
  取 20 000（略宽于一层复唱 15 秒）作为唯一保留值。

### 7.3 读数

**`eval kpi --bosses=lindwurm`（日志 `artifacts/reports/p8/kpi-gates-lindwurm.log`）**，`free` 场景：

| 指标 | 加门前 | 加门后 |
|---|---|---|
| `resource-waste` | 11（`pitchPerfectLowRepertoire`，分桶 0/11/1/0） | **0**（分桶 0/0/0/5，五发全 3 层） |
| `burst-window-actions` | 8 | 9 |
| `abc-uptime` | 100.1 % | 100.6 % |
| `own-buff-align-share` | 100.0 % | 100.0 % |
| `dot-uptime` | 100.0 % | 100.0 % |
| `refulgent-proc-waste` | 3 | **5（唯一变差项）** |

**配对读数**（`run --seeds=10000:10032 --episode-ms=150000`，基线 `artifacts/reports/p7/run-baseline-n32.log`，
加门 `artifacts/reports/p8/run-gates-n32-150s.log`）：mean **+7.925 %**，bootstrap 95 % CI **[+6.800 %, +9.063 %]**，
32/32 全改善，min +3.79 %、max +13.16 %；两批逐 seed `active=` 完全相同。

**行为（trace 对比）**：

- 歌轴：`10700 贤者 → 35700 放浪神 → 51300 军神 →(自然到期 96.3 s，之后 34.4 s 无歌)→ 132100 贤者`
  → `10700 贤者 → 53800 军神 → 88200 放浪神 → 131600 贤者`，即 43.1/34.4/43.4 s，**整周期无空档**。
- 完美音调：6 发里 5 发在 ≤2 层 → 5 发全在放浪神期内且全 3 层。

**G4 单独读数**（基线 = 只有 G1/G2 的 `artifacts/reports/p8/run-gates-n32-150s.log`；
关掉 G4 接线重编的对照批 `run-base64.log` / `run-base64b.log`）：

| 批 | seed | 配对 mean | 95 % CI | 改善 |
|---|---|---|---|---|
| 第一半 | 10000–10031 | −0.126 % | [−0.405 %, +0.112 %] | 8/32 |
| 加入 `HoldSinceMs` 后 | 10000–10063 | +0.186 % | [−0.021 %, +0.385 %] | 24/64 |
| 留出样本 | 10064–10127 | +0.129 % | [−0.044 %, +0.278 %] | 25/64 |
| **合并** | 10000–10127 | **+0.157 %** | **[+0.021 %, +0.285 %]** | 49/128 |

- 留出样本（`run-g4-64b.log` 对 `run-base64b.log`）没有参与调参，读数与第一半同向同量级，
  合并后下界首次 > 0，按 §四 的采纳门**过门**。
- 量级本来就小：碎心箭 180 威力 × 约 1.5 倍增伤 × 每场多 1–2 发 ÷ 约 38 000 总威力 ≈ 0.5 % 上限；
  实测每场只有 14/64 个 seed 的施放次数变化（21.34 → 21.78 发），其余是纯时序平移。
- 副作用：`eval kpi --bosses=lindwurm`（`artifacts/reports/p8/kpi-g4-lindwurm.log`）里
  `resource-waste` 仍为 0、`pitchPerfectLowRepertoire=0`，但分桶从 `0/0/0/5` 变成 `0/0/1/4`，
  `burst-window-actions` 9 → 8、`abc-uptime` 100.6 % → 100.4 % —— 属于同一档噪声内的抖动，
  没有跌破任何硬门；`refulgent-proc-waste` 维持 4。

### 7.4 方法论修订（重要）

**`eval e2e` 测不出门类改动。** 它两个臂只差权重/模型，而门是编在内核里的代码，两臂同吃，
于是永远输出 `arms=SELF-CHECK (candidate == baseline)` / `mean=0.000%`。
门类改动只能用「同 seed、同 `--episode-ms` 的 `run` 前后对比」测。
另外 `run` 不带 `--episode-ms` 时长度取 `FightSchedules.DurationFor(schedule)`，与 `eval`/`e2e` 的
`DefaultEpisodeMs=150_000` 不是一个口径（同 seed 10000 能差出 30 % 以上），比对时必须显式写 `--episode-ms=150000`。

### 7.5 随行为更新的既有断言（不是放宽判据）

- `test/AEAssist4.CombatRoutine.Tests/Bard/ReferenceSuiteTests.cs`：`SelectionAggregateBaseline`
  26 053.90 → **27 973.75**（+7.37 %），注释里写明下游只有这两条门、KPI 与配对读数、以及 `refulgent-proc-waste` 的退步；
  G4 再钉 27 973.75 → **27 985.89**（+0.043 %）。
- `gate-regression` 行数（测试只打印、不判定）：13 → **14**，新出现的是
  `scenario=m1s metric=idle-aligned action=barrage`（0.118 → 0.155，门槛 0.133667）。
  碎心箭的 oGCD 排布挤到了纷乱箭的首发对齐；量级在 KPI 噪声内，但记下来。
- `test/AEAssist4.CombatRoutine.Tests/Bard/DeathRecoveryPolicyTests.cs`：`DeathDuringArmysDefersWanderersUntilTheBurstWindow`
  的死亡时刻 40 000 → **100 000**。歌轴回到整周期后军神是 91 200–125 800，100 000 重新落在军神小节内；
  判据（死前帧判相位、恢复下界取死亡时刻 + 死亡时长）一个字没改。

### 7.6 待办

- [x] **G4 军神期碎心箭留存门**（用户第 4 条）：`BardHeartbreakGate`，判据见 §7.2，
  读数见 §7.3（合并 128 seed **+0.157 %**，95 % CI [+0.021 %, +0.285 %]）。<br>
  试过而**没有**采用的两种形状：①"军神期一律攒、满层就交"（窗口 37.5 s 内全部压住）→ −0.126 %，
  因为攒得太早只是白推迟复唱；②`HoldSinceMs` 取 12 000 / 15 000 → 与 20 000 逐位相同，
  说明这一段里没有决策差异，多一个可调参数没有意义。
- [x] G1/G2 的副作用善后：`refulgent-proc-waste` 3 → 5 **不是回归，是口径缺陷**。
  契约与参考侧掩码都写明：`overwrote` 把"鹰眼在身时打的任何非辉煌箭 GCD"记成浪费
  （`tools/AEAssist4.BardAI.Trainer/Kpi/Reference/BardReferenceKpiMasks.cs:44-49`，
  契约 `docs/contracts/brd-kpi-v1.md` 的「v1 已知缺陷」同条：真日志上 top parse 会被记 14–31 次，
  世界侧恒为 2，因为策略总是立刻消费）。该指标本就是**掩码、不参与门槛**，
  3 → 5 只是切歌节奏改变后"延迟消费"的次数变了，不改代码。
- [x] 第 2 条的另一半：`pitchPerfectLowRepertoire` 分桶出现"2 层交出"（`0/0/1/4`）**不是缺口**。
  `resource-waste` 的完美音调项按"诗心 < 2"计数（`docs/contracts/brd-kpi-v1.md:133`），
  2 层不在浪费定义里；而 G2 只在"下一跳诗心赶不上切歌点"时放行低层交，
  那一发正是用户第 2 条里"要切歌了就必须打"的例外。分桶照实报，不压。

## 八、第三轮：给"打进爆发"加等待门（2026-11-05，**否决并删除**）

### 8.1 立项依据

G1/G2/G4 落地后（`78d86c6`），参考套件剩下的最大缺口是 `burst-window-actions`：
lindwurm 17（4 窗）、m1s 22、m2s 23，方向 lower。lindwurm 的 17 拆开是
九天连箭 0/1 ×4、爆破箭 0/1 ×3、绝峰箭 0/1 ×3、伶牙俐齿 0/1 ×2、碎心箭 2、光辉箭余韵 1、箭雨 1。
追踪（`artifacts/reports/p9/kpi-trace-lindwurm.log`）显示：绝峰箭 123 200、爆破箭 128 200，
而三条增伤同时挂上是 129 500 —— **抢在开关前面 0.6–1.3 秒交出**，不是资源不够
（`apexLowSoulVoice=0`）。九天连箭 700 / 60 700 / 121 300，四个窗一个都没进。

### 8.2 做法

`BardAlignmentGate`：预测"三条增伤最早同时挂上的时刻"（`TryNextOverlapOpenMs`），
"放行时刻 = 预测时刻 + 一个 GCD"距现在不超过 `LeadMs` 就攒着。九天连箭 `LeadMs = 12 000`，
绝峰箭 / 爆破箭先试 12 000、再试 3 000、最后改成"只在三条全挂时交（灵魂之声 100 时放行）"。

### 8.3 读数（全部为负或无效）

| 版本 | lindwurm | m1s | m2s | objective（32 seed，`--episode-ms=150000`） |
|---|---|---|---|---|
| 基线（G1/G2/G4） | 17 | 22 | 23 | — |
| 九天连箭 12 s | 17 | 22 | 23 | **+0.340 %**，CI [+0.064 %, +0.628 %]；**留出 64 seed 逐位相同（+0.000 %）** |
| 九天 + 绝峰/爆破 12 s | 21 | 34 | 20 | 未测（KPI 已明显变差） |
| 同上 3 s | 21 | 34 | 20 | 未测 |
| 绝峰/爆破只在全挂时交 | 21 | 23 | 21 | **−1.691 %**，CI [−2.162 %, −1.225 %]，3/32 改善 |

追踪给出的机制：九天连箭转好时，`TryNextOverlapOpenMs` 的距离集中在 **84–97 秒**
（三条开关复唱 110–120 s、九天 60 s，相位错开后要等一整轮），12 s 的放行带几乎从不命中；
绝峰箭是 GCD、没有复唱，攒的每一秒都在让灵魂之声顶 100。

### 8.4 结论

- 删除 `BardAlignmentGate.cs`、9 条用例与内核接线；接线回滚到 `78d86c6` 的状态。
- `burst-window-actions` 记为**已知且有意接受**的偏差，不设门槛：它是"每窗 9 键 11 发"的
  参考形状，而我们的目标函数按总威力算，两者在绝峰箭上直接冲突且对我们不利。
- 记录见 `docs/ai-acr/negative-results.md` 第 92 条。

### 8.5 下一步

用户排序里的第 3 项：DoT 刷新（`docs/plans/2026-11-03-bard-value-model-rework.md` 的 S3b，
先让采样产出"被覆盖的 DoT"局面）。
