# 决策链路、判据归属与不变量

## 模块装配

决策面只有一个出口：**动作空间 × 约束集 → 合法候选域 → 闭式收益 → 策略选择 / 排班强交 → 安全层改判**。装配入口唯一为 `BardAiRotationEntry.Create` → `BardPolicy.Create(BardPolicyOptions)`，全部策略数据由 `SchedulePlan.Default` 与 `BardPolicyParameters.Default` 提供，不读取外部模型或权重文件。

| 模块 | 位置（`acr/src/AEAssist.ACR.BardAI/`） | 职责 |
|---|---|---|
| `BardAiPackageEntry` / `BardAiRotationEntry` | 根目录 | 包入口、动作目录、GCD/oGCD resolver、命令、UI 与应对轴切换 |
| `BardPolicy` / `BardResolver` | `Runtime/` | 每帧单次刷新、投影、约束构建、排班强交、候选展开、选择与提交 |
| `BardObservation` / `BardState` / `BardStateProjector` | `Runtime/` | 一帧只读观测与 `CombatFrame → PlannerState` 唯一投影入口 |
| `BardSessionMemory` | `Runtime/` | 上发 GCD、爆发窗起点、DoT 快照倍率与历史水位 |
| `BardRecoveryController` | `Runtime/` | 死亡边沿、爆发保持、尾声门、复活 DoT 门与歌复唱网格恢复 |
| `BardScheduler` / `BardScheduleArbiter` | `Policy/` | 消费 `SchedulePlan` 与 `BardPolicyParameters`，执行歌轴/爆发窗头强交与绝峰暂缓 |
| `BardCatalog` | `Decision/` | 动作空间：目录全动作规范枚举与事实表，不含优先级判断 |
| `GreedyCandidates` | `Decision/` | 按车道 × 目标 × `kernel.IsLegalIgnoringConstraints` × 约束门 × `PitchPerfectHoldRule` 展开候选并计分 |
| `BardExpectedGain` | `Decision/` | 唯一闭式打分：直伤 + DoT 差值 + 灵魂之声存量 + 战歌增量 − 鹰眼顶掉代价 |
| `IPolicyProvider` / `GreedyPolicy` | `Decision/` | 策略接缝与默认实现：资源依赖偏序 → 软裁少者 → 最大 Gain → 目录序号小者；oGCD 最优 ≤ 0 不织 |
| `ResourceDependency` / `WeaveCapacityFact` | `Decision/` | 换歌清空诗心时的结构偏序谓词与本周期剩余织入容量事实 |
| `PitchPerfectHoldRule` | `Decision/` | 默认开启的 PP 攒层机制（按档位曲线、歌剩余与目标可打判定），无开关 |
| `BardConstraintSource` / `BardPruneRules` / `BardCandidateGate` | `Runtime/`、`Decision/` | 唯一约束生产者、软裁剪裁定与候选资格过滤（硬过滤 / 搜索排序 / 启发式裁剪三档独立） |
| `BardConstraintLedger` / `BardConstraintProfile` / `BardConstraintScope` / `BardDecisionAudit` | `Decision/` | 帧内无分配裁剪账本、约束档位快照与逐动作审计计数 |
| `BardOpenerGate` | `Decision/` | 起手喝药门（`AllowsPotion`） |
| `BardSafetyPolicy` | `Decision/` | `iron_jaws_safety` 强制续期改判（命中时覆盖策略选择并计 `IronJawsOverrides`） |
| `BardPlanningKernel` / `PlannerState` | `Bard/`、`Planning/` | 职业合法性、状态转移、动作规格与内联定长状态表 |
| `BardDamageModel` / `BardDotValuation` / `BardSongValue` | `Valuation/` | 倍率计算、DoT 跳伤估值、战歌存量与换歌损失 |
| `BardJobFacts` | `acr/src/AEAssist4.JobPack.Bard/` | 职业事实唯一源（含 Codegen 生成的 `Generated/Facts.g.cs`） |

## 判据归属

一条判据只归一层：

| 判据 | 归属层 | 实现 |
|---|---|---|
| 等级 / 复唱 / 射程 / 前提 / 织入槽 / 预拉 | 游戏事实 | `BardPlanningKernel.IsLegal` / `IsLegalIgnoringConstraints` |
| 玩家禁用 / 关爆发 / 关 DoT / 定时抑制 | 玩家意图（硬约束） | `BardConstraintSource.ContributeMerged` → 约束集 |
| 死亡/复活 DoT 门、爆发保持、尾声保持 | 产品行为 | `BardRecoveryController`（硬门进约束集；保持进软裁剪并拦截排班强交） |
| 无可攻击目标不出手 | 环境事实 | `FrameQuery.HasAttackableTarget`（`BardResolver`） |
| 歌轴切点、爆发窗头开关、绝峰暂缓、窗头扣留 | 策略排班面 | `SchedulePlan` + `BardScheduler` / `BardScheduleArbiter` |
| DoT 临断强制续期 | 安全冗余（用户设置） | `BardSafetyPolicy.TryGetForcedRefresh`（改判，非加价） |
| 防御类零威力动作 | 宿主调度 / 时间轴命令 | 内丹归宿主全局阈值；行吟 / 抒情恋歌 / 礼赞凯歌 / 亲疏自行经 `BardControl.RequestDefensive` 认领（3s 窗） |
| 同格换歌与诗心出口先后 | 职业结构 | `ResourceDependency`（仅在常规胜者为换歌且本周期剩余织入槽 ≥ 2 时生效） |
| 外部时间轴禁爆发窗 | 环境事实（硬掩码） | `PlannerState.BurstWindowKnown && !InBurstWindow` |
| AoE 技能按覆盖数放大 | 环境事实 | `PlanEnemySlot.AoeCoverage` → `GreedyCandidates.Collect` |
| 每 GCD 周期至多 2 发 oGCD | 协议 | `BardResolver.MaxWeavesPerCycle = 2` 与宿主 `RemainingWeaveCapacity` 取小 |
| 倒计时预拉窗口 | 协议 | `ExecutionWindow.PrePullOpenMs` → `IntentBuild.Gcd/Ogcd(prePull: true)` |

- **防御动作收益为 0 而非被 mask**：`BardExpectedGain` 对零威力防御技返回 0，常规收益选择不会选中它们，仅由宿主阈值或时间轴命令触发。
- **续期是改判而非加价**：`BardSafetyPolicy` 在策略选择后直接替换结果；安全层命中时 `BurstHeadHold` 对该动作自动豁免（`BardPruneRules` 放行并计 `LastPruneExemptions`）。

## 硬不变量

1. 每帧至多一次动作提交；GCD 与 oGCD 两条车道共享同一帧刷新（`_refreshedAtMs` 帧门）。
2. 玩家控制、DoT 黑名单与复活硬门均在候选过滤阶段生效，不存在“先选再拒”的旁路。
3. 约束三档（硬过滤 / 搜索排序 / 启发式裁剪）全关时，候选域严格等于纯机制合法集。
4. 填充 GCD 永不被 Hold：GCD 车道存在合法候选时必交出一发；oGCD 车道最优 Gain ≤ 0 且无排班强交时不织入。
5. DoT 在施加/刷新时刻锁定快照倍率与发动率，后续跳伤按快照结算。
6. 死亡边沿冻结爆发窗锚点并清空在途缓存；死亡期两条车道均返回 `NoDecision`。
7. `iron_jaws_safety` 只归用户设置与 `BardSafetyPolicy`，不进策略优化数据面。
