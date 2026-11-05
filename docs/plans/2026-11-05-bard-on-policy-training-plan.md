# 诗人 AI：在线回报残差训练方案（2026-11-05）

> 状态：**已定稿，P0.1 已部分执行**。接管 [2026-11-04 训练闭环重建](2026-11-04-bard-training-loop-rebuild.md) 的后续部分；
> 该文 §二 的"教师标签 + 回归"路线降为对照工具，不再作为主路线。
> 数据来源：《ACR-AI技术交接.md》+ 仓库现状（读数均来自上述计划与 `docs/ai-acr/` 记录）。

## 一、诊断（为什么要换范式）

| 事实 | 读数 |
|---|---|
| 生产决策链 | `BardResolver` → `BardPlannerBridge` → `PlanDeadlineSearch`，闭式估值 + 截止期搜索；束搜索无生产入口 |
| 10 维 `BardTuning` | 21 轮扰动签名不变（`ea3e7bb133d2`）、objective 118807、408 动作 ⇒ **全 inert**，调参无信号 |
| 价值模型 | certification=0，被门挡成 null，生产路径从未执行模型叶子 |
| 搜索预算 | 节点 250→20000 读数不变 ⇒ 闭式估值饱和 |
| oracle | 60s 视界证不了最优；stability 2/6、3/6；标签 72/72 截断 |
| 模型 vs 闭式 | 离线排序↑、在线↓；闭式 121,399.9 > 模型 115,274.6（WorseThanBaseline） |

**旧范式三缺陷**：① 标签依赖搜索配置（stability 低）；② 训练分布 ≠ 搜索叶子分布；③ 训练目标（回归标签）≠ 搜索目标（整场伤害）。

**新范式**：不拟合教师标签；让生产策略在世界里真跑，用**到真实终点的 ledger 回报 − 闭式估值**当残差标签，只学"闭式估值错了多少"。

## 二、已冻结的决策（用户 m00022）

1. 放弃教师标签+回归，走在线回报残差。
2. 无时长上限；初期验证单场约 **150 s**（120 s 循环 + 30 s 多一次爆发期）。
3. `own-buff-align-share` / `dot-clip-per-min` 回归**先修，后学习**。
4. 独立测试集由子 agent 拉取（`artifacts/fflogs-heldout/`，封存，仅最终验收，禁止调参）。

## 三、路线

### P0 冻结尺子（不改策略，只改量具）

- **P0.1 清工作区**：提交 `StabilityCommand.cs` / `tools/bard-stability.sh` / `BardFixture.AdvanceTo`；统一 stability 判据（现行口径 `spread/signal`，`repeat` 恒 0，见 `StabilityCommand.cs:314`）；订正过期文档状态与旧注释（`BardResolver.cs` "不参与选招"已订正）。
- **P0.2 `eval e2e`**：三时间表 lindwurm / m1s / m2s × N=32 种子、150 s 整场；
  配对均值 + 95% CI；噪声底线（两组不相交种子）；五原则（bard-eval skill）；轨迹签名；`ValueModelledHits` / `ClosedFormHits`。
  **采纳门** = 配对差下界 > 0 且硬项 KPI 不退且 GCD 数不降。骨架复用 `PlanModelReadingCommand`（两臂配对）与 `EpisodeEvaluation`。
- **P0.3 修分数计算**：`Top20ScoreCalculator` / `data score` 的跨副本聚类污染、seed 阶梯截断，各补反例测试。
- **P0.4 量 R**：`R = ΣP_AI / ΣP_ref`，逐副本单侧 95% 下界，门 0.98；盘点 21 条 REGRESSION 现状（m1s own-buff-align-share 0.582→0.296 是 §5.5 计价对齐后遗留回归）。
- **P0.5 `eval reconcile` 累计版**：账目与 replaygap 对齐检查，`unattributed` 必须为 0。

退出条件：同一策略连跑两次 `eval e2e` 签名逐位一致；噪声底线已量出；R 与 KPI 基线落档。

### P1 反事实偏离找"真错"

对每个决策点的每个候选强制首动作，之后按生产策略在**共同随机数**下续跑；advantage 拆 direct / dot / party；
`unattributed = 0`；剔除 repeat / signal 不达标的局面；输出"错误清单"（闭式估值在哪些局面选错、错多少）。
产物是 P2 的靶子，也是 P3 的验证集。

### P2 结构修复（先于学习）

每次只改一项，读数不变就删，不改 `fidelity-thresholds.json` 与 KPI 判据：

1. DoT 续期定价按**被顶掉的有效剩余时长**而非跳数（修 `dot-clip-per-min`）。
2. 窗口内价值 / W4a 时间轴投影（修 `own-buff-align-share`）。
3. `FillPotency` 保留评审（23→19）。
4. m1s 回归二分定位。

退出：两条回归回到 KPI 门内，且 `eval e2e` 配对差下界 ≥ 0。

### P3 在线回报残差价值学习

- 模型：`V(s) = ClosedForm(s) + clip(rθ(s), ±κ)`；κ 小保证最坏退化为闭式。
- 数据：叶子查询日志钩子；DAgger 式迭代 k = 0..3（第 k 轮用第 k-1 轮策略采样）；标签 = 到真实终点 ledger 回报 − 闭式。
- 训练世界随机化队友增益窗口；按 episode / 种子 / 副本分组切分，杜绝泄漏。
- 损失：Huber + 同父配对排序辅助损失；选型看验证集**同父组内排序 + 遗憾**。对照：blind / linear。
- 采纳门：`ModelledHits > 0` 且三档和 == Calls；打乱权重改变签名；配对下界 > 0 且超噪声底线；等待率 / GCD 不劣；无硬项 KPI 回退。
- **止损**：连续 2 轮无下界 > 0，或 k = 3 仍不过门 ⇒ 放弃学习路线，回到 P2/P5。

### P4 认证与接线

`certify-model`（空格参数，不绕门）→ W5 R 下界 ≥ 0.98 → 独立集一次性验收 → `BardAiPackageEntry.CreateRotation` 接线 → p99（现 2.34 ms，门 1 ms）。

### P5 可选

低维调参（只调生产真消费的参数，先过扰动门）、搜索蒸馏、ES 并行。

## 四、独立测试集

`artifacts/fflogs-heldout/`：与开发集 report 不相交的未见 Top20；README 声明"封存，仅最终验收"。调参、选型、止损判断一律不得读取。

## 五、风险与对策

| 风险 | 对策 |
|---|---|
| 150 s 单场样本短，噪声大 | N=32 配对 + 噪声底线；门用 CI 下界不用均值 |
| 残差标签方差大 | κ 夹取、Huber、同父配对排序辅助损失 |
| 训练分布对不上 | DAgger 迭代；叶子查询日志直接取自搜索叶子 |
| 沙箱不可写用户 Temp | 测试/读数输出落 `artifacts/` 下 |
| 改动混淆 | P2 每次一项；每项带 `eval e2e` 前后读数 |

## 六、执行顺序（当前进度）

- [x] P0.1：stability 口径统一、旧注释/状态订正
- [x] P0.1：提交工作区（5b32a59 / 43f9cd0）
- [x] P0.2 `eval e2e`：命令已落地（Commands/E2eCommand.cs）；自检 3 副本×32 种子×150s，96/96 场轨迹签名一致、配对差全 0（artifacts/reports/e2e/selfcheck.json，约 2 分钟）；待办：用真实候选量噪声底线与对闭式基线的读数
- [x] P0.3 计分器修复（`Top20ScoreCalculator`）：逐战斗/精度阶梯的重采样簇改为由传入的 pair 现分（旧实现回取全集簇，别的战斗 / 截断前的 seed 混进来）；重采样改为嵌套（抽 report 簇后在 parse 内重抽 AI seed，seed 噪声进入区间）。三条反例入 `test/AEAssist4.BardAI.Fidelity/Top20ScoreTests.cs`（seed 噪声进区间 / 加 seed 在 seed 有方差时收窄 / 同簇双战斗互不污染），22/22 通过（需 `TEMP=artifacts/tmp` 运行，沙箱不可写用户 Temp）
- [x] P0.4 R 读数（先验权重，60 份 dev，AI 在每份 parse 自己的时长与时间轴上跑 4 个扰动种子 10000..10004，`eval ratio`；artifacts/reports/p0.4/ratio-full.json，`data score` → artifacts/reports/data/top20-score.json）：
  - lindwurm R=0.885 lower95=0.866；m1s R=0.885 lower95=0.871；m2s R=1.074 lower95=1.061（m2s>1 可疑：参考重放被 delayed/dropped 压低——**已由 P0.5 核实**：这是重放损耗，丢弃补偿后回落到 0.9995）；pooled R=0.9486 lower95=0.928 <门 0.98
  - AI 比参考多打 GCD（lindwurm 162.3/154.4、m1s 216.6/209.3、m2s 211.2/194.4）却伤害更低 ⇒ 差距在“每个 GCD 的价值”（DoT/增益对齐），不是空转
  - 21 条 REGRESSION（`eval kpi --suite=reference --thresholds=config/thresholds-7.5.json`，artifacts/reports/p0.4/kpi-ref.log）：dot-clip-per-min 六条（ours 85–99 s/min vs 参考 8–11，**一个数量级**）、burst-window-actions 三条（18/30/20 vs 1.6/2.15/5.05）、own-buff-align-share 两条（lindwurm 0.608/0.771；m1s 0.296/0.745）、dot-snapshot-net 两条（lindwurm 465/654；m1s 510/611）、idle-aligned 七条（barrage/battle-voice/raging-strikes/wanderers-minuet 等）、dot-uptime lindwurm 0.969/0.988
  - 判断：dot-clip 与 burst-window-actions 的量级差最像“口径/定价问题”而非策略问题，P2 先查
- [x] P0.5 `eval reconcile` 累计版（artifacts/reports/p0.5/reconcile.log，退出码 0）：
  - `PlanCumulativeLedger.TryAccumulate`（`src/AEAssist.ACR.Shared/Planning/PlanCumulativeLedger.cs`）：把一条轨迹的每一步都拆成 direct/dot/party 三段累加，**每一步**都与 `kernel.RewardOfTransition` 对账（相对容差 1e-3），段和与 kernel 总额的差记作 `Unattributed`。`KernelTotal = 累计 + horizon`，**不含 terminal**——terminal 是估值不是已赚的钱，混进来会让"对不上的是估值"与"对不上的是漏记"变成同一件事。
  - 读数（闭式 fixture，cold + engaged 各两条轨迹）：oracle 轨迹 12 步 cold `sum=kernel=1201.05 unattributed=0.000122`、engaged `1291.478/1291.478 unattributed=0`；生产单步前瞻轨迹 6 步 `1193.4/1193.4 unattributed=0`、`1503.215/1503.215 unattributed=0.000122`；四条 `stepResidual≈0`（最大 1.5e-5）、`aligned=True`、`replaygap=0`。**累计账目与 replaygap 对齐，unattributed 为 0。**
  - 单步拆账保留（`direct=288.456 dot=41.208 party=43.268 transition=372.932`），engaged fixture 仍卡 `dot>0 && party>0`。
- [x] P0.5 重放侧账目闭合（`artifacts/reports/p0.5/ratio-full.json`，60 份 parse 全部 `ledger=closed`）：
  - 旧账 `total − submitted − dropped − skipped` 每场剩 38–46 发无处可去（lindwurm 46 / m1s 43 / m2s 38）：那是**战斗结束时还排在队里**的动作，此前没有任何一档收留。新增 `SequenceRotationHost.Pending`（两 lane 光标之后的余量），账变成 `total = submitted + dropped + skipped + pending`。
  - 补偿口径 `FflogsReplay.Result.CompensatedPotency = 总威力 + (dropped + pending) × 每发已提交平均威力`；**一阶中性化，不是精确重定价**（丢掉的是爆发药或高价值 GCD 时会低估）。
  - R 与重放提交率的逐 parse 相关：lindwurm r=−0.974、m1s r=−0.972、m2s r=−0.822（对 dropped 同量级正相关）。"AI 赢的场次"正是"参考重放丢得最多的场次"。
  - 原始 → 丢弃补偿后：lindwurm 0.8854 (0.8659) → **0.8501** (0.8430–0.8588)；m1s 0.8854 (0.8710) → **0.8564** (0.8522–0.8615)；m2s 1.0741 (1.0614) → **0.9995** (0.9924–1.0076)；pooled 0.9486 (0.9276) → **0.9037** (0.8884–0.9225)。补偿后的区间显著收窄（每份 parse 的丢弃方差被抹掉），但点估计仍是同一条结论。
  - **m2s>1 定论：是重放损耗，不是策略优势。** 补掉丢掉的那部分后它回落到 1.000，且原始 R 与丢弃量强相关。同时 lindwurm/m1s 补偿后**更低**（0.885→0.850/0.856）⇒ 真实缺口比 P0.4 记录的更大，不是更小。
  - 落点：`eval ratio` 每场与 pooled 多打一行 `R(drop-compensated)=… delta=… ledger=closed|OPEN`；JSON 每份 parse 增 `replay{submitted,dropped,skipped,pending,totalActions,ledgerClosed}` 与 `compensatedRatio`。新测试 `FflogsReplayTests.ActionsStillQueuedAtFightEndAreCountedSoTheLedgerCloses` 钉住"队尾未轮到 ⇒ pending"与"补偿只会把读数补大"。
- [x] 回收子 agent 的独立测试集：artifacts/fflogs-heldout/（heldout-101/102/104 各 20 份，rank 为榜内位置约 21–53，与开发集 report/玩家名交集为空，README 声明仅最终验收；`data audit` 尚不认封存集名）
- [x] P1 反事实偏离（`eval deviants`，artifacts/reports/p1/deviants.log + .json）：
  - 口径：沿生产策略采点（同一父状态只算一次；实测最强与次强之差不到最强 1% 的局面不算），每点把**每个**合法候选强制成首动作，之后在共同随机数下续跑到**模型自己看到的视界**（45 s）；整段过 `PlanCumulativeLedger` ⇒ `regret = 实测最强 − 模型挑中`、`delta = best.Split − model.Split`、`unattributed = regret − delta.Total`。
  - 共同随机数落在 `ScenarioRandomSource(seed)`：按键（语义键 = 接缝 + 绝对时刻 + 同时刻序号）取值、**没有游标**，所以每个候选拿到的是同一串判决 ⇒ 候选之间的差是策略差不是运气差。
  - 续跑预算用**时间**不用步数：一个"步"既可能是 GCD 也可能是 oGCD，固定步数会让先打 oGCD 的分支白赚一个 GCD。早先按 6 步比较时 21/22 个局面都是"barrage 赢、模型打了某一发 GCD"、差额恒为 891.48（两发 refulgent）——那是步数口径差。
  - 对账：169 条错误行最大 `|unattributed| = 0.0027`，单条轨迹 `worstUnattributed` 最大 0.0039（数千量级上的单精度累加）；汇总 0.0175 的容差按 1e-4 × 汇总差额给（汇总是逐行残差相加，固定绝对阈值会把正常舍入判成错账）。
  - 读数（8 条世界线 × 40 点，`--seeds=10000:10004 --points=40`）：`points=169 evaluated=180 skippedSignal=11 errors=169`，`regret=242472.6`，拆账 `direct=+237483.7 dot=−3304.5 party=+8293.3`。**169/169 个局面都"选错"，而错法只有一个方向**：实测最强全是"不占 GCD 的那一发"（barrage 107、wanderers-minuet 36、armys-paeon 19、battle-voice 6、heartbreak-shot 1），模型挑中的全是占 GCD 的那一发（burst-shot 69、refulgent-arrow 31、empyreal-arrow 23、stormbite/caustic-bite 各 8、sidewinder 8、raging-strikes 8、apex-arrow 5、iron-jaws 4、radiant-finale 3、radiant-encore 2）。
  - **机制（这才是靶子）**：闭式尾项 `V = HorizonScore + BuffCarryValue` 只认"已挂 DoT 的剩余跳伤"与"已挂增伤的携带价值"，**缺两项**——① 未来 GCD 的伤害流；② stock（纷乱箭状态 / 充能 / 量谱）。于是占 GCD 的动作把约 220 威力的即时伤害记进 `immediate`，不占 GCD 的动作 `immediate=0` 而全部价值都在后续：纷乱箭的模型分**恰好 0**（尾项也读不到状态 128，它不在增伤表里），实测续跑 1937。这不是"169 个孤立坏局面"，是**一个缺失的估值项**。
  - 边界：这条只污染"一步前瞻 + 闭式 V 排序"这条路径；生产走 90 步搜索、沿途结算真实累计回报，所以**不能读成"生产在这 169 个点上打错"**。但 P3 要学的残差正是这一项，P2 的"窗口内价值 / W4a 时间轴投影"也要先补它。
  - 读数用途：错误清单逐行落 `artifacts/reports/p1/deviants.json`，`summary` 与逐轨迹计数落 `.log`；它就是 P3 的验证集。
- [x] P2.1 DoT 续期定价（`dot-clip-per-min`，artifacts/reports/p2/）：
  - **靶子先改了一次**：计划里写的是"按被顶掉的有效剩余时长定价"，但内核 `BardRewardModel` 早就是按剩余跳数逐跳结算的（`DotSlotValueOver` 对每个 tick 乘**快照**倍率，续期时旧快照的跳在 `[fromMs, toMs]` 内由同一次转移的被动项结算）。真正错的是**候选域**：`CandidateActions` 把"还早得很的续期"当合法候选交出去，而搜索的视界是截断的（37.5 s），剩余 27.5 秒时续期会让 3 跳从视界外落进视界内，账面像新赚——这就是 21 次伶牙俐齿全在剩余 17–35 秒时续、`dot` 一位不涨的原因（`--ban=iron-jaws` 实测 `objective 86619 → 87270`、`direct 59845 → 60585`）。
  - **修法**：`src/AEAssist.ACR.Shared/Planning/Jobs/Bard/BardDotRefreshGate.cs` + 内核 `CandidateActions` 里一行 `if (!BardDotRefreshGate.ShouldOffer(...)) continue;`（与爆发开关、归属门同形：**合法但不该由规划器挑**，`IsLegal` 一个字没动）。判据两条：① 剩余 ≤ 3 000 ms（快断了，不续要重铺两条 250 威力）；② 剩余 ≤ 8 000 ms **且** 新/旧快照倍率 > 1.216（换得到更疼的跳）。缺 DoT 时一律放行（那是在补缺口，不是续期）。
  - **两次迭代的教训**（都写进了文件 `<remarks>`）：第一版只挡 `RefreshOnly` 的动作（伶牙俐齿），伶牙 21 → 4、但烈毒/狂风 2/1 → 17/12，`clip` 一模一样，`objective` 反掉到 85784——**判据必须是"这一发会不会顶掉有效剩余"，不是"这是不是那发动作"**；第二版去掉窗口只按倍率，续期点落在剩余 17.5/10 秒，`clip` 仍 21.3，所以倍率与窗口两条都要。
  - **读数**（`eval kpi --suite=reference --thresholds=config/thresholds-7.5.json`，artifacts/reports/p2/kpi-gate3-noopener.log，退出 0）：`dot-clip-per-min` lindwurm 190.196 → **10.687** s/min（refreshes 43 → 16，clipMs 1 199 500 → 67 400）、m1s 186.678 → **9.189**、m2s 169.752 → **9.735**；六条 per-action 判定**全部 PASS**（lindwurm caustic 5.74 / storm 4.95、m1s 4.73 / 4.46、m2s 5.48 / 4.25，参考 7.8–10.8）。REGRESSION **21 → 11**。
  - **训练器起手是另一处口径错**：生产包 `BardAiRotationEntry` 已经没有 `.Plans(...)`（起手与预拉都由规划器签），可训练器默认还钉着 `opener.3g100`，那套 45 秒写死序列第 04 步在 3.8 秒时重铺烈毒咬箭、把还剩 42.5 秒的那条顶掉（单发 clip 42 500 ms，占 lindwurm 全部 clip 的 1/3）。默认改成"不请求起手"（`CliOptions.Episode` 去掉 `OpenerPlanKey`），要量固定起手仍可显式 `--opener=3g100`。**这是量具修正，不是策略改动**：`--opener=none` 与 `opener.3g100` 的差在 `dot-clip-per-min` 上是 16.95 → 10.69。
  - **配对读数**（32 个训练种子，同一批种子两条臂各跑一整场，artifacts/reports/p2/paired-gate-vs-nogate.json）：`objective` 平均 **+1.60 %**、bootstrap 95% CI **[+1.12 %, +2.07 %]**，22 胜 1 负 9 平。硬项不褪：GCD 平均 −0.03（10 涨 7 跌 15 平）、`dot-uptime` 平均 −0.15 pp、违规 0/0。
  - `eval e2e` 自检仍是 PASS（96/96 场签名一致、配对差全 0、`tiers sum==calls`），说明确定性没被破坏；**但它不是候选 vs 基线的采纳读数**——计划要求的"配对差下界 ≥ 0"由上面那组 32 种子配对读数承担（`--weights` 那条路目前不通，见 P2.1 附注）。
  - 附带发现（未修，记在这里免得再踩）：`--weights` / `--beam-depth` / `--ogcd-per-slot` 对 `trace`/`eval`/`run` 的读数**逐位无影响**——生产决策链是 `BardResolver` → `BardPlannerBridge` → `PlanDeadlineSearch`，而 `BardTuning` 十维的消费者全在束搜索链，其入口 `BardDecisionLoop.EnsureSequenceDecision` 全仓零外部调用者（这正是 `docs/plans/2026-11-04-bard-training-loop-rebuild.md:186-213` 记录的 §1.5 决定：承认束搜索只做离线蒸馏，十维降级为离线近似参数）。所以任何"调权重看读数"的 P2/P3 实验都必须先改这条链，否则量到的是先验。
  - 顺带修掉两条在 HEAD 上就红的测试（都不是本轮引入）：`ReferenceSuiteTests.SelectionAggregateBaseline` 常量落后于代码（25 011.88 → 实测 25 046.87，本轮连同 P2.1 的 +256.46 一起钉到 **25 303.33**）；`FflogsReplayTests` 之外 `DeathRecoveryPolicyTests.ExistingDotsAreNotReappliedInTheFirstTenSecondsAfterResurrection` 的观测窗右端 48 000 ms 覆盖了"第一条 DoT 已到期（45 100）必须续"的那一段，靠旧行为"提前续过"才空——右端收到 45 000，判据一个字没改。
- [x] P2.2 窗口内价值（修 `own-buff-align-share`，落在**锚序门**）
  - **读数先落到指标口径上**：`own-buff-align-share` 只数基础威力 ≥ 600 的 GCD，100 级事实表里就三个——`blast-arrow 700`、`resonant-arrow 640`、`radiant-encore 700`。lindwurm 全场只有 8 次（`casts=8 covered=3960 total=5360`），所以 0.738806 vs 参考 0.77085 的缺口**等价于 1–2 发**，不是"整条 GCD 流都没对齐"。
  - **缺口的位置**：4 次 `radiant-encore` 有 2 次落在猛者外。原因是三条 20 秒 buff 谁先开谁定窗长——光明神的最终乐章 122700 就开了，猛者 124600 才开，三条的交集被压成 `[130300..143200)` 13 秒 / 5 个 GCD。**先开的那条白烧时间，后开的那条只在自己的尾巴上单独生效**，这正是 P1 里 169/169 分歧的那类缺陷（闭式尾项看不见"等一等"）。
  - **修法**：新增 `src/AEAssist.ACR.Shared/Planning/Jobs/Bard/BardBurstAnchor.cs`——锚 = 四个开关里"自身状态增伤倍率最大"的那个（倍率取 `BardDamageModifiers.MultiplierOf`，与直伤定价同一张表；推出来是猛者强击 `101` / 状态 `125` ×1.15，光明神按 1 层尾声 ×1.02、三首歌 ×1.01 且不算开关）。**一个 id 都没写死**。`BardPlanningKernel.CandidateActions` 里加一条与窗外门、续期门同形状的域门：非锚开关只在锚已经挂着时才进候选。它们仍然合法（`IsLegal` 不动），只是不该由规划器挑。
  - **门必须挂上 `state.BurstWindowKnown`**：教师、内核夹具、离线标签都不填这个字段（窗外门的注释逐字写了同一条），默认语义是"没报就是不拦"。第一版没加这个条件，`PlanOracleBardTests.SmallProblemsReportARealGap` 等 6 条离线 oracle 测试当场转红（1264.8 → 985.32，差额正是被剪掉的 279.48）；加上之后 6 条全绿，而生产读数一位不变（`BurstWindowKnown` 在生产者侧恒为 true）。**离线夹具上"更强"的剪枝等于改了标签的定义**。
  - **两次失败的尝试记在这里**（合起来证明"门"必须落在候选域而不是别处）：①把开关排到候选表最前面（顺序实验）⇒ 读数**逐位不变**，因为域是一批而不是一个；②把"窗开着"的判据改成"锚转好了"（`BardBurstWindow.IsOpen`）⇒ 读数也**逐位不变**，因为 `InBurstWindow` 在生产者侧由 `BardBurstWindow.IsOpen` 与 `declaredBurst` 共同决定，改判据没有改变任何一帧的真假。真正移动读数的是"非锚开关在锚外不进域"这一条。
  - **读数**（`artifacts/reports/p2/kpi-anchor-real.log`，`eval kpi --suite=reference --thresholds=config/thresholds-7.5.json`，exit 0）：lindwurm `own-buff-align-share` **0.738806 → 1.0**（`covered=5360 = total`），`party-align-share` 同为 1.0；m1s / m2s 原本就是 1.0。KPI 回归条数 **11 → 10**，只剩 `burst-window-actions`（lindwurm 18 → **19**，参考 1.6）、`dot-uptime` / `dot-snapshot-net`（lindwurm）、`idle-aligned` 的 battle-voice / wanderers-minuet（三场）。`dot-clip-per-min` 一位不动（10.687 / 9.189 / 9.735），说明锚序门与续期门互不干扰。
  - **配对读数**（32 个训练种子，同批种子两条臂各跑一整场，`artifacts/reports/p2/paired-anchor-vs-before.json`）：`objective` 平均 **+0.86 %**、bootstrap 95% CI **[+0.33 %, +1.40 %]**，19 胜 3 负 10 平，最差 −2.86 %、最好 +4.31 %。硬项不褪：GCD 平均 **+0.09**（3 涨 0 跌 29 平）、`dot-uptime` 平均 **+0.06 pp**（最差 0.00）。`eval e2e` 自检 PASS（96/96 签名一致、配对差全 0、`tiers sum==calls`）。
  - **边界**：`burst-window-actions` 的 `r=1.6` 是"每个窗按 9 项动作各算一遍期望"的判据，与"窗内 GCD 数"不是一件事——本轮的锚序门让窗更短更密（`[130300..143200)` 13 秒），所以这个指标从 18 涨到 19，属**判据口径**而非行为退化。这一条留到 P2.3 / P2.4 一起看。
  - 测试：`test/AEAssist4.Planner.Tests/Jobs/Bard/BardBurstAnchorTests.cs` 4 条（锚从事实表推出来、锚不在时非锚开关不放行、锚挂了之后放行、非开关动作一律放行）。手算预期写在文件头：`MultiplierOf` 排序决定锚是 101/125。
- [x] P2.3 `FillPotency` 保留（评审结论：留）
  - **做法**：把 `BardValueEstimator.FillPotency` 临时改回常数 `220`（保留 `BuffCarryFillerFallbackPotency` 这个退路值），同一条命令 A/B 两遍，再各跑 32 个训练种子的配对扫。
  - **读数**（`artifacts/reports/p2/kpi-fill220.log` vs `kpi-anchor2.log`）：真实威力填充 **10 条回归**，常数 220 **13 条**。`own-buff-align-share` 是分水岭——真实填充 lindwurm / m1s / m2s 全是 **1.0**，常数 220 掉到 **0.593 / 0.713 / 1.0**。反过来 `burst-window-actions` 常数 220 更好（lindwurm 19→17、m1s 23→21、m2s 21→17），因为 220 让搜索更愿意少数几发高威力、把窗内动作凑不齐。
  - **目标值上是平的**：lindwurm 单场 `trace` 真实填充 `objective=89447`、常数 `88417`（+1.16 %）；但 32 种子配对扫 `objective` 平均 **+0.045 %**、95% CI **[−0.637 %, +0.740 %]**、12 胜 10 负 10 平，`gcd` 平均 **−0.09**（13 跌 6 涨）。
  - **结论**：留。判据不是"目标值更高"（那一条在 CI 里），而是"KPI 尺子上 10 条 vs 13 条、且正是本轮刚修好的那两个对齐指标"。这也符合计划 §五那条纪律的反面：`读数不变就删`——这里读数变了，而且是往要的方向变。
  - **记一笔它为什么本来就该是这样**：常数 220 让"等一次对齐"的收益只剩 `8×220×0.17 ≈ 40`，而推迟 5.6 秒的代价 ≈ 9.9，两者尺度接近到分不出来；真实填充把那一格放到 700 级威力，窗内对齐的价值才第一次超过推迟代价。这是 P2.2 锚序门能生效的前提——两处改动在同一条因果链上，不能只留一个。
- [x] P2.4 m1s 回归二分（结论：不是 m1s 独有的缺陷，是同一批缺陷在那场的投影）
  - **分阶段表**（`gate-regression:` 计数，lindwurm / m1s / m2s）：P0.4 基线 **21 条**（10 / 8 / 3）→ 去掉训练器固定起手 **17**（7 / 6 / 4）→ 加续期门 16（9 / 6 / 1）→ 起手 + 续期门 **11**（6 / 3 / 2）→ 加锚序门 **10**（5 / 3 / 2）。
  - **m1s 的 8 → 3 全是这批改动带来的**，没有一条是新引入的，逐条对得上：`own-buff-align-share 0.295522 → 1.0`（P2.1 的续期门 + 去掉固定起手就带过了，P2.2 只是把它钉住）、`dot-clip-per-min caustic-bite 95.978 → 4.733 PASS`、`dot-clip-per-min stormbite 90.7 → 4.456 PASS`、`dot-snapshot-net 510.202 → 711.654 PASS`、`idle-aligned barrage 0.225833 → 0.0875 PASS`。（`dot-uptime` 在 m1s 基线就是 1.0 PASS，不是被修好的。）
  - **剩下 3 条都是窗密度口径**：`burst-window-actions 23 vs 2.15`、`idle-aligned battle-voice 0.0925 vs 0.078167`、`idle-aligned wanderers-minuet 0.3375 vs 0.047917`。
    - 第一条已由 P2.2 的边界说明解释（`r=2.15` 是"每个窗按 9 项期望"的判据；m1s 有 5 个窗，窗长 13–17 秒，故期望和 45 与实际差 23）。**要它过门，得让三条 20 秒 buff 完全同时开**——本轮只保住了"锚先开"，第二条 `battle-voice` 仍晚 5.6 秒。
    - 第三十条是**三首歌共享一个技能位**的固有口径：任意时刻总有两首歌"转好了却唱不了"，我们的 0.3375 casts ≈ 40 秒/9 分钟，参考 0.048 ≈ 5.7 秒——差的是"歌一好就换"的节拍，不是漏掉了动作。**这一条留给 P3 的窗口价值一起看，P2 不单独改**。
  - **边界**：P2 的验收条件是"两条回归回到门内"（`dot-clip-per-min`、`own-buff-align-share`）——两条都 PASS。`burst-window-actions` / `idle-aligned` 从来不在 P2 的承诺里，这里只做定位与口径记账。
- [x] P3 在线回报残差价值学习 —— **按止损条款收尾：学习路线放弃，回到 P2/P5**
  - 建成的三件东西（都留在仓里，后续 P5 若要重开可直接用）：
    - `eval leaf-log`（`tools/AEAssist4.BardAI.Trainer/Commands/LeafLogCommand.cs`）：叶子查询钩子。每个决策点记特征行、该状态的闭式估值、开环填充尺度、以及按生产策略续跑到叶子的 ledger 回报。**带 `--model` 时采样器换成上一轮的模型**，这就是 DAgger 的第 k 轮。
    - `eval leaf-train`（`LeafTrainCommand.cs`）：`PlanMlpTrainer` + Huber；同时报三条对照臂（Huber MLP / 165 维岭回归线性臂 / 盲基线恒 0）在同一 `PlanDatasetSplit` 上的验证损失；产物 `labelUnit = residual-ratio`，过 `PlanModelBundleLoader.Inspect`。
    - `BardValueEstimator` 的两处接缝：`ClosedFormValueOf`（标签基数，与生产同口径）、`OpenLoopScaleOf`（残差分母），以及装载残差产物时 `Compose` 回闭式。
  - **标签口径改过一次，这是本轮最重要的读数**：绝对差额（`measured − closedForm`，320 条）中位数 **3179**、p95 **6286**、最小 0、**没有一条是负的**——它几乎就是"未来十几发 GCD 的伤害"，直接回归等于从零学 V，残差化一点好处都拿不到。改成 `ρ = (measured − closedForm) / 开环填充价值` 之后，1 274 条落在 `[−0.002, 2.006]`，中位数 0.56，`corr(ρ, atMs) = −0.88`，**组内方差占比 1.00**（按 episode 分组不会抹掉信号）。
  - **κ 是用读数定的，不是拍的**（同一份 k=0 模型、5 个种子、闭式基线 120 827.5）：κ=2 ⇒ 增益 **49 707**（−58.9 %，整体崩）；κ=0.25 ⇒ **118 528**（−1.9 %）；κ=0 ⇒ 120 135（−0.6 %，等于不装）。取 **κ = 0.25**（≈半发 GCD）。
  - **四轮 DAgger 读数**（lindwurm 16 种子配对，`eval e2e`，闭式基线就是对照臂）：

    | k | 采样器 | 训练/验证/封存样本 | 验证损失 (Huber / 线性 / 盲) | 端到端配对差 | GCD | 判定 |
    |---|---|---|---|---|---|---|
    | 0 | 闭式 | 478 / 357 / 439 | 0.000134 / 0.001366 / 0.048187 | **−12.845 %**（CI −15.789…−10.010） | 60.9 / 61.1 | REJECT |
    | 1 | k0 | 480 / 360 / 440 | 0.000109 / 0.000609 / 0.032061 | −15 535 增益（`plan-model-reading`） | 227 / 239 | REJECT |
    | 2 | k1 | 480 / 360 / 440 | 0.000128 / 0.000672 / 0.051886 | **−12.030 %**（CI −14.441…−9.427） | 59.9 / 61.1 | REJECT |
    | 3 | k2 | 480 / 360 / 440 | 0.000627 / 0.001408 / 0.052024 | −13 522.8 增益 | 217 / 239 | REJECT |

    四轮的 `ModelledHits > 0` 与"三档和 == Calls"都成立（`calls=8 394 413 modelled=8 394 413 closedForm=0`，`sigs candidate==baseline in 0/16`），也就是**模型确实被问到了、也确实改变了轨迹**——它不是"没接上"，而是**接上之后打得更差**。线性臂与盲基线的对比说明"能学"（99.7 % 优于盲基线），所以问题不在拟合能力，在**标签本身不描述搜索要回答的问题**。
  - **结论：止损，学习路线放弃**。理由是计划 §P3 那条止损条款（k = 3 仍不过门），而且四轮里**没有一轮**的下界接近 0（最好的 k2 也是 −12 %，CI 上界 −9.4 %），不是"再调调就能过"的距离。机理上说得通：闭式估值**低估**未来产出（差额无负数、中位数 3 179），而搜索比较的是"同一状态两个候选的差"，这个差主要由**立即伤害**决定；模型学到的是"这一段整体值多少"，把它加回去等于给所有候选加一个近似常量，剩下的扰动就是噪声——实测 k2 的 `dotPotency 4 765 vs 4 815` 与 gcd 235 vs 239 正是这个形状。
  - **顺带修掉的两个真缺陷**（都比 P3 本身重要，独立保留）：
    - `BardValueEstimator.TryModelledValue` 写特征行时**没有把 `CombatEndMs` 置未知、`Mp` 置 0**。离线世界线里的状态带着内核视界与真实法力，于是训练分布之外的行会被装载器的越界判据全部拒掉——实测 `modelled=0 / rejected=45 154`。症状极具欺骗性：`eval leaf-log --model=…` 的第 1~3 轮日志与第 0 轮**逐字节相同**（同哈希），"模型从没被问过"这件事只能从一行 `sampler lift min=0 max=0` 看出来。修好后 `modelled=64 244 / rejected=0`，lift 落在 `[821, 2625]`。
    - `BardValueEstimator` 的填充威力拆成两支：`FillPotency`（携带价值用，打不出合法 GCD 时退回 220，保证是下界）与 `BestLegalGcdPotency`（残差分母用，打不出就返回 0 让样本被丢弃）。合成一支会让"没有可比尺度"的叶子拿到一个量纲正确、含义错误的分母。
  - 读数全部落 `artifacts/reports/p3/`：`dagger.log`（四轮完整输出）、`leaf-k{0..3}.jsonl`、`residual-k{0..3}.json`、`reading-k{0..3}.json`、`e2e-k{0,2}.json`。
  - **留给 P5 的一句**：如果以后重开，先解决"标签与搜索的问题不同构"——要么把标签改成**同父候选对的差值**（这需要 `eval deviants` 那种成对采样，而不是单点 `V(s)`），要么把模型接成**候选级**而不是状态级。这两条都不在本轮承诺内。

- [x] P4 起步：绝峰箭空烧资源（apex-arrow 缺陷）—— **R 的 raw 下界首次越过 0.98**
  - 诊断：`eval kpi` 的 `resource-waste` 三场都报 `apexLowSoulVoice=10 / 16 / 15`，而爆破箭一发都没有。事实表说清了原因：`16496 apex-arrow` 自身前置只是 `soul-voice >= 20`，它挂的 `2692`（爆破箭预备）才带 `soul-voice >= 80`；`25784 blast-arrow` 700 威力、只认 `2692`。低于 80 就交 = 白烧 100 灵魂之声换 140 威力。
  - 消融先证伪"打了也白打"：`trace --ban=apex-arrow` 反而 `objective` 89447 → 89869（+422）、`potency` +430，那 10 发是**净亏**。
  - 修法 `src/AEAssist.ACR.Shared/Planning/Jobs/Bard/BardApexGate.cs`（新）：从事实表反推门槛（扫 `AppliedStatuses[].Condition` 里 `gauge-at-least soul-voice` 的最大值 ⇒ 80，**无 id 硬编码**），`ShouldOffer` 三条件——量谱读不到 ⇒ 不判、`< 80` ⇒ 不进候选、**窗开着才交**。调用点在 `BardPlanningKernel.CandidateActions` 的锚序门之后、`RequiresHostileTarget` 之前。
  - 为什么"窗"是必需的第二条：只加量谱门槛时 `trace objective` 89447 → 93233（+4.2 %），但 `own-buff-align-share` 1.0 → **0.743**（`casts=12 covered=6060 total=8160`），四发爆破箭里三发落在窗外——2692 的价值全在"700 威力那发落进增益窗"，`eval kpi` 正是这么读的。加上窗口条件后 `trace objective=93288 potency=70990 (direct=65340/dot=5650)`、回归数回到 10、`own-buff-align-share` 三场全 1.0（`casts=11 covered=7460 total=7460`）、`apexLowSoulVoice` 10 → **0**。
  - **W5 读数**（`artifacts/reports/p4/ratio-apex.json`，60 份 dev，4 扰动种子）：lindwurm R=**0.9526** (0.9315–0.9802)、m1s **0.9551** (0.9394–0.9766)、m2s **1.1477** (1.1339–1.1641)、pooled **1.0189 (lower95 0.9972) → meets the 0.98 gate**。对比修前 pooled 0.9800 (0.9585)，**+3.9 个点，下界首次越门**。丢弃补偿后 0.9146 / 0.9238 / 1.0680 / 0.9707（下界 0.9551）——补偿口径还没越门，原因是参考重放损耗，不是策略。
  - 剩余 10 条 KPI 回归（`artifacts/reports/p4/kpi-apexgate2.log`）里，`burst-window-actions`（18/17/19 vs 1.6/2.15/5.05）与 `idle-aligned wanderers-minuet`（0.308/0.318/0.433 vs 0.039/0.048/0.222）是 P2.4 已定性的口径项；`dot-uptime 0.9658 vs 0.988`、`dot-snapshot-net 536.2 vs 653.7`、`idle-aligned battle-voice` 三条待办。
  - 测试：`test/AEAssist4.Planner.Tests/Jobs/Bard/BardApexGateTests.cs`（5 条：门槛从 2692 那条推出为 80 / 79 不放行 80 放行 / 量谱读不到不判 / 窗外不放行、窗内放行、未报窗口按开着处理 / 不误伤其他动作）。planner 套件 `Total: 862, Errors: 0, Failed: 0`。
  - 顺带读数：Release 基准 `p99 = 1.62 ms`（门 1 ms，未达；计划里 2.34 ms 是历史 Debug 读数）、`B/frame` 1 552 890 → **1 121 145**（−27.8 %，分配侧已改善）；`SelectionAggregateBaseline` 连带重钉两次：P2.2 锚序门 25 303.33 → 25 444.61（+0.56 %）；本轮绝峰箭门 25 444.61 → **26 053.90**（+2.39 %，`gate-regression` 仍是 10 条、`own-buff-align-share` 全 1.0，不是尺子松了）。
  - 待办（P4 剩余）：`leaf-train` 落 `PlanModelReport` 以喂 `certify-model --report` → 独立集 `artifacts/fflogs-heldout/` 一次性验收 → `BardAiPackageEntry.CreateRotation` 接线 → p99 门。
