# 诗人 Top20 破坏性重构：Review 与执行补充

> 审查日期：2026-10-30。对象：用户在会话中提供的《诗人 ACR 破坏性重构：以 FFLogs Top20 为验收目标》。
> 状态：**建议采纳方向，补齐下列阻断项后再下发实现。** 本文是审查附录，不是已批准实施的新主计划，不替代现行契约，不宣告 R0–R6 完成。
> 范围：代码、契约、历史产物的静态审查及一次完整 Debug 构建；没有重新测量 Top20、运行训练、下载 FFLogs 或实机验证。本文的建议接口、命令和测试名均为待实现，不代表当前已有能力。

## 执行范围约束：提前失败，不建设复杂容错

按用户补充要求，本计划不以完善异常恢复或防御性框架为目标：

- 能在构建、导出或 ACR 初始化时发现的问题（模型缺失/格式错误、维度或版本不匹配、非有限权重、必要配置不可用），集中校验一次；失败说明原因，**该 ACR 直接不启动**。无需为此维持部分可用状态。
- 不建设旧模型兼容、备用策略、自动修复、自动重试、运行中换模型或多级降级；不为加载失败另造恢复状态机、权限体系或专门 UI。复用现有错误展示即可。
- 初始化检查不进入每帧热路径；模型不可变时不逐帧重验 hash/schema。运行中才出现的致命数值错误或内部不变量破坏，同样报错并停止该 ACR，不尝试带错继续运行。
- 测试集中验证“合法产物能加载且推理一致；非法产物被拒且不运行”，使用参数化用例即可，不扩张成独立安全工程，也不作为 R0 的大项阻断。
- 正常战斗变化仍需正确处理：技能冷却、proc、目标变化、提交反馈、玩家控制和搜索预算耗尽。这些是旋转本身的正确性与性能，不是额外容错需求。现有宿主提交门直接复用，不重复建设。
- 本文后续所有拒载、禁自动、失败测试和安全相关建议均受本节约束；工作重点仍是机制可信、搜索正确、训练部署闭环及 Top20 效果。

## 1. 结论与当前基线

这份计划比继续给 P1–P5 勾完成更接近真正的问题：先固定外部尺子、收敛唯一生产路径、交付可部署权重，再讨论第二职业。保留宿主与事实资产、删除旧战术决策链的边界合理。

**但目前它仍是架构计划，不是能直接交给低能力执行模型的任务书。** 最危险的缺口不是再少一个模块，而是下面这些词尚不能机械判定：同条件、有效伤害、可重放、未知状态、随机 MPC、可行 incumbent、统计通过。必须先变成版本化输入/输出与反例测试。

审查基线：`main`，HEAD `78e910c`，包含审查开始时工作区已有的 12 个未提交文件；结论不是只针对 HEAD。本文不修改这些文件。完整构建命令：

```powershell
dotnet build AEAssist4.sln -c Debug -p:Platform=x64 --no-restore
```

本次结果：**0 警告、0 错误**。不等于单测、Release 性能、模拟效果或实机通过。工具和 ACR 的部分输出目录跨配置共用；执行性能测试前必须重新构建 Release，不能拿本次 Debug 产物计时。

### 1.1 值得保留，但不能直接授予认证的资产

| 资产 | 当前证据与限制 | 新计划处理 |
|---|---|---|
| 宿主调度、控件、timeline、attempt | 已有生产路径；结算与关联仍有待修风险，见 §5 | 复用，增加专项回归，不重造整个 Core |
| 职业事实与机制内核 | [BardMechanics](<../../src/AEAssist.ACR.Shared/Planning/Jobs/Bard/BardMechanics.cs#L855-L863>) 仍使用可预测的 4/5 节拍 | 事实复用；转移与随机改造后重新认证 |
| 新搜索/约束/缓存/oracle | 有真实实现，但搜索收益、合法性、截断有缺口，见 §6 | 按行为挑选复用，不能按目录全盘信任 |
| 当前生产诗人 | [装配入口](<../../src/AEAssist.ACR.BardAI/BardAiRotationEntry.cs#L77-L130>) 仍带固定起手、旧策略，未启用规划时钟 | 新链未接管生产，原文判断成立 |
| 新规划桥 | [Project](<../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs#L389-L413>) 从 `CreateStart` 起步，只覆盖少量状态 | 重做观测投影，不能只把影子输出接到 Submit |
| 价值学习 | [FeaturesOf](<../../src/AEAssist.ACR.Shared/Planning/PlanLinearValue.cs#L145-L170>) 只有剩余时间、自身状态数量、首目标状态数量 | 不是拟议的 MLP，也不是部署闭环 |
| FFLogs 参考资产 | [历史 KPI 汇总](<../../artifacts/reports/kpi/reference-summary.json>) 记载三套各 20 份可读取 | 60 份开发数据，不代表属性齐全或 60 个独立报告 |
| B6 保真工具 | [现有契约](<../contracts/brd-fidelity-v1.md#L47-L108>) 是回归棘轮，分母有排除 | 复用匹配器，另建严格外部认证 |

### 1.2 旧保真 PASS 与新目标差距很大

以下来自[历史保真报告](<../../artifacts/reports/fidelity/summary.json>)，**不是本次重跑**，且采用旧指标口径，不能与新口径直接等同：

| 内部副本名 | Cast 匹配 | DoT 窗匹配 | Buff 匹配 | 新目标 |
|---|---:|---:|---:|---|
| lindwurm | 84.957% | 68.049% | 80.263% | 99% / 95% / 95% |
| m1s | 86.855% | 85.094% | 89.000% | 同上 |
| m2s | 80.595% | 74.648% | 75.510% | 同上 |

旧门来自“实测减约 2 个百分点”；旧 DoT 口径还排除了 m2s 约 **51.2%** 的窗口。不能把旧门跑绿换个标题当新认证。R1 应按实质性的机制、数据和时间模型工程排期，而不是“调整几条阈值”。

## 2. 下发实现前必须关闭的 Review Findings

| 级别 | 问题 | 必须补充的决策 |
|---|---|---|
| P0 | 人类参考序列在新随机环境下可能非法 | 区分观测轨迹计分、证据驱动复现、反事实策略评估，禁止强行播放动作并白送 proc |
| P0 | 有效伤害/团辅贡献/模型误差未完整定义 | 冻结 ledger 分解、归一公式、属性来源、误差验证域及误差对 0.98 门的影响 |
| P0 | 32→128→256、多副本“至少一场显著”仍有统计歧义 | 冻结估计量、聚类单位、停止规则、有效样本下限与优越性多重比较规则 |
| P0 | 机制共享不等于信息共享 | outcome 进入纯机制；世界 RNG、未来轨迹与事后推断状态不得进入在线输入或教师选招 |
| P0 | R2 的“唯一链”未落到调度顺序 | 单 owner + 首动作 token + lane 路由 + attempt 状态机；特别解决倒计时与 GCD 优先扫描 |
| P0 | 当前搜索的推进收益/叶子价值/截断不可信 | 先用手算题修到可证，再启动训练，不能以旧 oracle 对账替代 |
| P1 | 必测缺失、低覆盖目前可能不判红 | 新 required-metric 契约必须 fail-closed；NOT-APPLICABLE 也需预注册证据 |
| P1 | 1 ms/2 ms 目标缺少端到端预算定义 | 每帧两 lane 合计预算、观测/复检/推理/重规划都计入；无穷小测试或空闲帧不能稀释 |
| P1 | 阶段依赖容易造成后期推倒重来 | R0 后立即做小规模垂直切片和性能探针；正式性能门留 R3，但不等 R4 才看可行性 |

P0 的含义是“这项不决策，后续结果无法解释”，不是要求先把全部代码写完。数据拿不到可以继续开发，但必须明确相应认证阻断，不得把未知降为可选项。

## 3. R0：把 Top20 尺子写成可执行契约

### 3.1 身份、数据清单和分组

1. 内部名称不是副本身份。现有[轴 lindwurm](<../../test/AEAssist4.Simulation/Schedules/lindwurm.json#L2-L9>) 声明 CN encounter `104`、zone `1327`、patch `7.5`；[轴 m1s](<../../test/AEAssist4.Simulation/Schedules/m1s.json#L2-L8>) 是 encounter `101` / Vamp Fatale；[轴 m2s](<../../test/AEAssist4.Simulation/Schedules/m2s.json#L2-L8>) 是 encounter `102` / Red Hot and Deep Blue。后两者 zone `73`。这些只是当前文件声明，R0 仍要与原始缓存核验，不能从别名猜常规副本俗称。
2. 固定榜单维度：站点/region、patch、zone、encounter、difficulty、level/sync、partition、rank metric、排名截止时间、筛选条件、是否按唯一玩家取样。Top20 是按哪种统计量选出的，必须明写；aDPS/rDPS 排名不自动成为本项目的伤害单位。
3. 每条 manifest 至少携带 `parseId, report, fight, actor, playerGroup, reportGroup, split, encounter, patch, durationMs, environmentHash, sourceHashes, sourceCompleteness, exclusions`，以及装备/武器伤害/主属性/副属性/食物/药/队友增益的值、单位、来源与已知性。
4. `unknown` 不得补成 0、false 或默认装备。参考导入当前存在补零逻辑，见 [Importer](<../../tools/AEAssist4.BardAI.Trainer/Fflogs/FflogsV2Importer.cs#L110-L129>)；新 schema 要破坏性拒绝这种歧义。
5. 同 report/fight 多 actor 不是多个独立战斗；同玩家跨报告也有相关性。按共享 report、player、派生环境的关联关系分组，派生帧/截断/扰动继承组。若关联使数据只剩少数大组，如实报样本不足，不能拆组凑数。
6. 60 份现有参考全部是开发可见数据。train/validation 可以在开发域内分，但不能再称其 sealed；calibration 也是已接触数据，不能与最终认证重叠。
7. “未见报告”不等于“未见玩家”，更不等于“未见环境族”。分别给报告/玩家/副本机制三个覆盖声明。三个副本均参与开发时，只能证明这些副本中的新战斗泛化，不能宣称跨副本泛化。
8. frozen manifest 应列完整候选与排除清单，不能在看到 AI 结果后更换难样本。各副本有效 report/cluster 的最低数量必须先确定；旧 `n≥10` 的 KPI 出线条件不能自动代替新认证的样本设计。

### 3.2 采集与离线消费必须隔离

当前 [FflogsV2Command](<../../tools/AEAssist4.BardAI.Trainer/Fflogs/FflogsV2Command.cs#L99-L163>) 的若干 probe/import 路径会先读凭据、缓存缺失时自动下载，import 还会覆盖参考序列。不要把这些命令当只读验证器直接交给执行模型。

- 新增明确的离线 audit/cache-only 路径：先检查本地完整性，零网络、零凭据访问、不覆盖源数据；缺失输出结构化错误。
- 采集独立 opt-in。遵守已有 v2 OAuth 通道；凭据不进日志、manifest 或模型包，不改回 v1。
- raw 缓存键至少包含站点/report/fight；若查询按 actor/filter 缩小事件，过滤范围也入键；若保存全 fight，actor 只进入派生产物键。不要盲目把同场原始数据重复下载 20 次。
- 校验请求覆盖范围、分页链、事件数、SHA256、meta 身份；分页重叠不能简单按 timestamp 去重，否则同毫秒的合法 AoE 多目标事件会丢失。明确定义事件身份，保留可复核的分页来源。
- 一次 dataset 先写完整 staging，再发布带 hash 的 manifest，避免三文件分别原子写却形成混代数据；中断恢复不能把部分结果视为完整。
- 固定最大请求数、分页数、超时/重试预算；服务维护立即明确失败，不通过换凭据或无上限重试掩盖。

建议任务产物：versioned manifest schema、offline audit 命令、可公开的缺失/排除汇总、split 检查器。先做这些，不先训练。

### 3.3 三种“重放”必须拆开

**A. 观测轨迹重新计分**：对人类已经实际发生的动作/目标/状态/伤害轨迹，在冻结模型下计算参考值。可以剥离暴击/直击伤害波动，但仍是选择出的实际 proc 历史，不是人类策略期望。

**B. 机制保真复现**：输入外部观察到的施放与随机结果证据，检查世界能否在允许误差内重现事件。结果缺失时明确未知；若只能从“玩家后来用了某技能”倒推 proc，这属于事后重建，不是独立的 proc 机制证书。

**C. 策略反事实评估**：AI 在正确概率的环境中多 seed 运行。固定的人类动作串在另一组 proc 下可能不可执行，日志本身没有提供“没有 proc 时玩家会选什么”。不能强发、跳过后不计损失、临时补资源或自动换招后仍称为同一 Top20 序列。

**建议第一版主声明使用 A 与 C 比较**：AI 的条件期望对已观察 Top20 轨迹的同模型参考值。注明 Top20 是经过成绩选择的样本，参考中 proc 运气与玩家决策无法完全分离。只有另行实现并验证人类策略模型，才谈“对人类策略随机期望”的比较；不要把它作为本轮隐含新增范围。

外部保真 B 可以使用已观测 outcome，但这些数据不得进入 C 的在线 observation、特征、缓存、教师选招或随机流。

### 3.4 同环境与公平信息不是同一件事

建立每 parse 一个不可变 `EnvironmentSpec`，不用固定三条轴代表全部 60 场：

- 真实外生战斗起止、目标实例及出生/消失、可选中/可伤害/锁行动、位置/射程证据、属性、药的可用条件、队友实际外生增益。
- 玩家起手前状态、预拉药/歌、倒计时、预拉动作和 t=0 锚点，不能统一重置后仍声称等条件。
- `world facts` 与 `policy-visible forecast` 分栏。世界知道整场轨迹，不表示实机在线可知道未来队友 buff/精确击杀点。仅把真实可取得的 timeline 和已揭示状态给规划器。
- 如实验把精确未来窗口或击杀时间给 AI，明确命名为“已知轴条件”，实机用同等输入验证；不要把这条结果外推为无轴实战。
- 外生击杀时间固定；无 AI 伤害驱动的 HP 提前收场。有效伤害目标集合、overkill/无敌/治疗回血/转阶段伤害怎么计，必须固定；“HP 不扣”不代表所有过量伤害都有效。
- 队友增益是环境输入；诗人自己的团辅、歌效果是决策的输出。不得既从参考环境注入旧诗人 buff，又由 AI 重复施加。
- 药的品级/库存/初始 CD 相同，使用时机允许规划优化；若强制同一时机，双方都按此实验条件并明确标记。

### 3.5 主分数、归一化和模型误差

建议在计分契约中逐项给出：

```text
D_personal = direct + dot + autoattack + other_explicit_personal
D_party_delta = party_damage_with_our_buffs - party_damage_without_our_buffs
D_effective = D_personal + w_party * D_party_delta
```

- `w_party` 不是沿用旧调参 θ。决定是否主门纳入团辅及权重；如纳入必须固定、认证该项，并给单独分项门/报告。不能在实现时临时取一个有利值。
- `D_party_delta` 是固定队友行为条件下的反事实增量，不是 FFLogs rDPS 的同义词；必须处理多个团辅乘算、暴击/直击增益交互，不能把队友基础伤害重复归给诗人。
- 若只认证个人伤害，标题和通过声明就限定个人伤害；不能随后用未认证团辅项抬高主分数。不得中途更改主门单位。
- 明确整数取整位置、武器伤害/主属性/暴击/直击/速度/等级修正、自动攻击、DoT 快照、药/食物、AoE 衰减；只有威力表不够。
- “误差≤1%”要定义是偏差、绝对相对误差、分位数还是置信上界，在哪些动作/目标/装备/速度域验证。仅给整场均值会掩盖各项正负抵消。
- 外部伤害有暴击/直击噪声，单次 hit 不应机械要求期望伤害误差≤1%。应分别验证确定公式、条件期望/聚合偏差及不确定性；分层报告不足的域标未认证。
- 归一化系数只由 calibration 拟合，validation 决定模型方案，最终认证不再拟合。不能对每个 sealed parse 用伤害反解缩放系数再声称误差小。
- **1% 模型误差不一定足以区分 2% 伤害差。** AI 与人类动作组成不同，误差不一定相消。给比值做差异误差敏感性分析；若两边相对误差界分别为 `eA/eH`，保守下界可按 `LCB_model * (1-eA)/(1+eH)` 检查。无法证明适用域误差时只发 KPI 与模型内成绩，不发伤害认证。

### 3.6 统计门：必须冻结一个算法，不能留“bootstrap”三个字

建议采用等 parse 权重的 **ratio of means**，不要与 mean of ratios 混用：

```text
A_i = 第 i 份环境中 AI 多 seed 的 D_effective 平均值
H_i = 第 i 份人类观测轨迹的冻结模型 D_effective
R = sum_i(w_i * A_i) / sum_i(w_i * H_i),  默认 w_i = 1/N
```

同环境两侧时长相同。此口径仍会使更长战斗贡献更多总伤害；另报逐 parse 比值及按时长标准化的敏感性分析，但不能看到结果再改主口径。

实施要点：

1. 保存逐行身份与结果，不只存排序后的 `values`：`report/fight/actor/environmentHash/modelHash/seed/D_personal/D_party_delta/KPI`。
2. bootstrap 保持 A/H 配对；以 report 为外层 cluster、fight/actor 按冻结嵌套规则保留。多 seed 是同一环境的 Monte Carlo 重复，不是多个独立玩家。玩家跨 report 相关时采用预定分组/聚类方案，不事后挑更窄 CI。
3. 单侧 95% 下界与双侧 95% 的下端不是同一东西；percentile 实现应使用 5% 分位，不沿用现有 2.5% 分位并改名。选择 bootstrap 方法、重复次数、PRNG、排序/tie/缺值处理后冻结。
4. 临界值按未四舍五入的值判断；0.979999 不因显示 0.980 而通过。伤害下界低于门即失败；模型/数据证书缺失为 UNTESTED，而不是通过。
5. 32→128→256 要区分 **seed Monte Carlo 误差** 与 **report 间采样误差**。增加 seed 不能消除报告数量不足带来的区间宽度；不能无限加种子去补少报告。
6. “单侧区间半宽”不明确：建议用另行定义的双侧精度区间半宽控制 seed 数；种子阶梯只作精度检查，不因 LCB 刚过线提前停。正式认证可用独立冻结的最终 seed 批次，或采用预注册且覆盖率有效的序贯方法。两者必须选定其一，不能多次查看普通 95% CI 后择时通过。
7. 三副本全部非劣是共同门；“至少一副本显著优于”另涉及在三项里择优，应预定一个主优越性副本或采用 Holm 等校正。不能挑最有利的未校正 p 值。
8. 接近与超过是预注册的两级声明，不是事后修改阈值；“超过”建议至少一个经预定检验严格大于 1，不能只靠显示精度造成 `≥1`。
9. 各 KPI 明确方向：对齐率看差值的下界；空转/缺失率看差值的上界。若容差依赖参考均值，bootstrap 中按同一配对样本重算，不把参考均值当无误差常量。
10. 空转 `0.05 次` 的归一单位、缺失率的分母、机会窗口的加权方式都要入 schema。不能一侧用全战斗、另一侧用每分钟。

原提议的 `.98 / 1.00 / 2pp / 0.05次 / 10% / 95%` 保留为待锁定目标；本文不擅自放宽。R0 只有在统计实现用手算小样本、完全相等样本、复制 seed/actor 不增有效 n 等反例验证后才关闭。

## 4. R1：共享机制与外部认证的执行细节

### 4.1 源码 owner 和状态边界

- 世界拥有权威可变状态、事件队列和随机源；planner 只拥有副本及推演结果。“世界唯一可变状态”指权威状态，不妨碍 arena 内修改私有节点副本。
- 当前 [Simulation 工程](<../../test/AEAssist4.Simulation/AEAssist4.Simulation.csproj#L17-L20>) 链接职业 facts；[BardAI 工程](<../../src/AEAssist.ACR.BardAI/AEAssist.ACR.BardAI.csproj#L39-L47>) 另链接 Planning。今天并非已经共享全部转移。
- 先列源码 owner 矩阵：共享纯状态/事实/转移分别编进哪些程序集，测试从哪侧引用。源码链接会产生不同程序集类型身份；不要让跨程序集公开签名暴露包私有的链接类型，也不要在同个测试编译中造成重复同名类型。
- 保留单 DLL；纯机制不得引入 Core、Simulation、Dalamud、文件 I/O 或实际时钟。Contracts 扩展只放纯值/接口，同次更新所有宿主适配器、mock 和契约面快照。

### 4.2 一个转移结果覆盖动作与时间推进

建议先固定概念接口，而不是让模型自行发明三套 reward 函数：

```text
TransitionResult = nextState + emittedEvents + nextRandomRequest + validity
ApplyAction(state, action, explicitOutcome, eventSink)
AdvanceTo(state, timeBoundary, explicitOutcome, eventSink)
```

- 实际签名可按 Span/arena 调整；两个入口必须走同一结算规则。
- 事件至少包含 epoch、sequence、source、target incarnation、cause/attempt、发生时刻、效果类别、数值/快照及证据来源；同一事件只入账一次。
- 同时刻全序明确：状态失效/命中/DoT tick/目标消失/歌到期/充能恢复如何排序，由外部证据决定，并测试边界前 1ms、恰好边界、后 1ms。
- 固定半开区间或事件游标归属，确保 action 后 Advance 不重算同刻伤害；不要笼统写“奖励由 ledger 累计”却留两处累计。
- 区分 submit、queue accepted、cast start、snapshot、effect、confirmation。不是所有瞬发都在提交时生效，也不是所有技能都在 effect 时取快照；按动作事实记录。
- DoT 相位归属必须验证，刷新不重置相位；每个目标实例独立持快照，不从当前自身 buff 反推历史快照。当前未知快照不能补成倍率 1 或当前倍率。
- 短命 add、共享血条、无敌但可选中、AoE 实际命中/距离/衰减、自动攻击开关和重置均有事件级例子。

### 4.3 随机与防预知

- 环境 PRNG 算法/seed 固定并可复现，概率采样替代 4/5 和 EveryNthUse；不沿用“可复现所以固定节拍正确”的推理。
- 纯机制接收显式 outcome，世界负责取样；planner 拿概率分布，不能拿世界 RNG 对象、计数器或未来 script。
- 规划采样另有流。相同 observation + 固定节点预算下，改变世界未来 seed/script 不应改变当前首动作。
- 随机场景比较不能简单给每条候选相同 seed 后顺序消费：候选改变 RNG 调用数会错配事件。用语义事件键或可复核的配对规则，明确流的消费策略。
- 机会节点按概率加权，不许取最大样本。相同可观测历史的节点必须共用当前决策，观察到 outcome 后才分叉。状态不同但当下不可区分的样本不能提前采取不同动作。
- 未来时间轴也有信息边界；教师只能使用学生可获信息，高预算不等于多看未来。
- 用小题检查期望值，并增加“给予未来 outcome 会得到不合理高分”的负控；仅断言 seed 相同结果相同不够。

### 4.4 外部保真门的分母

- cast 按动作、目标、成功事件类型一对一匹配；同一条日志不能匹配多个模拟事件。报告 precision/recall 或等价双向遗漏，不能只统计已映射记录的召回率。
- `±100ms` 是对哪一时刻：cast start 还是 effect，必须固定；不能拿日志 cast 对模拟 effect，然后自由平移每个 parse。
- DoT 覆盖所有有效目标实例；没有跳伤可能是无敌、寿命结束或缺日志，不能统一当没有机会。
- buff 不只测一个状态 141；列出影响伤害、速度、资源及快照的关键状态，检查真实 apply/refresh/remove 边界。
- critical mapping 100% 的分母包括药、自动攻击、关键伤害、资源与状态事件；非关键未知必须列明确排除名单，不能“未知即排除”。
- 时间偏移/相位/延迟只在 calibration 拟合后冻结；未见报告中仅允许使用可观测的 t=0 对齐，不再搜索最有利偏移。
- 小题 oracle 证明搜索，独立探针证明机制，共享核一致证明适配；三份报告不能互相替代。

## 5. R2：唯一生产决策链必须有执行协议

### 5.1 完整投影字段矩阵

每个字段都写五列：来源、单位/时间域、已知性、失效条件、消费者。最低清单：

- 实际 GCD 基准与速度、各复唱组充能/上限/下一层剩余、动画锁、排队与在途动作。
- 所有相关自身状态的剩余时间/层数/来源；歌、歌计时、Muse/Ethos、Coda、资源与 proc。
- 每目标实例身份、生命周期、可选中、可伤害、距离/命中几何、两条 DoT 到期与快照证据。
- 当前队友 buff 和允许提供的未来窗口；玩家控制、义务、timeline 版本。
- source loss、事件缺口、history cutoff、回调 epoch 与 publication generation。

不得从 `CreateStart()` 带出满 CD、满资源、预设歌或完整状态时长。可定义显式 `EmptyUnknown` 构造；已知性进入特征，缺值不能归一成“0秒已就绪”。

未知项按用途分类：决定合法性/安全的未知→不提交相关动作；仅影响估值的未知→显式估计/区间并报告，不能凭一个次要未知把全旋转永久禁用。具体分类必须是表，不留给执行模型猜。

`PlanningHorizonEnd` 与 `CombatEnd` 分离。当前 [投影](<../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs#L389-L413>) 和 [重放](<../../src/AEAssist.ACR.Shared/Planning/PlanIndependentReplay.cs#L54-L56>) 会把 horizon 写成 CombatEnd；这会把“12 秒以后还有战斗”误成终局，掩盖叶子价值问题。

### 5.2 单 owner、lane 和 attempt

建议协议：

```text
Observe/Settle -> owner.Reconcile -> owner.PlanOrResume
-> immutable FirstIntentToken -> lane route -> live recheck -> Submit
-> bind AttemptId -> observe outcome -> invalidate/rebase
```

1. owner 每帧只有一个实例/一次更新，两 lane 消费同一 token；token 含 frame/plan/version、动作、目标实例、not-before/expiry 与预期证据。
2. 当前宿主 resolver 扫描 `Always→Gcd→Ogcd`。若新计划首动作是 oGCD，而 GCD lane 也有可用候选，GCD lane 必须按共享 token 返回 no-decision，不能自行抢选另一招。
3. token 被宿主强制请求/utility 抢占时不能标为已经消费；真正提交成功绑定 attempt 后才推进。高优先级提交也是外生状态变化，要让 owner 在下次观察后重规划。
4. 区分本帧重复求值、排队被接受、服务器生效、拒绝、超时、未知结果。提交接受不等于状态已兑现；在途不得重复扣资源/重复发招。
5. 等待是 `notBefore`/规划边，不是伪 ActionId 0 提交，也不是允许旧 resolver 顺手接管。
6. 暂停时宿主可能不调包的 OnUpdate；恢复后先重投影，不推进暂停前预测。死亡、复活、转区、重载、中途接管、事件缺口均有独立状态重置/失效规则。
7. 目标 key 至少包含 session/epoch、ObjectId 与 respawn incarnation；同 ObjectId 重生不能继承 DoT、快照和计划。
8. 跨帧只能保存拥有的纯值副本；CombatFrame、借用 Span、callback context 不能放入 arena 或异步任务。框架当前同步全序不应被随意改成后台 Task。
9. 前沿复用只在观测、控制、义务、目标、模型版本仍匹配时成立。实际 outcome 已揭示时可重根到匹配分支；不匹配则丢弃，不靠“缓存过了几毫秒”猜有效。
10. 义务超过 12 秒视界时，短期可行不等于最终可达；保留义务可达性约束或明确未来风险，不能靠 V 奖励假装满足硬义务。

### 5.3 倒计时和手动操作是必测项

删除自动固定起手不等于删除宿主 Plan 能力。当前倒计时扫描仅接受 PlanRequest；新 owner 不改宿主入口就可能没有合法预拉执行通道。必须选择：扩展统一首动作执行许可，或用无职业策略的通用适配；**不能悄悄保留旧 opener 来通过测试**。

列清“自动规划”“用户显式强制动作”“用户手写序列”三种来源的控制权限。禁用对每种来源是否生效、谁能覆盖、义务冲突如何报错，需要显式语义。复用 Forced 不等于允许自动规划绕过禁用；也不能误删用户手动功能。

### 5.4 沿用宿主前要补的两个回归

静态审查发现：

- [AttemptLedger 关联](<../../src/AEAssist4/Modules/CombatRoutine/Scheduling/AttemptLedger.cs#L287-L306>) 允许 null target 通配，冲突检查只看 actor/action/提交序号，未按目标过滤。同 batch 中 A 目标失败可能影响 B 目标成功的关联。null target 有时是合法缺信息，不能简单一律拒绝；需要精确/唯一歧义策略及多目标 fixture。
- [Transition](<../../src/AEAssist4/Modules/CombatRoutine/Scheduling/AttemptLedger.cs#L274-L284>) 已记一条带 `EffectiveAtMs` 的终态，而 [OnAttemptTransition](<../../src/AEAssist4/Modules/CombatRoutine/Scheduling/CombatScheduler.cs#L723-L735>) 再写不带该字段的终态；[RecentActionUse.Find](<../../src/AEAssist4.CombatRoutine.Contracts/CombatFrame/ExecutionHistory.cs#L99-L108>) 选择更高 Sequence，可能选到丢失生效时间的记录。

建议先补失败测试：一个 attempt 终态事实唯一或合并后不丢信息；请求绑定 RequestId、EffectiveAtMs、发生/确认时刻同时保留；双目标同技能混合成败、乱序/重复/缺 target、epoch 变化均不串单。

**R2.2 已关闭这两条**（见 §12 的 R2.2 行与 `test/AEAssist4.CombatRoutine.Tests/Scheduling/AttemptLedgerTests.cs` 3 条）：`FindMatchingAttempt` 现在先取**目标完全相等**的候选，没有精确候选时才允许"至少一侧缺目标"且必须**恰好一个**，否则不猜；`RecordTerminal` 从同一 attempt 已有终态**继承** `EffectiveAtMs`。两条记录保留而不合并——前者的 `OccurredAtMs` 取自 `attempt.SubmittedAtMs`，后者是结算时刻，`DetachedSettlementClockTests.StopSettlesInFlightAttemptAtTheLastKnownFrameTimestamp` 钉着两者必须不同。

### 5.5 旧观测、控制与缓存不能原样搬运

- [BardObservation](<../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardObservation.cs#L150-L160>) 直接数历史里所有 Submitted；历史是追加式，同 attempt 后续 Confirmed 不会删除旧 Submitted。新投影必须按 AttemptId 折叠终态，测试 `Submitted + Confirmed -> pending=0`，截断则保留未知。
- [BardResolver](<../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardResolver.cs#L179-L188>) 返回意图前就 RecordGcd；这不证明宿主已接受。新执行记忆只由真实提交/反馈推进，测试 ValidateLive/Request 失败不增加执行次数。
- [控制刷新](<../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardResolver.cs#L291-L319>) 每次先 `ReplaceAll([])` 再加回约束，并发生在同帧去重之前；[ReplaceAll](<../../src/AEAssist.ACR.Shared/Planning/PlanConstraintSet.cs#L246-L254>) 的内容比较不能消除“非空→空→非空”造成的版本变化。应一次合并全部来源后原子替换；稳定非空禁令跨100帧及双lane版本不变，toggle只变一次。
- 控制刷新还按全部 `ai.bard:` 前缀删除来源，容量不足只记诊断；新链按精确 owner 更新，硬约束放不下必须阻断自动，不能静默漏禁令。
- 缓存 key 与新投影 schema 同步覆盖充能、proc/buff、DoT快照、inflight、目标实例和控制变化；不能只以首动作仍合法判断价值方案仍适用。区分连续倒计时推进与离散事实变化，避免每帧零命中。
- 当前桥的250ms普通节流不能阻挡控制/模型/目标失效。失效当帧即撤销旧意图；重新求解可受预算限制，但不能在等待预算时继续发过期动作。

**R2.2 已关闭前四条**（证据：`test/AEAssist4.CombatRoutine.Tests/Bard/DecisionObservationTests.cs` 4 条、`test/AEAssist4.CombatRoutine.Tests/PlanConstraintSourceTests.cs` 3 条）：`BardObservation.Refresh` 改成按 `AttemptId` 折叠的零分配两层循环（跳已结算、跳过有更早 `Submitted` 的同 attempt）；`RecordGcd` 与两处调用已删，`_noteRecoveryGcd` 只喂 `ObserveSubmittedGcds`；约束重建改走 `BardConstraintSource.ContributeMerged`（暂存集贡献 → 保留非本生产者 → 一次 `ReplaceAll`）；`Owns` 按精确来源四档判，不再按 `ai.bard:` 前缀删。最后两条（缓存 key 覆盖与 250ms 节流的失效语义）**仍未关闭**，属 R3.2/R4.3。

## 6. R3：搜索正确性、随机 MPC 与实时预算

### 6.1 先修已知逻辑，不用训练“补偿”

当前 [PlanDeadlineSearch](<../../src/AEAssist.ACR.Shared/Planning/PlanDeadlineSearch.cs#L316-L373>) 至少有这些需要先用反例钉住的行为：

- Advance 边保留 `node.Accumulated`，没有计入推进产生的被动收益；另一条[独立重放](<../../src/AEAssist.ACR.Shared/Planning/PlanIndependentReplay.cs#L85-L98>) 却计入 passive，口径不一致。
- 候选 `out _` 丢弃截断，动作扩展只 `Apply` 而未独立 `IsLegal`；不能假定候选永远已过滤约束。
- 到视界时只以 accumulated 比较 incumbent，叶子 V 未进入最终比较；动作/推进的排序也使用不同常数基准。
- 深度限 `continue` 丢分支，最后前沿空就报 Exhausted；丢了候选/深度/arena 分支不代表域穷尽。
- 每条边复制 `PlanStep[]`，不是预分配搜索。

修复任务必须附：只等待才能得到 DoT/AA 收益的手算题；相同即时伤害但续期价值不同的两分支；非法候选；候选/深度/arena 各自溢出；动作与推进排序同尺度；同刻事件恰好一次。改完再评教师质量。

**R3.1 进展（已落盘）**：前四条已修，反例在 `test/AEAssist4.Planner.Tests/PlanSearchCorrectnessTests.cs`（9 条，自写 `ScriptedKernel` 逐项注入缺陷形状）。第三行里"叶子 V 未进比较"已修（`LedgerScore` + `EstimateOf`，`Score` 与 `EstimatedTotal` 分开存），**但同一行后半句"动作/推进排序使用不同常数基准"只修了代码、没有测试**：两次尝试都做不出分辨力（预算充足时搜索穷尽，展开顺序不影响解），所以那条测试被删除。要在 R3.2 有节点预算之后才可测——今天的 `PlanDeadline` 只有时钟预算，卡不住展开步数。第五行（复制 `PlanStep[]`）有意不动。

### 6.2 价值的时间语义

```text
t = 当前观测时刻
h = min(t + planningHorizon, 已知真实战斗终点)
Score = ledgerReward(t..h, 按冻结事件边界) + V(observation/belief_at_h, remainingFightContext)
V(真实终局) = 0
```

- h 不是 CombatEnd；不知道战斗何时结束就编码为 unknown/分布，不能设成 h。
- V 仅估 h 以后，不能包含 root 之前收益或已累计 DoT 未来收益。事件 ledger 与 V 必须使用同单位/团辅定义。
- 深度截断在 h 之前时，要明确使用 `G(t..cut)+V(cut)` 作为近似，或不把该节点当完整 incumbent；不能以不完整累计伤害和完整方案比较。
- 临界点训练标签明确 after-event/before-decision 状态，transition discount/terminal/truncated 分开；有限时长收益是否折扣必须固定，不能库默认 gamma 改写目标。

### 6.3 “随机 MPC”需要指定可实现算法

建议首版固定为：有限事件树/场景树 + 概率加权 chance node + 预算化 anytime 搜索 + 单一 V；候选只做机制合法性与显式硬约束，不用旧 Due 战术门。

R0/R3 冻结：候选动作/目标/等待生成规则，chance 分支抽样法与权重，非预知合并规则，最大节点/深度/目标数/事件数，队列排序与 tie-break，incumbent 定义，何时检查预算，重根条件。12 秒、2×64 MLP 是初始方案，不是未经验证的质量保证；改变容量应经 validation 并产生新 solver hash。

结果不要把多个维度挤成一个枚举，至少包含：

```text
feasibility = Feasible | ProvenInfeasible | Unknown
stopReason = Completed | NodeBudget | ComputeDeadline | DepthLimit | Capacity | InformationGap
hasIncumbent, domainComplete, truncatedDimensions, optimalityProven
```

名称可调整，但含义不可合并。近似搜索通常只能说“未找到可行解”；只有独立完整域证明才说无解。随机分支未穷举或场景被截断时，不声称真实随机问题全局最优。

### 6.4 无旧 fallback 不等于停手也通过

- 超时仅允许使用当前新求解器的可行 incumbent/有效前缀，首动作在最新状态复检；不能把“曾经合法”当现在可用。
- 无 incumbent 就等/告警并记数；这符合安全策略，但若频繁发生必须在活性/质量门失败。安全零违规不能靠持续不出招刷出来。
- R0 预定可行动机会下无方案率、连续等待时长、义务错过率及超时率门；诊断区分正常等待和求解失败。
- 模型/配置加载与静态校验统一在初始化完成；失败直接不启动该 ACR，复用现有错误展示，不另设“仅手动可用”等降级模式。运行中出现非有限推理结果等致命错误则停止该 ACR；不回退旧策略、不自动修复。

### 6.5 实时预算如何测

当前 [时钟 provider](<../../src/AEAssist4/Modules/CombatRoutine/Timing/CombatRoutineClockProvider.cs#L13-L19>) 直接包装会被模拟器替换的 IClock。新增不可被虚拟时间替换的计算时钟；调度时间仍只来自 frame。

- 节点预算用于确定性正确性与跨宿主轨迹对账；真实单调计算时钟用于性能，不混成同一种“相同输入必然同轨迹”承诺。
- p99≤1ms/max≤2ms 是参考硬件上的有限运行验收线，不是操作系统抢占下的数学实时保证；报告样本数、预热、GC、JIT、系统配置和最大观测值。
- 分别报端到端主线程耗时、owner 各步骤、非空规划帧、所有帧、重规划高压帧；不能用大量 idle 帧降低 p99。
- 同帧两 lane 总预算不能变成每条 lane 各 2ms；deadline 的最坏超出包括单次展开、MLP、观测拷贝、候选生成与复检。
- arena 容量×实际状态大小、前沿/父索引/事件池/推理 scratch 全部计内存；满容量显式截断，不转到 List 动态扩容。
- 预分配目标是稳态热路径零分配，启动/JIT/模型加载单列；每节点闭包、LINQ、装箱、日志字符串都在测量范围。
- “有效提交提前量≥200ms”必须定义起点与截止点。建议测 `legalQueueDeadline - firstValidIntentAvailableAt`，另报真正 submit/effect；不能用等待完成后的意图时间或把“不宜提前提交”的 oGCD 判成晚 200ms。
- 新观察/控制在截止前不到 200ms 才到达的不可预见情形单列，不伪造过去已经有方案；这些情形仍测安全与响应延迟。

**R3.2 进展（已落盘）**。第一、二、三条已兑现：

1. **计算时钟**：新增 `src/AEAssist4/Framework/Services/IComputeClock.cs`，与 `IClock` 是两个服务。`Clock` 同时实现两者，`ServiceRegistrar.AddCore` 里两行手工映射指向同一实例（`[Service(typeof(X))]` 只能表达一个服务类型）。`CombatRoutineClockProvider` 的构造参数从 `IClock` 改成 `IComputeClock`——这是缺陷的实质修复点。`SimulatorEnvironment` 按 ServiceType 替换 `IClock`，于是"环境时基可换、计算预算不可换"由**容器结构**保证，不靠约定。
2. **节点预算与时钟预算分开**：`PlanDeadlineSearch.Run(..., int nodeBudget = int.MaxValue)` 与 `GreedyDiveForSeed(..., int nodeBudget)`，撞上报 `PlanSearchStopReason.NodeBudget`。注释里写清两者正交：节点预算可复现、用于对账与正确性；时钟预算测真实实时性；混成一种会失去其中一样。
3. **分层报告**：`docs/combat-routine-performance.md` 与 `artifacts/CombatRoutineBenchmarks/` 现在是 14 档 + 一张单独的 `Heavy frames and liveness` 表（高压帧数/占比/p99/max/无方案率/判据读数）。所有档都报 `Samples`、`Max`，报告头写明预热与测量帧数、runtime、GC 模式。

**读数与未达标项**：高压重规划帧 p99 **0.89 ms**（在 1 ms 线内）、max **2.20 ms**（**超过 2 ms 线**，三次运行 2.29 / 2.07 / 1.07 ms）、无方案率 **0.03%**。max 超线的原因是到点收尾路径仍要复制轨迹数组与扩容前沿堆——与第 5、6 条（arena、零分配）是同一件事，属 P5。**不掩饰这条读数**：p99 达标而 max 不达标的组合是真实状态，"平均很快"不能替代。

**仍未做**：第 4 条的后半（owner 各步骤的分步计时）、第 5 条（arena 与容量×状态大小计内存）、第 6 条（预分配零分配）、第 7、8 条（有效提交提前量、迟到观察单列）。这些都是 P5 与 R6 的量。

## 7. R4：训练到单 DLL 的最小闭环

### 7.1 训练算法也要成为任务输入

“两层64 MLP”没有规定训练闭环。建议先实现最小可复核的 return-to-go 回归：

1. 只在 train 环境采样起点；起手、爆发前后、长停手、双目标、失败恢复和中途接管都有覆盖，不只在旧策略轨迹上采样。
2. 高预算新求解器滚动选首动作、观察 outcome、继续整场；教师只是预算更高，不能读环境 future seed/script。
3. 同一状态多次独立完整续跑，标签为未来事件收益的均值，记录方差、rollout 数、教师版本/预算、截断原因。真实战斗结束为 terminal；预算截止是 truncated，不给零尾回报。
4. 初始 V=0 的搜索仅用于采样启动。保留固定小题，证明它能看到牺牲即时收益换未来收益的动作，避免自举永远停在短视数据分布。
5. 一轮 teacher 用冻结的旧 V，生成完固定 dataset 后拟合候选 V；不能生成一半时偷偷换标签模型。
6. validation 先看保存后的候选，按冻结规则选择；不能用训练 loss 或“比当前网络的自身预测更高”作为策略提升证据。
7. 重新载入选中 bundle，跑完整闭环 validation；模型哈希必须与之后嵌入 DLL 的完全一致。

**R4.1 进展（已落盘）**：第 3 条要求的四件东西里三件已进类型层——"截断原因"是 `PlanEpisodeTermination` 七档，"rollout 数"与"方差"是 `PlanTeacherLabel.RolloutCount` / `ReturnToGoVariance`，合并算术在 `PlanTeacher.Aggregate`（**样本方差，除以 n−1**；n=1 时是 `NaN` 而不是 0，因为 0 是"每次都一模一样"那个强得多的断言）。"教师版本"**没做**：`PlanTeacherLabel` 上没有版本字段，`EnvironmentHash`/`ModelHash` 折在 `Versions` 里但没进标签。第 3 条最后半句"真实战斗结束为 terminal；预算截止是 truncated，不给零尾回报"是这一轮的核心：`Classify` 有六个输入分支，其中最容易写错的是"搜索很干净地穷尽了、但它穷尽的是一个提前钉死的窗口"——那时所有既有读数都正常，唯一的证据是"这个窗口早于战斗终点"，因此判据**必须用调用方给的起点**而不是 `PlanOracle.Solve` 内部收紧过终点的那份。实测六格课程 `terminal=0`（视界 600–20000ms 全早于 60000ms 战斗终点）。

**仍未做**：第 2 条"滚动选首动作、观察 outcome、继续整场"是 R4.3 的事；本轮的 `PlanRollingTeacher` 只是把终止档逐段合并，仍然是**在同一个起点上分多段搜索**，不是真的"打一场、观察、再打下一场"。第 5 条"一轮 teacher 用冻结的旧 V"也没动——`BardPlanningKernel.EstimateTerminalValue` 至今返回 `NaN`（非末端），所以自举的 V 从哪儿来仍未定。

训练任务书必须补齐：激活函数、是否含 bias、loss、优化器、学习率/批量/epoch 上限、梯度裁剪、早停指标、标签尺度、缺值编码、归一统计来源、模型初始化 seed、训练算力/时间上限。上述超参可由 validation 选择，但搜索空间和预算先写下；不要求在线 BCL 推理就必须手写所有训练库。

### 7.2 特征与数值一致性

- 固定特征名/顺序/维度/单位与正常范围；所有归一统计只用 train。未知 mask 与数值分开，禁止 NaN 进入网络。
- 覆盖资源、复唱、状态剩余与快照、速度、目标实例及寿命/可伤害窗口、控制/义务、在途动作、允许的未来信息。不能只统计状态数量。
- 多目标槽排序必须稳定且不依赖 report/actor 原始编号；超过最大目标容量明确策略与截断标志，不能只取第一目标而静默丢收益。
- 目标交换/编号重命名测试、同即时威力不同后果测试、unknown 与 known-zero 测试、时间单位 ms/s 测试必备。
- 训练导出的 float 权重与包内 BCL 推理用黄金向量对账，含极值/缺值/饱和；明确数值容差、求和顺序和 tie-break。不承诺不同 CPU/JIT/SIMD 逐位等价，除非专门验证。

### 7.3 产物与一次性启动检查

bundle 除原计划字段外还应包含网络拓扑/激活、每个 tensor 的名称/shape/dtype、输入上下界、标签/损失单位、计算时钟/节点预算方案、适用补丁/等级/动作表域、编译来源与 dirty snapshot 标识。机制 hash 覆盖动态规则和事件顺序，不只动作表。训练来源等审计信息可放离线报告，不要求全部进入每帧运行状态。

导出/构建期验证完整性与保存重载推理一致；初始化只做必要的格式、维度、版本/特征、hash 和有限值检查。用一组参数化测试覆盖损坏或不兼容产物，统一预期为“报错，ACR 不启动”。不为每种错误设计恢复分支，不增加外部权重加载能力，也不推迟核心训练实现去完善异常体系。

包只嵌一个冻结模型，运行时不读任意权重文件、不现场训练。训练器/Simulator/实机适配调用同一 owner；相同完整输入、反馈顺序、节点预算、版本和运行条件下对比轨迹。不要只对首帧，至少跨过歌切换、120秒窗、失败重规划与战斗结束。

**R4.2 进展（已落盘）**：

- **§7.2 的"固定特征名/顺序/维度/单位"有了载体**：`src/AEAssist.ACR.Shared/Planning/PlanFeatures.cs` 是一张 68 维定序表（32 总览 + 4 敌人槽 × 6 + 6 自身状态槽 × 2），每个下标都是具名常量；归一统计（`PlanFeatureNormalization`，均值 + 尺度，尺度必须严格为正）**进产物**而不是散在代码里，于是"这份统计是不是只用 train 算的"有一个可以被检查的落点。未知量写 0 并置掩码位（10 个），**永远不写 NaN**——"unknown 与 known-zero 必须分开"这条在类型上就不允许混。多目标槽按 `PlanTargetId.LifecycleOrdinal` 插入排序，**不按 `ObjectId`**：报告与游戏分配的编号会变，按它排会让同一场战斗在重命名之后得到不同的特征行。超容量置 `FlagEnemiesTruncated` / `FlagSelfStatusesTruncated` 并把标志写进特征本身，而不是静默丢。
- **§7.2 的"黄金向量对账"有了双向判据**：`PlanGoldenVector` 带上 `Kind`（`Sample` / `Saturated` / `MissingInput` / `Zero`），加载时**强制要求** `MissingInput` 与 `Saturated` 各至少一条。理由写在类型注释里：只拿一批正常样本对账，会让"掩码全置上时数学上仍然对"这种情形从来没被走到过。容差是**装载环境声明的**（`PlanModelLoadEnvironment.GoldenTolerance`），产物自报的那个只做追溯——否则一份把容差写成 `1e9` 的产物可以自证清白。
- **§7.3 的产物清单逐条落地**：拓扑与激活（`HiddenCount` / `Activation`）、shape（由 `PlanMlp.WeightCountFor` 唯一决定，不逐 tensor 存）、输入上下界、标签单位、计算预算与节点预算、事实/机制哈希、来源与 dirty 快照标识，全部是 `PlanModelBundle` 的字段且**全部进内容哈希**（规范串逐字段显式列出，漏一个字段的后果是"改了它但哈希不变"）。保存/重载用 BCL JSON，浮点走 `R` 往返格式；**非有限值连落盘都做不到**——BCL 默认拒写 NaN，而这条成立的理由不是我们写了检查，是**没有**打开 `AllowNamedFloatingPointLiterals`，`ANonFiniteWeightCannotBeSerializedAtAll` 让"有人顺手加上那个开关"变成一次红灯。
- **§7.3 的"统一预期为报错、不为每种错误设计恢复分支"落成了类型**：`PlanBundleRejection` 十档，每档只对应一种处置（重新导出 / 重新训练 / 修归一化 / 补事实 / 查代码缺陷），而**控制流只有一条**：`PlanModelBundleLoader.Load` 抛。`PlanBundleVerdict` 这个"可被忽略的返回值"只用于参数化测试逐条核对拒载原因，生产入口不给调用方"尽力而为地读下去"的机会。

## 8. 五原则补充：避免奖励错误行为

- **对齐**：分母包含所有本应评估的高威力动作机会；必须同时报动作数/漏用/伤害，不能少打一半只留下窗内动作。爆发缺失率按真实速度、资源、插槽与已知约束计算；计算器不能调用被测策略来决定“本来应该打几发”。
- **空转**：按真实共享复唱和充能积分；贤者歌减充能不能用静态 cooldown 反推。参考侧不可观测时，不能以模拟器的精确值对比人类近似值并给同等级结论。
- **DoT**：先冻结“有挂 DoT 收益的机会”定义。刚出现且极短命的 add 若无回本机会，不应机械要求95%；不能让 AI 自己决定哪些目标不算分母。黑名单/控制禁用、短寿命/无敌边界分别记原因与全量伤害代价。
- **快照净收益**：比较刷新与不刷在同状态、同环境下的增量，含被替代 GCD 与未来跳数；不能只看倍率提高。未知快照就 UNKNOWN，不用裁剪秒数替代净收益。
- **资源与 proc**：按状态实例区分覆写、到期、正常消费；晚一帧消费不是“浪费”。同时跟踪资源溢出、被迫转换、目标无效与控制原因，不能一条总浪费数覆盖所有。
- **Army/Muse**：新规则要统一技能/评价文档。当前[评价定义](<../ai-acr/evaluation.md#L120-L157>) 以逐帧有效 GCD 积分，技能说明仍有整段剔除口径；重构时同步，不能选择更容易过门的分母。
- **控制与安全**：分别报自动候选违规、被宿主拦截、实际非法请求、真实执行违规。宿主拦掉所有错误动作不等于规划器合法；“请求被拒”也不自动等于用户控制违规。
- 每项记录 `required/evidenceKind/status/denominator/coverage/missingReason`；参考不可观测项可由预先指定的独立 probe/oracle 认证机制，但不能借此编造“Top20 均值”。

## 9. 建议的执行工作包与退出条件

每个工作包要求一个小提交或一组原子提交；不在一次任务里同时改数据 schema、搜索和评分器。下表中类型/命令名称是职责建议，需在 R0 工程落点表确认。

| 包 | 依赖 | 交付物 | 最小失败测试 / 退出证据 |
|---|---|---|---|
| R0.1 资产冻结 | 无 | 源码快照、60开发parse清单、缺失报告 | 同 report 多actor不算独立报告；dirty来源可追溯 |
| R0.2 数据契约 | R0.1 | manifest、EnvironmentSpec、known/provenance、离线audit | hash错/混代/unknown补零/跨split复用拒绝 |
| R0.3 计分统计 | R0.2 | effective damage、required metric、CI/seed算法 | 手算分解、临界0.98/1、重复seed、聚类配对反例 |
| R0.4 任务边界 | R0.1–3 | 文件owner、公共接口、删除清单、未决决策表 | 每个必测项有证据来源和负责阶段；不靠“后补”关闭 |
| R1.1 机制接口 | R0.4 | 共享状态/事件/转移与源码链接矩阵 | 时间推进与动作都计reward；类型身份无冲突 |
| R1.2 随机与信息边界 | R1.1 | 正确采样、显式outcome、规划独立流 | 不同世界未来不改当前动作；手算期望与变异负控 |
| R1.3 逐parse环境 | R0.2、R1.1 | human证据复现与AI同环境适配 | 不白送proc、不重置CD、短命add/药/团辅不丢 |
| R1.4 外部认证 | R1.2–3 | strict fidelity、伤害校准报告 | 三副本99/95/95/100关键映射；未测不得通过 |
| R2.1 投影 | R1.1、R0.4 | 字段矩阵、unknown构造、中途接管 | 冷启动与中途输入同样不编造；history gap可见 |
| R2.2 协议与宿主补口 | R2.1 | owner/token/attempt/倒计时接线 | 双lane仅一个动作、混目标反馈、强制抢占、暂停重载 |
| R3.1 搜索正确性 | R1.1–2 | 事件MPC、统一G+V、状态结果 | 被动收益、合法性、截断、非预知oracle对照 |
| R3.2 时间与容量 | R2.2、R3.1 | compute clock、arena、预算/活性报告 | 静止虚拟时钟仍能截止；高压帧p99/max、无方案率 |
| R4.1 教师数据 | R1.4、R3.1 | 完整续跑标签与来源/方差 | truncated不冒充terminal；教师不读未来 |
| R4.2 训练与导出 | R4.1 | 固定特征MLP、训练配置、冻结bundle | 保存/重载黄金向量；NaN/hash/shape拒载 |
| R4.3 唯一生产与删除 | R2.2、R3.2、R4.2 | 默认新owner、嵌入DLL、旧决策移除 | 三宿主同输入轨迹、旧决策零生产构造/调用 |
| R5 完整认证 | R1.4、R4.3 | 每副本×parse×seed与独立认证报告 | 主门+五原则全过；required UNTESTED即非0 |
| R6 受控实机 | R5 | 同构建木桩/副本、延迟恢复/控制证据 | 独立实机报告，不由模拟器结论推导 |

可以并行的只有明确分界：R1.1 完成后 R2.1 与 R1.2/1.3 并行；早期用合成小世界做 R3 性能可行性探针。任何正式训练成绩必须在 R1.4 认证过的冻结世界重跑。R2/R3 用测试装配接线不等于允许未认证模型在用户实机自动执行。

## 10. 删除清单、CI 与执行纪律

### 10.1 删除不是按目录通配

- 逐符号列“保留/改造/删除/仅测试”，包括旧 beam/decision/rollout、Window/Song、10维/Prices/Utility、固定自动起手、CLI flags、UI options、默认设置、资源与文档。
- 不要因为删除诗人自动起手就删宿主通用 Plan/Sequence 能力；用户手动序列按 §5 权限处理。
- 行为测试按价值迁移：用户控制、真实机制、安全边界、失败恢复继续保留并转向新链；只锁旧策略输出的快照才删除。不能删红测试来宣布旧链退出。
- 新旧策略不得同时可选，不能藏 research/compat 开关作为生产 fallback；过渡分支可保留未接入旧源码直到新链可编译。
- 旧 schema 明确拒绝；有意义的用户控制白名单式迁移，未知 key 报错/诊断，不能遇旧设置就默认全开。
- 删除验证同时看源码引用、DI/构造图、嵌入资源、CLI help、UI schema、本地化键与部署包；仅 grep 一个类名不构成唯一链证明。

### 10.2 CI 分层及命令规范

当前 [CI](<../../.github/workflows/gate.yml#L107-L145>) 的 KPI 路径没有新 strict gate，不能沿用 exit 0 当目标达成。

建议待实现的命令面职责：离线数据 audit、机制 fidelity、teacher generate、value train/export、paired eval/certify、runtime perf。统一一个 CLI，但不要把全部实现继续堆成一个巨型 Program。

- 快速门：schema/分组/信息边界/手算oracle/负控/模型拒载/单owner/契约面/最小轨迹。
- 夜间门：冻结数据全目标保真、多seed完整战斗、训练可复现 smoke、完整数据/模型证据。
- 指定硬件门：Release 真实链路热路径、高压重规划、内存、尾延迟和有效提交提前量。
- `0` 仅表示该命令声明的门全部通过；必测失败或必需证据缺失为 `1`；用法/无效参数或格式错误为 `2`。可区分 invalid input 与 missing required dataset，不能两种都伪装 skip。
- PASS/FAIL/UNTESTED/NOT-APPLICABLE 四态；N/A 必须来自冻结适用性规则，未声明来源或无分母通常是 UNTESTED。
- 每条报告带构建、模型、数据、世界、solver、schema、split、阈值版本与原始逐行结果；工具不可因报告文件已存在就当本次运行成功。
- 离线 gate 不隐式下载、拟合、重定阈值或选模；nightly 训练产物也不能自动替换发布 DLL。
- 真机采数必须显式授权并先做只读观测；不让执行模型因为 R6 标题自动开战或提交动作。

### 10.3 给低能力模型的任务卡模板

```text
任务ID / 只解决的问题：
前置契约与精确输入版本：
允许修改的文件/符号：
禁止触碰的边界与旧功能：
输入 -> 输出（含失败状态、单位、已知性）：
先写的失败测试（含手算数值/外部证据）：
实现步骤（最多5–8步）：
验证命令（确实存在，注明配置与Platform）：
通过标准（机械判断，不写“基本可用”）：
产物路径与hash：
未测/排除/偏离：
后续任务需要消费的接口：
```

强制纪律：

1. 不明确的统计、机制或控制语义先回报，不能凭常识补值。
2. 先写会红的例子再实现；变异测试必须真的改变关键行为并让断言失败。
3. 不为“过测试”同时改被测实现、参考值和阈值；更改外部事实要附证据与独立审查。
4. 不以编译成功替代行为通过，不以同源一致替代真实性，不以模型文件存在替代部署闭环。
5. 不提前扩大第二职业、策略网、自动移动、真实队友行为模型等范围。
6. 一项退出条件未满足就保留未完成；不能把缺口移到后阶段同时写本阶段完成。
7. 整合主计划时，原规划归档、新主计划唯一、评价/契约/AGENTS/技能/CI 同步；本 review 附录不自行执行归档或重命名。

## 11. 本轮建议的最终批准条件

**方向批准，实施前有条件批准：**先完成 R0 的定义与离线资产审计，尤其是 §3.3 人类参考语义、§3.5 伤害认证、§3.6 统计规则和 §5 执行协议。允许用小型垂直切片验证机制/投影/计算预算，不允许把它标成完成 R1–R5。

最终声明应拆开发布：

- 固定开发基准上的模型内效果；
- 通过外部机制/伤害认证后的固定基准效果；
- 独立未见报告上的效果及其实际泛化范围；
- 同构建实机安全与时序验证。

这四项可以有不同状态。任何一项通过都不能替代其余三项；更不能把“超过选定 Top20 轨迹均值”写成“已经超过所有 Top20 玩家”。

## 12. 执行进度（2026-10-30）

逐包状态。**只有退出证据真的拿到才算完成**；门没关闭的包写成"已交付但门未闭"，不进 `Top20BoundaryTests.CompletedStages`。

| 包 | 代码 | 门 | 说明 |
|---|---|---|---|
| R0.1–R0.4 | 已交付 | 闭 | 资产冻结、manifest/EnvironmentSpec 契约、计分统计、owner 与边界 |
| R1.1 | 已交付 | 闭 | 共享状态/事件/转移与源码链接矩阵；`PlanSharedTypeIdentityTests` 钉类型身份；边界契约"DoT 刷新不重置相位、逐目标实例快照"那一格由 `BardRewardTests.PerTargetSnapshotsAreIndependentAndTheTickPhaseIsGlobal` 补上（逐目标独立 / 未知不补 1.0 / 相位全局，两处变异验证） |
| R1.2 | 已交付 | 闭 | 语义键采样替代 4/5 与 EveryNthUse；世界与规划两份采样逐键对拍 |
| R1.3 | 已交付 | 闭 | 逐 parse `EnvironmentSpec`：`worldFacts` 与 `policyForecast` 分栏，缺项逐维命名 |
| R1.4 | 已交付 | **未闭** | 严格匹配器 + 认证门已实装并出读数；三副本 recall **95.3 / 95.4 / 92.4 %**、precision 91.7 / 98.1 / 95.7 %，判据 99 %。recall 涨了一截是因为找到了真因：`ProcScriptDeriver` 记的序号是"记录里第几发 GCD"，世界只给**成功提交**的 GCD 推进 `_weaponUseCount`，重放每漏一发此后每个鹰眼序号就整体前移一位（`HawksEyeLookbackGcds = 12` 只吸收 1 位以内）；现在按"前 k 条记录 GCD 里世界接受了几发"重推脚本并重放，最多 3 轮、只接受数增加才采纳。`key-buffs-beyond-141` 已由 `UNTESTED` 转**实测 FAIL**（**75.4 / 69.9 / 67.1 %**，判据 95 %）——日志侧区间读取器原先只认 141 与三首歌，放开到全部建模自身状态后这些状态才有分母；`critical-mapping` 也由 `UNTESTED` 转**实测 FAIL**（94.8 / 89.1 / 77.0 %，判据 100 %）——世界侧原先只记 DoT 跳、日志侧只收 DoT 伤害，两处补上后这一项才有分母；配对锚到 cast 时刻（`damage.timestamp` 比 `cast` 晚 533–1955 ms），药与自动攻击在 detail 里显式排除，`gaugeupdate` 因 `sourceID` 全为 `null` 仍无法判定归属。`dot-windows-main-target` 从 73.7 / 86.0 / 74.2 % 涨到 **84.4 / 91.3 / 74.2 %**（判据 95 %），仍未达标但修掉了那一半"整段后段没有世界跳"：世界的 DoT 从**施加时刻**起算 45 s，而日志里 DoT 的起边比产生它的 `cast` 晚（新鲜 `applydebuff` 实测滞后 1 241–1 332 ms，262 对样本 p50 = 1 292 ms），于是世界总比日志早到期；`Iron Jaws` 的 `RefreshOnly` 那一发 3560 只要落进"世界已到期、日志还没到期"的缝里就既不铺也不续，此后整场再无 DoT（实测 `fQrtxmF2LpcKJYPj-f4`：世界 382 149 到期、日志 382 759 移除、3560 在 **382 359**，因此丢掉 138 秒 DoT）。**修法**：世界记下"最近一次到期移除的状态 id/目标/时刻"，`ShouldApplyStatus` 在**刚刚到期**且距移除 ≤ `RefreshOnlyGraceMs = 1_900` 时也判挂着。**不重开 §29.5**：`_expiredStatusId` 只在"真挂过并到期"时写，从没挂过的 DoT 仍判 false；语料支持这个形状（31 份 parse 383 发 Iron Jaws，挂在时 374 发中 363 续、11 铺；真正缺失只有 9 发）。测试 `B1aSemanticsTests.IronJawsStillRefreshesADotThatOnlyJustExpiredButNeverInventsOne` 两个方向都钉（宽限改 0 ⇒ 红；`RefreshOnly` 短路 ⇒ 红）。**剩下的是多目标**：m2s 停在 74.2 % 而 `world/log ticks` 已是 105.3 %（世界比日志多跳），51.2 % 的窗口算 off-target，归 `dot-all-targets`。这一条又查过一次，成因已经钉死并撤回了一个看似有效的改法：m2s 是**两个 boss 交替上场**（`actors.json`：`id=12 Red Hot` / `id=18 Deep Blue`），单目标重放结构上表达不了它——actor 12 从 89 570 起不可选中、152 836 才回来，期间 DoT 挂在它身上照跳（实测全语料 21 份 parse、9 897 条 DoT 跳里 **657 条（6.64 %）落在该目标不可选中区间内**）。所以"目标不可选中就没有这一跳"是**错的**前提：照它把窗口截断能让读数涨到 92.9 / 95.5 / 95.5 %，代价是每份 parse 丢 20–40 条真实日志跳（`logTicks` 4720 → 4558），那是改分母（[negative-results.md](../ai-acr/negative-results.md) §21）。时间轴 json 那两段窗口本身没错，它覆盖的是"两个都不可选中"。m1s 那条也查过了（[negative-results.md](../ai-acr/negative-results.md) §22）：27 份 parse 确实共享一段 Boss 离场（交集 `[68807, 113652]`，长 44 845 ms），全语料 19 265 条 DoT 跳落在其中 **0 条**（与 m2s 相反）；但给它补全局 `untargetable` 段会让 **cast recall 7349 → 6811（−538 发）** 而 dot 一分不涨（484/530 → 484/530）——因为那 44.8 秒里诗人打了 8 346 发（占 7.05 %）在 add 上，全局段把 add 一起关掉了。`segments: []` 不是漏填：`evidence` 的判据是"连续 GCD 空档"，而 Boss 离场期间没有空档。真正缺的是**逐目标在场区间**（`targets` 的 `SpawnMs`/`DespawnMs`），同样卡在"重放是单目标结构"上。**要动它得先让重放支持多目标。****`key-buffs-beyond-141` 的两条主缺口已定性**（**m1s 69.9 %，判据 95 %**）：原先说 `3861` 是"时长病"**不成立**（那条探针读错了口径）。真正的根因是**发放通道的键**：`HawksEyeAfterWeaponUse` 按全局武器技能序号声明，而世界只给成功提交推进它，重放漏一发就整体前移一位。**已换成逐发通道**（`(动作 id, 该动作自己的第几次成功提交)`，`SimulatedProcScript.HawksEyeAfterActionUse` + `DeriveHawksEyePerAction`），三场 `3861` 280/308/308 → **442/539/508**，cast-recall 94.7/94.1/91.1 → **95.4/95.4/92.4 %**；消融（逐发分支短路成 `false`）逐位回到基线。同时纠正一条**错误归因**：`AGENTS.md` 里"日志时刻换算出的序号常落在没有 proc 声明的动作上"是错的——946 段锚点按动作分布恰好是 `{16495×784, 3560×81, 7406×32, 25783×28, 7407×21}`，正是满级全部五个 `Proc: HawksEye` 声明源（[negative-results.md](../ai-acr/negative-results.md) §23）。**"把起边锚到某处"那一族仍未成立**：`OrdinalBefore` 两版把 `7409` 未匹配从 150 翻到 317/328，锚到最近 proc 源那版 `3861` 308→298（§19、§19.4）；回看窗口的**宽度**也不是杠杆（关掉 recall 掉到 91.5 %、放宽到 24 格只换 0.3 点 recall 却把区间准确率从 32.5 % 压到 30.1 %，§19.1）。**下一步是逐发键上的配对**：`3861` 仍是 442/667 = 66.3 %、539/946 = 57.0 %、508/932 = 54.5 %，而数量已经对上（m1s `log n=946 / world n=972`），差在 `missing=393 / extra=436` 与时长（`logDurationP50=2494` vs `worldDurationP50=2623`）。容量不是瓶颈：20 份 parse 里记录下来的 proc 源 GCD 共 2 760 发，日志新开区间只有 946 段。**同轮还挖出一个真缺陷并对齐修掉**：`AlignProcScript` 的收敛判据比的是 `ScriptedGrantCount`（数量），而对齐改的是**序号**——12 格回看会把计数补回同一个数，于是"数量相同、序号不同"这个**最常见**的情形被当成已收敛，函数直接返回对齐前那份脚本，对齐静默不生效（实测只差 1 发 `cast`、1 条 `3861` 区间，没有任何东西会红）。改成比序号集合（`IsSameProcScript`）后 `7409` 未匹配 150→149，回归测试 `TheAlignmentConvergenceComparesOrdinalsNotGrantCounts` 钉这个形状。`2692` 是供给病（`16496`/`25784` 各 165 发、日志 `2692` 正好 165 次施加，严格 1:1；世界只挂 92 次）。（按 canonical run 计，不是去重聚合）给出**两个**成因：165 发绝峰箭模板里世界只接受 **107** 发，而接住的 107 发里只有 **69** 发是 `SoulVoice ≥ 80` 时打出的。所以"根在诗心产出少"的单因结论不成立。被拒那 58 发的**原因已由逐动作探针纠正**：GCD 侧几乎全是"缺 buff"（`7409` 18 条报"前提不满足：身上有状态 3861 或 128"），"当前不就绪"只剩 oGCD 个位数——早先"58 发被 GCD/动画锁拒"的说法是只盯 `16496` 单条动作混读出来的（[negative-results.md](../ai-acr/negative-results.md) §19.5）。同一轮的 `GCDSPREAD_PROBE` 也否掉了"固定中位数 GCD 带偏节奏"：被拒 GCD 的 `remaining` 几乎全为 0。 |
| R2.1 | 已交付 | 闭 | 投影起点换成 `EmptyUnknown`；`CombatEndMs` 与 `PlanningHorizonEnd` 分离（`PlanScoringWindow` 显式裁剪并报 `IsTruncated`）；29 字段五列矩阵（契约 `brd-projection-v1.md` + `BardProjectionMatrix.Rows` + 17 条测试）；`GcdRemainingUnknown`/`AnimationLockUnknown` 两个显式未知位；自身状态表、敌人状态表、复唱层数、在途动作首次真正投影 |
| R2.2 | 已交付 | 闭（协议层） | §5.4 两条宿主回归：`AttemptLedger.FindMatchingAttempt` 精确目标优先、唯一缺目标才通配；`RecordTerminal` 从同一 attempt 已有终态继承 `EffectiveAtMs`（两条记录保留、不合并——`OccurredAtMs` 与结算时刻是两个事实）。§5.5 四条旧缺陷：`BardObservation.Refresh` 按 `AttemptId` 折叠在途、删 `RecordGcd`（执行记忆只由真实提交推进）、`BardConstraintSource.ContributeMerged` 一次原子替换、`Owns` 按精确来源而非 `ai.bard:` 前缀。首动作 token：类型在 `src/AEAssist.ACR.Shared/Planning/PlanIntentToken.cs`，签发在 `BardPlannerBridge.TryReadFirstIntent`，消费在 `BardResolver.ResolveGcd` 的让路门；每帧重签、版本每帧 +1。另修一条 R2.1 遗留的真实缺陷：桥给内核的构造期视界原本是 `EventHorizonMs = 2000`，而内核把 `NowMs >= horizonMs` 当终止 ⇒ 战斗打过 2 秒后每个动作都判不合法、token 永远签不出来，**且没有任何读数报警**；现改成 `KernelHorizonMs = long.MaxValue`。测试：`AttemptLedgerTests` 3 条、`DecisionObservationTests` 4 条、`PlanConstraintSourceTests` 3 条、`PlanFirstIntentTests` 10 条 |
| R3.1 | 已交付 | 闭（搜索口径） | §6.1 的前四条缺陷全部修掉并各自配一条反例：① 推进边改走 `kernel.RewardOfTransition(node.State, default, advanced, ...)`（默认动作 `ActionId == 0`、`IsWait == false`，`DirectRewardOf(0)` 返回 0 ⇒ 恰好只剩被动），与 `PlanIndependentReplay` 同一表达式；② 动作边展开前独立过 `IsLegal`（`Apply` 比它宽松），`CandidateActions` 的 `out truncated` 不再丢弃；③ 到视界时 `LedgerScore` + `EstimateOf` 进比较，`Score` 仍是重放可复现的 ledger 数、`EstimatedTotal` 才是比较分（`ComparisonUsedEstimate` 区分）；④ 深度到顶与前沿空分别归因为 `Depth`/`Capacity`/`InformationGap`，不再无条件报 `Exhausted`；两条边的排序分共用 `RankOf`（旧实现差整个 `V(start)`）。新增 `PlanFeasibility`（`Feasible`/`ProvenInfeasible`/`Unknown`）与 `PlanSearchTruncation`（`None`/`Candidates`/`Depth`/`Information`），`PlanSearchStopReason` 新增 `Capacity`/`InformationGap`，`Result.IsComplete` 改成 `StopReason.IsComplete() && DomainComplete`。测试 `test/AEAssist4.Planner.Tests/PlanSearchCorrectnessTests.cs` 9 条（自写 `ScriptedKernel` 逐项注入缺陷形状，手算 6000 / 7500 / 100 / 50 等判据）；**分辨力逐条验证**：把四处改动改回旧写法，对应测试各自转红（6000→0、100→10000、叶值→"方案无动作步"、截断位→`Exhausted`）。`AEAssist4.Planner.Tests` 712 条 / Failed 0 |
| R3.2 | 已交付 | 闭（时间与容量半项） | §6.5 的时钟那一半：新增 `src/AEAssist4/Framework/Services/IComputeClock.cs`（与 `IClock` **分开**的服务），`Clock` 同时实现两个身份、`ServiceRegistrar.AddCore` 里两行手工映射把它们指向同一实例（`[Service(typeof(X))]` 只能表达一个服务类型），`CombatRoutineClockProvider` 的构造参数从 `IClock` 改成 `IComputeClock` —— **这是缺陷的实质修复点**：模拟器把 `IClock` 整体换成只随 `world.Advance()` 前进的虚拟时钟，于是预算在一次 `Run` 内部读数恒定、`PlanDeadline.IsExpired` 恒假、`Deadline` 结构上不可达。生产入口 `BardAiRotationEntry.CreatePolicy` 因此可以重新接上 `Clock = host?.Services.Get<ICombatRoutineClock>()`，并补出读数消费者（`PlannerLoopEnabled` / `PlanAttempts` / `LastPlanBudgetExercised` / `DeadlineStops` / `LastPlanIsComplete`，桥 → resolver → policy 三层转发）。同时修掉 `Result.Feasibility` 的判据（`IsComplete` 而不是 `DomainComplete`——"三个维度都没截断"与"搜到穷尽"是两件事，一次因到点停下的搜索会对空方案报 `ProvenInfeasible`），并给 `Run`/`GreedyDiveForSeed` 加**节点预算**（`nodeBudget`，与时钟预算正交：节点预算可复现用于对账、时钟预算测实时性；撞上报 `NodeBudget`）。测试：`ComputeClockTests` 3 条 + `ClockPrecisionTests` 的反射钉子 + `SimulatorEnvironmentTests` 的对照改写；**变异已验证**（provider 改回 `IClock` 时两条同时红）。基准：`replan high-pressure frames` 档（真 `BardPlannerBridge` + `BardObservation` + 60fps + 真计算时钟），高压帧 p99 **0.89 ms**、max **2.20 ms**、无方案率 **0.03%**；`Markdown` 加 `Max` 列与 Heavy 表；`B/frame` 与环境速度强相关，已明确排除出分配门禁 |
| R4.1 | 已交付 | 闭（标签类型层） | §7.1 第 3 条"真实战斗结束为 terminal；预算截止是 truncated，不给零尾回报"现在有可编译载体：新增 `src/AEAssist.ACR.Shared/Planning/PlanEpisodeTermination.cs`（七档 + `IsTerminal`/`IsTruncated`/`IsKnown`/`Combine`/`Describe`/`Classify`），`PlanTeacherLabel` 加 `Termination`/`RolloutCount`/`ReturnToGoVariance`/`IsTerminalSample`（后者的默认值是 `Unknown` 而不是"战斗打完了"），`PlanTeacher.Aggregate` 做多 rollout 均值与**样本方差（除以 n−1）**，`PlanRollingTeacher` 逐段合并终止档，`PlanSample` 把 `Termination` 带进契约样本并在 `Validate()` 里加两条判据（`Oracle` 必须说清窗口怎么结束；声称真终局的样本末端补偿必须为零）。`Classify` 的判据**用调用方给的起点**，不用 `PlanOracle.Solve` 内部收紧过终点的那份——用后者会让 `HorizonReached` 永远不可达，而那正是本仓已经错过一次的"干净地穷尽一个提前钉死的窗口"的形状。测试 `test/AEAssist4.Planner.Tests/PlanTeacherTerminationTests.cs` 13 条全绿，四条判据各做过正反变异验证；`teacher-labels` 每格新增 `terminal=`/`truncated=`/`term=` 三列，六格实测 **terminal=0**（视界 600–20000ms 全早于 60000ms 战斗终点） |
| R4.2 | 已交付 | 闭（模型产物层） | §7.2/§7.3 的产物层：新增 `src/AEAssist.ACR.Shared/Planning/PlanFeatures.cs`（**定序特征表** 68 维：32 总览 + 4 敌人槽 × 6 + 6 自身状态槽 × 2，配 10 个未知位掩码；目标槽按 `PlanTargetId.LifecycleOrdinal` 排序**不按 `ObjectId`**，超容量置截断标志并写进特征；自身状态按剩余时间降序、同剩余按 `StatusId` 升序，选择排序不分配）、`PlanActivation.cs`、`PlanMlp.cs`（固定拓扑单隐层，权重规范顺序 = 隐层行优先 → 隐层偏置 → 输出权重 → 输出偏置，`WeightCountFor` 由拓扑唯一决定；前向纯标量循环、预分配 scratch、**不做归一化**——归一化藏进前向会让"训练与推理各归一一次"完全看不见）、`PlanGoldenVector.cs`、`PlanFeatureNormalization.cs`（尺度必须严格为正：0 会让 `(x−mean)/0` 把整行污染成 NaN，症状是"输出恒为 NaN"）、`PlanModelBundle.cs`、`PlanModelBundleLoader.cs`、`LoadedPlanModel.cs`、`PlanBundleVerdict.cs`、`PlanModelBundleSerializer.cs`。**判据收敛到一处**：第一版把版本/形状/有限性校验写进 `PlanModelBundle` 构造器，于是装载器里那些分支永远执行不到（"看起来在检查、实际是装饰"），已返工成构造器只保存、`PlanModelBundleLoader.Inspect/Load` 是唯一判定者、`LoadedPlanModel` 是唯一可估值产物（构造函数私有）。十档 `PlanBundleRejection` 每档对应一种处置；`Load` 抛而不返回可忽略值。黄金向量**由导出时那个前向算出**（不是手写期望值），因为手写的验的是"我以为前向是什么"、导出算的验的是"包内那条与训练器那条是不是同一条"；加载时强制要求 `MissingInput` 与 `Saturated` 两类各至少一条，容差用**环境声明的**而不是产物自报的。保存/重载用 BCL JSON（`R` 往返格式），非有限值连落盘都做不到（BCL 默认拒写 NaN，**没有**打开 `AllowNamedFloatingPointLiterals`）。测试 `test/AEAssist4.Planner.Tests/PlanModelBundleTests.cs` **24 条**全绿，五处判据（归一秒度、黄金不符、出处为空、黄金类别覆盖、隐层宽）逐条做过正反变异验证；`AEAssist4.Planner.Tests` **749 条 / Failed 0** |
| R4.3 | 已交付 | 闭（唯一生产半边 + D3/D4 两条 opt-in 叶子层已删） | **R4.3 之前的确切缺口**：`PlanFirstIntentGate.Route` 在 token 归属本 lane 时返回 `PlanLaneRouting.Own`，但两条 lane 都没有消费它——`BardResolver.ResolveGcd` 只问 `MustYield`（让路是否定式的），"该出哪一手"仍由 `_decision.Select(...)` 的束搜索各算一次。于是协议只在"首动作是 oGCD"这一种情形下看得见效果。本轮把 `Own` 接上：`BardResolver` 新增 `TryResolveFirstIntent`（token 的机制动作 id → `BardAction` 的唯一翻译点，四道递进拒绝：包不认识的动作、tag 不匹配、目标当帧不可打、安全门）与 `FindTarget`（只在当前目标 + 两个焦点里按 `ObjectId` 找**观测层的真 `BardTarget`**，不凭投影伪造——DoT 剩余只存在于观测层，伪造会让"复活后不重上 DoT"的门读到 0 剩余而失效）；`BardPlannerBridge.TryResolveTarget` 只把 `PlanTargetId` 换成 `ObjectId`，不造目标。两条 lane 各新增一个 `Own` 分支，命中时置 `LastGcd/OgcdFromFirstIntent = true` 且 `LastGcd/OgcdScore = NaN`（**没经过搜索就不许报搜索分**）。新增读数 `LastIntentRejectReason`（`unknown-action`/`wrong-lane-kind`/`burst-switch-held`）：首动作被拒时两条 lane 都静默退回搜索，症状是"方案说先打 X、实际打了 Y"，而这三类原因的处置完全不同。契约 `docs/contracts/brd-top20-boundary-v1.md` 的 `唯一链` 行改 `R2.2 / R4.3 / PASS`。**删除侧本轮也动了**：按同一份契约的删除清单移除了 D3 影子价格与 D4 续期价值两条 opt-in 叶子层——`BardPrices` / `BardUtility` / `BardUtilityFeatures` / `BardUtilityActionFeatures`、训练器 `Prices/`（4 文件）与 `Utility/`（6 文件）两个整夹、`PriceCommand` / `UtilityCommand`、`PriceFitTests` / `UtilityTests`，以及 `--prices*` / `--utility*` / `eval prices` / `eval utility` 全部开关与 dispatch。选这两条是因为生产默认 `null`、CI 从不运行、负结果已落盘（D3 留出 −1.98 %，D4 两轮 −6.912 % / −6.608 %），删完叶子表达式是字面量 `BardSequenceValuation.LeafScore(in roll, _horizonEndMs)`，与原 `Prices == null && Utility == null` 逐位相同。**旧决策主链一行未动**（约 1500 处引用，见下方边界段）。 | `test/AEAssist4.CombatRoutine.Tests/Bard/PlanFirstIntentTests.cs` 15 条（新增 `TheOwnedGcdLaneEmitsTheActionThePlanSays`、`TheOwnedOgcdLaneEmitsTheActionThePlanSays`、`AnActionIdThePackageDoesNotKnowFallsBackToTheSearch`、`APlanNamingATargetThatDoesNotExistIsNeverSigned`）；`BardResolver.TryResolveFirstIntent` / `FindTarget`；`BardPlannerBridge.TryResolveTarget` | **变异已验证**：两条 `Own` 分支各自改成 `if (false && ...)` 后，只有对应那一条测试转红；`TryReadFirstIntent` 的 `IsLegal` 门短路后 `TheBridgeRefusesToSignAnActionThatIsNoLongerLegal` 与 `APlanNamingATarget...` 双双转红。 |

R2.2 的"闭"只到**协议层**：§5.2 的那条唯一链有 token 的形状、签发点与消费点，而本轮之前**没有方案源**——`Step` 交出的下一状态被丢弃，选招仍是束搜索，`AdoptPlan` 只有测试在调。R3.2 把 `Clock` 重新接上（计算时钟 + 读数消费者），所以"回路上有读数"这句成立；R4.3 又把 `Own` 路由接上，所以"首动作 token 决定选招"这句现在也成立（两条 lane 各一条测试钉住）。但**方案源本身仍未接线**：`BardResolver.Refresh` 里 `_planning.AdvanceThroughOneEvent` 之后 `_loop` 交出的 `next` 仍被丢弃，token 只有在缓存里已有方案时才签得出来，而缓存里那份仍由 `RunPlannerLoop` 的搜索写入。

**2026-10-30 试过接上，不成立，已撤回**（`docs/ai-acr/negative-results.md` §20）。把执行档的 `next` 采用下来、让 `AdvanceToNextEvent` 让路之后，回路**一步也执行不了**：每帧该函数第一步是 `Project(...)`，把 `NowMs` 钉在本帧时刻，而缓存里的方案建在上一帧的锚点上、推进步是**绝对**时刻（实测 `adv->5900`，此时 `now=5650`）；`PlanExecutionLoop.StepAdvance` 用内核在当前状态重新导出下一事件（实测 `kernelNext=7650`，即视界本身），与 5900 不等即判 `LateArrival` + `StalePlan`，游标原地不动。读数 `attempts=20 adopted=20 steps=0 outcome=NeedsPlan reason=StalePlan`——`PlansAdopted` 每帧 +1 而 `StepsExecuted` 恒 0，**从读数上完全看不出异常**。

根因是**"每帧重新投影"与"方案跨帧存活"两个前提互斥**，不是接线位置的问题；调大 `EventHorizonMs` 也不解决（方案活得更久但仍每帧重建）。要真接上得先决定哪一边让步：要么让回路在同一帧内连续执行到追上时间，要么让投影在已有方案的视界内不重置 `NowMs`。**这是设计决定，不是一处 `if`**，所以缺口如实保留，代码注释里写明了原因。

这一轮唯一的正向产物是**读数转发**（已保留）：`BardPlannerBridge` / `BardResolver` / `BardPolicy` 各加 `LoopStepsExecuted` / `LoopProvisionalExecutions` / `LoopConclusiveExecutions` / `LastLoopOutcome` / `LastLoopReplanReason`。在此之前回路自己的 `StepsExecuted` 与出口档在包外**一个读者都没有**，缺口能藏这么久正是因为它不可观测。回归测试 `PlanFirstIntentTests.ThePlanLoopProducesPlansButItsStepsAreDiscarded` 钉住缺口的存在（含 `StalePlan` 这个指纹），它变红时先查清是"真的接上了"还是"方案都产不出来了"。

R3.1 的"闭"只到**搜索口径**：§6.1 前四条已修且有反例钉住，但两条边同尺度的**排序**正确性没有被测试覆盖——试过两次都做不出分辨力（预算充足时搜索是穷尽的，展开顺序不影响最终解；把 `RankOf` 改回旧写法后测试仍然全绿），于是那条测试被删掉，而不是留下一条永远会绿的假证据。**R3.2 已补上它缺的那个工具**（`PlanDeadlineSearch.Run(..., int nodeBudget)`），但排序敏感性测试本身**仍未写**——它现在可测，只是不在 R3.2 的清单里，留给 P5 或专门的正确性补丁。另有两处**未修**：`PlanValueInducedSearch` 里存在同一对缺陷（动作边减 `baseline`、推进边不减），它不在本轮清单内；第 5 条缺陷（每条边复制 `PlanStep[]`）有意留给 P5。

R3.2 的"闭"只到**时间**：容量那一半（arena、前沿/父索引/事件池/推理 scratch 全部计内存、满容量显式截断、稳态热路径零分配）没有动。实际读数：高压重规划帧 `B/frame` 约 175–180 KB，其中绝大部分是搜索每节点复制 `PlanStep[]` 与前沿堆扩容——那就是 P5 的量。此外**高压帧 max 2.20 ms 超过审查 §6.5 的 2 ms 验收线**（p99 0.89 ms 在线上），如实记录、未掩饰；要关掉需要把收尾路径预分配化。

R4.1 的"闭"只到**类型层**：§7.1 第 3 条那句"真实战斗结束为 terminal；预算截止是 truncated，不给零尾回报"现在有可编译的载体——
新增 `src/AEAssist.ACR.Shared/Planning/PlanEpisodeTermination.cs`（七档：`Unknown` / `CombatEnded` / `Died` / `HorizonReached` / `CapReached` / `BudgetReached` / `InformationGap`，加 `IsTerminal` / `IsTruncated` / `IsKnown` / `Combine` / `Describe` / `Classify`），`PlanTeacherLabel` 加 `Termination` / `RolloutCount` / `ReturnToGoVariance` / `IsTerminalSample`，`PlanTeacher.Aggregate` 做多 rollout 的均值与**样本方差（除以 n−1）**，`PlanSample` 把 `Termination` 带进契约样本并在 `Validate()` 里加两条判据（`Oracle` 必须说清窗口怎么结束；声称真终局的样本末端补偿必须为零）。

**判据为什么不能靠 `Confidence` 推**：那三档说的是"我有多信这个数"，`Termination` 说的是"视界之外还有没有未来"，两者正交。最容易错的是第三种形状——**搜索很干净地穷尽了，但它穷尽的是一个提前钉死的窗口**：`OptimalityProven` 为真、`CapReached` 为假、既有读数全部正常，只有"这个窗口早于战斗终点"这一个事实能说明末端那笔 0 是"我算到这儿为止"。本仓已在这个形状上错过一次（`PlanTeacher.ReplayTerminalValue` 曾把 `CombatEndMs` 钉在视界上，48 个样本 `tv` 全 0 而 `Validate()` 只查 `NaN`）。因此 `Classify` 的判据**必须用调用方给的起点**，不能用 `PlanOracle.Solve` 内部收紧过终点的那份——用后者会让 `HorizonReached` 这一档永远不可达。

**实测读数**（`teacher-labels` 六格，新增 `terminal=`/`truncated=`/`term=` 三列）：`MinimalVerifiable`/`BasicMechanics` 是 `term=horizon-reached=8`，`FullCycle`/`NonStandardResources`/`Disruption` 是 `term=budget-reached=8`，`Obligations` 是 `horizon-reached=1+budget-reached=7`；**六格 `terminal=0`** —— 课程里的视界（600–20000 ms）全部早于 60 000 ms 的战斗终点，所以一格终局样本都没有。这正是这个功能该报的东西：此前那六行只写 `usable=8`，看上去像"标签齐了"。

**测试**：`test/AEAssist4.Planner.Tests/PlanTeacherTerminationTests.cs` 13 条，全绿；`PlanTeacherTests` 既有 17 条不变。四条判据各做过**正反两侧的变异验证**——把 `ClassifyWindow` 的"窗口早于终点"分支短路成 `false` ⇒ `AWindowEndingBeforeTheCombatIsATruncationNotATerminal` 与 `TheRollingTeacherCombinesTheTerminationAcrossSegments` 双双转红；把方差从我写的 `/(n−1)` 改成 `/(n)` ⇒ 10000 变 6666.7；把 `Combine` 的 `Unknown` 分支短路 ⇒ 报 `CombatEnded`；把 `Validate` 的新判据短路 ⇒ `null`。

R4.2 的"闭"只到**模型产物层**：§7.2 的定序特征表、§7.3 的产物清单与拒载判据、以及"保存/重载推理一致"现在都有可编译载体，但**包启动接线没做**——`PlanModelBundleLoader.Load` 今天没有任何生产调用方，`BardAiPackageEntry.CreateRotation` 也还没有加载模型的路径。所以"一份坏产物会让 ACR 拒绝启动"这句话**今天不成立**，它需要的是 `CreateRotation` 里的一次 `Load` 加一次抛，那归 R4.3（唯一生产与删除）。

**两处刻意的设计选择，以及为什么**：

- **判据只能有一处。** 第一版我把版本/形状/有限性/归一校验写进了 `PlanModelBundle` 的构造器，于是 `PlanModelBundleLoader.Inspect` 里对应的分支**永远执行不到**——构造期已经抛了。那正是本仓反复禁止的"看起来在检查、实际是装饰"。返工后的分工是：`PlanModelBundle` 只保存字段（全部属性可空）、`PlanModelBundleLoader` 是唯一判定者、`LoadedPlanModel` 是唯一可估值的产物（构造函数私有，`internal Create` 只给 loader 用）。这么改的收益立刻可见：`PlanModelBundleTests` 里那些"断言 `Inspect` 返回 `Shape`/`NonFinite`/`Normalization`"的测试，在旧结构下会变成构造期抛异常而当场红——**于是那些分支不可能悄悄变成装饰**。
- **黄金向量必须是"导出时算出来的"，不是手写的。** 手写的期望值验的是"我以为我的前向是什么"；导出时算的验的是"包内那条前向与训练器那条是不是同一条"。后者才是会悄悄坏掉的那个——两份代码各自都自洽，合起来才错。加载时还强制要求 `MissingInput` 与 `Saturated` 两类向量各至少一条：只拿一批正常样本对账，会让"掩码全置上时数学上仍然对"这种情形从来没被走到过，而矩阵乘法最容易在饱和区算错。容差用**装载环境声明的**那个，不用产物自报的——否则一份把容差写成 `1e9` 的产物可以自证清白（`TheToleranceComesFromTheLoadEnvironmentNotFromTheBundle` 同时钉住了两个方向）。

**实测与变异验证**：`test/AEAssist4.Planner.Tests/PlanModelBundleTests.cs` 24 条全绿；五处判据逐条做过正反变异——把归一秒度判据短路成 `false` ⇒ `AZeroNormalizationScaleIsRejected` 转红；把黄金对账短路 ⇒ `AGoldenMismatchIsRejected` 与 `TheToleranceComesFromTheLoadEnvironmentNotFromTheBundle` 双双转红；把出处非空判据短路 ⇒ `AnEmptyProvenanceIsRejected` 转红；把必需类别循环改成空集合 ⇒ `AMissingGoldenCategoryIsRejected` 转红；把隐层宽区间判据短路 ⇒ `AHiddenWidthOutsideTheAllowedRangeIsRejected` 以 `PlanMlp` 的异常转红（说明该判据确实挡在构造之前，而不只是重复了它）。`AEAssist4.Planner.Tests` 从 725 条涨到 **749 条 / Failed 0**。

**仍未做**：训练本身没有动——`PlanLinearValue` 仍是 3 个特征（剩余时间、自身状态数、首目标状态数），新的 68 维定序特征表**只有生产侧的类型与编码，没有拟合器**；`BardTuning` 的 10 维删除也还没开始（210 处引用、49 个文件），按删除清单仍归 R4.3。契约 §7.1 末段点名的训练任务书（激活、loss、优化器、学习率、批量、epoch 上限、梯度裁剪、早停指标、初始化 seed、算力上限）**一个字都没写**——本轮只把这些选择做成产物里的字段（`HiddenCount` / `Activation` / `LabelUnit` / `ComputeBudgetMicroseconds` / `NodeBudget`），没有做任何"选哪一组"的实验。这是有意为之：先有可拒载的容器，再有往里装的东西；反过来做会让"训练得怎么样"与"产物合不合格"两件事在同一个未定型的地方纠缠。

**一处中途被推翻的做法**（记录，避免以后再犯）：我最初让 `ToSample` 把截断的 `Proven` 标签降级成 `HighBudgetTeacher`，想让"截断不冒充 oracle"。被既有测试 `TheTeacherProducesContractSamples` 立刻挡下（Expected Oracle / Actual HighBudgetTeacher）——**那是对的，而我的改动是错的**：一次在 600ms 窗口内穷尽的搜索确实证明了"在这个窗口内最优"，降级会让这个真实事实消失。等级回答"搜索得怎么样"，`Termination` 回答"窗口到哪儿为止"，两维都要有、谁都不替谁说话。正确的落点是 `IsTerminalSample` 与 `Validate` 的新判据。

R4.3 的"闭"**只到唯一生产那一半，删除那一半只做完了两条 opt-in 叶子层**。`Own` 路由现在真的决定选招，首动作被拒也有了可读的理由。删除侧本轮按边界契约的删除清单移除了 D3 影子价格与 D4 续期价值：`BardPrices` + `BardUtility` + `BardUtilityFeatures` + `BardUtilityActionFeatures` 四个类型、训练器 `Prices/`（4 个文件）与 `Utility/`（6 个文件）两个整夹、`PriceCommand` / `UtilityCommand`、`PriceFitTests` / `UtilityTests` 两个测试类，以及 `--prices` / `--utility` / `eval prices` / `eval utility` 的全部开关与 dispatch。选这两条是因为证据齐：负结果已落盘（D3 Selection −0.73 % / 留出 −1.98 %，门槛 ≤ 0.5 %；D4 两轮 −6.912 % / −6.608 %，门槛 +0.4968 %），生产默认 `null`、CI 从不运行，删掉不改变任何生产行为——叶子表达式现在是字面量 `BardSequenceValuation.LeafScore(in roll, _horizonEndMs)`，与原 `Prices == null && Utility == null` 路径逐位相同。但**旧决策主链一行没动**——`BardTuning` 234 处、`BardSequenceSearch` 207 处、`BardPolicy` 190 处、`BardRollout` 189 处、`BardDamageModel` 136 处、`BardDotValuation` 124 处等**约 1500 处引用、49 个文件**仍在（这些是删掉 D3/D4 之后重测的数，与删除清单同步），旧决策链照常参与选招，所以"旧决策零生产构造"这一格**依然不成立**。主链删除必须独立成轮：它跨 `src`/`test`/`tools` 三层，且本文件 §10.1 明写"不能删红测试来宣布旧链退出"、"新旧策略不得同时可选"。未决决策「旧 schema 显式拒绝名单」也因此保持 `未决`——名单要从被删掉的那些配置键与权重长度里长出来，主链没删就无从定。"三宿主同输入轨迹"同样尚未开始。

**同一轮补上的一个真缺陷：`Own` 交出去之后不推进游标。** `BardPlannerBridge` 里 `_cache.` 原本只有三处（`Reset` 的 `Clear`、`AdoptPlan` 的 `Store`、`TryReadFirstIntent` 的读），**全类没有一处 `AdvanceCursor()`**。于是 `TryReadFirstIntent` 每帧都从 `entry.AlignTo(nowMs).StepIndex` 重读同一格：一条方案在它的**整个视界**里反复重签同一个首动作，两秒视界等于三到四发 GCD 全部被同一发顶掉。症状是"方案说先补伶仃、结果连补三次"。它长期没被发现，是因为视界到点就整体换方案——到期这件事把游标没动盖住了。修法是 `ConsumeFirstIntent()`（`_cache.Store(entry.AdvanceCursor())`，只推进一格不清空，剩下的步仍按顺序交），两条 `Own` 分支命中后各调一次。**这条测试一开始是假绿的两次**：先用 `GcdPlan` 的两秒视界，第二帧不签是因为"越过视界"；改成二十秒视界但只推进 600 ms，第二帧不签是因为"GCD 还没转好"。两条都是独立判据，与游标无关。只有二十秒视界 **加** 跨过一整格 GCD（`world.Advance(2_600)`）之后仍然重签，才是游标的问题——那时测试红在 `LastGcdFromFirstIntent` 上。变异验证：把 GCD 分支那句改成 `if (false)`，`AConsumedStepIsNotSignedAgainOnTheNextFrame` 单条红；恢复后 Bard 命名空间 55 条全绿。

**另一半被证明是通的：方案由 owner 自己产出，不是只有测试能塞。** 此前所有首动作测试都走 `AdoptPlan`，证明的是"给一条方案，两条 lane 会用"，证不到"生产里真的有人产出方案"。`TheOwnerProducesThePlanTheLanesConsume` 只给一个亚帧时钟（生产装配在有 `ICombatRoutineClock` 时就是这一档），让 `Refresh` 每帧跑执行回路，实测读数 **`attempts=20 adopted=20 empty=0`**（20 帧 × 250 ms）。所以判据能钉住"真的接受了方案"，而不只是"回路跑起来了"——后者一个 `PlanAttempts > 0` 就够，"搜了但没人接受"同样满足它。`BardPolicy` 与 `BardResolver` 为此各补两个转发读数 `PlansAdopted` / `EmptyPlanAttempts`（桥里本来就有，中间两层没转）。变异验证：把 `PlansAdopted++` 去掉（模拟"接受了但没人记得"），`adopted + empty == attempts` 立刻红。

**这一轮删除里最值得记住的一条**：删掉一个重载会让原调用点**静默绑到另一个重载**。`BardSequenceSearch` 里私有 `LeafScore(in BardRollout, int usedGcdSlots)` 被删后，`LeafScore(in rootNode.Rollout, 0)` 与 `LeafScore(in node.Rollout, node.Decided)` 照样编译通过——它们会绑到 `public static LeafScore(in BardRollout, long horizonEndMs)`，把 GCD 槽数当成毫秒视界传进去，读数当场变成另一套而不报错。所以删除的验收不是"能编译"，是**逐个调用点看清楚它现在绑到谁**。

**一次过程事故（写进记录，避免重演）**：为撤销一处变异我跑了 `git checkout -- src/AEAssist.ACR.BardAI/Ai/Runtime/BardResolver.cs`，而该文件此前 R2.2/R3.2/R4.3 的所有改动都处于**未提交**状态（仓库 HEAD 是 `193199e`，本身已是 R2.1 及以前），于是整份文件被退回 410 行、构建 12 处 `CS1061`。逐段重建后构建与测试恢复。**教训：本仓改动基本都在未提交状态，撤销变异只能用 `Copy-Item` 备份 + `Move-Item` 恢复，绝不能用 `git checkout -- <path>`。**

R4.1 的缺口：**生产上还没有任何调用方做多次续跑**——`PlanTeacher.Aggregate` 今天只有测试在调，`teacher-labels` 每一步仍是单次 `LabelAll`，所以"方差被真的报出来"要等续跑接线。`teacher 版本` 那一项也没做：`PlanTeacherLabel` 上没有版本字段，`EnvironmentHash`/`ModelHash` 折在 `Versions` 里但没进标签。

R1.4 的两类缺口要分开看，修法不同：

1. **recall 缺口（FAIL，已修一截）**：世界漏复现日志打过的技能。归因已逐条列出——`7409` 前提不满足（身上有 3861/128）、`36975` 与 `3558` 当前不就绪、Battle Voice 在动画锁内被拒（>500 ms 队列吃不下）。

   **一条实测探针（用于分清"哪个缺口值得修"）**：把 `ProcScriptDeriver` 的鹰眼下发改成"每一发武器技能都给一次鹰眼"
   （`hawksEye.Add(every)`，临时探针，已恢复），m1s 的 recall 从 `6786/7813 = 86.9 %` 涨到 `7023/7813 = 89.9 %`，
   且 `7409` 的"前提不满足"整类失配消失。**结论：那 276 条不是世界机制算错，而是 proc 序号对不上**——记录侧的序号
   数的是"记录里第几发 GCD"，而世界只给**成功提交**的 GCD 推进 `_weaponUseCount`；重放每漏一发 GCD，此后每个鹰眼
   序号就整体前移一位，辉耀箭就再也对不上。推导器留 `HawksEyeLookbackGcds = 12` 的回看窗口正是为此，但错开的位数超过
   1 位时补位也不够。**"多给鹰眼"不是修法**（那只是把分母凑上来）。

   **已落盘的正解**：`ProcScriptDeriver.Derive(actions, acceptedPrefix)` 收一份"前 k 条记录 GCD 里世界接受了几发"的前缀，
   序号按它取；`FidelityFightRunner.AlignProcScript` 重放 → 按 `canonical.Attempts` 算前缀 → 重推脚本 → 再重放，最多 3 轮，
   **只在接受数增加时采纳**（对齐之后反而更差就留上一轮那份），不收敛也不抛。轮次实测是单调收敛的（m1s 一条 parse：
   `353 → 357 → 360`）。前缀长度是契约的一部分（"记录 GCD 数 + 1"），少一项会静默错位，所以当场抛。三副本 recall
   `84.9 → 86.9 → 94.7`、`86.9 → 88.8 → 94.0`、`80.6 → 82.0 → 91.1`。

   **同一条探针的另一半**：把 500 ms 的 requeue 窗口关掉（探针），recall 掉到 `6125/7813 = 78.4 %`——说明那个队列
   本来就在替时序错位兜底。**仍未到 99 %**：剩下的是真机制差（`3558` 的诗心层数、`36975` 的充能节拍、Battle Voice
   在动画锁内被拒），不是口径差，也不能靠调鹰眼概率或回看窗口关上。

   **第三段：排队等待量本身接错了一条 lane（本轮，`+8` 点）。** proc 序号对齐之后，`reasons` 里最大的一类仍是
   「`3558` 当前不就绪」。探针（`CHARGE_PROBE=1`）打出的是 `id=3558 cd=25 charges=0/1 gcd=1684`——自己的复唱只剩
   25 ms 却被判成不就绪。原因是重排队对两条 lane 用了同一个等待量 `max(剩余 GCD, 复唱)`：oGCD 本该插在 GCD 中间打，
   `max(1684, 25)` 越过 500 ms 上限，整发放弃。症状不是"打不出去"而是"晚了半秒"，所以在报告里只表现成"没在 100 ms
   内对上"。修法是分 lane：GCD 仍等 `max(剩余 GCD, 复唱)`，oGCD 等 `max(动画锁, 复唱)`；动画锁**没有**一起放宽
   （有测试钉住 600 ms 仍要等满）。三副本 recall 因此到 `94.7 / 94.0 / 91.1 %`，`buff-battle-voice` 在 lindwurm 与
   m1s 转 PASS。三条测试在 `test/AEAssist4.BardAI.Fidelity/DirectWorldReplayTests.cs`，改回共用 GCD 剩余时前两条同时红。
2. **`key-buffs-beyond-141`（已从 `UNTESTED` 转实测 `FAIL`，本轮）**：原先以为是"缺读取器"，实测是**清单只列了 4 个状态**——日志里 `applybuff` 对 125/128/2692/2964/3861/3862/3863 都有事件（同一份缓存里 `1003861=75`、`2692=12`、`2964=77`），只是 `FidelityLogData.IsModelledBuff` 硬编码了 `141/2216/2217/2218` 四个，其余被判成 `unmodelled` 只计数不进区间。现在 `IsModelledBuff` 读 `CertifiedBuffStatuses`（从技能表 `Side == Self` 推），读数 61.7 / 55.9 / 54.6 %（判据 95 %）。**棘轮分母没动**：`GateBuffStatuses` 仍只列那四个，扩展前后 141/2216/2217/2218 的读数一字未变（`89/100`、`14/16`、`9/14`、`13/14`）。主力缺口是真机制差：鹰眼 3861 在 m1s 是 `282/946`，`logDurP50=2494` 而 `worldDurP50=4988`——世界在"没打出辉煌箭"时也让鹰眼挂着，日志里它会被消耗；爆破箭就绪 2692 是 `74/165`。
3. **`critical-mapping`（已从 `UNTESTED` 转实测 `FAIL`，本轮）**：原先记的理由是"只对账 cast"，实际是**两处都没记**——世界侧 `DiagnosticDamageEvent` 只在 `isDot` 分支写入（直伤一次都不进账），日志侧 `case "damage"` 只把 DoT 跳收进 `dotTicks`（其余直接丢）。两处补上后这一项有了分母（三副本 5 133 / 7 517 / 8 094 条直伤），读数 94.1 / 87.8 / 75.7 %（判据 100 %）。
   两个坑写进记录：① **配对必须锚到 cast**，日志的 `damage.timestamp` 比产生它的 `cast` 晚 533–1955 ms（服务器结算节拍，与 `applybuff` 的 −624 ms 同类），直接比会把每一发都判成没对上（第一次读数 `56/7517` 就是这个假象）；② **排除名单必须显式**，自动攻击（`guid 8`，每场 3 516 发）与药（状态 49）世界都不建模，写成 `excluded: none` 等于把实测存在的排除项说没了。
   `gaugeupdate` 仍是死结：全语料 7 298 条的 `sourceID` 都是 `null`，一份战斗只有一个 `gaugeID`，"是不是诗人的"没有判据，它不在分母里也不假装测过。

**本轮（2026-10-30 续）把 `key-buffs-beyond-141` 的两条主缺口定性到机制层**，判据 95 %、当前 61.7 / 55.9 / 54.6 %：
4. **`3861` 是时长病，但"消耗没走到"的猜想已被证伪**：m1s `307/946`（`missing=619` / `extra=543`），
   `logDurP50=2494` 而 `worldDurP50=4991`——世界区间恰好两倍长。在 `FidelityFightRunner` 临时数世界的
   `3861` 事件（`removed` 与"同刻 ±50 ms 内有已接受的 7409/16494"），逐 parse 得到
   **`removed == removedByRefulgent` 完全相等**（`31=31`、`45=45`、`44=44` …），且 `removed ≈ applied` 的一半
   （`68 → 31`、`80 → 45`）。⇒ 辉煌箭**确实在消耗**鹰眼；多出来的时长来自世界多挂的 543 条 `extra`
   （重放打出的那一发在日志里可能根本没触发）。修法是让"哪一发该给鹰眼"与日志锚定，**不是把 30 000 改小**
   ——那会把"窗口外合法挂着"的那部分一起砍掉。探针已恢复。

   **"改成日志锚定"这条路已经走过七次，全部是负结果（见 [negative-results.md](../ai-acr/negative-results.md) §19 / §19.4 / §19.6）。**
   用 `3861` 的 `applybuff` 起边经 `FflogsV2ProcScript.OrdinalBefore` 换算成武器技能序号，两版读数
   （`ordinal - 1` 与 `+1` 修正）都把 `7409` 未匹配从 150 推到 **317 / 328**，`3861` 的世界区间从 850 掉到
   634 / 628。原因是世界**只在声明了 `Proc: HawksEye` 的那一发**上发放，日志时刻换算出的序号常常落在没有
   proc 声明的动作上，于是脚本声明了、世界无处可挂，整条 30 秒窗口反而丢失。`HawksEyeLookbackGcds = 12`
   的回看窗口看上去像多给运气，实际是在给世界**多个可挂点**。
   **§19.6 把三个坑都填上之后仍然要拿 recall 换区间**：锚点换成 `AnchoredStartMs`（① 结算延迟）+ 
   经 `acceptedPrefix` 换世界序号（② 重放漏 GCD 后序号前移）+ 落点不是 proc 源就回看（③），这一版把 
   `3861` 从 32.6 % 抬到 **38.8 %**（308 → 367、missing 618 → 563、extra 543 → 384，前六次唯一变好的一版），
   但 cast 三副本一起掉（7349 → 7276、5632 → 5580、6912 → 6851）。并集版更差（cast 只多 2/11/16 发，
   `3861` 在 m1s/m2s 反而低于基线）——两套推导的可挂点**已经饱和**。⇒ 七次尝试的一致结论：
   `HawksEyeAfterWeaponUse` 这套按武器技能序号声明的接口无论怎么推导都无法同时满足位置准与发得出去，
   这是**接口形状**的问题。所以剩下的修法只能是改**发放通道**（让世界在提交时直接查这一发发不发），
   不是继续在推导器里找口径，也不是把序号换成日志时刻。
5. **`2692` 是供给病，根在诗心的产出**：m1s `91/165`（`missing=73` / `extra=1`），时长完全对得上
   （2 496 vs 2 497）。决定性读数是配对关系——`reference-101` 里 `16496`（绝峰箭）与 `25784`（爆破箭）
   **各 165 发**，日志侧 `2692` 也正好 **165 次**施加，真机上是严格 1:1（每发绝峰箭都给、下一发吃掉），
   即玩家只在 `SoulVoice ≥ 80` 时才打绝峰箭。世界只挂上 **92** 次 ⇒ 73 发绝峰箭落下时世界 `SoulVoice < 80`。
   灵魂之声跟着**诗心**走（每次 +5，`BardGaugeFacts.ProcPermille = 800`）；`castGauge` 是动作落下之前的
   快照（`SimulatedCombatWorld.Action.cs:208`），条件判定本身没错位。**探针实测（已恢复）**：
   `apexTemplate=165 accepted=107 acceptedSv80Plus=69 rejected=58` ⇒ 世界只接住 107/165 发绝峰箭，
   且其中只有 69 发落在 `SoulVoice ≥ 80`。世界实际挂上 92 次 ⇒ 还有别的授予路径。
   **探针汇总必须按单次 run 计数**（每份 parse 会跑 canonical + 最多 3 轮 AlignProcScript + direct，
   去重会得到 523/525 的污染读数）。

   **那 58 发的归因后来被逐动作聚合推翻（见 [negative-results.md](../ai-acr/negative-results.md) §19.5）**：
   当时读的是"绝峰箭这一条动作被拒 58 发"，把它写成了"GCD / 动画锁、不是资源"。按动作和原因重新聚合之后，
   **GCD 侧几乎全是"前提不满足"**（7409 缺 3861/128 最多、25784 缺 2692 次之），"当前不就绪"只剩
   oGCD 侧的个位数（36975 / 117）。同一份探针还打印了每条被拒 GCD 的 `sinceLast` 与 `remaining`，
   `remaining` 几乎全是 **0**（GCD 早转好了）——所以"GCD 间隔用全场中位数会带偏节奏"这条路线也一并否掉。
   R1.4 的 recall 缺口几乎全在**状态发放**（3861 / 2692），不在时序精度。

按 §9 的 R1.4 行"未测不得通过"，当前状态是**未通过**，不是"通过但读数偏低"。
