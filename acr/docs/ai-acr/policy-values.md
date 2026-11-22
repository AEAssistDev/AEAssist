> 回答什么问题 / 读者 / 不回答什么：回答策略面上每一个取值**现在是多少、凭什么这么取、改了会动到哪些读数**；读者是改策略数据、复核读数归因的人；不回答收益算术（见 [valuation.md](valuation.md)）、不回答指标定义与门槛（见 [evaluation.md](evaluation.md)）、不留改动史与迭代过程（过程在 `artifacts/analysis/value-iter-*.md`）。

> 行号锚定当前工作树；与代码不一致时以符号名为准。

> 每个取值的依据只有两类：**事实**（时间轴、诗人包里由 Codegen 生成的 `Generated/Facts.g.cs`（`acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs`）、世界常数、动作表）与**从原则推出**（写明哪条原则、哪个式子）。既不是事实也不是推出来的数不许出现在这张表里。

# 策略面：排班项与容差

策略数据只有两处：`src/AEAssist.ACR.BardAI/Policy/SchedulePlan.cs` 的排班项，与同目录 `BardPolicyParameters.cs` 的五个标量（三个执行面容差 + 两个措施面 gate）。生产默认值是 `SchedulePlan.Default` / `BardPolicyParameters.Default`（由 `BardPolicyOptions.Schedule` / `.Parameters` 收下），`BardScheduler` 只读它们。

**五个标量的现行值**（出处都是 `BardPolicyParameters.Default`，逐项依据见下表同名行）：

| 标量 | 现值 | 类别 | 出处 / 依据行 |
|---|---|---|---|
| `SongCutWeaveLeadMs` | `800` | 执行面：切歌织入余量 | `BardPolicyParameters.cs` 注释「实测平台 700–1000 ms」；本表 `SongCutWeaveLeadMs` 行 |
| `BurstStepSkipGraceMs` | `5000` | 执行面：排班项搁置时长（两个 GCD 格） | 本表 `BurstStepSkipGraceMs` 行；`2 × GcdSlotMs = 5000` |
| `SongCutRetryMs` | `1000` | 执行面：歌切重问配额（`0–5000`，旧行为 `5000`） | 本表 `SongCutRetryMs` 行；六档实测（`250/500/1000` 同档取最高、`2500` 已越格掉档） |
| `PpMinStacksToHold` | `0`（关） | 措施面 gate：PP 层数门槛 | 本表同名行；T4.4 五格 + 三集配对否证 |
| `PpProcGuardMs` | `0`（关） | 措施面 gate：PP proc 保护 | 本表同名行；T4.4 五格 + 三集配对否证 |

歌轴余量 `BardSongCycle.DefaultCycleSlackMs = 1500` **不是**这五个标量之一（它在 `acr/src/AEAssist.ACR.BardAI/Bard/BardSongCycle.cs` 里、由 `SchedulePlan.SongAxisFor` 推三段长度），现值与出处见下表 `歌轴余量` 行；`SongCutWeaveLeadMs` / `BurstStepSkipGraceMs` / `SongCutRetryMs` 三个执行面容差与它共同决定切点余量（`CutLeadMs + SongCutWeaveLeadMs` 对 `120 000 + 1 500` 的差）。

| 项 | 现值 | 含义 | 依据 | 若改动会影响 |
|---|---|---|---|---|
| `SongAxis[0]` | `3559`（放浪神的小步舞曲） | 歌轴第一首 | **事实**：动作 id 与其歌身份来自动作表（`BardActionTable` / `Facts.g.cs` 的歌动作行） | 换首曲 = 换整套窗内相位；三集 `R` 与 `own-buff-align-share` 同时动 |
| `SongAxis[1]` | `114`（贤者的叙事谣） | 歌轴第二首 | 同上 | 同上 |
| `SongAxis[2]` | `116`（军神的赞美歌） | 歌轴第三首，承担周期压缩量 | 同上 | 同上；`idle-aligned` 里的歌这一类读数直接跟着变 |
| 歌轴顺序 | 放浪神 → 贤者 → 军神 | 三首串成 121.5 秒的循环 | **从原则推出**：歌时长 45 秒、复唱周期 120 秒（`GeneratedFacts.SongDurationMs = 45000`、`Gauge.SongCycleMs = 120000`，`Facts.g.cs:24`），三首共 135 秒，必须压回「120 秒 + 余量 1.5 秒」；顺序取自「两首团辅歌在前、军神在后」——军神段是加速段，压在末尾对 GCD 预算最省 | 顺序决定窗头落在哪首歌里；动它 = 动 `own-buff-align-share`、`burst-overlap-gcds` 与三集 `R` |
| `SongAxis[0].CutLeadMs` | `2000` | 放浪神提前 2 秒切出（唱 43 秒） | **从原则推出**：有效切点 = `CutLeadMs + SongCutWeaveLeadMs = 2800 ms`，即「剩 3 秒」——歌的诗心判定落在剩 42/39/…/3 秒，**45 秒与 0 秒不判定**（`ffxiv-brd-pve.md:74`）。攻略的 42 秒切与本仓 43 秒切拿到相同诗心次数，差的是歌自身增益一秒 | `resource-waste` 的诗心桶（少一次判定 = 少一层诗心）、`pitch-perfect` 发数、三集 `R` |
| `SongAxis[1].CutLeadMs` | `2000` | 贤者提前 2 秒切出（唱 43 秒） | 同上 | 同上 |
| `SongAxis[2].CutLeadMs` | `9500` | 军神提前 9.5 秒切出（唱 35.5 秒） | **事实 + 式子**：`45000 − 35500 = 9500`；周期 = `SongCycleMs` + `BardSongCycle.DefaultCycleSlackMs` = `120000 + 1500 = 121500`，于是军神段 = `45000 − 9500 = 35500`。提前量 = 排班数据（`SchedulePlan.SongAxisFor` 由 `BardSongCycle.CutLeadMs(军神, 0, slack)` 推），不是手写常数 | 军神段长度 = GCD 加速时长；动它 = 动 `abc-uptime`、`burst-overlap-gcds` 与三集 `R`；同时改 `ScheduleFingerprint.ProductionDefault` 与 `SongCycleSlackMs`（让位预算也跟着变） |
| 三首提前量之和 | `2000 + 2000 + 9500 = 13500` | 三首 135 秒压回 121.5 秒 | **从原则推出**：`3 × 45000 − (120000 + 1500) = 13500`（1 500 = 歌轴余量，让每首歌的"复唱就绪 → 切进去"恒有 1.5 秒） | 改任一提前量而总和不为 13.5 秒，歌轴与复唱就会逐圈错位：切点被推到复唱就绪之前（`no charge left in the recast group`）或歌轴往后漂到爆发窗之外 |
| 歌轴余量 `BardSongCycle.DefaultCycleSlackMs` | `1500` | 周期 = `120000 + 1500`；每首歌"自己的复唱就绪 → 下一次切进去"的余量恒 = 这个数 | **式子 + 实测**：余量 = 周期 − 复唱周期 = slack（三首同值，与三段怎么分无关）。扫描（`selection` / `phase` 聚合）：0 → 25462.24 / 28801.73；600 → 25462.24 / 28787.93；1000 → 25462.24 / 28366.86；**1500 → 25603.05 / 28596.53**；2000 → 25510.54 / 28552.61；2500 → 25433.27 / 28552.61。1500 是唯一"selection 取峰 + lindwurm 27667 → 28278 + 自由场保持 28744"的一档；它同时是让位预算的毫秒上界（三首各让一次 = 1800 > 1500 ⇒ 第三刀必须被拒） | 改它 = 改三段长度、`ScheduleFingerprint`、让位预算与 phase 基线；爆发网格**不受影响**（仍按 `PartyBuffCycleMs = 120000`） |
| `BurstHead` 猛者 `101` | `GcdOffset = 0`、`WeaveSlot = 0`（窗头当拍第一格） | 猛者落在时间轴窗头那一拍的第一个织入槽 | **从原则推出**：`DueAt = 锚点 + (GcdOffset + 延后) × GcdSlotMs + WeaveSlot × 600`（`BardScheduler.DueAt`，`GcdSlotMs = 2500`，`Facts.g.cs:23`；`WeaveLockBudgetMs = 600`）；锚点就是时间轴声明的窗头，`GcdOffset = 0` 才是「窗头即落地」。`P5.2` 的格点搜索把 `WeaveSlot = 1`（第二格）也当候选扫过，冠军仍是 `0` | `first-use-offset`（猛者上限 2 500 ms = 一个槽位，晚一拍必越界）、`own-buff-align-share`、三集 `R` |
| `BurstHead` 战斗之声 `118` | `GcdOffset = 1`、`WeaveSlot = 0` | 与光明神同一拍（`N` 拍），占这一拍的第一格 | **实测（`P5.2`，2026-11-22）**：从 `GcdOffset = 0` 挪到 `1` 是这次采纳的唯一实质改动——三集 20 副本配对 `+0.22 % / +0.02 % / +0.61 %`（合计 `+0.2225 %`、`p = 0.0027`、`decisionChanges = 60/60`），`selection 25 533.47 → 25 609.14`。机制解释见下一行：猛者占当拍第一格之后，战斗之声与光明神同拍各占一格，两件 0 威力 buff 就不再和猛者抢窗头第一拍。旧值 `0` 是「与猛者同拍两槽」的排法 | `burst-overlap-gcds`（窗内 GCD 数）、`party-align-share`、三集 `R` |
| `BurstHead` 光明神 `25785` | `GcdOffset = 1`、`WeaveSlot = 0`，且受「猛者未交出就不交」保序约束 | 第二拍（与战斗之声同拍，按 `WeaveSlot`/表序先后） | **从原则推出**：光明神的返场余音要落进猛者窗（同拍晚 0.6 秒就整发 700 掉出窗）；保序只在时间轴声明了窗时生效（`BardScheduler.TryDueBurst` 的 `IsRadiantFinaleGatedByRagingStrikes`） | `own-buff-align-share`（返场余音/共鸣箭在窗内）、`burst-overlap-gcds`、三集 `R` |
| `BurstHead` 纷乱箭 `107` | `GcdOffset = 3`、`WeaveSlot = 0` | 第 4 拍交出 | **实测（`P5.2`，2026-11-22）**：从 `GcdOffset = 1` 挪到 `3`，与战斗之声那格一起构成冠军 `0/1/1/3`。纷乱箭给的是「下一发武器技能必暴」、本身 0 威力，往后挪不吃亏；挪到第 4 拍之后窗头两拍全留给三件团辅，`ogcd` 从 63 变 64、`potency 35 875 → 36 286`。再往后（`4`）越过格点域 | `burst-window-actions` 的纷乱箭项、`refulgent-proc-waste`、三集 `R` |
| `ApexHold` | `16496`、`RagingRemainingAtLeastMs = 8000`、`RagingCooldownBelowMs = 12000` | 绝峰箭的暂缓条件：猛者还剩 ≥ 8 秒、或猛者冷却 < 12 秒时先打别的 GCD | **从原则推出**：绝峰箭（16496）给自己上「爆裂箭可用」，一对 apex+blast 要 5 秒（两发 GCD）；`8 000 = 5 000 + 一个 GCD 余量`，`12 000 = 窗长 20 000 − 8 000`（对称带）。阈值只写**时间**，因为它要跨 GCD 速度与歌相位不变 | `own-buff-align-share`（爆裂箭 700 的窗内占比）、`burst-window-actions` 的绝峰箭/爆破箭项、三集 `R`；副作用是暂缓期间灵魂之声可能溢出 → `resource-waste` |
| `BurstHeadHold` | `3560`（伶牙俐齿） | 窗头四件没交齐之前扣住的动作：DoT 续期要等团辅落地 | **实测 + 从原则推出**：伶牙俐齿把这一发的伤害记成双 DoT 的快照基准，窗头四件分拍落地（猛者 0、团辅 1、纷乱箭 2），交齐之前续期会把基准记在增益之外。三集 × 20 副本配对（**100ms 尺子 G1，G2 下未重测**，跨尺子不可相减，见 [evaluation.md](evaluation.md) 的「尺子的代数」）：`reference-102` +0.180 %（18 正 1 负 1 零，p = 7.6e-5）、`reference` +0.301 %（20 正，p = 2e-6）、`reference-101` +0.098 %（13 正 4 负 3 零，p = 0.049），三集合计 +0.178 %（p = 0）；同一条扣留面换到非 DoT 动作上三集全负（−0.439 %），所以增益来自 DoT 续期本身 | DoT 段落的快照基准与落点：`own-buff-align-share` 的 DoT 桶、三集 `R`；判据只到「窗头交齐」为止，扣更久会断档；**安全豁免**：安全层这一拍判出强制续期时扣留对那一件不生效（`BardSafetyPolicy` 判、`BardPruneRules` 放行），完整取值见 [negative-results.md](negative-results.md) 的「资源门接进 L1」 |
| `SongCutWeaveLeadMs` | `800` | 切歌指令要在歌尾再提前这么多毫秒织入 | **实测平台 700–1000 ms**（`BardPolicyParameters.cs` 的原注释）：取 0 或 350 时切歌指令赶不上后半段，歌会断档一整圈 | 歌断档 = 战歌增益缺失：`idle-aligned`、`own-buff-align-share`、三集 `R` |
| `BurstStepSkipGraceMs` | `5000` | 排班项到期却不合法（复唱没转好 / 起手 plan 刚交过）时搁置多久再试 | **实测**：两个 GCD 格（`2 × GcdSlotMs`）；锚点取歌轴起点与复唱实测最多差 2.2 秒 | 调小 = 整圈丢件（实测每圈少两件开关）；调大 = 晚交，窗头那拍被别的动作占掉 |
| `SongCutRetryMs` | `1000` | **歌**被判非法（目标歌复唱还没转好）后多久再问一次；只管歌轴，爆发项仍走 `BurstStepSkipGraceMs`。歌分支 = `NoteSkipped` 的非排班项通道：只改 `_songBlockedUntilMs` 与「段」计数，不碰爆发项的搁置计时。形状范围 `0–5000`（`0` = 每帧重问 = 取消搁置，`5000` = 旧行为） | **实测六档**（`2026-11-22`，同一棵树只改默认值，`trace` + `eval --suite=selection` + `eval --suite=phase`）：`0`（每帧重问）free trace 与 `1000` 逐字节相同（`24720`、SHA `0DF45E6E…`）、selection `22686.29`（`noteSkipped=1` PASS）、phase **`24913.09`** 但 `noteSkipped=5` 越过地板 → `FAIL(noteSkipped:phase-lindwurm-2415,phase-lindwurm-2415-party+2000)`，否证；`250`、`500`、`1000` 三档读数完全相同（selection `22686.29` `noteSkipped=1` PASS、phase `24826.27` `noteSkipped=2` PASS）；`2500` 掉到 selection `22532.87`（`noteSkipped=3`，`FAIL(noteSkipped:lindwurm)`）／phase `24787.54`；`5000`（旧行为）selection `22645.14` 且 `songLapse=8600ms` 留 `FAIL(songLapse:lindwurm)`／phase `24893.65`。见 [negative-results.md](negative-results.md) | 取 `1000` 而不是 `5000`：切点按构造压在 120 秒复唱边界上（`43+43+34 = 120`），旧值等于「整条歌轴停两个 GCD 格」，一个不到 2 秒的错过被放大成 5 秒相位偏移。`250/500/1000` 同档，取正数档里最高的一档留网络与帧抖动余量，又不越过一格（`2500` 已越格、掉档）。`0` 不省任何东西（free 与 selection 逐位相同），反而把 phase 的搁置段数从 2 推到 5 撞地板——搁置段数按**段**计，重问得越勤，越容易在歌复唱转好前反复记段 | 歌轴相位：`songLapse`、`recastMargin`、`noteSkipped=song`（按**段**计，不是按重试次数），以及第二圈起的所有窗头落点 |
| `WindowTailDot` | `null`（关） | 第五类排班项 `WindowTailDotStep(uint ActionId, long TailLeadMs, long RefreshWithinMs)`：窗尾把 DoT 续期那一发**强制**排在团辅窗的尾段，让快照锁进「猛者 × 队伍支援（× 尾声）」的乘积 | **实测六格否证**（`2026-11-22`，`TailLeadMs {1500,2500} × RefreshWithinMs {12000,15000,18000}`）：selection 六格全是 `22655.55`（−30.74）、phase 六格全是 `24796.27`（−30.00），两轴、六格读数全同（free trace 六格同一 SHA `8A17D61F…`／`180 300 B`；`RefreshWithinMs` 三档等价，窗尾那一刻 DoT 剩余总 ≤ 12 000，机制门从不生效；`TailLeadMs` 1 500/2 500 也不改变结果）；配对三集合计 n = 60 median `0.000 %`、`p = 0.66`（`reference` 1/0/19、`reference-101` 20/20 副本决策逐位相同＝一次没触发、`reference-102` −0.050 %、`p = 0.50`）。见 [negative-results.md](negative-results.md)「窗尾 DoT 排班项」 | 启用时写进 `ScheduleFingerprint` 的条件行（`window-tail-dot <id> <lead> <within>`）。「窗尾」读的是**观察到的猛者剩余**（`BardStatusIds.RagingStrikes` ∈ `(0, TailLeadMs]`），不是「锚点 + 窗长」：窗长 20 000 ms 只在 `Generated/Facts.g.cs:143` 的动作事实里，在调度器里再写一遍就是第二份事实。机制门 `RefreshWithinMs` 是「任一目标 DoT 剩余 ≤ 该值」，防的是刚刷完还硬刷（提前续期不增加跳数）。**判`dotSnapshot` 要看 1.40 桶而不是 1.15**：1.40 = `1.15（猛者）× 1.15（队伍支援）× 1.06（光明神三尾声）= 1.4019` 的取整（与 [design.md](../../openspec/changes/archive/2026-11-22-bard-strategy-discovery/design.md) §3 的 M1 附带结论同族：那一档是 `1.15（猛者）× 1.04（两尾声）× 1.15（队伍支援）= 1.3754` → 取整 `138`；1.40 只是尾声取 3 层＝`1.06`）；猛者单吃（1.15）那一桶在无队伍支援的场次才出现。形状范围：`TailLeadMs ∈ (0, 20000]`（窗长上限；`0` 等于窗尾当拍，越过半窗会把续期挤到窗头），`RefreshWithinMs ∈ [0, 18000]`（`0` = 关掉机制门、只按猛者剩余判；实测 ≥ 12 000 时机制门从不生效，因为窗尾那一刻 DoT 剩余总 ≤ 12 000） |
| `PpMinStacksToHold` | `0`（关） | 完美音调持层 gate 的第一半：持到几层才交。`0` 或 `1` = 关；`3` = 只在 `stacks == 2` 时考虑扣，`stacks >= 3` 必交 | **实测五格否证**（`2026-11-22`，`PpMinStacksToHold = 3 × PpProcGuardMs {600,900,1200,1800,2400}`）：`ppStacks` 从出厂 `1:9 2:4 3:1` 变成 `1:6 2:1 3:3`（3 层 1 → 3、2 层 4 → 1，验收前半条成立），但 selection 五格全负（`22622.97` … `22645.13`，随 guard 单调改善）、phase 五格全正（`24835.45` … `24875.30`）；三集配对（`PpMinStacksToHold = 3`、`PpProcGuardMs = 1200`）：`reference` 中位 +0.197 %（19 正 1 负，`p = 4e-5`）、`reference-102` +0.201 %（17/3，`p = 0.0026`）、`reference-101` **−0.038 %**（7/12/1，`p = 0.36`），三集合计 n = 60 中位 **+0.194 %**（43/16/1，`p = 0.0006`）——合计已显著为正，否证只挂在两条上：必需数据集 `reference-101` 仍为负，且 selection 五格全负（−41…−63）。见 [negative-results.md](negative-results.md)「PP 持层 gate」 | 启用时写进 `ScheduleFingerprint` 的条件行（`pp-hold <stacks> <guard>`）。扣留走**既有裁剪通道**（族 `ScheduledPitchPerfectHold`、`HeuristicPrune` 角色、软 `ActionBan`），与 `BurstHeadHold` / `ApexHold` 同路；安全层豁免照旧。判据在 `BardScheduler.HoldsPitchPerfect`：`stacks == 目标 − 1` 且「距下一次 3 秒诗心判定的倒计时（`SongRemainingMs % 3000`）≤ `GcdRemainingMs + PpProcGuardMs`」才扣 |
| `PpProcGuardMs` | `0` | 完美音调持层 gate 的第二半：距下一次诗心判定还有多少毫秒时值得等它 | 同上五格：`600` 与 `900` 在 selection 上差 9.85 分，`900` 以上 free 轴逐位相同（150 秒假人只有 15 次 PP），`1200` 起 phase 才明显上扬（`24865.79` → `24875.30`）。形状范围 `0–3000`（= 一个判定间隔）；取 `3000` 等于「永远等下一次判定」，会把 2 层一律扣住，与「3 层必交」冲突，所以上限设在一格 | 完美音调的发出时点与诗心层数分布（`ppStacks=1:次 2:次 3:次`）、`resource-waste` 的诗心桶；**已知缺口**：判据里「下一个 GCD 自带诗心来源（九天连箭 3558 之类）时也持有」这一半没有实现——裁剪发生在 GCD 候选选出之前，判不出来 |

## 三个容差与两个 gate 为什么留在这里而不是并进排班表

`SchedulePlan` 描述「什么时候交哪一件」，`BardPolicyParameters` 描述「交不出去时等多久」。前者是策略，后者是执行面的机制容差（织入余量、搁置时长），两者改动的影响面也不同：改排班项动的是**决策**，改容差动的是**落地时刻**。混在一起会让「策略改了」与「网络/后摇变了」在读数上分不开。

`SongCutRetryMs` 与 `BurstStepSkipGraceMs` 都在这一类里，但**语义不同，所以是两个数**：歌那一条问的是「复唱什么时候转好」，答案是确定的、通常只差几百毫秒，按 GCD 尺度重问就好；爆发项问的是「这一圈先跳过这件、下一圈再说」，本来就该按圈搁置。把两者并成一个数，要么让歌轴陪着等两个 GCD 格，要么让爆发项每个 GCD 重问一次把 `noteSkipped` 刷爆。

## 窗头槽位：`4⁴` 的整数格点，以及为什么现在是 `0/1/1/3`

四个 `BurstHead` 槽位（猛者 `101`、战斗之声 `118`、光明神 `25785`、纷乱箭 `107`）各取 `[0,1,2,3]`，合起来是 **`4⁴ = 256` 点**的整数格点；`acr/config/search-space-burst-head.json` 只声明这四维（`P5.2` 起另加四维织入槽，见本节末），其余七个旋钮各钉一个单值——`--space` 是**覆盖取值**而不是白名单，不钉住的话其余七维仍按基因组默认域参与枚举（实测会变成 `total=8192000 selected=256 truncated=yes`，结论就不是格点的了）。

`2026-11-22` 在**原始威力**尺子上用 `search run --optimizer=discrete --max-points=256` 扫完格点（`evals=256`）：选优集 `best = 22883.7788`、均值 `22748.2596`、`stdev = 89.13`，基线是 `22686.2905`，即选优集 **+0.87 %**；冠军把战斗之声与纷乱箭同时压到第 3 拍（`0/2/0/2`）。**配对复核不通过，不采纳**：`reference` 中位 +0.062 %、`p = 0.049`；`reference-101` 中位 **−0.066 %**、符号检验 `p = 0.824`；`reference-102` 中位 +0.566 %、`p = 0.0118`；三集合计 n = 60 中位 +0.112 %、`p = 0.0163`——必需数据集里 `reference-101` 仍为负。且冠军装配在 selection 套餐上多出 `FAIL(noteSkipped:lindwurm)`（3 > 地板 2）。逐场与 p 值见 [negative-results.md](negative-results.md)「窗头槽位格点」。

**P5 重判（2026-11-22，加权尺子 v3，同一份 `--space`）**：`start = 25 533.4713`（= `eval --suite=selection` 的 aggregate，同一把尺子）、`evals = 256`、`best = 25 533.4713`、均值 `25 197.888`、`stdev = 157.7922`、`candidateBest = 25 460.6658`——**256 点里没有一个超过默认**，冠军就是当时的默认 `101@0 / 118@0 / 25785@1 / 107@1`。所以三项否证里只有这一项必须重判：换上能看见倍率的尺子之后，旧尺子上那个「选优集 +0.87 %」没有复现，说明它是选优集自选噪声，不是被「看不见倍率」压掉的收益。

**P5.2 采纳（2026-11-22）：默认改成 `101@0 / 118@1 / 25785@1 / 107@3`。** 上一段「256 点无一超过默认」的读数是**格点本身钉错了**：那份 `--space` 把 `song-cut-lead-third-ms` 钉在 `11000`（`SongCutRetryMs` 改成 `1000` 之前的旧值），等于在一条已经不存在的歌轴上扫槽位。把该键改回 `9500`、`--optimizer=discrete --max-points=256 --fit=selection` 重扫（`evals=256 truncated=no dropped=0`，`elapsed=141.7s`）：`best = 25 609.1351`，冠军把战斗之声挪到第 2 拍、纷乱箭挪到第 4 拍（`0/1/1/3`），比当时默认的 `25 533.4713` 高 **+75.66 / +0.30 %**。

判据只看**三集 20 副本配对**（`eval scenario --paired=<默认快照>,<冠军快照> --sets=reference,reference-101,reference-102 --copies=20`，`DeltaRatio = 候选 − 基线`，`Ratio ≈ 1.03`）：

| 集 | n | 中位 Δratio | 胜/负 | 符号检验 p | `decisionChanges` |
|---|---|---|---|---|---|
| `reference`（lindwurm） | 20 | **+0.22 %** | 14 / 6 | 0.115 | 20 / 20 |
| `reference-101`（m1s） | 20 | **+0.02 %** | 10 / 10 | 1.000 | 20 / 20 |
| `reference-102`（m2s） | 20 | **+0.61 %** | 18 / 2 | 0.0004 | 20 / 20 |
| 合计 | 60 | **+0.2225 %** | 42 / 18 | 0.0027 | 60 / 60 |

三集无一为负、合计中位为正且 `p < 0.05` ⇒ 采纳。**这不是「过了 0.3 % 半宽」**：0.3 % 从来不是闸门（[tuning.md](tuning.md):74 实测 20 副本中位半宽 `0.38 %–1.66 %`，它只作效应量下限），判决只有逐副本配对 Δ 与符号检验；`reference-101` 那格的中位 +0.02 %、10/10 正是「0.3 % 落在噪声里」的证据，采纳靠的是三集同向 + 合计显著，不是那 0.30 % 的 level 差。

采纳后：新指纹 `f784f2af5ffef8a2e87ec5a501873617878c905786c95c88bc75d334ea4a5ca0`（旧 `ca8ed7e4…`），装配 hash `0437e50f…`（与冠军快照逐字节相同）；`eval --suite=selection` 的 `aggregate` 从 `25 533.47` 变成 **`25 609.14`**，与搜索 `best` 逐位相同（同一把尺子）。`m2s` 的应对轴 `test/AEAssist4.Simulation/Schedules/responses/m2s.json` 同步改成 `0/1/1/3`——六份应对轴都是「迁自旧出厂排班」的拷贝，`ResponsePlanSourceTests.AShippedAxisResolvesItsResponsePlan` 要求 `m2s` 逐项等于出厂排班，其余五份随同批同步。

**织入槽（`P5.2` 任务 2）：`BurstHeadStep.WeaveSlot`。** 「本 GCD 的第 1 格还是第 2 格」以前不是可搜索维——`GcdOffset` 只到 GCD 粒度，一件团辅落在这个 GCD 的哪一格由调度器的织入顺序隐式决定。现在 `BurstHeadStep(uint ActionId, int GcdOffset, int? GcdOffsetWhenHeadUnweavable = null, int WeaveSlot = 0)` 显式带上槽位（`0` = 第一格、`1` = 第二格 = 再等 `BardScheduler.WeaveLockBudgetMs = 600` ms），到期时刻 = `锚点 + (GcdOffset + 延后) × GcdSlotMs + WeaveSlot × 600`；同一 GCD 内两件按 `WeaveSlot` 升序交，同槽仍按列表顺序。基因组因此多四维 `weave-slot-raging / weave-slot-battle-voice / weave-slot-radiant-finale / weave-slot-barrage`（取值 `[0,1]`，与四个 `burst-head-offset-*` 一样是整数区间维），`acr/config/search-space-burst-head.json` 同步声明成 `[0,1]`，格点从 `4⁴` 变 `4⁴ × 2⁴ = 4096`。**默认全 `0` 与加字段之前逐位相同**：`ScheduleFingerprint` 只在 `WeaveSlot != 0` 时追加 ` weave <slot>` 续行、`PolicySnapshot` 只在非 0 时写 `weaveSlot` 键，所以 `ScheduleFingerprint.ProductionDefault` 在「只加字段、不动默认」的那次构建上仍是旧的 `ca8ed7e4…`（`ScheduleFingerprintTests` 逐字节钉死），free trace 的摘要行也逐项不变（`objective=28 700`、`ogcd=63`、`buffOverlap=raging:37.4s bv:36.4s rf:39.3s`）。`BardSchedulerWeaveSlotTests.TheProductionDefaultSitsInTheFirstSlot` 现在同时钉「四件默认槽位全 0」与「出厂规范文本里没有 ` weave ` 续行」。

**三个优化器在「第几格」这一维上的答案（`2026-11-22`，`--fit=selection`、`--select=reference-101`）**：

| 跑法 | 冠军 `(GcdOffset, WeaveSlot)`：猛者 / 战斗之声 / 光明神 / 纷乱箭 | `selection` |
|---|---|---|
| `--optimizer=discrete --max-points=256`（8 维笛卡尔积被截断，只覆盖 `raging=0, bv=0` 那一块） | `(0,1) / (0,0) / (2,1) / (2,0)` | `25 648.78` |
| `--optimizer=discrete --max-points=4096`（`4⁴ × 2⁴` 全格点） | `(0,1) / (3,1) / (0,1) / (3,0)` | `25 664.86` |
| `--optimizer=cmaes --generations=8`（`lambda=100`、`evals=801`，8 维都当整数区间采样） | `(0,0) / (1,0) / (1,0) / (3,1)` | `25 660.02` |

读法三条：① 全格点冠军把**猛者放进第二格**（`raging WeaveSlot = 1`），另两件团辅也进了第二格——「猛者尽量占 GCD 窗内第二个 oGCD 位」这个先验在 `selection` 上确实被搜索自己选中，不是手写的；② 但 `cmaes` 那一跑把猛者留在第一格、只把纷乱箭挪到第二格，**同一维上三个跑法给出三个不同的冠军**，说明这一维在这把尺子上的信噪比与那 0.2 % 的格点内分散度同量级（全格点 `stdev=158.9`、`mean=25 271.7`）；③ 三跑的 `select` 配对都是中性（`median +0.022 % / p = 0.82`、`-0.082 % / p = 0.82`、`0.000 % / p = 0.125`），所以「冠军比现默认高 40–56 分」只是**单点 selection 读数**，没有过配对。**默认仍全 `0`**：没有一条新读数够格改默认（判据同 T4.2：三集 20 副本配对，任一集中位为负即不采纳）。

口径上有一条必须记住：**团辅窗对齐在 P3 之前的目标函数里看不见，现在看得见**。现行目标函数是 `ObjectiveValue = WeightedPotency / max(1, ActiveMs) × 120 000`（`tools/AEAssist4.BardAI.Trainer/EpisodeResult.cs`，见 [objective-v3.md](../contracts/objective-v3.md)），`WeightedPotency = Σ 威力 × 倍率`，倍率来自世界结算的增伤快照；它不含信念 / 暴击 / 直击。所以「这一发的增益覆盖了几点 GCD」现在**进**了目标函数（这正是 P1 的意义），同槽内因 GCD 量化吸收而 `stdev` 只有 157 分（约 0.6 %）。旧口径（原始威力）下这两件 0 威力团辅挪到哪一拍直接效应恒为 0，那份旧推理连同旧读数一并作废。

## 怎么复核一次读数用的是哪版排班与哪把队伍尺子

报告里带两份指纹：`ScheduleFingerprint.Of(plan, parameters)` 把排班取值拼成一行无歧义文本（每项一行、字段空一格）后取 SHA-256；`ProfileFingerprint.Of(SimulatedPartySpec)` 把队伍剖面九字段拼成同样形状的 `profile-v1` 文本后取 SHA-256。

- `eval scenario` 的报告顶层写 `ScheduleHash`、`ProfileHash`、`SongCutWeaveLeadMs`、`BurstStepSkipGraceMs`，控制台另打一行 `scenario policy scheduleHash=… profileHash=…`；
- `eval kpi` 的 JSON 顶层 `policy` 块写同样四项（`schemaVersion = 4`），控制台打 `kpi policy scheduleHash=… profileHash=…`。

指纹只覆盖可调面，不覆盖动作表与收益算术——那两处分别由 `formulaHash`（KPI 公式面）与包版本负责。两跑对不上时，先看 `ScheduleFingerprint.CanonicalText` 或 `ProfileFingerprint.CanonicalText` 的哪一行不同，再看读数。

**已闭合**：`SongCutRetryMs` 现在无条件进 `ScheduleFingerprint`（`song-cut-retry <ms>` 一行，排在 `burst-step-skip-grace` 之后），报告顶层的 `ScheduleHash` 因此能分辨它；出厂指纹随之换成 `fff2b9b9…086f`（旧 `e2e474d4…7097` 是加这一行之前的基线，`ScheduleFingerprintTests` 已改钉新值）。`WindowTailDot`（`window-tail-dot <id> <lead> <within>`）与两个 PP 标量（`pp-hold <stacks> <guard>`，仅 `PpMinStacksToHold > 0` 时出现）仍是**条件行**：默认关闭时不多这一行——配对复核靠指纹判「两侧是否真的换了装配」，不加这些行就会把换过策略读成「其实没换」。

## 不在策略面里的数

- 收益算术的常数（`FillerGcdPotency` = 填充 GCD 的面板威力 = `burst-shot` 的 `220f`（`Generated/Facts.g.cs:99`，由 `Valuation/BardSongValue.cs:34` 从动作表读，不手写）、`RefreshDeadlineMs = 3000`（`Bard/BardDotRefreshGate.cs:29`））与用户设置项（`burst` / `dot` / `opener` / `iron_jaws_safety`）不进排班，见 [tuning.md](tuning.md)。P4 删掉的是旧的 `RefreshSavedGcdCredit` 那套「提前续期省一发 GCD」的折扣项，`FillerGcdPotency` 仍被 `RefreshSlotGain` 的机会成本项使用。
- 药水时点不由排班决定：仍由 `BardPotionRule` 的起手期望判。
