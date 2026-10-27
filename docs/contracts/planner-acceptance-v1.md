> 回答什么问题 / 读者 / 不回答什么：回答规划器的**验收口径**——必过门的判据、数据拆分、数值门槛的冻结流程、以及当前读数与未测项；读者是跑门、看读数、决定能否接默认执行的人。不回答语义（见 [planner-v1.md](planner-v1.md)）、不回答阶段推进（见 [规划器重建计划](../plans/2026-10-26-model-based-combat-planner.md)）。

> 状态：**P0 冻结的是流程与案例，不是数值**。本文出现的每个数值门槛都带一行「冻结状态」；
> 未冻结的值一律写 `未冻结`，**不得**用测量结果倒填、也不得在 sealed test 跑过之后反向放宽。

# 冻结规则（不可协商）

1. **先冻结，后测量。** 任何门槛必须在 sealed test 上跑之前写进本文；改门槛必须留下"改前 / 改后 / 理由 /
   改动时是否已看过 sealed 结果"四栏记录。
2. **不依赖阈值的固定要求**（无论数值如何都必须为真）：硬违规为 0、标签口径正确、无策略旁路、
   三态结果不混淆、产物哈希不匹配必须拒载。
3. **不允许用退出码 0 代替通过**；未测、未覆盖、样本不足一律显式记为 `Untested`，不得算过。

# 一、必过门

| 门 | 核心要求 | 判据（可机械检查的部分） |
|---|---|---|
| 机制 | 关键动作/状态/时间边界有独立证据 | 共享内核一致性**不算**外部保真；每条机制证据带 `probe`/`owner`+`log` 之一，见 [mechanics.md](mechanics.md) |
| 约束 | 所有自动提交硬违规为 0 | 计划中途变化、在途动作、指定生效时刻三种情形各有用例，违规计数必须为 0 |
| 可行性 | 不可行 / 未知 / 预算不足严格区分 | 三态各有正例与反例；`Infeasible` 必须带证据；义务无解不得静默成功 |
| 小问题最优性 | 完整合法动作 oracle，含 GCD/oGCD/等待/目标 | 报平均、尾部、最坏 gap；oracle 与搜索吃同一个合法域定义 |
| 小问题 oracle 精确性 | oracle 的"最优"必须是**可证**的最优 | 触到任何自身上限时**不得**输出 gap 或"最优"；只报"未证明"，五项上限逐项可观测，见下文 §2.1 |
| 完整战斗质量 | 相对高预算教师比较 | 报教师覆盖与不确定性；不得称全局最优 |
| 实时性 | 真实 OnlinePlanner/ExecutionBridge 的读数 | p50/p95/p99、每决策分配、超预算率、截止前可用率 |
| 泛化 | sealed test 分层通过 | 按环境族 / 控制模式 / 义务类型分层报告，不得用 aggregate 掩盖失效层 |
| 跨职业 | 第二职业无新增策略排序/资格门 | 同一条流水线跑通，且新增代码里没有职业优先级 |

# 二、数据拆分

| 集合 | 用途 | 禁止 |
|---|---|---|
| train | 拟合与搜索自举 | — |
| validation | 模型 / 超参 / 搜索配置选择 | 不得进 sealed |
| sealed test | 冻结，只在门槛冻结后跑 | 不得参与任何候选接受与重复调参 |

- 按**整场、环境族、控制模式、seed** 分组拆分；相邻帧随机拆开不算泛化。
- 特别留出：未见的控制切换、机制组合、敌人阶段、目标数、初始状态。

## 2.1 oracle 精确性规则（P0 冻结，不依赖数值）

"oracle 说最优"与"搜索没找到更好的"必须是两件事。因此：

1. oracle 触到**任何**自身上限时，`Gap` 一律为不可用（`NaN`），并必须能看出"未证明最优"。
   **不得**把截断结果当最优发布。上限共五项，每项都要能看出来：
   节点预算、动作数、等待数、**计划长度**、**候选缓冲**。
2. `Infeasible` 只能来自**证明**：穷举在未触任何上限的前提下走完且确实无解。
   因自身上限而走不下去，只能是 `BudgetExhaustedWithoutFeasible`。
3. oracle 的合法域必须与求解器**同一份定义**（同一个 `CandidateActions`），
   否则 gap 度量的是"域不同"而不是"搜索差"。
4. oracle 的域覆盖必须被实际跑过：GCD、oGCD、等待、**多目标**、道具、药水各有至少一个手算最优的夹具。
   只在类型层断言"这些类存在"不算覆盖。
5. **计分公式必须被实际跑过**：至少一个夹具的 `TerminalValue` 非零，且最优分支只有在计入它之后
   才是最优（否则 `Score` 恒等于 `CumulativeReward`，三项目标公式从未被执行）。
6. **候选缓冲的归属要说清**：缓冲由调用方给，因此"缓冲是否够"不能让 oracle 去猜。
   内核必须能报告自己被截断（`CandidateActions` 的返回值或显式标志），oracle 把该标志并进上限判定；
   缓冲写满时按"可能被截断"处理（保守），因为"写满了"与"域正好这么大"不可区分。
7. **搜索必须包含"推进到下个事件"这条边**：只有候选动作的搜索在"整段窗口全禁"时
   （`ActionLock` 就是）会得到"没有候选 → 死路 → 全面无解"，从而**证明一个假不可行**。
   这条边不算动作、不带收益，但必须计入步数上限（**包括等待数上限**）、必须拒绝零推进（否则造出自环），
   并且**不得被物化成 `PlanAction` 写进方案步骤**——推进与动作必须是两个可区分的东西，
   否则"已证明最优"的方案里会含一条内核判非法的等待。
8. **返回的方案必须逐步复检**：至少一个测试把 `Steps` 的每一步按顺序喂回 `IsLegal`，
   全部为真才算通过。只断言"步骤非空 / 收益为正"不算——那正好放过一条非法步骤。
   这一条与"硬约束违规 = 0"是同一件事在规划器内部的自检。

**证据变体的可达性必须诚实记录。** 不可行证据是三选一的联合体，但"写着三选一"与"实际三选一"
是两件事。当前哪些变体有生产调用路径、哪些只在测试里构造，必须在契约或本文件里点名
（当前记录见 §六）。留着"三选一"的样子而实际只有一选，与把"未测"写成"通过"是同一类问题。

## 2.2 编码碰撞（P1 起生效，P0 只冻结要求）

两个**语义不同**的动作若能产生逐位相同的特征向量，价值模型就永远分不出它们，
策略会稳定地学错。硬项判据：

- 至少一组"同威力、不同后果"的动作对（例如同伤害但一个施加 DoT、一个给资源）不得被编码成同一输入；
- 至少一组"同动作、不同目标"不得被编码成同一输入；
- 碰撞测试**不许**用"训练后准确率还过得去"来替代——它检查的是编码，不是拟合。阈值冻结在该阶段的
  门槛表里。

# 三、数值门槛

每行必须填满四项才能从 `未冻结` 转为已冻结：**值 / 硬件与配置 / 案例集 / 冻结日期**。

| 门槛 | 值 | 硬件与配置 | 案例集 | 冻结状态 |
|---|---|---|---|---|
| 单决策预算（ms） | 待测 | 待定 | 见"五、案例" | `未冻结`（P5 实测后填） |
| 提交提前量（ms） | 待测 | 同上 | 同上 | `未冻结`（P5） |
| 超预算容忍率 | 待测 | — | 同上 | `未冻结`（P5） |
| 小问题平均 gap 上限 | 待测 | — | 小问题 oracle 夹具 | `未冻结`（P1 实测：无合法读数，见下） |
| 小问题尾部 / 最坏 gap 上限 | 待测 | — | 同上 | `未冻结`（P1 实测：无合法读数，见下） |
| 完整战斗教师差距 | 待测 | — | 完整战斗教师 | `未冻结`（P4） |
| 相对基线改善线 | 待测 | — | 现行诗人包基线 | `未冻结`（P4） |
| 机制生效误差 | 待测 | — | 机制边界用例 | `未冻结`（P1 实测：无误差读数，见下） |
| 风险包络 | 待测 | — | 义务用例 | `未冻结`（P2：判据已落地，值未冻结） |
| 教师最大墙钟 / 内存 | 待测 | — | 训练配置 | `未冻结`（P3） |

**P1 为什么要保持 `未冻结`（这是测量结论，不是"还没做"）**：

- **小问题 gap（平均 / 尾部 / 最坏）**：今天的合法读数只有一个规模，
  而那个规模上 gap **恒为 0，且这个 0 是定义必然**——oracle 与参照搜索吃**同一个**
  `IPlanningKernel.CandidateActions` 域（§2.1 第 3 条硬要求），在 ≤ 2400 ms 的诗人问题上
  贪心参照搜索恰好也拿到最优，于是 gap 为 0。用这个 0 冻结一条上限，等于把
  "两种搜索在这道题上没有分叉"记成"求解器已经最优"，**不构成质量证据**。
  而任务书点名的 6 个动作 / 30 s 规模**连 oracle 自己的 `PlanOracleLimits.Small` 都装不下**
  （节点预算在读到可行解之前用完，`OptimalityProven` 为假），所以那个规模上连 gap 都不可用。
  冻结还需要一个**有区分力**的夹具：参照搜索必须真的明显弱于 oracle（例如带 beam 宽度或
  搜索步数限制的近似求解器），且要在 Release 下跑一遍固定场次。今天没有这样的夹具，故不填。
- **机制生效误差**：这一栏要的是"机制核结算的时刻/伤害与独立观测之间的误差"，
  今天**没有任何夹具产出这个读数**——世界侧的同源转移测试（`BardWorldParityTests`）比的是
  "两边相等"，那是同源一致而不是外部误差；`probe` 类外部证据尚不存在（见 §六"实机"）。
  缺的夹具是一条**带外部观测源**的对照：同一段动作序列，机制核算出的逐事件生效时刻与
  伤害，对一份来自实机 probe 或已经过保真度门禁的世界回放逐项做差。
  有了它才谈得上"上限是多少毫秒 / 多少百分比"。

**已冻结的固定要求（不随测量变化）**：

- 硬约束违规 = 0；
- `ReturnToGo` 标签算术自洽（`ReturnToGo(s) − ReturnToGo(s') = r`，容差 = 浮点精度）；
- 自动路径无策略旁路（固定起手也走同一份约束复检）；
- 产物 schema/hash 不匹配 → 拒绝装载，退出码非 0；
- 三态结果互斥且穷尽，`BudgetExhaustedWithoutFeasible` 不得计为成功。

# 四、读数口径

- gap 的分母、收益接近零时的处理、绝对差与时间窗边界必须**在契约里写死**，不能每次换一种算法。
- 教师与学生的信息条件必须一致；教师预知未知未来的部分必须显式标注并从归因里扣除。
- 所有墙钟读数在 `-c Release` 下取；Debug 与 Release 差距可达数倍（现行读数：诗人 `eval --suite=selection`
  Debug 约 12.1 s / Release 约 3.6 s），跨配置比较一律无效。
- 唯一不可逐位复现的字段是 `wallClockMs`，其它产物必须同输入两跑逐字节相同。

# 五、案例集

P0 冻结的是**案例的形状**，具体场次随阶段补充：

| 案例 | 用途 | 当前状态 |
|---|---|---|
| 小问题 oracle（≤ 6 个动作、≤ 30 秒、穷举或 DP） | 最优性门 | P0 建夹具，P1 接机制。**实测：诗人机制接上之后，30 s 这一端超出 `PlanOracleLimits.Small` 的节点预算**，能自证最优的规模今天只到约 2.4 s；可用的夹具见 `PlanOracleBardTests` |
| 执行反馈夹具（提交/生效/确认/拒绝/超时五种边） | 三态与执行桥 | P0 建夹具 |
| 完整战斗（多周期、机制密集、多目标） | 教师差距 | 复用 `test/AEAssist4.Simulation` 的 boss 轴（`Schedules/`） |
| 控制与义务组合（禁用、定时解禁、爆发持有、义务新增/取消） | 约束门 | **P2 部分建成，逐项如下**：<br>**禁用** — 有（`BardControl` → `BardConstraintSource` → 候选门 → 真实提交路径，`BardConstraintWiringTests`）；<br>**义务新增** — 有（三种求值器 + 义务表 + `ObligationDeadline` 事件与等待候选）；<br>**定时解禁** — **只有一半**："解禁时刻未知 ⇒ 报风险不猜"已做（`UnknownReleaseBlocksDomain`）；"**已知**的定时解禁进入未来规划"**未做**；<br>**爆发持有** — **未做**；<br>**义务取消** — **未做**（`TryAddObligation` 只管新增，没有 Remove） |
| 死亡 / 复活 / 目标消失 / 目标重生 | 状态估计 | 复用现有死亡场景 |

# 六、当前读数与未测项

| 项 | 状态 |
|---|---|
| 内核 | **P1 通过（第九轮评审 PASS）**，仍未完整：诗人机制核 `BardPlanningKernel`（`src/AEAssist.ACR.Shared/Planning/Jobs/Bard/`）覆盖 GCD / oGCD / 等待 / 推进边，自报 `ModelHash` 与 `Constraints`；状态施加、歌计时、复唱组容量、诗心 4/5 节拍四项已于修复轮接线（见下四行）。**未完成项**：必中/连击的真实剩余（诗人没有连击，字段留着但内核不写）、checkpoint 定义、第二职业（P6）。在那些项落地前不得描述成"机制核已完成" |
| 状态施加（P1，已接线） | `BardMechanics.TryApplyStatus` 是唯一写入口：`AppliedStatuses` 按 `side` 落到 `SelfStatuses` 或 `Enemies[].Statuses`，DoT 走 `RefreshDotUntil`（到期与锁定快照同刻写），非 DoT 走 `RefreshUntil`；`ConsumedStatuses` 走 `ConsumeSelfStatus`。判据三件（proc 节拍 / 声明条件 / `RefreshOnly`）与世界的 `ShouldApplyStatus` 逐条对齐。门禁：`BardWorldParityTests` 三个场景逐字段对账 + `BardCapacityGateTests.TheProcRhythmFollowsTheUseCounter`。**未建模**：`AppliedStatuses` 的 `Condition` 只支持 `gauge-at-least`/`gauge-equals`/`gauge-not-equals`（诗人今天只用这三种） |
| 歌计时（P1，已接线） | `BardMechanics.AdvanceTo` 按**量谱到期时刻切段**推进：每段结算复唱恢复 → 诗心判定 → 加护/遗志/歌的计时递减 → 歌到期（`ExpireSong`：军神自然到期存 Ethos、**不发 Muse**）→ 状态到期清格。门禁：`BardWorldParityTests.TransitionMatchesTheSimulatedWorldOnASingleTarget`（45 s 到期那一刻逐字段相等）+ `TheProcGridActuallyGrantsResourcesInsideTheKernel` |
| 动作速度落点（P1，已修） | 复唱组是动作速度的**唯一事实来源**，`GcdDurationMs`/`GcdRemainingMs` 从它派生。修复前速度只写进读数、被复唱组门禁原样盖掉（读数 2 100、实际间隔 2 500，整场 GCD 少 16%），且基准读的是上一发的输出（二次缩放：2 500 × 0.84² = 1 764）。门禁：`ActionSpeedLandsOnTheRecastGroupNotJustTheGcdReadout` + `TheRecastGroupFollowsSpeedBothWays` + 世界对账里比 `GcdDurationMs`/`GcdRemainingMs`/组 57 的 `PerChargeMs` || 复唱组容量（P1，已修） | `PlanCapacity.RecastGroups = 24`（事实表 22 个组键 + 2 格余量），`CreateStart` 撞上限即**抛**而不是 `break`。门禁：`BardCapacityGateTests.EveryRecastGroupInTheFactTableIsRepresentable`（从事实表数键、逐键查槽位、并核对单次时长与满层数）。旧值 12 曾静默丢掉 10 个组键，其中包含 1 秒复唱的完美音调 |
| 不可行证据变体可达性 | **P2 后逐变体实情**，逐变体清单如下（`PlanInfeasibilityKind` 共 8 个成员）：<br>**① `DomainExhaustive`** — 有（穷举走完无解，`PlanOracle` 的 `BuildExhaustiveEvidence`）。<br>**② `UnknownReleaseBlocksDomain`** — 有（结束未知的硬约束与搜索窗口相交 ⇒ `UnknownForbidsDecision`）。<br>**③ `ConstraintConflict`** — 有（P2-WP4）：`PlanOracle.TryBuildConflictEvidence` 在**搜索之前**调 `PlanConstraintSet.DetectConflicts`，需要内核自报的 `IPlanningKernel.ActionKinds` 才能判出"类别禁令 vs 动作义务"的重叠。证据双方点名。<br>**④ 单方类** — **两格有**（`PlanInfeasibilityReasoning`，先于搜索）：`SurvivalImpossible`（已死 / 风险预算最好情况也死）、`WindowTooShort`（终点已过）。**`TargetUnavailable` 已删除**（`bc02d6b`）：判据"有敌人但此刻都不可攻击"与结论之间没有蕴含关系——转阶段/读条/瞬移/无敌帧/掉帧都会让它成立，而域里有一批动作不需要敌对目标（实测：同一份 10 步方案在那种状态下逐步重放全部合法）。假不可行会触发已声明的仲裁政策。<br>**⑤ `ObligationUnreachable`** — 有（`PlanObligationEvaluator.CollectMissedEvidence`，WP2）。<br>**⑥ `ResourceUnreachable`** — **没有，且刻意不做**：判它需要"这个动作要多少资源、视界内能不能凑齐"，而内核不知道资源恢复速率；猜一个速率会把"暂时打不了"报成"永远打不了"。<br>**截断**：冲突检测撞容量时 `PlanOracleStatistics.ConstraintConflictTruncated` 为真并进 `CapReached`，于是"最优已证明"与"没有更多冲突"两句话同时失去依据 |
| 诗心 4/5 节拍相位（原缺口，已补） | `PlanGaugeField.GlobalProcTicks`（13 号字段）承载**全局**判定序号，`序号 % 5 < 4` 给诗心；序号跨歌累计、不随换歌归零（与世界的 `BardGaugeModel._procTicks` 同口径）。"这首歌判了几次"是**派生量**（`SongDurationMs − SongRemainingMs` 除以判定间隔），不另存字段。门禁：`BardMissingFieldTests.ProcPhaseHasACellButTheSongLocalCountDoesNot` + `BardWorldParityTests.BothSidesJudgeTheProcGridFourteenTimesPerSong`（两边都是 14 次） |
| 动作提交计数（proc 节拍的"第几次"） | `PlannerState.ActionUseCounts` 按动作 id 记**成功提交次数**（容量 `PlanCapacity.ActionUseCounters = 16`，撞满即抛）。鹰眼（每 3 次）/重射（每 5 次）这类节拍按它判。门禁：`BardCapacityGateTests.EveryProcGatedActionIsRepresentable` + `TheProcRhythmFollowsTheUseCounter` |
| 小问题 oracle gap | **1800 ms 上 gap = 160，且两侧读数都可手算**（oracle `纷乱箭 → 共鸣箭 → 推进 → 侧风诱导箭 = 1040`；贪心 `侧风诱导箭 → 帝国箭 → 爆发射击 = 880`）。600 / 1200 ms 上 gap 仍为 0（那两道题没有区分力，不当质量证据）；`6 动作 / 30 s` 规模超出 `PlanOracleLimits.Small`，`OptimalityProven` 为假、gap 不可用。**2400 / 3000 ms 已移出可证最优范围**：状态接线后同一视界的分支数翻倍，实测 2400 ms 即撞穿 400 万节点预算 |
| **假最优缺陷（P1 实测，已修）** | `PlanOracle` 曾在诗人 1800 ms 与 3000 ms 题上自称 `OptimalityProven` 却报出低于真实最优的值（820 对 880、1000 对 1060）。根因：`OracleSearch` 的候选缓冲是整个搜索共用的一份字段，递归进入子节点时父层未走完的候选被覆写，分支被静默跳过且**不记在任何计数器上**——于是 `CapReached` 仍为 false、最优性照样"被证明"。这是"上限/截断的可观测性"那一族缺陷里最危险的一种：错误本身没有计数器可见。修法是把候选池按**递归层号**分区（子层从父层区域之后开始写）。回归测试 `OracleOptimumSurvivesIndependentBruteForce` 覆盖 600 / 1200 / 1800 ms **三道题**（2400 / 3000 见上一行），另加 `ParentCandidatesSurviveChildExpansion` 专门钉住"父层候选不被子层破坏" |
| 在线 p99 | 未测 |
| 第二职业接入 | 未测（P6，机工士） |
| 实机 | **未测**：本机无窗口/OpenGL 上下文，`--ai-run` 无法完成；实机门不得标通过 |

# 七、改门槛记录

| 日期 | 门槛 | 改前 | 改后 | 理由 | 是否已看过 sealed 结果 |
|---|---|---|---|---|---|
| 2026-10-26 | （无） | — | — | P0 冻结流程与案例，数值未冻结 | 否 |
| 2026-10-27 | 小问题平均 gap 上限 / 小问题尾部·最坏 gap 上限 | `未冻结`（P1 有 oracle 后填） | `未冻结`（P1 实测：无合法读数） | 值**未变**，只把"为什么还不能填"写进文档：≤ 2400 ms 上 gap 恒为 0 且是定义必然（两侧同域），30 s / 6 动作规模超 oracle 能力边界。缺一个参照搜索明显更弱、在 Release 下跑固定场次的有区分力夹具 | 否 |
| 2026-10-27 | 机制生效误差 | `未冻结`（P1） | `未冻结`（P1 实测：无误差读数） | 值**未变**。今天没有任何夹具产出"机制结算 vs 外部观测"的误差读数（同源转移测试比的是相等，不是误差）。缺一条带外部观测源的对照夹具 | 否 |
| 2026-10-27 | （无门槛变动） | — | — | 修掉 oracle 假最优（候选池按递归层分区）；这是**正确性**修复，不动任何门槛数值，也不放宽任何判据。修复后小问题 gap 仍恒为 0，故 §三 两行继续 `未冻结` | 否 |
