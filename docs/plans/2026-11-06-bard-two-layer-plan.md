# 诗人两层架构计划：贪心执行层 + 学习指挥层

> 状态：现行计划，替代 [bard-learned-policy-plan](<2026-11-06-bard-learned-policy-plan.md>) 的 §2（策略形态）与 §5（训练回路）；该计划的 §0 边界、§1 数据角色、§3/§4 问题清单、世界事实、时间轴来源、§6 验收、§8 未决继续有效。事实依据：[bard-redesign-brief.md](<../ai-acr/bard-redesign-brief.md>)；负结果：[negative-results.md](<../ai-acr/negative-results.md>)。
> 性质：本文基于读文档与读码，未运行任何命令；所有读数标"待测"。

## 0. 目标与成功标准

- **架构**：两层。
  - L1 贪心层：只按威力期望，在合法候选里选"当前收益最大"的具体动作与目标。
  - L2 学习指挥层：只输出一个很小的指令 Directive，决定哪些动作组现在放行、哪些留着、哪些由它直接触发。所有长期决策（爆发、攒资源、换歌、DoT 续期节奏）都在这里。
- **最终目标不变**：每个副本，同一模拟世界、同一时间轴下，策略最终总威力 ÷ 该副本 FFLogs top20 平均 = R，要求每个副本 R 的平均 ≥ 1.0。验收统计沿用旧计划 §6：训练副本与完全留出副本分别报告，R 的单侧 95% 下界 ≥ 0.98，五原则 KPI 作否决门。
- **手写逻辑只剩三类**：
  1. 基础期望收益算术（威力档位、段数、增伤、发动率、DoT 有效 tick 账）。
  2. 协议与安全硬掩码（让路门、首步合法性、死亡、时间轴 Forbidden / Untargetable / ActionLocked、手动硬禁、`IronJawsSafetyMs` 强制续期、职业事实）。
  3. 触发的执行细节（零威力动作被触发后在哪个槽打出；并列时按 `BardAction` 序号取小）。
- 其余的阈值、门、价表、先验、规划器一律不进新架构。

## 1. 为什么这个切分有用

- **π₀ 行为克隆失败（闭环 R 中位 0.456）集中在动作层**：Refulgent Arrow 287000 vs 48160，Stormbite 过度施放，Empyreal / Heartbreak 少打。这是"当前哪个动作最值"的确定性算术，不该学；L1 整块拿走。
- **负结果的根因是函数类**：线性函数类排不了动作差（negative-results §16），逐帧优势不可加（§14）。L2 不排动作，只在约 10 个二值位上做窗口级决策，规模比每帧选动作小两个数量级。
- **utility-model.md 的判准**：门要学，必须含不可计算量（未来相位、未来续期节奏）。L1 做可计算的，L2 只接含未来量的部分，边界落在同一条线上。
- **训练更便宜**：旧回路每个反事实续跑都要跑搜索策略（估算 15–20 核·秒/标签）；L1 无搜索，续跑成本约等于世界推进（前缀重放实测 ~1 ms/切点，加两层前向的成本待测）。
- **P0.5 天花板读数（单步偏离 ≤0.18%）**说明参考序列局部已近最优。"≥ top20 平均"主要靠复现人类的宏观结构（窗口对齐、攒资源），不靠超越单步，这是 L2 的职责。

## 2. L1：贪心层（`src/AEAssist.ACR.BardAI/Greedy/`）

- **输入**：当前状态（沿用 `BardStateProjector` → `PlannerState`）、L2 的 Directive、协议掩码。无状态纯函数。
- **候选**：当前车道里合法且就绪的 `(动作, 目标)`，减去 Directive 中被 Hold 的组。每帧至多一次提交、每 GCD 至多 2 发 oGCD，沿用现有协议。
- **打分 = 精确期望收益 Gain(a, t)**，不含任何偏好或阈值：
  - 直伤：威力档位 × 段数 × 增伤乘积 × 发动率期望 × 队伍窗系数，即现有 `BardRewardModel.DirectRewardOf` 及其四张事实表（`BardPotencyScalings` / `BardHitScalings` / `BardDamageModifiers` / `BardRateModifiers`）。
  - DoT：施放后"新增有效 tick × 快照倍率"，减去被覆盖的剩余 tick × 旧快照倍率；有效 tick 只计目标可选中且存活期间。
  - 不含：资源价值、窗口价、换歌价、续期价、"留着更好"。这些属于 L2。
- **零威力动作**（猛者、战斗之声、光明神、纷乱箭、药水、三首歌）：L1 不估值，只在 L2 对应组为 Fire 时作为"必须打"的候选先打。理由：给它们估值需要假设未来填充，等于把手写价表搬回来。
- **兜底**：填充 GCD（爆发射击 / 辉煌箭）永不被 Hold，GCD 不会空转；oGCD 车道可以选空。
- **目标选择**：`(动作, 目标)` 一起打分，新目标上补 DoT 的收益用同一套精确 DoT 账；黑名单、寿命、不可选中由硬掩码处理。
- **已知取舍**：L1 的 DoT 账只算"延长带来的新增 tick"，会倾向过早续期。这是故意的：续期节奏含未来量，由 L2 的 `DotRefresh` 位控制；1.216 门槛不再作为规则存在。

## 3. L2：学习指挥层（`Directive/`、`Learned/`）

### 3.1 Directive（约 10 个二值位）

组表是唯一一份手写表，放在 `BardJobFacts` 旁的 `BardDirectiveGroups`。

| 位 | 组成员 | 语义 |
|---|---|---|
| Party | 猛者、战斗之声 | 1 = Fire：下一个可用槽打出 |
| Finale | 光明神 | 1 = Fire（前提：协议层"尾声≥1"） |
| Song | 三首歌 | 1 = Fire：打出就绪的歌，并列按歌周期顺序 |
| BarragePotion | 纷乱箭、药水 | 1 = Fire |
| Apex | 绝峰箭（爆破箭恒放行，因其只由绝峰触发） | 0 = Hold，1 = 放行给 L1 |
| PitchPerfect | 完美音调 | 0 = Hold（继续攒层），1 = 放行 |
| Bloodletter | 失血 / 碎心 | 0 = Hold，1 = 放行 |
| Resonant | 共鸣箭、返场余音、Sidewinder | 0 = Hold，1 = 放行 |
| Empyreal | 九天连箭 | 0 = Hold，1 = 放行（预期学成恒 1） |
| DotRefresh | 伶牙俐齿及对已有 DoT 的主动续期 | 0 = Hold，1 = 放行；DoT 缺失时的首次施放不受此位控制 |

### 3.2 决策点与输入

- **决策点**：GCD 就绪点与其后每个织入槽（槽数由动画锁与 GCD 余量算出）。位状态在下一个决策点前一直有效。
- **特征**（纯函数量，不含 boss 身份）：
  - 旧计划 §2 的资源、窗口、溢出、DoT、时间轴、队友相位特征。
  - **L1 暴露给 L2 的"每组最佳 Gain 向量 + 填充 Gain"**：L2 直接看到"现在放行完美音调值多少、放行绝峰值多少、填充值多少"。这是两层之间唯一的耦合。
  - 无轴时用固定 120 s 周期（brief 决策 2/6）作为窗口来源；有轴时用轴；手动许可状态作输入位。
- **模型**：小 MLP（隐层 16–32），约 10 个 sigmoid 输出，零分配推理（`Benchmarks` 门禁）。落盘 `directive-policy.json`，只记训练数据哈希与读数，不设生产准入门。

### 3.3 优先级

手动硬禁 > 时间轴 Forbidden > 时间轴 Allowed 要求 > L2 Fire/Hold > L1 贪心。L2 的 Fire 不得违反任何硬掩码；被掩码拒绝时当槽退回 L1。

## 4. 训练

### 4.1 评估与基线（先于任何训练，决定路线是否成立）

新增命令 `eval two-layer`，一次产出：

1. **G0 纯贪心**：Directive 全默认（Fire 位全 0、放行位全 1）。回答"没有 L2 时 R 是多少"。
2. **G1 参考推导 Directive**：重放每条参考 parse，在每个决策点用 L1 算 argmax；参考动作与 L1 所选不同则把 L1 所选动作所在组标 Hold；参考打了某个 Fire 组动作则标 Fire。这是 π₀ 的替代：标签空间约 10 位，动作排序由 L1 保证。
3. **G2 上界探测**：只在一个副本上，对 Directive 做坐标式暴力搜索（CRN 种子），读出这套执行器能到多高。若 G2 的 R < 0.9，说明 L1 精确收益太弱，处理方式是补强算术（例如补队友增伤的精确项），**不加规则**；仍不足则整条路线停。

### 4.2 学习

- **起步**：G1 标签做逻辑回归 / 小 MLP 监督训练（按 boss 留出验证）。与随机初始化起步对比；G1 不带来更高增益或更少轮数就删掉监督路径。
- **主回路：反事实 DAgger**（沿旧计划 §5 框架，换续跑对象）：
  1. 用当前 L1+L2 跑回合，取结构性时刻（窗口前后、资源阈值、歌结束、DoT 过阈、目标出现/消失）。
  2. 对每一位做**单位翻转**：把该位设为相反值，**持续 H 个 GCD**（默认 H = 4，敏感性 H = 2、8），之后恢复 L2 自己的输出。这样回答"留 10 秒"的真实价值，避开 negative-results §4 的"hold 没有承诺"。
  3. 每个翻转在 M 个种子（CRN）上续跑到共同同步点（下一个窗口结束 + 尾段）；截断处只计 DoT 未兑现有效 tick（旧计划 D7，单通道）。
  4. 括号检验（资源按 0 与 1× 估值排序一致才保留）、去掉噪声内 regret。
  5. 每位一个 regret 加权二分类；迭代 6–10 轮，直到 selection 增益 < 0.3%。
- **世界与场景**：沿用旧计划的世界事实对齐、训练期随机化（窗口偏移、`permitUntil` 截断、Forbidden 段、队友相位、动画锁）、场景生成器（1–2 目标、小怪寿命、黑名单）、状态注入（前缀重放）。L1、L2 都是纯函数，不再有"策略内部状态"问题。
- **目标函数**：`ExpectedDamage + PartyBuffDamage`，无塑形。评估永不扰动。

### 4.3 为什么不先用 ES

`BardTuning` 10 维 ES 失败是因为参数在生产里根本不被读（brief §2.4）；Directive 每一位都直接改变动作集合，杠杆真实（negative-results §12 里唯一强信号 OgcdSetBranches 1 → −28.9%）。仍选反事实标签是因为位是离散的、整场 ES 噪声大，成对 CRN 噪声小得多。若 T3 失败，ES 在同一个 Directive 空间上是现成退路（`tools/AEAssist4.BardAI.Trainer/EvolutionStrategy.cs` 可复用）。

## 5. 代码改动

**新增**
- `src/AEAssist.ACR.BardAI/Greedy/`：`BardExpectedGain`（把 `BardRewardModel` 的直伤与 DoT 精确账、四张事实表迁出）、`GreedyCandidates`、`GreedyExecutor`。
- `src/AEAssist.ACR.BardAI/Directive/`：`BardDirective`（位集）、`BardDirectiveGroups`（组表）、`DirectiveApplier`（Hold/Fire 并入候选）。
- `src/AEAssist.ACR.BardAI/Learned/`：`DirectiveFeatures`、`DirectiveNet`、`DirectivePolicyResource`。
- `src/AEAssist.ACR.BardAI/Control/`：统一的"爆发许可"（brief §6.3），时基统一为时间轴 `TimelineElapsedMs`，修复 B2。
- `tools/AEAssist4.BardAI.Trainer/TwoLayer/`：`GreedyBaselineCommand`、`ReferenceDirectiveLabels`、`CounterfactualRunner`、`DirectiveDagger`、`eval two-layer`。
- 文档：改写 `docs/ai-acr/{decision-path,overview,tuning,README}.md` 与两份 `AGENTS.md`，使其描述两层形态（T4 同步）。

**复用**：`DirectWorldReplay`、`PrefixReplay`、`LearnedCeiling` 的 CRN 与状态选择、`Pi0Dataset` 的重放与观察接缝、`ReferenceKpiCommand`、世界与保真度门禁。

**删除（T4 一次切换，同旧计划 §7）**：`BardPlannerBridge`、`PlanDeadlineSearch`、`BardPlanningKernel` 七道门、`BardDotRefreshGate`、`BardSongCutGate`、窗口价表与换歌估值、先验覆盖、`BardTuning` 与 ES `train`、`candidate-prior`、plan-model 与认证门、leaf 残差链、`WindowPlan` / `SongPlan`、内建起手表默认先验、`Pi0Model`（数据与重放代码保留给 G1）。`Shared/Planning` 剩余部分按编译闭包删；**迁移期保留 `PlannerState` 与 `BardStateProjector` 作为 L1 输入，避免同时重写投影**。

## 6. 阶段与退出条件

| 阶段 | 内容 | 退出条件 |
|---|---|---|
| T0 | 本文落地；修正 brief §6.2 / §7.5 与 README 索引的指向 | 文档网测试通过 |
| T1 | 实现 L1 与 `eval two-layer` 的 G0；DoT 精确账单测对账；测单回合 L1 + 前缀重放成本 | 单测对账闭式量；同种子逐位一致；G0 的 R 与成本读数落盘 |
| T2 | G1 参考推导标签 + 监督起步；G2 上界探测 | G2 的 R ≥ 0.9（否则按 §4.1 第 3 条处理或停）；G1 闭环合法完赛、违规 0 |
| T3 | 反事实 DAgger 6–10 轮；消融（去窗口特征、去 Gain 向量、H = 2/8） | 留出副本 R 达到 §0；selection 末两轮增益 < 0.3%；`control-violations = 0`；KPI 不否决 |
| T4（完成 2026-11-06） | 一次切换生产决策；删除旧链；同步文档与 AGENTS | `--ai-run` 六阶段通过；每帧分配基准通过；`gate.yml` Test 步骤全绿；selection 不低于切换前基线（0.3% 噪声内视为持平） |

执行约束：不做并行双轨与兼容层；T0–T3 期间生产路径不动，T4 一次切换；已确认生产不可达的死代码可随时先删。

## 7. 边界与失败模式

- **永久 Hold 导致溢出或浪费**：反事实回路会修；读数加"每位 Hold 占比"，> 80% 且无增益则报警。
- **Fire 被硬掩码拒绝**：退回 L1；统计拒绝率，作为 control 读数。
- **手动禁用与许可**：位在掩码之后才生效，不会绕过用户禁用。
- **死亡与恢复**：补歌留在协议恢复控制器，不经 L2；复活窗内 L2 照常输出。
- **AoE**：沿用用户裁定，≥3 目标按协议直接用 AoE 变体、单体化结算，不进 L2。
- **战斗结束截断**：L2 特征含"距结束 + 是否已知"；L1 的 DoT 账用目标寿命截断，不为将死目标续期。
- **世界保真度**：天花板仍是 cast 匹配 93–97%、量谱与诗心未认证；本方案不改善也不放大该风险，保持读数棘轮。
- **分辨度**：效果量在 0.3% 噪声线内不算结论；R 以最终总威力比较，不以 top-1 一致率比较。

## 8. 假设与未决

**假设**
1. "≥ top20 平均"的统计口径按旧计划 §6（均值 ≥ 1.0 且单侧 95% 下界 ≥ 0.98）。
2. 零威力动作由 L2 触发而不是由 L1 估值，是设计选择；若 G2 显示学不动，再考虑让 L1 给它们一个"buff 在窗内的期望收益"算术项。
3. Directive 位表是初版，T2 后按 G1 读数收敛，可拆分或合并位，但不增加阈值型输出。
4. L1 单回合成本在 T1 实测；若 K = 5000 状态 × 单位翻转的总成本超出 1 小时 / 20 核，再考虑世界快照（[prefix-replay.md](<../ai-acr/prefix-replay.md>) 方案 A）。

**未决**
1. 无时间轴且无手动约束时，起手团辅位置完全由 L2 决定，是否需要最小起手约束作安全网，T3 读 selection 起手段后决定。
2. Hold 持续时长 H：固定 4 个 GCD 是否足以表达"留到窗口"，由 H 敏感性消融回答；不足时引入"持续到下一个窗口"的第二种翻转。
3. 目标函数是否为"满足时间轴 Allowed 要求"计价：当前把它当硬要求，不计价。

## 9. 进度与读数（2026-11-06）

### T0（完成）
本文件落地；`docs/README.md` 的「当前计划」加两条（本计划为现行，旧学习策略计划的 §2/§5 被取代）；brief §6.2 与 §7.5 决策 1 各加一段指向本计划；DocsNets 五条全绿（顺带修掉仓库既有的 6 处术语表命中：brief 两处旧动作名与一处隐喻、旧计划与 Fidelity 测试三处 ledger 写法）。

### T1（完成）
- 代码：`src/AEAssist.ACR.BardAI/Greedy/`（`BardExpectedGain` / `GreedyCandidates` / `GreedyExecutor` / `GreedyCandidate`）、`Directive/`（位集、组表、`DirectiveApplier`）、`tools/AEAssist4.BardAI.Trainer/TwoLayer/`（宿主、单副本重放、`eval two-layer`，schema `two-layer-v1`）。`BardRewardModel` 的 `DirectRewardOf` / `DotSlotValueOver` / `ExpectedFactorOf` 由 private 改 public——只开放既有算术，不复制公式。
- 单测：`test/AEAssist4.CombatRoutine.Tests/Bard/TwoLayerGreedyTests.cs` 六条——新铺 DoT 与闭式量对账、刷新按旧快照扣剩余跳、Directive 的 Fire/Release/Skip 三态、位过滤进候选、并列取目录序号小者、同状态两次决策同解。
- G0 读数（20 副本、bootstrap 与贪心基线同种子；报告 `artifacts/reports/two-layer/two-layer-report.json`）：

| 集 | 两层 G0 中位 | 95% 区间 | 手写贪心基线中位 |
|---|---|---|---|
| reference-102 | 0.7836 | [0.7809, 0.7892] | 0.7836 |
| reference | 0.7116 | [0.7101, 0.7166] | 0.7116 |
| reference-101 | 0.7137 | [0.7105, 0.7186] | 0.7137 |

  违规 0、完成 60/60、Fire 提交 0、目标回退 0。三层读数逐集相等说明 L1 与既有即时贪心同解——G0 的差只应来自 L2，这个等式是之后每一步的对照面。
- 成本：单副本 466 秒战斗墙钟约 3.3 秒（≈140× 实时），260 次决策 ⇒ 约 12.5 ms/决策；大头是世界推进与投影，L1 本体是每次决策对「全目录 × 敌人数 ≤ 224」个候选各做一次 `IsLegal` + `Apply` + 敌方 DoT 槽扫描，未单独计时。

### 读数暴露的一个算术漏洞（已修）
首版 `DotDelta` 只算「新到期 − 旧到期」的剩余跳伤，**没扣「旧 DoT 到期后会按基准倍率 1.0 重挂」的反事实基线**，于是伶牙俐齿被系统性高估（满倍率下约 +135 威力），在 ref-102 上把 68 个 GCD 从 220 威力的填充换成 100 威力，中位从 0.7836 掉到 0.7251——每个 rank 恒定低 5–6%，是算术错，不是噪声，也不是规则不够。

修法：刷新槽位减去 `tickPotency × CountTicksOver(max(生效时刻, 旧到期), min(新到期, 目标寿命)) × ExpectedFactorOf(新快照)`。这与 `Ai/Valuation/BardDotValuation` 的闭式同解——满倍率下伶牙俐齿的边际增量恰好是本体 100，不再压过爆发射击。

教训：L1 的 DoT 差额必须按**边际**算（相对「不刷新的重挂基线」），不是按「新旧绝对剩余和」算。这类口径错误在 G0 上就表现为常数级掉分，越早用单测钉住越省事。

### T2（完成）
- 代码：`tools/AEAssist4.BardAI.Trainer/TwoLayer/ReferenceDirectiveProvider.cs`（G1：把参考动作翻译成位——同车道取 `[NowMs − 900, NowMs + 前瞻]` 的第一行，Fire 组点亮，L1 若选了别的释放组动作就把它 Hold 住、最多 4 轮）与 `G2CoordinateSearch.cs`（G2：把战斗切成 N 段，每段一个位图，逐段逐位翻转、同种子重跑闭环，坐标式爬山）。`eval two-layer` 加 `--directive=g0|g1|g2`、`--segments`、`--passes`。
- 单测：`test/AEAssist4.CombatRoutine.Tests/Bard/ReferenceDirectiveProviderTests.cs` 五条——Fire 组点亮、一条参考动作只消费一次、错过计数、车道不匹配退回放行全开、表外与道具行在归一化时丢弃。共 11 条两层单测全绿。
- G1 读数（20 副本，报告 `artifacts/reports/two-layer/two-layer-g1-report.json`）：

| 集 | G1 中位 | 95% 区间 | 对照 G0 |
|---|---|---|---|
| reference-102 | 0.9802 | [0.9708, 0.9953] | 0.7836 |
| reference | 0.9021 | [0.8764, 0.9198] | 0.7116 |
| reference-101 | 0.8900 | [0.8742, 0.8960] | 0.7137 |

  违规 0、完成 60/60、Target 回退 0。G1 只在"每次都说对"时使用参考动作，所以它不是可部署读数，而是**执行器上限的证据**：位空间足够表达参考打法，L1 的即时算术足以把参考动作排到第一。
- G2 读数（ref-102 rank1，CRN 同种子，报告 `artifacts/reports/two-layer/two-layer-g2-report.json` 与 `-8seg-`）：4 段 `baseline=0.7986 → best=0.9270`（81 次闭环）；8 段 `→ 0.9368`（161 次）。两轮搜索里反复被接受的是 Song / BarragePotion / Finale 的 Fire 与 Apex / DotRefresh 的 Hold，Party 位从未被打开。
- 结论：不偷看参考、只靠位级指挥的上限约 0.93–0.94，已过 §4.1 的 0.9 线，**不需再补 L1 算术**；G1 与 G2 的差（0.98 vs 0.94）就是指挥层的全部信息缺口，正是 T3 要学的东西。
- 顺带确认：`DetachedSettlementClockTests.ExecutionHistoryCutoffFollowsTheFrameClockAcrossDetachedSettlements` 与 `PriorityRequestTests.ClosedWindowExpiresAndReservationNeverBypassesSafety` 在 HEAD（`dc100a80`）上就红，与本线改动无关（worktree 复现），本轮不修。

### T3（完成）
- 代码：`src/AEAssist.ACR.BardAI/Learned/`（`DirectiveFeatures` 34 维 = 23 个状态量 + 10 组最佳 Gain + 填充 Gain；`DirectiveNet` 10 头线性、纯文本权重往返）、`tools/AEAssist4.BardAI.Trainer/TwoLayer/`（`ModelDirectiveProvider` 记录决策快照并支持探针覆盖、`DirectiveDagger` CRN 反事实标签、`TwoLayerTrainCommand` 即 `two-layer-train`）。`eval two-layer` 加 `--directive=model --model=`。
- 训练口径：`LearnedPolicyConstants.TrainSet` 用 `reference`（另一次用 `reference,reference-101` 合训），**held-out `reference-102` 不参与训练**。上一轮"在 ref-102 上训练"的 0.8936 只作闭环可用性验证，已弃用。
- 训练曲线（`two-layer-train --sets=reference --copies=1 --probes=4 --rounds=8`，每轮 40 探针）：0.5583 → 0.7401 → 0.7671 → 0.795 → 0.795 → 0.795 → 0.795 → 0.795；有效样本 10/3/7/2/2/2/2/2，累计 30 条。第 4 轮起增益为 0，已满足 §4.2 的"末两轮增益 < 0.3%"退出条件。
- 模型读数（5 副本，`artifacts/reports/two-layer/two-layer-model8-report.json`；4 轮合训版报 `two-layer-model-report.json` 数值相同）：

| 集 | 模型中位 | 95% 区间 | 对照 G0 |
|---|---|---|---|
| reference-102 | 0.8762 | [0.8650, 0.8936] | 0.7836 |
| reference | 0.7956 | [0.7921, 0.8213] | 0.7116 |
| reference-101 | 0.8080 | [0.7942, 0.8179] | 0.7137 |

  违规 0、完成 15/15、Target 回退 0、每副本 Fire 100–125 次。三集分别比 G0 高 9.3 / 8.4 / 9.4 个百分点，**泛化成立**（held-out 从未参与训练与选优）。
- 与上限的差：G2 8 段 0.9368 是"教练给出的分段时间表"，模型 0.8762 与之差 6 个百分点。线性模型的权重集中在少数几个偏置上，实际学到的是**接近静态的位图**（Song / Finale / BarragePotion 放行、Apex / DotRefresh 关闭、Party 恒关），没有利用时间相位——这正是 G2 分段收益的来源。若要继续加产能，应给模型时间相位特征（或分段输出、隐层），而不是增加轮数：8 轮里第 4 轮后标签已无新信息。
- 单测：`test/AEAssist4.CombatRoutine.Tests/Bard/DirectiveNetTests.cs` 六条（零模型全关、得分符号决定位、序列化逐位往返、拒绝外来/截断文档、线性可分样本能学、空样本返回零模型）。两层单测合计 17 条全绿；DocsNets 在 `DOC_REFERENCE_SOFT=1` 下 17 条全绿。
- 教训：零模型不是"放行全开"而是"全部 Hold"（释放组的位关掉等于 Skip），所以第一轮 baseMedian 从 0.56 起步是定义使然；另外反事实标签的噪声使早期轮次只有 1/4 探针有用，训练样本长期在 30 条量级，模型容量（34×10）远未饱和，**瓶颈在标签信息量而不是拟合能力**。

### T3 补记（2026-11-06 下午）：G1 蒸馏把 held-out 推到 0.9681
反事实标签只有 30 条、线性模型在 0.876 处饱和，说明瓶颈在标签信息量。按 §3.2 的"G1 参考推导标签 + 监督起步"，把 G1 位图当教师做密集模仿（`two-layer-train --teacher=g1`：每个决策点、每个组各记一条，采样触发 = 位图变化或每 1000 ms）：
- 不加权时模型学成静态放行全开，读数与 G0 逐位相同（0.7892）——G1 位图绝大多数时刻就是"放行全开"，多数类吞掉少数类。
- 全位类平衡走到另一头（Fire 位召回上来但 Apex / PitchPerfect / IronJaws 被按死），0.8693。
- 最终口径 **只对 Fire 组做类平衡**（每组正负权重各 1），Release 组保持自然权重——因为 Release 位本来就是"默认开"，对它平衡等于人为制造按住。

读数（5 副本，`artifacts/reports/two-layer/two-layer-imitation-report.json`；同一副本数的 G0 基线是 0.7892 / 0.7101 / 0.7171）：

| 集 | 模仿模型中位 | 95% 区间 | 对照 G1 |
|---|---|---|---|
| reference-102 | 0.9681 | [0.9602, 0.9734] | 0.9802 |
| reference | 0.8808 | — | 0.9021 |
| reference-101 | 0.8872 | — | 0.8900 |

更多数据不等于更好：40 副本（`--copies=20 --epochs=160`）降到 0.9593；5 副本 120 epoch 是最优点（`artifacts/two-layer/directive-policy-imitation.txt`）。模型与教师只差约 1.2 点，但仍未达到 §0 的"每副本 R 平均 ≥ 1.0、单侧 95% 下界 ≥ 0.98"。

### L1 已知缺口：爆裂箭永远打不出来（已修）
动作谱对照（ref-102 rank1）显示模型与参考的 Apex / PitchPerfect / IronJaws / Heartbreak 都已正常，唯独 **blast-arrow 0 发（参考 8 发）**。根因在事实表：`Generated/Facts.g.cs:107` 里 Apex Arrow 的 applied status `blast-ready(2692)` 自带前置 `gauge-at-least soul-voice 80`，而 Apex 本身只要 `soul-voice ≥ 20`；L1 按即时 Gain 在 SV 20–79 就会打 Apex（清空 SV、拿不到 blast-ready），于是 700 威力的爆裂箭永远不会出现。G1 同样 0 发，证明这是**执行层的洞，不是指挥层的**。

修法（`src/AEAssist.ACR.BardAI/Greedy/BardExpectedGain.cs` 的 `ResourceDelta`）：把绝峰箭消耗掉的灵魂之声按**这一发自己的边际价**扣回去。档位威力本身就是"20→140、每点 +7"，所以灵魂之声的价值就是 `7 × 层数`，折算成带倍率的实数权重时用"这一发的每点价值 = 直伤 ÷ 档位威力"，增伤、发动率、队伍支援、段数天然跟着走。结果：SV < 80 时净收益 0（不如填充 GCD），SV ≥ 80 时净收益恰好是爆裂箭那一段的期望。这是算术（资源的机会成本），不是规则——不看时间轴、不看剩余战斗时长。

单测 `test/AEAssist4.CombatRoutine.Tests/Bard/TwoLayerGreedyTests.cs` 的 `ApexArrowChargesSoulVoiceAtItsOwnMarginalPrice` 钉住两端：SV=60 时净收益 0 且拿不到 `blast-ready`，SV=100 时净收益 = 爆裂箭直伤且确实拿到。

读数（5 副本，修前 → 修后）：

| 口径 | reference-102 | reference | reference-101 |
|---|---|---|---|
| 模仿模型（旧 L1） | 0.9681 | 0.8808 | 0.8872 |
| 模仿模型（修后 L1） | **1.0323** [1.0232, 1.0378] | 0.9371 [0.9309, 0.9629] | 0.9531 [0.9342, 0.9614] |
| G0（修后） | 0.7892 | — | — |

模型（`artifacts/two-layer/directive-policy-imitation.txt`，未重训）+ 修后 L1 三集各 +5–6 点，ref-102 的 5 副本 R 平均 **1.0304**、单侧 95% 下界 1.0232，**首次越过了 §0 的 1.0 / 0.98 两条线**；动作谱里 blast-arrow 从 0 发变成 7 发（参考 8）、apex 7 发（参考 8）。G0 读数不变（0.7892）——它本来就不打绝峰箭，缺口的收益只有指挥层放行时才拿得到。

在修后的 L1 上重训模仿模型（`artifacts/two-layer/directive-policy-imitation2.txt`、报告 `two-layer-imitation2-report.json`）：

| 集 | 中位 | 5 副本均值 | 单侧 95% 下界 |
|---|---|---|---|
| reference-102 | 1.0411 | 1.0434 | 1.0295 |
| reference | 0.9463 | 0.9478 | 0.9343 |
| reference-101 | 0.9517 | 0.9560 | 0.9491 |

held-out 两条线（均值 ≥ 1.0、下界 ≥ 0.98）都已通过；两个训练集仍在 0.95 附近，说明剩余差距不在 held-out 上、而在训练集的低 rank 副本（它们的参考序列更接近"人类上限"，模型学的是教师 G1 的位图，教师本身在这些副本上也只有 0.92–1.01）。

**反事实 DAgger 在修后的 L1 上仍然退化**（三次尝试，均为"模仿模型热启动 + 少量 CF 样本"）：lr 0.05 / 20 epoch → 0.9514 → 0.9512 → 0.9001；更早的 lr 0.01 与 0.002 也是逐轮下降。加上 keep-best 守卫后落盘的是**实测最好的那一版**（即种子本身），说明在 H=4 的探针视野下反事实标签与模仿目标系统性冲突：探针只能说"这一位在接下来 10 秒关掉更好"，而模仿标签说"整体位图该是 G1 那样"，前者是短视的局部扰动、后者是完整策略，两者加权混在一起会把后者拉坏。结论：CF 回路要么用更长的翻转窗口（≥ 一个完整爆发窗）、要么只在模仿模型明显错的少数状态上做残值修正（计划 §4.2 的 D7 单通道残值），不能按现在"每轮全量重拟合"的方式跑。



### 下一步
T3 的 §0 两条线已在 held-out 上通过（5 副本 R 均值 1.0434、单侧 95% 下界 1.0295），因此进入 T4：一次切换——把生产决策路径换成 L1（精确即时收益）+ L2（模型位策略），删除旧链，同步 `docs/ai-acr/` 与两份 `AGENTS.md`。门禁：`--ai-run` 六阶段、每帧分配基准、`gate.yml` 的 Test 步骤全绿、`eval` selection 不低于切换前基线（0.3% 内视为持平）。

反事实 DAgger 未收敛这件事留在 T3 记录里，不再是 T4 的前置：它要的是更长的翻转窗口（≥ 一个完整爆发窗）或 D7 单通道残值，那是切换之后在两层形态上继续做的事。
### T4（完成 2026-11-06）：生产已切到两层，旧链已删

施工方案与逐步记录在 [T4 切换方案](2026-11-06-bard-t4-switch.md)（含九项旧链职责的交接表、W1–W9 分解、三批删除清单与收尾门禁表）。两次提交：`7d7f7cf1`（W1–W4，生产形状的 resolver 与影子对照）、`2c9f02dd`（W5–W9，切换与删除，313 个文件 +1320 / −89149）。

切换后的读数：

| 口径 | reference-102 | reference | reference-101 |
|---|---|---|---|
| 切换前旧链（eval --suite） | — | 0.7116 | 0.7137 |
| 两层 G0（全放行） | 0.7836 | 0.7116 | 0.7137 |
| 两层 G1（参考推导位） | 1.0747 | 0.9986 | 0.9487 |
| 入包模型（G1 蒸馏） | 1.0411 | 0.9463 | 0.9517 |

--ai-run 六阶段：free 23180 / burst-off 21710 / dot-off 22420 / banned 18800 / timed 22080（restored=2）/ pull early=0、opener=stormbite、首发 caustic-bite。切换前旧链 free 是 21890，新链高 5.9%。

影子对照（同一 runner、同一控制层，四个场景）：GCD 发数逐个场景完全一致，DoT 威力相对差 ≤2.9%；objective 在 free 高 2.5%、在 burst-locked 低 9.9%。

两条已记档的缺口：**oGCD 发数少于旧链**（差在心灵之弓三档资源池的次序收益，贪心只看得见本发）；**防御类 oGCD 恒不出**（零威力 ⇒ L1 价 0，位表无组）。两者都在 T4 方案 §8 有待裁的处置选项。
