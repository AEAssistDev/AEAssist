> 回答什么问题 / 读者 / 不回答什么：回答每个目标模块负责什么、一条判据归哪一层、改代码前必须守住哪些不变量；读者是改决策 / 贪心执行 / 位策略 / 估值的人；不回答公式推导（见 [valuation.md](valuation.md)）与训练流程（见 [tuning.md](tuning.md)）。

> 代码行号锚定两层架构的当前工作树。行号仍会随重构失效；与当前工作树不一致时以符号名为准。

# 目标架构与装配

决策分两层。**L1 只做算术**——在合法候选里挑当前即时收益最大的动作与目标；**L2 只做指挥**——输出 12 个二值位（Fire 组直接触发、Release 组放行或 Hold），不选动作、不看目标。两层之间唯一的耦合是 L1 向 L2 暴露的「每组最佳 Gain 向量」。

| 模块 | 实现 | 职责 |
|---|---|---|
| `BardAiPackageEntry` | 同名 | 唯一 `IRoutinePackage`；`CreateRotation` 只装载位策略（`DirectivePolicyResource.Load()`），装不上就让装配失败 |
| `BardAiRotationEntry` | 同名 | 动作目录、两条 lane 的 resolver、命令与 UI；**唯一装配入口**是 `BardAiRotationEntry.Create`，策略经 `BardPolicy.Create` + `BardPolicyOptions` 装配 |
| `BardTwoLayerResolver` | `Runtime/BardTwoLayerResolver.cs` | 每帧执行面：刷新 → 投影 → 约束重建 → 死亡边沿 → L2 位 → L1 选择 → 提交；`BardPolicy` 只有一行转发 |
| `BardFrameFacts` | `BardObservation` + `BardState` | 一帧只读事实：State / Timeline / Control |
| `BardStateProjector` | 同名 | world → `PlannerState` 的唯一投影入口（宿主的伤口径都在这里） |
| `BardSessionMemory` | 同名 | 上一发 GCD、窗起点、DoT 刷新与快照、历史水位 |
| `BardRecoveryController` | 同名 | 死亡 / 复活、补歌、补 DoT、爆发开关保持 |
| `GreedyCandidates` | `Decision/GreedyCandidates.cs` | **唯一**候选域：车道、位过滤、覆盖数、`kernel.IsLegal`、约束集，以及起手期望 / 诗心层数两道形状门；只挡「此刻交出会把存量作废」的少量门（窗前短蓄 / 切歌时刻 / DoT 到期），不接内核的全套资源门——L1 要吞吐，全量接入会把合法动作挡成少打 |
| `BardExpectedGain` | `Decision/BardExpectedGain.cs` | **唯一**打分：直伤 + DoT 差值 + 灵魂之声存量 |
| `GreedyExecutor` | `Decision/GreedyExecutor.cs` | 选择与并列：资源存续依赖偏序 → Fire 优先 → 最大 Gain → 目录序号小者 |
| `ResourceDependency` | `Decision/ResourceDependency.cs` | 依赖偏序的唯一判据：常规胜者是换歌、且本格还剩 ≥2 发时，把诗心出口提到它前面 |
| `WeaveCapacityFact` | `Decision/WeaveCapacityFact.cs` | 「本 GCD 周期还剩几发可提交 oGCD」的合成事实，作 `GreedyExecutor.Select` 的显式入参 |
| `BardOpenerGate` | `Decision/BardOpenerGate.cs` | 起手期望：目标拍之前压住双团辅与猛者，过期即退回稳态 |
| `BardDirective` / `BardDirectiveGroups` | `Decision/` | 12 位位图、Fire / Release 组表与动作映射 |
| `DirectiveApplier` | `Decision/DirectiveApplier.cs` | 位 + 动作 → `Skip` / `Allow` / `Fire` 三态 |
| `DirectiveFeatures` / `DirectiveNet` | `Decision/` | L2 的 55 维特征与 12 头线性位策略（纯文本往返） |
| `BardCandidateGate` | `Decision/BardCandidateGate.cs` | 剩余判据：`IsBurstWindowOpen` / `ActionInRange` / `AllowedByKnowledge` |
| `BardSafetyPolicy` | `Decision/BardSafetyPolicy.cs` | 安全冗余改判（伶牙俐齿），在贪心之后覆盖 |
| `BardDefensiveRules` | `Decision/BardDefensiveRules.cs` | 防御类零威力 oGCD 的硬性触发（血量阈值，不训练） |
| `BardJobFacts` | 同名（链接进包与模拟世界） | 唯一职业数据表（GCD / 歌 / DoT / 威力），与模拟世界同源 |
| `BardDamageModel` / `BardDotValuation` | 同名 | 动作 → 伤害；DoT 跳数 / 快照 / 刷新 |
| — | — | 没有可调参数集：L1 的算术是闭式的，L2 的模型是训练产物 |
| `BardDiagnostics` | 同名 | 诊断；热路径一次 null 判断；`IBardOgcdCommitObserver` 是提交测量接缝 |

**默认值**：全部是常量，没有外部参数文件。装配入口只有 `BardPolicy.Create`，它只收 `BardPolicyOptions`：训练器经 `EpisodePolicyOptions.ToPolicyOptions` 把 `EpisodeOptions` 映射过来。唯一的学习产物是 L2 的位策略模型（[tuning.md](tuning.md)）。

# 判据归属

一条判据只归一层。归属错了会出现「把确定性换成噪声」或「mask 藏在常量 0 里」。

| 判据 | 归属 | 实现 |
|---|---|---|
| 等级 / 复唱 / 射程 / 前提 / 织入槽 / 预拉 | 游戏事实 | `BardPlanningKernel.IsLegal`（每一条候选都过） |
| 玩家禁用 / 关爆发 / 关 DoT（含定时抑制） | 玩家意图 | `BardConstraintSource.ContributeMerged` → 内核约束集 |
| 死亡 / 复活期间禁用 DoT 动作、保持爆发开关 | 产品行为 | `BardRecoveryController.BlocksDotAfterResurrection` / `HeldBurstSwitch`，在候选域里剔除 |
| 无可攻击目标不出手 | 环境事实 | `FrameQuery.HasAttackableTarget`（`BardTwoLayerResolver.ResolveGcd`） |
| 零威力动作只在 L2 Fire 时出手 | 学习策略 | `DirectiveApplier.Judge` = `Fire` / `Allow` / `Skip` |
| 开爆发 / 开歌 / 上 DoT 的时机 | 学习策略 | L2 的 12 个二值位（[tuning.md](tuning.md)） |
| DoT 必须续期 | 安全冗余（用户设置） | `BardSafetyPolicy.TryGetForcedRefresh(in BardState, long, out BardAction)`，命中即改判（加价不行） |
| 防御类零威力动作何时交 | 硬性规则（不训练） | 内丹按 `BardDefensiveRules.Trigger` 的自身血量阈值；行吟 / 大地神的抒情恋歌 / 光阴神的礼赞凯歌 / 亲疏自行由副本轴 `command` 节点经 `BardControl.RequestDefensive` 请求，三秒窗口内由 resolver 认领 |
| 换歌（提前切歌会白烧剩余覆盖） | 职业结构 | `BardSongCutGate.ShouldOffer`：剩余时间判据 + `BardSongModel.PrefersAnotherSong` 的顺序弱偏好（放浪神 → 贤者 → 军神，与 FFLogs top-20 一致） |
| 换歌会清空诗心（同一格内的先后） | 职业结构 | `ResourceDependency.PreferredIndex`：只在这一格确实还剩第二发时，把诗心出口提到换歌之前 |
| 诗心没攒满就先不打（这一发让给下一拍） | 职业结构 | `BardPitchPerfectGate.ShouldOffer`：未满层且切歌前还落得下下一拍时，完美音调不进候选域；战斗在下一拍前结束则放行 |
| 起手第几拍开完双团辅、这一瓶药喝不喝 | 玩家意图 | `BardOpenerGate`：目标拍之前把三件零威力开关从候选域里剔掉；拍数来自设置项 `opener` |
| 外部时间轴窗禁爆发 | 环境事实 | `PlannerState.BurstWindowKnown && !InBurstWindow`，在候选域里拦掉 |
| 群体技能按覆盖数放大 | 环境事实 | `PlanEnemySlot.AoeCoverage` → `GreedyCandidates.Collect` 的 `coverage` 乘子 |
| 每 GCD 周期至多 2 发 oGCD | 协议 | `BardTwoLayerResolver` 的 `MaxWeavesPerCycle` 与本周期 `RemainingWeaveCapacity` 取小 |
| 倒计时窗口内才发预拉 | 协议 | `ExecutionWindow.PrePullOpenMs` → `IntentBuild.Gcd/Ogcd(prePull: true)` |

两条容易误判的边界：

- **防御动作的价是 0，不是被 mask**：`BardExpectedGain` 对零威力动作返回 0，且它们没有对应的 L2 组，所以事实上不出手。文档写「本包不打防御技」，不写「交给估值」。
- **续期是改判，不是加价**：`BardSafetyPolicy` 命中时 `BardTwoLayerResolver` 直接把选择换成判据指定的那一个（两条都快断→伶牙俐齿，否则只补快断的那条）并计 `IronJawsOverrides`；把它做成增益项会让它和爆发箭竞争，实测会把 68 个 GCD 从 220 威力换成 100 威力。

# 不变量

1. 宿主每帧至多一次动作提交；GCD 与 oGCD 各一个 resolver（`BardAiRotationEntry.Create`）。
2. 每帧只刷新一次：两条 lane 共享同一份 `PlannerState` 与同一次位判定（`BardTwoLayerResolver` 的 `_refreshedAtMs` 帧门）。
3. 两层绕不过玩家控制、DoT 黑名单与复活保护：全部压在候选域（`GreedyCandidates.Collect`）与 `kernel.IsLegal`，没有"先选再拒"的通道。
4. 候选面只有「游戏事实 + 玩家意图 + L2 位」；战术判据留在 L2 位、安全层或候选域门里。
5. **零威力动作里只有歌有价**：三件爆发开关与纷乱箭的收益恒 0，只在 L2 对应组 Fire 时先打；三首歌由 `BardSongValue.Delta` 按"诗心拍数 + coda 阶梯"定价，`BardSongModel` 再补上持续时间与增伤窗重叠，所以位全灭时也照样换歌（§7 Step 3 / WS-B）。
6. **填充 GCD 永不被 Hold**：GCD 车道只要有合法候选就必须交出一发。
7. DoT 在施加 / 刷新那一刻锁倍率，之后每跳按快照结算（`BardSessionMemory` / `PlanStatusSlot.DotSnapshot`）。
8. 死亡帧清空计划与缓存；复活后重新求值，不续跑死前那一条（`BardRecoveryController` 识别边沿，`BardTwoLayerResolver` 清窗起点）。
9. 裁决顺序固定：资源存续依赖偏序 → Fire 优先 → 最大 Gain → 目录序号小者（`GreedyExecutor.Select`）。依赖偏序只在「常规胜者是换歌、本格还剩 ≥2 发、域里有诗心出口」三件同时成立时生效，不普遍压过所有 Fire。
10. 时间轴是输入，不是 mask；它只让执行面避开窗口、让 DoT 估值终点按战斗结束收紧（`BardTimeline`）。
11. 安全层在贪心之后覆盖，不在评分里加价（`BardSafetyPolicy` + `IronJawsOverrides`）。
12. 安全参数不进训练空间：`iron_jaws_safety` 只出现在用户设置与安全层默认值里（[tuning.md](tuning.md)）。
