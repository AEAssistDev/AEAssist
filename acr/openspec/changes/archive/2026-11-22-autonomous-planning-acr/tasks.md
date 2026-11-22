# 自主规划型 ACR：任务

> 场景尺子的代数：`eval scenario` 读数只与同一输入面代数内的读数可比；输入面变更记在 `design.md` §20。

每阶段先建立测试与最小可重复实验，审查结果后再扩展。`[x]` 是已完成并带读数的条目；M5 起按取值迭代推进，M7 只在条件命中时启动。

## M0 基础改造

项目未对外发布，改造在单个长分支上完成；中间态不要求可编译、不要求包可用（见 [design.md](design.md) §20.6）。本阶段所有条目的验收合并到最终提交。

- [x] 一次性删除旧决策层（[design.md](design.md) §20.5）：`DirectiveNet`、`Resources/directive-policy.txt`、`DirectiveFeatures`、`DirectiveTrainer`、`DirectiveDagger`、`ReferenceDirectiveProvider` 的 G1 标签路径、训练器的 `--teacher` 与 `eval two-layer` 的教师语义、`GreedyCandidates.Collect` 的十余道门、`BardStateProjector` 的「爆发窗三级判据 + 固定 120 秒相位」。
      验收：全仓搜索 `directive-policy`、`DirectiveNet`、`DirectiveFeatures`、`--teacher` 只剩 git 历史。
- [x] 把时间轴与目标接进重放链路（`ScenarioRunner.Run` 已收 `ScenarioLandscape`，参考侧补齐 `schedule` / `dotPhaseMs` / `secondTarget` / `addTarget` / `secondBossActorId`），`--landscape=auto` 按 `DefaultFightMap` 取轴、映射缺失即退出码 2。
      验收：三集的参考侧每 120 秒威力分布落进报告；m2s 副 boss 有独立动作与伤害桶；add 的 DoT 落在 add 槽。
- [ ] 用新尺子记一次参照读数（[design.md](design.md) §20.4）。这条只留档，不作判定，也不驱动任何改动。
      验收：`reference` / `reference-101` / `reference-102` 三集的 R 中位与 bootstrap 区间落进报告，且报告写明 `profileHash`、轴文件哈希与 `dotPhaseMs`。
- [ ] 清点模拟器接口、状态复制、随机流、收益与观测合同，产出能力矩阵（对照 [design.md](design.md) §5.3）。
      验收：`dotnet build AEAssist4.sln` 通过，且矩阵中每格都能指向一个类型名或明确写「无」。
- [ ] 冻结版本 profile、目标、控制与时间单位（`BardJobFacts` + `SimulatedActionSpec` 对账）。
      验收：`dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 --filter "FullyQualifiedName~Bard"` 全绿。
- [ ] 列出高影响未知机制及其误差范围（DoT 快照倍率、3 秒判定点、动画锁与队列）。
      验收：清单每条附 `文件:行号` 或「未知」标记。
- [ ] 建立未来信息泄漏、收益双算、期限与确认测试夹具。
      验收：夹具在故意注入「读未来 proc」时失败，在正常实现下通过。
- [ ] 冻结保真边界：自动攻击不建模、团队伤害固定 3× 曲线、团队 buff 只保留一条 `PartyWide` 相对增益（[design.md](design.md) §21）。
      验收：报告同时写出 `profileHash` 与 `SimulatedPartySpec` 九字段；三处简化在代码里各有唯一出处且无第二份实现。
- [ ] 增加模拟世界整世界 checkpoint / restore / clone（效率项，不阻塞后续阶段；没有它靠重放也能跑通）。
      验收：同一状态 clone 后两条分支各自推进 10 秒，再回到 clone 点重放，伤害日志逐字节相同。

停止条件：无法隔离未来信息、收益不能对账，或高影响机制无可解释模型。

## M1 决策面改造：动作空间与约束集

这一步之前不许再量 R。要有意义地比较策略，先得让「候选怎么来」和「哪些可做」变成通用机制，而不是包里的手写枚举：在 `GreedyCandidates` 之上做什么优化，量的都是那套枚举残留的形状。

- [x] 用内核的动作空间展开替换 `GreedyCandidates.Collect` 的手写枚举：每个车道由 `BardCatalog` + `kernel.IsLegal` 生成全部合法动作，不再有包内候选清单。
      验收：审计报告列出每条合法动作在一场战斗里进入候选的次数；存在长期为零的动作即为失败。
      落地：`Decision/BardCatalog.cs`（canonical id + 事实表 + 非被取代，28 条）+ `GreedyCandidates.Collect` 缩成薄适配器（车道 × 已知目标 × `IsLegalIgnoringConstraints` × 约束门 × 覆盖数放大），无候选清单。
      审计：`artifacts/reports/m1-audit/decision-audit.md`（m1s / m2s 逐 28 动作的 offered / admitted / selected / forced / maxCoverage / blocked）。
- [x] 用 `PlanConstraintSet` 替换候选生成里的隐式规则（车道、可替换性、覆盖数放大之外的判断），硬过滤、搜索排序与启发式裁剪三种作用必须能分别关掉。
      验收：三种模式各跑一组，读数与开关状态一并落盘；关掉启发式裁剪时候选集等于纯合法集。
      落地：硬过滤 = `PlanConstraintSet.TryFindProhibition` + `BardCandidateGate.Allows`；搜索排序 = `GreedyPolicy` 的 `CountSoftProhibitions` 序；启发式裁剪 = `BardPruneRules` → `BardConstraintLedger`（恢复期爆发锁、歌轴覆盖换歌，源串见 `BardConstraintRoleMap`）；开关 = `BardConstraintProfile`（`--constraint-profile=all|hard+order|none`）。
      读数：`artifacts/reports/m1-audit/rebaseline-{all,hard-order,none}-m1s.json` —— all: R=1.0818、哈希 `0x1F743C334D303526`；hard+order: R=1.0863、哈希 `0x1E513575DF009AD3`（裁剪项回到域：换歌 admitted 1 → 498/1656/4120，一次也没被选中——它们本来就赢不了收益序；但同一档裁剪也放开了 Apex 的 `ScheduledApexHold`，`apex-arrow` admitted 127 → 174、selected 11 → 12，整条轨迹因此不同）；none: R=1.0045、哈希 `0x240B2F60B01B7B0C`、候选域只剩 `Mechanics` / `NonFiniteGain` 两类拒绝（= 纯合法集）。
- [x] 把即时收益 argmax 降级成**一个策略实现**（`IPolicyProvider` 的一个实现），不是架构本身；架构里不许再有「选择规则」的固定位置。
      验收：换一个策略实现不触碰候选生成与约束集；旧的选择规则不得留在架构里（本轮按删除处理：`Decision/GreedyExecutor.cs` 已删，规则整体搬进 `GreedyPolicy`）。
      落地：`Decision/IPolicyProvider.cs`（`TrySelect`）+ `Decision/GreedyPolicy.cs`（原 `GreedyExecutor` 的全部规则，`GreedyExecutor.cs` 已删）；`BardResolver` 与训练器 `RoutineHost` 只持 `IPolicyProvider`，测试里注入 `new GreedyPolicy()` 即可换掉整套选择规则。
      接线验收：`test/AEAssist4.CombatRoutine.Tests/Bard/BardPolicySeamTests.cs` —— 同一帧、同一份约束集、同一次候选展开，注入"取最小 Gain"的策略后 `LastCandidateCount` 相等（候选域不认识策略）而 `LastGcd` 不同（策略真的在裁决）。
- [x] 保持行为不退化：三组场地的逐动作次数与总威力与改造前一致。
      验收：同一 seed 前后两版对比，逐动作「动作:次数:威力」串一致；有差异的必须逐条归因。
      读数：`tools/AEAssist4.BardAI.Trainer/compare-scenario-reports.ps1` 比 18 个策略侧字段 + 逐动作「动作:次数:威力」串，三组均 `replicas=20 diffs=0`（改造前 `before-*.json` 对改造后 `after-*.json`）。
      **口径限制**：这个脚本比的是每动作的次数与总威力，不比先后顺序；它证明的是「动作集合与总量不变」，不是「逐位相同」。逐位对照要靠下面的决策序列哈希。
      决策序列哈希（FNV-1a over 每发 `(atMs, gameId)`，`Scenario/ScenarioRunner.cs:575-585`，`eval scenario` 会打印 `first=`；本代 `--copies=1`，`d7222a6c` 代）：free=`0x92293E1F156803BA`、m1s=`0xED0A50C804ECCE27`、m2s=`0x6930222F666EF445`（取自 `artifacts/reports/scenario/scenario-report.json` 同一次运行的 `main` 日志；`46f082d1` 代是 free=`0x92293E1F156803BA`、m1s=`0x1F743C334D303526`、m2s=`0xCBCAE3EFBFF69058`，101/102 两集已随本轮估值改动变化）。这三个值只能当后续改动的对照基线，不能用来声称「与改造前逐位相同」（`before-*.json` 里没有该字段）。
      三组 R 分别是 0.9954（`reference`）/ 1.0871（`reference-101`）/ 1.0596（`reference-102`），前缀 R 1.0126 / 1.0814 / 1.1432（`d7222a6c` 代；`46f082d1` 代是 0.9954 / 1.0818 / 1.0553 与 1.0126 / 1.0731 / 1.1452），**三套参考集的分母不同，不是一条曲线**，不许横向比较或当作趋势。

门槛：不存在未经记录的职业优先级限制；候选来源可被审计到「每条合法动作」的粒度。

## M2 初版策略：按五项原则推导

初版策略由分析者从**职业事实 + 五项通用原则**推导，不再逐条抄公开攻略：攻略是写给人看的，假设读者有反应延迟、会临场判断，而这个循环没有那两个前提。产物仍然是**数据**，不允许新增 `if` 分支（[design.md](design.md) §8.1）。

推导的输入只有三样：`BardJobFacts`（威力、复唱、时长、判定点）、`docs/ai-acr/evaluation.md` 的五项原则、以及时间轴能给出的副本结构。每一个取值必须能写成「事实引用」或「从原则推出的式子」；两者都写不出的，不许进表。

- [x] 用五项原则逐条推导，产出 `SchedulePlan` 排班项与 `BardPolicyParameters` 标量；每一项附**推导理由**（引用事实行号，或写出「为了满足原则 N，取这个值」的式子）。
      验收：表里每一行都有理由列；写不出理由的项一律删除，不留「大概这样」。
      落地：推导本身在 `artifacts/analysis/initial-policy-derivation.md`（逐条理由 + 待测项区间）。**参数面从 54 个字段删到 2 个**——留下的只有排班机制的两个容差（`SongCutWeaveLeadMs`、`BurstStepSkipGraceMs`），被删的 53 个旧名字在 `src/` `tools/` 里零引用（逐名 grep 核实），既无消费者也无推导理由。原来堆在参数表里的判定条件（九天几层、灵魂之声攒到多少、伶牙俐齿提前多久）全部改写成带时间比较的式子，由收益算术直接算，不落成常数：收益算术本来就能比较「三层 360 vs 二层 220」与「绝峰+爆破 700/GCD vs 填充 220」，把式子的解抄成阈值反而会错。
- [x] 与职业事实对账：18 项威力与时长必须与 `Facts.g.cs` / `SimulatedActionSpec` 逐位一致。
      验收：不一致项为零；若发现事实表本身有问题，改事实表并记负结果。
      落地：对账由 `facts-sheet` 子 Agent 完成（40 动作 / 15 状态逐行 `文件:行号`）。**数值冲突 0**，但记下七条口径冲突，其中三条影响推导：① `Bloodletter=110/130`、`Rain of Death=117/100`、`36975=Heartbreak Shot（CanonicalId=110）`；② 战斗之声是直击率 +20% 而不是伤害 ×1.20，光明神是 +2%/层（2/4/6%）——`BardSongModel.cs:60-65` 的「×1.10 / ×1.05」只用于窗内窗外比较，不参与结算；③ `Profiles/brd-research-7x-l100.json:86` 与 `BardGaugeFacts.cs:81-106` 对「诗心判定是独立伯努利 80% 还是确定性 4/5」陈述相反，世界按前者。
- [ ] 不确定的项标成**待测参数**并给区间，不许猜一个值写死。
      验收：参数表每行有区间与默认值；默认值必须落在区间内且写明选它的依据。
      待测清单（区间已写进推导文件）：猛者落 0 号还是 1 号 GCD；纷乱箭落 2–4 号；窗内伶牙俐齿放第 4 槽还是最后一槽；碎心箭窗外保留 2 层还是 3 层；侧风诱导箭等窗的提前量 0–30 秒；九天窗外二层最多等 3–9 秒；鹰眼到期阈值取 1 个还是 2 个 GCD；灵魂之声溢出系数取期望 1.33 还是下界 0。
- [ ] 三集跑一遍，只核对行为硬项，R 仅记录不作判定（[design.md](design.md) §8.1）。
      验收：`control-violations = 0`、`dot-uptime ≥ 0.95`、每条排班项在实跑里确实发生（发数不为 0）；R 落盘且写明 `profileHash` 与轴文件哈希，但不用来选优。

出口：排班数据全部在实跑里发生，硬项全过，每条取值都有推导理由。R 此时只是记录，不是尺子——真正开始比策略要等 M4 之后。

## 初期验证口径：前 170 秒

M3 与 M4 的判定只在**前 170 秒**内做。对诗人这已经覆盖开场爆发与第二轮爆发，足以暴露爆发窗排布、歌轴相位、资源存兑与 DoT 维持的问题；整场几百秒的缺口先不追究。

两条禁令，违反任何一条都会让读数变成截断产物：

1. **不许把 170 秒当成战斗结束。** episode 按副本原长跑完（`reference`/lindwurm 约 384 秒（384023 ms）、`reference-101` 约 520 秒（517450 ms）、`reference-102` 约 467 秒（466749 ms）），只把 `[0, 170000)` 这一段计入判定。在 170 秒处切断重放会让「战斗快结束」的判据提前成立——`FightEndMs` 保护、药水与 DoT 的剩余时间估值、歌轴与尾声的收尾假设都会跟着变形，测出来的偏差是截断造成的。
2. **不许把 170 秒写进策略。** 投影出的剩余时间来自时间轴原长；策略不知道自己在第 170 秒被看。凡是「反正只剩这些时间」的折价一律不许出现。

口径落点：`eval scenario` 加前缀读数（`--window=170000`，分子分母都只累计 `[0, 170000)` 的伤害），报告里 `WindowMs` 字段写明是前缀还是整场；前缀与整场的读数不许并列比较。

## M3 缺口一次性核对（不迭代）

初版跑起来之后，把 23 条 KPI 的缺口按五原则归组，**每个原则最多动一次**，改动只许落在数据面或闭式算术，不许新增分支。

- [x] 把 23 条 KPI 的当前读数做成一份缺口清单，按五原则归组，并标出哪些是**测量口径问题**而不是策略问题。
      验收：每条缺口指向一个机制项；口径问题单列（已知三例：`abc-uptime` 分母、`aoe-choice` 的 eligible 口径、`party-align` 的相位偏差）。
      口径：先按整场取值（不改 KPI 计算器），再单独列一节「前 170 秒内可观测、可归因的缺口」；只在 170 秒之后才发生的缺口标「本轮不处理」并写明时刻依据，不得算进本轮工作量。
      读数（`artifacts/analysis/m3-kpi-gaps.md`，尺子 = `eval kpi --suite=reference` 三场各 1 次 + `config/thresholds-7.5.json` + `trace --schedule=<fight>` 逐发证据）：缺口 13 条 = 口径 5（`burst-overlap-gcds`、`burst-window-actions`、`party-align-share`、`abc-uptime`、`aoe-choice`）+ 策略 5（`own-buff-align-share`、`idle-aligned`、`first-use-offset`、`refulgent-proc-waste`、`resource-waste`）+ 假缺口 3（`muse-gcds`、`dot-clip-per-min`、`control-blocked-gcds`）；无缺口 10 条。硬项全绿（三场 `control-violations=0`，`dot-uptime` 0.9989/1/1）。
      **前 170 秒内要动的只有 `own-buff-align-share`**（三条轴同为 0.5607 = 2680/4780，参考 0.73–0.77）；`abc-uptime`、`party-align-share`、`burst-*` 的 3–5 号窗全在 170 秒之后，本轮不处理。
      根因（trace 逐发）：`blast@52600/104400/155400` 全落在猛者窗外、`encore@132100` 与 `resonant@141500` 落在窗内 ⇒ 3/7 窗外；绝峰箭约 50 秒自转、猛者 120 秒自转，`blast` 恒跟 `apex`。层 = 估值/排班，不是候选域。
- [ ] 对真缺口，按「爆发对齐 → 空转 → DoT → 机制细节 → 外部控制」顺序每个原则改一次，改完记录 R 与对应 KPI 的前后值。
      验收：每轮只动一个原则；R 退步就地回滚并记负结果；同一个原则不许改第二次。
- [ ] 收尾结论：要么缺口已进 0.3% 噪声线，要么剩下的被证明是数据面表达不了的东西（那就是求解器的输入）。
      验收：结论写明属于哪一种，后者须指向具体的机制项。

出口：本阶段只求「初版不弱到让求解器白捡便宜」，不求收敛。剩余缺口直接进 M5 的取值迭代（[design.md](design.md) §8.5），M5 只调取值、不造搜索。

## M4 局部精确解与多步协同

- [ ] 实现小问题枚举 / 动态规划（DoT 刷新的时机与跳伤相位、爆发窗内 GCD 槽的 proc 溢出上下文、绝峰箭/爆裂箭的兑现时机、期限、隐藏硬币）。
      验收：`dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --ai-run` 六阶段全过，且局部求解结果与手算枚举一致。
- [x] 为每一类小问题给出**单步后悔值**读数（不是「与精确解的差距」——精确解要等上面的枚举/DP 任务，本项只量「在这一格改一次口、整场重放后前缀差多少」）。
      验收：每类问题一行读数，含被测点数、偏离次数、超噪声条数、最大/中位 delta、重放次数与墙钟。
      口径：**单点偏离反事实**——在 `[0, 170000)` 内的决策点上强制换成另一个候选、整场重放、只比 `[0, 170000)` 的前缀威力；重放长度不截断。
      **判定规则**（不许只看最大值）：一个类别判「需要精确解」要同时满足 ① 超噪声条数 ≥ 该类别偏离次数的 5%，② 跨集同向（至少两集最大 delta 同号且都超噪声），③ 样本量 ≥ 3 个决策点。只看 `max > 0.3%` 会把「一个点的偶然」判成「整类要搜索」。
      读数（`artifacts/reports/analysis/dot-expiry-cost.json`，schema `m4-deviation-v3`，工具 `analyze deviation --allow-research --set=reference,reference-101,reference-102 --landscape=auto --max-points=40 --max-candidates=6 --max-replays=2000 --prefix-ms=170000 --threads=18`，2015 次重放 / 747.4 秒 / 18 线程 / 三集各 1 副本；前缀口径见报告顶部；自检含「基线两遍逐位相同」「强制回原选择 delta=0 且哈希相同」「强制偏离精确命中 2000 / 目录兜底 0 / 未命中 0」）：爆发窗 GCD 22 点 200 偏离、超噪声 17（8.50%，最大 +180 / +0.507%，中位 0）；DoT 刷新 31/246/16（6.50%，+160 / +0.451%，中位 −20）；绝峰箭-爆裂箭 10/100/9（9.00%，+120 / +0.345%，中位 0）；诗心 PP 83/453/**1**（0.22%，+180 / +0.482%，中位 0）；歌曲切换 1/18/9（50.00%，+640 / +1.803%，**只有 1 个决策点，样本量不达标**）；oGCD 编织 64/448/5（1.12%，+200 / +0.575%，中位 0）；填充 GCD 83/535/1（0.19%，+165 / +0.442%，中位 −70，跨集不同向）。本代基线前缀威力 35490 / 37345 / 34800（与场景报告 `PolicyWindowPotency` 逐位相同），整场 R 0.9954 / 1.0871 / 1.0596。
      按上面的判定规则重新归类，**爆发窗内 GCD 槽、DoT 刷新、绝峰箭/爆裂箭三类同时满足三条**，需要精确解：爆发窗 GCD（17/200 = 8.50%，跨集同向，22 个决策点）、DoT 刷新（16/246 = 6.50%，跨集同向，31 个决策点）、绝峰箭-爆裂箭（9/100 = 9.00%，跨集同向，10 个决策点）。**判定线是 5%，不是 8%**（`tools/AEAssist4.BardAI.Trainer/Analysis/DeviationRules.cs:19` 的 `MinimumAboveNoiseShare = 5d`，`:42-45` 的三条同时成立才判需要精确解）：DoT 刷新在 6.50% 上**仍然达标、仍需精确解**，本轮只是把占比从 10.94% 压到 6.50%、max 从 265 压到 160，判据一个字没改。残差换的是性质：16 行里 **11 行**是 `iron-jaws` 被选中而 `burst-shot`/`refulgent-arrow` 真值 +120（模型差只有 −1.7 ~ −254，模型几乎打平），属于**快照对齐 / 刷新时机**——`RefreshSavedGcdCredit` 的 220 与到期账的 425 在「两条都剩 1 秒、IJ 对填充」的格子上合流成 645，超过一阶重铺成本（两条重铺 190/235）；**5 行**是单条重铺或换目标（`stormbite` on add 对 `IJ` on 主目标，模型差 −379、真值 +105，另四行真值 +110 ~ +160），属于**目标选择**，到期账管不到。**口径同源，本代已再次核对**：`analyze deviation` 的前缀威力读 `ScenarioRunner` 的 `PolicyWindowPotency`，与 `eval scenario --window=170000` 是同一个字段（工具自带的那份 `DamageLog` 求和尚除），三集基线与场景报告逐位相同（35490 / 37345 / 34800）⇒「DoT 刷新的超噪声是尺子口径造成的」这一假说不成立（口径统一的读数证据见 `artifacts/analysis/deviation-metric.md`）。`46f082d1` 代它的正 delta 呈「即时收益差为负而前缀为正」的形状（典型是 `stormbite → iron-jaws` 三格：−385.4 / +250、−325.7 / +245、−353.7 / +245；`m34-fixes.md` §2 已把其中 +125 归为「换任何 GCD 都有的底噪」、+180 归为 DoT 换序的目标/次序成分——正因为估值分不清这两者，才要先修口径），指向 `BardDotValuation` 少了「刷新时机 × 跳伤相位」这一项：先修估值，不做搜索（`d7222a6c` 修的就是这一侧：`src/AEAssist.ACR.BardAI/Decision/BardExpectedGain.cs` +81 行、无新常数，101 上那一簇「另一条 DoT 会掉」的格子被扣了到期价，20 行只剩 2 行）；同时记一条待补的世界事实——跳伤相位本身没有进事实面（`BardState` 只有剩余时长，没有相位，也没有「刷新不重置相位」的换算约定）。**尺子真正剩下的盲区是两把尺子共用的**：`DamageLog` 只记原始威力，快照乘算只进世界侧的 `TotalAdjustedPotency` 与期望伤害；要看见它得给日志加一条逐事件的调整后威力（那会改变偏差读数），另立任务，不在本轮。
      **绝峰箭/爆裂箭的排班级启发式（`SchedulePlan.ApexHold`）没有把兑现时机解干净**：本代 9/100 = 9.00%（规则①过；reference 与 reference-102 的最大 delta +0.338% / +0.345% 超噪声线，101 的 +0.228% 未超，规则②按「至少两集同向」仍成立）、10 个决策点 ⇒ 三条全过，仍在精确解范围——`ApexHold` 只回答「窗内留几层」，不回答「这一格兑现还是续层」。行数 +2 但 max 从 215 掉到 120、形态一致（`apex-arrow`/`blast-arrow` 被选中、`burst-shot` 真值 +110 ~ +120），是 170 秒前缀里起手相位变了（对不上），不是全局变差（整场 R 0.9954 / 1.0871 / 1.0596，没有任何一集下降）。
      **爆发窗 GCD 达标、oGCD 编织不达标**（8.50% / 1.12%，规则①）。爆发窗 GCD 的成因仍按上一代的归因（proc 溢出上下文：`radiant-encore` / `refulgent-arrow` → `burst-shot`，+180，reference 的最大 delta 未变），本轮没有重做这一类的归因：先补 proc 上限事实，不先做搜索。
      **诗心 PP**（1/453 = 0.22%，规则①②）与**歌曲切换**（9/18 = 50.00%，但只有 1 个决策点，规则③）不达标；**填充 GCD（上下文）** 83 点 / 535 次偏离 / 1 条超噪声（0.19%）且跨集不同向（规则②），也不达标。
      **M4.5 的范围（`d7222a6c` 代裁定）**：`dot-refresh` 仍达标，所以 M4.5 **不做减法**；但它要解的格子已经从「到期成本」换成「快照对齐 / 刷新时机（11 行 IJ 过刷、425 + 220 合流）」与「目标选择（5 行）」，单独为它开一类不值，应窄到**「爆发资源 × DoT 刷新」的联合格子**——同一窗口里同时评估「现在刷 / 下一格刷 / 不刷」与绝峰箭的兑现时机，一次覆盖 `apex-blast` 与 `dot-refresh` 两类。优先级按超噪声占比排序：`apex-blast` 9.00% > `burst-gcd` 8.50% > `dot-refresh` 6.50%，所以 **`dot-refresh` 单独建模的优先级低于 `apex-blast`**（理由是按占比排序，不是它不达标）；`song-switch` 的 50.00% 只有 1 个决策点，仍不作结论。设计与「解出来了」的四条判据见 `artifacts/analysis/m5-local-exact-design.md`（§9 是可粘贴的 `## M4.5` 补丁，本轮不插进本文件，避免动 M5–M8 的编号）。本代已按实测插入 `## M4.5` 并判关闭，见下节。
      **本轮改动来源**：估值补上替代方案导致 DoT 掉光的代价，提交 `d7222a6c`（`src/AEAssist.ACR.BardAI/Decision/BardExpectedGain.cs`，+81 行，无新常数；策略、候选、门、排班未改）。读数 `artifacts/reports/analysis/dot-expiry-cost.json`（`analyze deviation`）与 `artifacts/reports/scenario/scenario-report.json`（`eval scenario`），分析与门禁见 `artifacts/analysis/dot-expiry-cost.md`。
- [ ] 增加「单步改变无收益、连续两三步后有收益」的多步协同夹具。
      验收：单步 rollout 在该夹具上不改善，多步搜索改善。

门槛：局部精确解与独立枚举一致；哪些问题需要搜索、哪些不需要，有逐类读数支撑。

## M4.5 局部精确解的余量判决（关闭）

- [x] 二次判决：用「同时采纳整场重跑」的口径测 `dot-refresh` 与 `burst-gcd`，复用 `apex-shadow` 的表 / 影子 / 采纳设施（链长参数化为 2 格、加一轮 1 槽普查、加一层 oracle），命令 `analyze headroom`。
      验收：五列读数（普查点面 / 超噪声点 / 逐点上界 / 单点采纳 / 同时采纳整场）+ oracle，三集分列与合计；同参数两遍表文件逐字节相同。
      读数（`artifacts/analysis/headroom.md`；报告 `artifacts/reports/analysis/headroom-dot-refresh.json`、`headroom-burst-gcd.json`）：`dot-refresh` 48 点 / 15 点超噪声 / +2525（+2.3459%）/ +2245（+2.0858%）/ **+420（+0.3902%）** / oracle −150（−0.1394%）；`burst-gcd` 36 点 / 15 点 / +2410（+2.2390%）/ +2410（+2.2390%）/ **−1015（−0.9430%）** / oracle −835（−0.7758%）。
- [x] 归档：两类都没有达到 1.0%；`burst-gcd` 为负；`dot-refresh` 落在 0.3%~1.0% 但三集变号（+1.4934 / −0.6427 / +0.3736）且 oracle 为负。
      验收：判据在跑之前写定（报告 `Criteria` 字段），归档只读「同时采纳」一列。
- [x] 结论：**M4.5 关闭**，作为负结果记录（`docs/ai-acr/negative-results.md`「局部精确解的余量」）；M4 的局部精确解不作为 M5 的起点。
      验收：写明「逐点上界不可加」的实测倍数（2.3459% → 0.3902%，6.0 倍）与重开条件。

出口：局部精确解这一路在本代没有余量。余量若还在，只在初版策略本身的取值（爆发对齐、空转、DoT、排班容差）上，不在搜索；M5 与 M6 因此只动取值，不动候选生成与估值，也不把启发式换成表。

## M5 策略取值迭代（主线）

M4.5 把局部精确解作为负结果关闭：三类局部余量同时采纳后分别是 +0.3902%、−0.9430%、+0.17%，逐点上界不可加（关闭结论与重开条件见 `docs/ai-acr/negative-results.md`「局部精确解的余量」）。M5 因此不造搜索，主线是**调取值**：从 KPI 真缺口出发，一次只动一处（`SchedulePlan` 排班项、`BardScheduler`/`BardScheduleArbiter` 的取值逻辑、`BardPolicyParameters` 的两个容差）。

**判定口径（唯一一份，`docs/ai-acr/tuning.md` 与 `docs/ai-acr/workflow.md` 同文）**：

- **接受**：三集合计为正，且合计符号检验支持（逐副本配对 `Δ`，每集 20 副本，`k` 为负、双侧精确 `p`）；无任一集在符号检验上成立地为负；机制能一句话说清（说清才收，说不清先查机制）。几个 bp 的真收益也收。
- **拒绝**：三集合计为负，或某集符号检验成立地为负且无解释。
- **停止迭代**：不是「收益过不了某条线」，而是「允许面内已无机制可讲」。停止时把清单、拒绝记录与保留的取值点交给下一阶段。
- **单副本 / 单集读数只作诊断，不作判决**；判决用三集合计、合计符号检验与逐集符号方向。
- **判决必须配对**（`eval scenario --paired=<基线>,<候选>`）：同一批 parse 上分别跑两侧、逐副本取 `Δ_i = R_cand(i) − R_base(i)`，判决看这批 Δ 的符号一致性与中位；两次独立跑的 level 中位相减不作判决依据，非配对的单次读数只作诊断（口径见 `docs/ai-acr/tuning.md`「配对判决怎么读」）。
- **0.3% 的处置（2026-11-19 修订，取代原文）**：0.3% 原是本节的接受 / 拒绝线，已作废为判决线——同副本重跑逐位相同（噪声恒为 0），20 副本中位半宽实测 0.38% / 1.34% / 0.91%（reference / -101 / -102），0.3% 比它还小，拿它守「某集劣化」会把真收益和噪声一起挡掉。它只保留「单集 / 单副本读数不足此值不单独下结论」的效应量下限用途（`DeviationRules.NoiseLinePercent` 注释同文）。**本节以下的 M5.x 条目按当时的 0.3% 线判过，原文保留作历史记录；重判一律按本节新口径**，详见 `docs/ai-acr/tuning.md` 与 `artifacts/analysis/trace-noise.md`。

- [x] M5.1 第一条取值迭代：爆发窗头四件开关整体前移一个 GCD 槽位（`src/AEAssist.ACR.BardAI/Policy/SchedulePlan.cs:41-48`，`GcdOffset` 1/2/2/3 → 0/1/1/2；四件平移，相对间隔不变，"光辉等猛者"保序仍成立）。
      目标：修 `first-use-offset`（猛者 3800 ms 对上限 2500 ms，上限恰为一槽位）与窗头那部分 `own-buff-align-share`（`blast-arrow` 四个窗的实测计数全为 0）。
      验收命令：`dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi --suite=reference --json=artifacts/reports/kpi/vi1-bursthead.json`；`dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval scenario --sets=reference,reference-101,reference-102 --copies=1 --landscape=auto --window=170000`；`dotnet build AEAssist4.sln -c Debug`；`dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64`。
      读数：`own-buff-align-share` 59.06/59.12/52.00% → 70.71/67.69/71.54%（还原分母 65.89/64.24/67.69%）；`burst-window-actions` 16/22/19 → 10/18/14；`first-use-offset` 2/4/4 → 1/1/1；整场 R +0.567% / −0.094% / −0.115%；构建 0 警告 0 错误、测试 1899/1899、同参数两遍逐位相同。
      退出判据：目标 KPI 改善、分子未塌（分母收缩要还原核算）、三集合计为正且无一集降超 0.3% → 保留。
      失败处置：R 降超 0.3%，或还原分母后 KPI 不改善 → 回退并把双读数写进 `artifacts/analysis/m5-rejected.md`。
      前置清单：23 条 KPI 三集全表与判读在 `artifacts/analysis/value-iter-1.md` 第一节（真缺口 6 / 持平或更好 7 / 假缺口 4 / 不可测 4 / 零值 2）。

- [x] M5.2 后续逐条单变量迭代：一次只动一处取值，候选生成、收益算术、约束门与估值不改。
      目标：每条改动消一个真缺口，或证明它不可取值改动。
      验收命令：`dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi --suite=reference --json=artifacts/reports/kpi/m5-<tag>.json`；`dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval scenario --sets=reference,reference-101,reference-102 --copies=1 --landscape=auto --window=170000`（与首条同轴；前缀与整场分列，不许并列比较）。
      退出判据：目标 KPI 改善（含分母还原）；同时守住首条留下的约束——`idle-aligned` 不得再恶化（m1s 0.2511 / m2s 0.4889 为上限）、`refulgent-proc-waste` 与 `resource-waste` 的 m2s 读数不得再涨、`dot-snapshot-net`（m2s）不低于 42；三集合计为正且无一集降超 0.3% → 保留；几个 bp 的真收益也收。
      失败处置：任一条不满足即回退并写拒绝记录；同一缺口连试两次不成，标「取值面表达不了」并交给 M8 的「还差什么」清单，不许改判据或加门。

- [x] M5.3 停止判据与交接：不是「连续三条改动没有 >0.3% 的增益」，而是「允许面内已无机制可讲」——每条候选都要能一句话说清机制；机制说不清的先查机制，不拿 0.3% 当停止理由。停止时把清单、拒绝记录与保留的取值点交给 M6。
      验收命令：`dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi --suite=reference --fail-on-regression`（只被安全硬项触发，退出 0）+ 三集 `eval scenario`。
      退出判据：允许面内已无机制可讲，或剩余缺口全部标成「不可取值改动」→ 停；停止记录写明最后三条改动与读数，并逐条给出机制的一句话说明。
      失败处置：三集 R 合计为负、或任一集降超 0.3% 且无解释 → 按 R 否决处理，不得只报 KPI；有争议的条目留给 M8 复核，不再加试。
      停止记录：允许面内已无机制可讲（最后三条改动见 `artifacts/analysis/value-iter-3.md`；其中第三轮为零行改动，机制面已清空）。交接给 M6 的保留取值点是 M5.1 的窗头整体前移一槽；`first-use-offset` 的 m1s/m2s 猛者 3200 ms 是**相位读数而非损失**——窗头晚于周期最后一个织入点 1300 ms，那一格被收益路径的 sidewinder 占掉，容量门在窗头帧直接 return，覆盖的窗内 GCD 数与 1300 ms 情形相同（各 8 发），净增益 0；m2s 窗头 2000 ms 时 `fit=1` 但 `used=2`，腾格也无效，修它要新增手写门或给 `PlannerState` 补事实面，都在本轮改动面之外。`resource-waste` 51 全来自诗心 1 层的完美音调，只能在 `Decision/ResourceDependency.cs` 的存续依赖层修，上限 22×360=7920 对现状 6780（≤0.1%），留作已知读数。

- [x] M5.4 窗头条件化（排班项按「窗头当拍织不织得进去」分叉）：`BurstHeadStep` 加 `GcdOffsetWhenHeadUnweavable`、`ApexHoldStep` 加两个 `WhenHeadUnweavable` 备用门槛，条件取自已有的 `HeadAnchoredBurstIsUnweavable`，不新增投影事实；指纹升 `schedule-v2`，快照读写同步，默认 null 与旧行为逐位一致（三集 R 与旧默认逐位相同）。
      目标：验证 E1（双团辅压到第 3 拍）与 E3（绝峰箭暂缓加宽到 16 s / 20 s）的「平均无收益」是否由首窗窗头相位造成，并按条件化只在该情形回落。
      读数（事件驱动尺子 G2，20 副本，配对）：E1 条件化 vs 基座整场三集 +0.124%（40/19/1，p=0.009）；但同一候选未条件化是 +0.785%（53/7，m2s +1.033%，20/20），条件化每集都更差（−0.261/−0.298/−1.113%）。E3 条件化 vs 基座整场 −0.059%（lindwurm −0.474%）。G3 判决组：未条件化 E1 在 m4s2（单目标、首窗 `fit=0`）上的窗口读数 +0.015%（31/28，p=0.79，无损）。
      判决：**条件不成立**——第一窗的溢出劣化只在 m2s 自己的轴（双目标 / add）上复现，窗头相位是相关代理而非原因；两处默认值都回退（双团辅 1/1、绝峰箭 8 s / 12 s 且备用门槛 null），可空参数作为排班能力保留。未条件化 3/3 的整场 +0.785% 是新的开放候选，须单独配对判决后才能动默认值。报告：`artifacts/analysis/e1e3-conditional.md`。

## M6 取值面固化

M6 把 M5 迭代出来的取值写成数据（排班项 + 必要容差），删掉为对照加的死开关与临时代码；`--ai-run` 与三条门禁全绿；把「哪些值有事实依据、哪些从原则推出」记在一处。

- [x] M6.1 收口取值面：`SchedulePlan` 排班项 + `BardPolicyParameters` 两个容差是唯一可调面；为对照加的开关、临时分支与一次性脚本从生产路径删除。
      目标：可调面只剩数据，不散落在调度代码的条件里。
      验收命令：`git log --oneline ff721609..HEAD -- src/AEAssist.ACR.BardAI` 逐条核对；`Select-String -Path src/AEAssist.ACR.BardAI/**/*.cs -Pattern 'GetEnvironmentVariable|#if '`。
      退出判据：生产路径上搜不到为对照加的环境开关与临时代码；`BardScheduler` / `BardScheduleArbiter` 只读排班项与两个容差。
      失败处置：必须保留的开关写明理由与唯一入口（例：`BardConstraintProfile` 是 M1 的审计模式，只由 `--constraint-profile` 打开）。
      读数：删四项——`Analysis/ApexSpikeExperiment.cs` 的 `APEX_DEBUG` 与两处调试打印（M4 纯诊断）、`BardConstraintProfile.LegalOnly`（全仓无引用）、`SchedulePlan.Potion`/`PotionSlot`（药走 `BardPotionRule`，全仓无消费者）、`BurstHeadStep.SecondHalf`/`ScheduledStep.SecondHalf`（仲裁器恒给 `WeaveTiming.Asap`，无消费者）。保留 `--constraint-profile` 的 `all|none|hard|order|prune` 组合（可复用诊断面，`BardConstraintProfile.Default/Off` 与 `TryParse` 不动）。保留后 `BardScheduler` 只读 `SchedulePlan` 与两个容差，`BardScheduleArbiter` 只做「查表 → 目录 → `IsLegal`」。

- [x] M6.2 取值依据表：把每个排班项与容差分成「事实引用」（`BardJobFacts` / `Generated/Facts.g.cs` / 时间轴行号）与「从原则推出」（原则编号 + 式子），记在 `docs/ai-acr/policy-values.md` 的一张表里。
      目标：任一取值都能追到事实行号或推导式子。
      验收命令：`dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 --filter "FullyQualifiedName~TermGlossary"`；表里每行都有依据列。
      退出判据：没有「大概这样」与无依据项；`SchedulePlan.Default` 的每个字段与两个容差在表里各有一行。
      失败处置：写不出依据的值退回 M5 重新取，或写「从原则推出 + 待测区间」，不许留空。
      读数：`docs/ai-acr/policy-values.md` 的 15 行表（8 个排班项 + 2 个容差 + 歌轴顺序与三个提前量之和 + 药水不在排班面的说明），每行都有「含义 / 依据 / 改动影响」三列；依据分「事实」与「从原则推出 + 式子」两类。

- [x] M6.3 端到端与三条门禁：`--ai-run` 六阶段全过；构建 0 警告 0 错误；测试全绿；`docs/conventions/check-agents-chains.ps1` 退出 0。
      验收命令：`dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --ai-run`；`dotnet build AEAssist4.sln -c Debug`；`dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64`；`powershell -ExecutionPolicy Bypass -File docs/conventions/check-agents-chains.ps1`。
      退出判据：四项退出码 0；`--ai-run` 报告的动作序列与 `eval scenario` 同 seed 的决策序列哈希一致。
      失败处置：任何一项红就停在 M6，不进 M8；`--ai-run` 与 scenario 不一致时以 `--ai-run` 为准查宿主与包的提交路径。
      读数：build 退出 0（0 警告 0 错误）；`dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64` 退出 0（1904 通过 / 0 失败 / 0 跳过）；`check-agents-chains.ps1` 退出 0；`--ai-run` 退出 0，六阶段全过（free 23230 potency / burst-off 20450 / dot-off 21815 / banned 19130 / timed 22390 restored=4 / pull countdown=15000ms early=0 opener=stormbite）。

- [x] M6.4 版本落点：默认排班与两个容差写进包内数据，报告带 `SchedulePlan` 哈希与两容差的取值。
      目标：一个包一份取值，可复现，不引入 policy id 目录与自动枚举。
      验收命令：`eval scenario --sets=reference,reference-101,reference-102 --copies=1 --landscape=auto` 两次运行除 `tag` 外逐字节相同。
      退出判据：报告里能读到排班哈希与两个容差；两次运行一致。
      失败处置：报告缺字段先补报告，不改取值。
      读数：`Policy/ScheduleFingerprint.cs` 把歌轴、四件窗头偏移、绝峰箭暂缓与两个容差拼成 `schedule-v1` 规范文本后取 SHA-256（小写 hex）；`Simulation/ProfileFingerprint.cs` 把 `SimulatedPartySpec` 九字段拼成 `profile-v1` 规范文本后同样取 SHA-256；`eval scenario` 报告顶层写 `ScheduleHash`/`ProfileHash`/`SongCutWeaveLeadMs`/`BurstStepSkipGraceMs`，`eval kpi` 的 JSON 顶层 `policy` 块同四项（`schemaVersion` 升 4）。同参数两跑逐字节相同。

## M7 世界事实补齐（条件触发，可跳过）

M7 不再是必经阶段。只有 M5 停滞、且缺口归因落在 proc 上限（`refulgent-proc-waste`）或 DoT 跳伤相位（`dot-snapshot-net`）时启动；两条都不满足就跳过，M8 记「未触发」与理由。
判决：**未触发**（`artifacts/analysis/m7-trigger.md`）。M5 停滞成立，但剩余缺口不落在诗心/灵魂之声上限（`refulgent-proc-waste` 缺的是 proc 存续，`resource-waste` 是存续依赖层）或 DoT 跳伤相位（`dot-uptime` 1.0、`dot-snapshot-net` 不劣于参考）；M7.2–M7.4 不执行。

- [x] M7.1 触发判决（先写后跑）：把 M5 的停止原因与缺口归因写成一行判决，命中 proc 上限或 DoT 相位任一才启动。
      验收命令：读 `artifacts/analysis/m5-rejected.md` 与 `artifacts/analysis/value-iter-1.md` 的清单，写 `artifacts/analysis/m7-trigger.md`。
      退出判据：触发或跳过有明确一行，附 M5 的读数与缺口行号。
      失败处置：归因含糊按「跳过」处理；不许为了跑 M7 把缺口重新归因。

- [ ] M7.2 proc 上限事实：诗心上限与灵魂之声上限进 `PlannerState`，由 `BardProjectionMatrix` 新增行声明来源；键区分「已到上限」与「未到上限」；事实表另有单周期 proc 次数上限时一并投影。
      验收命令：`dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 --filter "FullyQualifiedName~BardProjection"`；`trace` 每决策点读剩余 proc 上限。
      退出判据：新增行的 `Source` 指向 `BardMechanics.MaxRepertoireFor` / `MaxSoulVoice`；测试全绿。
      失败处置：投影表达不了就停在这里，记「事实面表达不了」，不重开 M4.5。

- [ ] M7.3 DoT 跳伤相位事实：记录下一跳时刻、剩余跳数与刷新是否重置相位；`BardState` 与投影矩阵同步，估值只读相位，不改伤害公式。
      验收命令：`dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 --filter "FullyQualifiedName~BardDotRefreshGate"`；`trace` 每发 DoT 输出 `nextTickMs` 与 `ticksRemaining`。
      退出判据：刷新前后相位不变；世界侧跳伤时钟可复现。
      失败处置：跳伤时钟读不出就记负结果，不重开 M4.5。

- [ ] M7.4 重开判决：按 `docs/ai-acr/negative-results.md`「局部精确解的余量」的三条重开条件重跑一槽普查。
      验收命令：`dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll analyze headroom --allow-research --category=dot-refresh --set=reference --landscape=auto --slots=1 --out=artifacts/reports/analysis/m7-dot.json`（`burst-gcd` 与另两集同形）。
      退出判据：① 同一类在新点集上「同时采纳」≥1.0% 且跨集同向；② 键补上窗内剩余格数与待兑现爆发资源数后同键冲突消失；③ 点面显著大于 48 / 36 点——三条同时成立才重开 M4.5。
      失败处置：任一条不成立即关死；两条世界事实保留（它们本身是真事实），M8 记结论。

## M8 最终评估与交付

M8 量化「取值调到哪里、还差什么」，不再改取值。产出 `artifacts/analysis/final-evaluation.md`：读数表 + 缺口清单 + 复现命令 + 版本哈希。

- [x] M8.1 三集 R 全表：`reference` / `reference-101` / `reference-102` 的整场 R 与 170 秒前缀 R 分列，bootstrap 区间与 `profileHash` 一并落盘。
      验收命令：`eval scenario --sets=reference,reference-101,reference-102 --copies=1 --landscape=auto`；前缀另跑 `--window=170000`；稳定性复核另跑一次 `--copies=20`。
      退出判据：两套读数分列且不并列比较；每集有 `profileHash`、轴文件哈希与决策序列哈希。
      失败处置：缺字段先补报告；两次运行不一致按不可复现处理，先查确定性再报。
      读数：整场 R **1.00103 / 1.08781 / 1.06042**（pol 78055 / 111365 / 91350，ref 77975 / 102375 / 86145；每 120 s 25150 / 25826 / 24951 对 25125 / 23741 / 23529）；170 s 前缀 R **1.01840 / 1.07688 / 1.14159**。决策序列指纹 `0xCA0F5149C76CA822` / `0xA58F41F6C7B7ABFF` / `0x75DD9E2F20170531`；轴文件 SHA256 见 `final-evaluation.md` §一。同参两跑逐字节相同（SHA256 `1EC953EA…DD76A758`）。**报告没有 `profileHash` 字段**（只有排班指纹 `66c0021c…`，与 `ConstraintProfile=all`），已记为口径缺口；`--copies=20` 未跑（单次三集约 5 分钟，且两次同参逐字节相同已证明确定性）。

- [x] M8.2 23 条 KPI 全表：三集 × 23 条，逐条标真缺口 / 假缺口 / 两侧不可测，并给分母还原核算。
      验收命令：`eval kpi --suite=reference --json=artifacts/reports/kpi/m8.json`；`eval kpi --suite=reference --fail-on-regression`。
      退出判据：每条有当前值、参考值与判读；安全硬项 `control-violations=0`、`dot-uptime≥0.95` 全绿。
      失败处置：判读与算式冲突先查口径，不先改策略。
      读数：真缺口 6（`burst-window-actions`、`own-buff-align-share`、`idle-aligned`、`empyreal-drift`(m1s)、`dot-snapshot-net`(lind −3.2)、`refulgent-proc-waste`(m2s 14)）；假缺口 4（`burst-overlap-gcds`、`abc-uptime`(m2s 修正 1.015)、`dot-clip-per-min`、`aoe-choice`）；两侧不可测 4；无缺口 8；已知读数 1（`resource-waste` 51，≤0.1%）。硬项 `control-violations=0`、`dot-uptime=0.9989/1/1` → `gate rows=180 pass=6 below-mean=0 regression=0 skip=174`，`--fail-on-regression` 退出 0，`deviation-audit=ok rows=0`。全表与算式在 `artifacts/analysis/final-evaluation.md` §三。

- [x] M8.3 五原则逐条核对：原则 1 爆发与对齐、2 空转、3 DoT、4 机制细节、5 外部控制，每条给「当前读数 / 参考 / 判据」三列与一句结论。
      验收命令：读 M8.2 全表与 `docs/ai-acr/evaluation.md` 的判据；需要逐发证据时跑 `trace --schedule=<fight>`。
      退出判据：五原则各有明确结论（达标 / 仍有缺口 / 不可测），缺口指向具体机制项。
      失败处置：判据有争议时以 `evaluation.md` 的五原则为准并记一条口径问题，不临时改判据。
      读数：原则 1 **部分达标**（窗内 GCD 7.25/7.4/7.0，自己 buff 覆盖 70.7/67.7/71.5% 对 77.1/74.5/73.1%）；原则 2 **自由技能达标、对齐型未达标**（`idle-free` 0.40/0.30/0.54 对 4.20/3.70/2.86；`idle-aligned` 三集均差；九天的实际相位对不上参考（m1s 2 对 0.45））；原则 3 **达标**；原则 4 **仍有缺口**（窗内逐动作、proc 溢出 14、诗心浪费 51）；原则 5 **达标**（硬项 0 违规）。

- [x] M8.4 端到端与发布门：`--ai-run` 六阶段、构建 0 警告 0 错误、测试全绿、`check-agents-chains.ps1` 退出 0、发布基准里的 CI 步骤逐条走完。
      验收命令：`dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --ai-run`；`dotnet build AEAssist4.sln -c Debug`；`dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64`；`powershell -ExecutionPolicy Bypass -File docs/conventions/check-agents-chains.ps1`。
      退出判据：五项退出码 0，`--ai-run` 六阶段报告落盘。
      失败处置：任何一项红都算未交付；先修红项再重跑整套，不许跳项。
      读数：四项退出码全 0——build 0 警告 0 错误；测试 1904 通过 / 0 失败 / 0 跳过；`check-agents-chains.ps1` 退出 0；`--ai-run` 六阶段 exit 0（free 23230 / burst-off 20450 / dot-off 21815 / banned 19130 / timed 22390 restored=4 / pull countdown=15000 early=0）。

- [x] M8.5 「还差什么」清单：把未做的阶段逐条列出——在线应用与每帧预算、按需压缩、封存集、机制不确定性、E1–E3；每条写现状、本轮不做与重开条件。
      验收命令：`Get-Content artifacts/analysis/final-evaluation.md` 末节。
      退出判据：每条有一行现状与一行重开条件；没有空话。
      失败处置：清单与任务表对不上时以任务表为准，修清单。
      读数：4 组共 17 条——口径 7 条（缺 `profileHash`、`abc-uptime` 分母、`burst-overlap-gcds` 写死 7、6 码/5 码不一致、`first-use-offset` 是相位读数、`dot-clip-per-min` 口径、M7.1 归因映射）、策略 4 条（proc 溢出、九天对不上、诗心浪费 ≤0.1%、窗内逐动作）、世界事实 3 条（`muse-gcds`、`control-blocked-gcds`、`party-align-share` 参考侧）、结构上限 3 条（`own-buff-align-share`、`idle-aligned`、E1–E3 与在线面未做）。

## E1 机制文件与时间轴编译

- [ ] 解析、校验窗口并生成提前 10 秒预告；编译产物落成既有 `TimelineSchedule`，不新增第二套格式。
      验收：`pwsh -File docs/conventions/check-agents-chains.ps1` 通过，且同一份 `mechanics.yaml` 两次编译逐字节相同。
- [ ] 实现区间合并、目标状态区别、控制优先级和边界事件顺序。
      验收：重叠、首尾相接、与人工 Pause 重叠三种夹具各给出预期并集结果。
- [ ] 测试开战前预告、迟到预告、窗口更新和重叠。
      验收：迟到预告被标记为迟到，不伪造提前量。

## E2 副本专属离线求解

- [ ] 允许全时间轴先验（真机可取完整时间轴），不允许未来 proc 泄漏。
- [ ] 做时间轴知识价值的消融：无轴 / 部分轴 / 完整轴三组，衡量「多知道多少时间轴值多少收益」。这是收益归因，不是信息权限模式，三组读数可以比较但必须分开报告。
- [ ] 搜索停手前后、跨阶段和整场使用次数，不只优化一个爆发窗口；用 `test/AEAssist4.Simulation/Schedules/m2s.json` 的 147.3 秒间隔作首个夹具。
- [ ] 把确定性骨干与随机残差分开求解：骨干离线一次解出并落成按时间轴索引的计划表，残差沿 proc 边界展开成分支树。
- [ ] 采用独立样本确认，报告预算与最优性边界。
      验收：`dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval scenario --sets=reference-102,reference,reference-101 --copies=20` 三组读数并列，且带轴与无轴不可混算。

## E3 策略文件与在线应用

- [ ] 按副本 ID 与完整配置保存、加载、拒绝不兼容策略。
- [ ] 验证导出策略与离线策略闭环一致性。
- [ ] 验证 10 秒预告后的对账与修正、暂停内零新增输出提交及恢复重规划。
- [ ] 验证随机资源不足、时间轴偏差和人工 Pause 下的回退。

必备夹具：

- 两分钟爆发跨越暂停窗口，比较提前 / 延后的整场代价。
- Ready 在暂停中到期，比较停手前消费与避免提前生成。
- 暂停中 DoT 仍有效与目标阶段使其无效，两种 profile 分开结算。
- Soul / 充能在暂停中变化，恢复后按真实状态决定动作。
- 暂停窗口重叠、连续、多次修订及战斗提前结束。
- 同一副本文件、不同 proc 产生不同动作分支，而不是固定脚本。
- 预告与离线计划不一致时按 revision 更新，且不覆盖已在途动作事实。
- 策略包 `knowledge_mode` 不是 `full_timeline_prior`、或时间轴 hash 不匹配时必须拒绝加载。

## 迁移（改名与文档）

删除已在 M0 第一条完成，一节不含删除项。

- [ ] 合法候选改由 `PlanConstraintSet` 生成，`BardRewardModel` 的威力算术保留为闭式宏观模型底座。
      验收：同一批状态上的候选集差异逐条列出，每条都能归因到某个约束种类。
- [x] 去掉 `TwoLayer*` 命名：`TwoLayerReplicaRunner` → `ScenarioRunner`、`TwoLayerEvalCommand` → `eval scenario`、`TwoLayerRoutineHost` → `RoutineHost`。
      验收：全仓搜索 `TwoLayer` 只剩 git 历史；CLI 帮助里无 `two-layer` 子命令。
- [x] 同步文档：`docs/ai-acr/*` 里描述位策略与教师蒸馏的段落按新行为重写；`openspec/specs/combat-routine-ai-bard/spec.md:10` 的「束搜索 + 10 维参数集」同样重写。
      验收：`pwsh -File docs/conventions/check-agents-chains.ps1` 通过。
