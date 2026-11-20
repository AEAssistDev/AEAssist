> 回答什么问题 / 读者 / 不回答什么：回答策略面上每一个取值**现在是多少、凭什么这么取、改了会动到哪些读数**；读者是改策略数据、复核读数归因的人；不回答收益算术（见 [valuation.md](valuation.md)）、不回答指标定义与门槛（见 [evaluation.md](evaluation.md)）、不留改动史与迭代过程（过程在 `artifacts/analysis/value-iter-*.md`）。

> 行号锚定当前工作树；与代码不一致时以符号名为准。

> 每个取值的依据只有两类：**事实**（时间轴、诗人包里由 Codegen 生成的 `Generated/Facts.g.cs`（`acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs`）、世界常数、动作表）与**从原则推出**（写明哪条原则、哪个式子）。既不是事实也不是推出来的数不许出现在这张表里。

# 策略面：排班项与容差

策略数据只有两处：`src/AEAssist.ACR.BardAI/Policy/SchedulePlan.cs` 的排班项，与同目录 `BardPolicyParameters.cs` 的两个容差。生产默认值是 `SchedulePlan.Default` / `BardPolicyParameters.Default`（由 `BardPolicyOptions.Schedule` / `.Parameters` 收下），`BardScheduler` 只读它们。

| 项 | 现值 | 含义 | 依据 | 若改动会影响 |
|---|---|---|---|---|
| `SongAxis[0]` | `3559`（放浪神的小步舞曲） | 歌轴第一首 | **事实**：动作 id 与其歌身份来自动作表（`BardActionTable` / `Facts.g.cs` 的歌动作行） | 换首曲 = 换整套窗内相位；三集 `R` 与 `own-buff-align-share` 同时动 |
| `SongAxis[1]` | `114`（贤者的叙事谣） | 歌轴第二首 | 同上 | 同上 |
| `SongAxis[2]` | `116`（军神的赞美歌） | 歌轴第三首，承担周期压缩量 | 同上 | 同上；`idle-aligned` 里的歌这一类读数直接跟着变 |
| 歌轴顺序 | 放浪神 → 贤者 → 军神 | 三首串成 135 秒的循环 | **从原则推出**：歌时长 45 秒、复唱周期 120 秒（`GeneratedFacts.SongDurationMs = 45000`、`Gauge.SongCycleMs = 120000`，`Facts.g.cs:24`），三首必须压回 120 秒；顺序取自「两首团辅歌在前、军神在后」——军神段是加速段，压在末尾对 GCD 预算最省 | 顺序决定窗头落在哪首歌里；动它 = 动 `own-buff-align-share`、`burst-overlap-gcds` 与三集 `R` |
| `SongAxis[0].CutLeadMs` | `2000` | 放浪神提前 2 秒切出（唱 43 秒） | **从原则推出**：有效切点 = `CutLeadMs + SongCutWeaveLeadMs = 2800 ms`，即「剩 3 秒」——歌的诗心判定落在剩 42/39/…/3 秒，**45 秒与 0 秒不判定**（`ffxiv-brd-pve.md:74`）。攻略的 42 秒切与本仓 43 秒切拿到相同诗心次数，差的是歌自身增益一秒 | `resource-waste` 的诗心桶（少一次判定 = 少一层诗心）、`pitch-perfect` 发数、三集 `R` |
| `SongAxis[1].CutLeadMs` | `2000` | 贤者提前 2 秒切出（唱 43 秒） | 同上 | 同上 |
| `SongAxis[2].CutLeadMs` | `11000` | 军神提前 11 秒切出（唱 34 秒） | **事实 + 式子**：`45000 − 34000 = 11000`，120 秒周期下军神段只能占 34 秒（`artifacts/analysis/v1-policy-parameters.md` P04）；本节压缩量 = 周期余量，因为它后面没有第四首要接 | 军神段长度 = GCD 加速时长；动它 = 动 `abc-uptime`、`burst-overlap-gcds` 与三集 `R` |
| 三首提前量之和 | `2000 + 2000 + 11000 = 15000` | 三首 135 秒压回 120 秒 | **从原则推出**：`3 × 45000 − 120000 = 15000` | 改任一提前量而总和不为 15 秒，歌轴与爆发周期就会逐圈漂开：第二圈窗头不再落在同一首歌的同一相位 |
| `BurstHead` 猛者 `101` | `GcdOffset = 0`（窗头当拍） | 猛者落在时间轴窗头那一拍 | **从原则推出**：`DueAt = 锚点 + GcdOffset × GcdSlotMs`（`BardScheduler.DueAt`，`GcdSlotMs = 2500`，`Facts.g.cs:23`）；锚点就是时间轴声明的窗头，`GcdOffset = 0` 才是「窗头即落地」 | `first-use-offset`（猛者上限 2 500 ms = 一个槽位，晚一拍必越界）、`own-buff-align-share`、三集 `R` |
| `BurstHead` 战斗之声 `118` | `GcdOffset = 1` | 第二拍与光明神同拍织入 | **从原则推出**：两件都是 0 威力 buff，必须在窗内最靠前的 GCD 织入，且不能占掉窗头当拍的 GCD；`118` 与 `25785` 同为 1 = 同一拍的两个插槽 | `burst-overlap-gcds`（窗内 GCD 数）、`party-align-share`、三集 `R` |
| `BurstHead` 光明神 `25785` | `GcdOffset = 1`，且受「猛者未交出就不交」保序约束 | 与战斗之声同拍，但排在猛者之后 | **从原则推出**：光明神的返场余音要落进猛者窗（同拍晚 0.6 秒就整发 700 掉出窗）；保序只在时间轴声明了窗时生效（`BardScheduler.TryDueBurst` 的 `IsRadiantFinaleGatedByRagingStrikes`） | `own-buff-align-share`（返场余音/共鸣箭在窗内）、`burst-overlap-gcds`、三集 `R` |
| `BurstHead` 纷乱箭 `107` | `GcdOffset = 2` | 第三拍交出 | **从原则推出**：纷乱箭给的是「下一发武器技能必暴」，本身 0 威力，往后一拍照样吃满窗，而把第二拍让给两件团辅；再往后一拍会压到窗内第一个高威力 GCD | `burst-window-actions` 的纷乱箭项、`refulgent-proc-waste`、三集 `R` |
| `ApexHold` | `16496`、`RagingRemainingAtLeastMs = 8000`、`RagingCooldownBelowMs = 12000` | 绝峰箭的暂缓条件：猛者还剩 ≥ 8 秒、或猛者冷却 < 12 秒时先打别的 GCD | **从原则推出**：绝峰箭（16496）给自己上「爆裂箭可用」，一对 apex+blast 要 5 秒（两发 GCD）；`8 000 = 5 000 + 一个 GCD 余量`，`12 000 = 窗长 20 000 − 8 000`（对称带）。阈值只写**时间**，因为它要跨 GCD 速度与歌相位不变 | `own-buff-align-share`（爆裂箭 700 的窗内占比）、`burst-window-actions` 的绝峰箭/爆破箭项、三集 `R`；副作用是暂缓期间灵魂之声可能溢出 → `resource-waste` |
| `BurstHeadHold` | `3560`（伶牙俐齿） | 窗头四件没交齐之前扣住的动作：DoT 续期要等团辅落地 | **实测 + 从原则推出**：伶牙俐齿把这一发的伤害记成双 DoT 的快照基准，窗头四件分拍落地（猛者 0、团辅 1、纷乱箭 2），交齐之前续期会把基准记在增益之外。三集 × 20 副本配对（**100ms 尺子 G1，G2 下未重测**，跨尺子不可相减，见 [evaluation.md](evaluation.md) 的「尺子的代数」）：`reference-102` +0.180 %（18 正 1 负 1 零，p = 7.6e-5）、`reference` +0.301 %（20 正，p = 2e-6）、`reference-101` +0.098 %（13 正 4 负 3 零，p = 0.049），三集合计 +0.178 %（p = 0）；同一条扣留面换到非 DoT 动作上三集全负（−0.439 %），所以增益来自 DoT 续期本身 | DoT 段落的快照基准与落点：`own-buff-align-share` 的 DoT 桶、三集 `R`；判据只到「窗头交齐」为止，扣更久会断档；**安全豁免**：安全层这一拍判出强制续期时扣留对那一件不生效（`BardSafetyPolicy` 判、`BardPruneRules` 放行），完整取值见 [negative-results.md](negative-results.md) 的「资源门接进 L1」 |
| `SongCutWeaveLeadMs` | `800` | 切歌指令要在歌尾再提前这么多毫秒织入 | **实测平台 700–1000 ms**（`BardPolicyParameters.cs` 的原注释）：取 0 或 350 时切歌指令赶不上后半段，歌会断档一整圈 | 歌断档 = 战歌增益缺失：`idle-aligned`、`own-buff-align-share`、三集 `R` |
| `BurstStepSkipGraceMs` | `5000` | 排班项到期却不合法（复唱没转好 / 起手 plan 刚交过）时搁置多久再试 | **实测**：两个 GCD 格（`2 × GcdSlotMs`）；锚点取歌轴起点与复唱实测最多差 2.2 秒 | 调小 = 整圈丢件（实测每圈少两件开关）；调大 = 晚交，窗头那拍被别的动作占掉 |

## 两个容差为什么留在这里而不是并进排班表

`SchedulePlan` 描述「什么时候交哪一件」，`BardPolicyParameters` 描述「交不出去时等多久」。前者是策略，后者是执行面的机制容差（织入余量、搁置时长），两者改动的影响面也不同：改排班项动的是**决策**，改容差动的是**落地时刻**。混在一起会让「策略改了」与「网络/后摇变了」在读数上分不开。

## 怎么复核一次读数用的是哪版排班与哪把队伍尺子

报告里带两份指纹：`ScheduleFingerprint.Of(plan, parameters)` 把排班取值拼成一行无歧义文本（每项一行、字段空一格）后取 SHA-256；`ProfileFingerprint.Of(SimulatedPartySpec)` 把队伍剖面九字段拼成同样形状的 `profile-v1` 文本后取 SHA-256。

- `eval scenario` 的报告顶层写 `ScheduleHash`、`ProfileHash`、`SongCutWeaveLeadMs`、`BurstStepSkipGraceMs`，控制台另打一行 `scenario policy scheduleHash=… profileHash=…`；
- `eval kpi` 的 JSON 顶层 `policy` 块写同样四项（`schemaVersion = 4`），控制台打 `kpi policy scheduleHash=… profileHash=…`。

指纹只覆盖可调面，不覆盖动作表与收益算术——那两处分别由 `formulaHash`（KPI 公式面）与包版本负责。两跑对不上时，先看 `ScheduleFingerprint.CanonicalText` 或 `ProfileFingerprint.CanonicalText` 的哪一行不同，再看读数。

## 不在策略面里的数

- 收益算术的常数（`FillerGcdPotency = 235`、`RefreshDeadlineMs = 3000`）与用户设置项（`burst` / `dot` / `opener` / `iron_jaws_safety`）不进排班，见 [tuning.md](tuning.md)。
- 药水时点不由排班决定：仍由 `BardPotionRule` 的起手期望判。
