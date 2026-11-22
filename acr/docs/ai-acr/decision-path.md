> 回答什么问题 / 读者 / 不回答什么：回答每个目标模块负责什么、一条判据归哪一层、改代码前必须守住哪些不变量；读者是改决策 / 候选生成 / 约束集 / 估值的人；不回答公式推导（见 [valuation.md](valuation.md)）与调参流程（见 [tuning.md](tuning.md)）。

> 代码行号锚定当前工作树。行号仍会随重构失效；与当前工作树不一致时以符号名为准。

# 目标架构与装配

决策面只有一个出口：**动作空间 × 约束集 → 候选域，选择规则只是一个策略实现**。`BardCatalog` 是动作空间（目录全动作 + 规范化 id + 事实表），`GreedyCandidates.Collect` 把它展开成"合法目标 × 精确即时收益"的候选域，`BardConstraintSource` 每帧发布约束集并由 `BardCandidateGate` 在域上过滤，最后由注入的 `IPolicyProvider` 选出这一发；默认实现是 `GreedyPolicy`（即时收益贪心）。包里没有第二决策者，没有优先写死的候选清单，也没有位图、模型装载与手写优先级门。

把「展开」与「选谁」拆开是为了让后者可替换：换一个策略实现（`IPolicyProvider`）不需要碰 `BardCatalog`、`GreedyCandidates` 与 `BardConstraintSource` 中任何一行。

| 模块 | 实现 | 职责 |
|---|---|---|
| `BardAiPackageEntry` | 同名 | 唯一 `IRoutinePackage`；`CreateRotation` 只装配策略，不装载任何模型文件 |
| `BardAiRotationEntry` | 同名 | 动作目录、两条 lane 的 resolver、命令与 UI；**唯一装配入口**是 `BardAiRotationEntry.Create`，策略经 `BardPolicy.Create` + `BardPolicyOptions` 装配 |
| `BardResolver` | `Runtime/BardResolver.cs` | 每帧执行面：刷新 → 投影 → 约束重建 → 候选展开 → `IPolicyProvider` 选择 → 提交；`BardPolicy` 只有一行转发 |
| `BardFrameFacts` | `BardObservation` + `BardState` | 一帧只读事实：State / Timeline / Control |
| `BardStateProjector` | 同名 | world → `PlannerState` 的唯一投影入口（宿主的伤口径都在这里） |
| `BardSessionMemory` | 同名 | 上一发 GCD、窗起点、DoT 刷新与快照、历史水位 |
| `BardRecoveryController` | 同名 | 死亡 / 复活、补歌、补 DoT、爆发开关保持 |
| `BardCatalog` | `Decision/BardCatalog.cs` | **动作空间**：目录全动作的规范枚举（canonical id + 事实表 + 非被取代），不含任何"哪个动作值得考虑"的判断 |
| `GreedyCandidates` | `Decision/GreedyCandidates.cs` | 动作空间的**薄适配器**：车道 × 合法目标 × `kernel.IsLegalIgnoringConstraints` × 约束门 × 精确收益；不持有候选清单 |
| `BardExpectedGain` | `Decision/BardExpectedGain.cs` | **唯一**打分：直伤 + DoT 差值 + 灵魂之声存量 |
| `IPolicyProvider` | `Decision/IPolicyProvider.cs` | 策略接缝：`TrySelect(in PlannerState, ReadOnlySpan<GreedyCandidate>, PlanActionKind, in WeaveCapacityFact, out GreedyCandidate)` |
| `GreedyPolicy` | `Decision/GreedyPolicy.cs` | 默认策略实现：资源存续依赖偏序 → 软裁排序 → 最大 Gain → 目录序号小者；`oGCD` 最优 ≤ 0 不织 |
| `ResourceDependency` | `Decision/ResourceDependency.cs` | 资源存续依赖的三个结构谓词（`Applies` / `IsDestroyer` / `IsDestroyedInput`）：换歌清空诗心，所以本格还剩 ≥2 发时诗心出口要提到换歌之前再排一次；它**不做选择**，选谁由 `GreedyPolicy.SelectBest` 的同一套排序决定 |
| `WeaveCapacityFact` | `Decision/WeaveCapacityFact.cs` | 「本 GCD 周期还剩几发可提交 oGCD」的合成事实，作策略入参 |
| `BardConstraintSource` | `Runtime/BardConstraintSource.cs` | **唯一**约束生产者：玩家控制 / 定时抑制 / 复活 DoT 门 / 禁用名单（硬）+ 启发式裁剪（软） |
| `BardConstraintLedger` | `Decision/BardConstraintLedger.cs` | 本帧裁剪 ledger（动作 → 来源族），定长无分配，候选项按它裁剪 |
| `BardPruneRules` | `Decision/BardPruneRules.cs` | 裁剪的**裁定**：问恢复期锁了哪几件、排班覆盖了哪些换歌（名单不在这里） |
| `BardConstraintProfile` | `Decision/BardConstraintProfile.cs` | 三种作用（硬过滤 / 搜索排序 / 启发式裁剪）各自的开关，默认为三档全开 |
| `BardConstraintScope` | `Decision/BardConstraintScope.cs` | 当帧约束面的一份只读快照（集合 + ledger + 档位 + 审计） |
| `BardCandidateGate` | `Decision/BardCandidateGate.cs` | 候选资格门：先裁剪、后硬过滤；三档全关时恒放行（= 纯合法集） |
| `BardDecisionAudit` | `Decision/BardDecisionAudit.cs` | 逐动作审计（进域 / 选中 / 拒绝原因 / 拒绝来源族），定长计数 |
| `BardOpenerGate` | `Decision/BardOpenerGate.cs` | 起手期望剩下的唯一落点：这一段喝不喝药 |
| `BardSafetyPolicy` | `Decision/BardSafetyPolicy.cs` | 安全冗余改判（伶牙俐齿），在策略之后覆盖 |
| `BardDefensiveRules` | `Decision/BardDefensiveRules.cs` | 防御类零威力 oGCD 的硬性触发（血量阈值，不训练） |
| `BardJobFacts` | 职业包 `AEAssist4.JobPack.Bard` 的 `BardJobFacts.cs` | 唯一职业数据表（GCD / 歌 / DoT / 威力），世界与包同源 |
| `BardDamageModel` / `BardDotValuation` | 同名 | 动作 → 伤害；DoT 跳数 / 快照 / 刷新 |
| — | — | 没有可调参数集：收益算术是闭式的，选择规则由 `IPolicyProvider` 提供 |
| `BardDiagnostics` | 同名 | 诊断；热路径一次 null 判断；`IBardOgcdCommitObserver` 是提交测量接缝 |

**默认值**：全部是常量，没有外部参数文件。装配入口只有 `BardPolicy.Create`，它只收 `BardPolicyOptions`：训练器经 `EpisodePolicyOptions.ToPolicyOptions` 把 `EpisodeOptions` 映射过来。V1 的显式策略数据（排班项与标量参数）尚未落地，见 `openspec/changes/archive/2026-11-22-autonomous-planning-acr/design.md` §8.1。

# 判据归属

一条判据只归一层。归属错了会出现「把确定性换成噪声」或「mask 藏在常量 0 里」。

| 判据 | 归属 | 实现 |
|---|---|---|
| 等级 / 复唱 / 射程 / 前提 / 织入槽 / 预拉 | 游戏事实 | `BardPlanningKernel.IsLegal`（`IsLegalIgnoringConstraints` 是同一段的"不查约束"入口，给候选展开用） |
| 玩家禁用 / 关爆发 / 关 DoT（含定时抑制） | 玩家意图 | `BardConstraintSource.ContributeMerged` → 内核约束集（硬） |
| 死亡 / 复活期间禁用 DoT 动作、保持爆发开关 | 产品行为 | `BardRecoveryController.BlocksDotAfterResurrection`（硬，l约束源）/ `CollectHeldBurstSwitches`（软裁剪，lledger） |
| 无可攻击目标不出手 | 环境事实 | `FrameQuery.HasAttackableTarget`（`BardResolver.ResolveGcd`） |
| 零威力动作什么时候交 | 策略实现 | 收益算术给不出正值；`IPolicyProvider` 的替代实现可以在指定时刻交出 |
| DoT 必须续期 | 安全冗余（用户设置） | `BardSafetyPolicy.TryGetForcedRefresh(in BardState, long, out BardAction)`，命中即改判（加价不行） |
| 防御类零威力动作何时交 | 硬性规则（不训练） | 内丹按 `BardDefensiveRules.Trigger` 的自身血量阈值；行吟 / 大地神的抒情恋歌 / 光阴神的礼赞凯歌 / 亲疏自行由副本轴 `command` 节点经 `BardControl.RequestDefensive` 请求，三秒窗口内由 resolver 认领 |
| 换歌会清空诗心（同一格内的先后） | 职业结构 | `ResourceDependency.Applies` / `IsDestroyer` / `IsDestroyedInput`：只在这一格确实还剩第二发时，让 `GreedyPolicy` 在「被清空的诗心出口」子域里再排一次 |
| 起手这一瓶药喝不喝 | 玩家意图 | `BardOpenerGate.AllowsPotion`；拍数来自设置项 `opener` |
| 外部时间轴窗禁爆发 | 环境事实 | `PlannerState.BurstWindowKnown && !InBurstWindow`，在候选域里拦掉 |
| 歌轴覆盖时的换歌 | 排班（软裁剪） | `BardScheduler.CollectBlockedSongSwitches` → ledger；关掉裁剪档即回到"合法就先看收益" |
| 群体技能按覆盖数放大 | 环境事实 | `PlanEnemySlot.AoeCoverage` → `GreedyCandidates.Collect` 的 `coverage` 乘子 |
| 每 GCD 周期至多 2 发 oGCD | 协议 | `BardResolver` 的 `MaxWeavesPerCycle` 与本周期 `RemainingWeaveCapacity` 取小 |
| 倒计时窗口内才发预拉 | 协议 | `ExecutionWindow.PrePullOpenMs` → `IntentBuild.Gcd/Ogcd(prePull: true)` |

两条容易误判的边界：

- **防御动作的价是 0，不是被 mask**：`BardExpectedGain` 对零威力动作返回 0，所以收益算术事实上选不中它们。文档写「本包不打防御技」，不写「交给估值」。
- **续期是改判，不是加价**：`BardSafetyPolicy` 命中时 `BardResolver` 直接把选择换成判据指定的那一个（两条都快断→伶牙俐齿，否则只补快断的那条）并计 `IronJawsOverrides`；把它做成增益项会让它和爆发箭竞争，实测会把 68 个 GCD 从 220 威力换成 100 威力。

# 不变量

1. 宿主每帧至多一次动作提交；GCD 与 oGCD 各一个 resolver（`BardAiRotationEntry.Create`）。
2. 每帧只刷新一次：两条 lane 共享同一份 `PlannerState`（`BardResolver` 的 `_refreshedAtMs` 帧门）。
3. 决策面绕不过玩家控制、DoT 黑名单与复活保护：硬的那几条全部压在约束集与 `kernel.IsLegal`（`GreedyCandidates.Collect` 的 `IsLegalIgnoringConstraints` + `BardCandidateGate` 的硬过滤档），没有"先选再拒"的通道。
4. 候选面只有「游戏事实 + 玩家意图 + 约束集」；战术判据要么进约束集，要么进策略实现，不再写进候选生成。三种约束作用（硬过滤 / 搜索排序 / 启发式裁剪）可分别关掉：全关时候选域等于纯机制合法集。
5. **零威力动作里只有歌有价**：三件爆发开关与纷乱箭的收益恒 0，本轮默认不交；三首歌由 `BardSongValue.Delta` 按"诗心拍数 + coda 阶梯"定价，所以默认仍会换歌。
6. **填充 GCD 永不被 Hold**：GCD 车道只要有合法候选就必须交出一发。
7. DoT 在施加 / 刷新那一刻锁倍率，之后每跳按快照结算（`BardSessionMemory` / `PlanStatusSlot.DotSnapshot`）。
8. 死亡帧清空计划与缓存；复活后重新求值，不续跑死前那一条（`BardRecoveryController` 识别边沿，`BardResolver` 清窗起点）。
9. 裁决顺序由策略实现决定，不在架构里固定：`GreedyPolicy` 的顺序是资源存续依赖偏序 → 软裁少者优先 → 最大 Gain → 目录序号小者。依赖偏序只在「常规胜者是换歌、本格还剩 ≥2 发、域里有诗心出口」三件同时成立时生效。
10. 时间轴是输入，不是 mask；它只让执行面避开窗口、让 DoT 估值终点按战斗结束收紧（`BardTimeline`）。
11. 安全层在贪心之后覆盖，不在评分里加价（`BardSafetyPolicy` + `IronJawsOverrides`）。
12. 安全参数不进策略数据：`iron_jaws_safety` 只出现在用户设置与安全层默认值里（[tuning.md](tuning.md)）。
