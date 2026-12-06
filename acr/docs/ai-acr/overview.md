# AI 诗人范围、决策顺序与术语

本包（`acr/src/AEAssist.ACR.BardAI`，`RotationId = "ai.bard"`）采用「约束集候选展开 + 闭式即时估值 + 可替换 `IPolicyProvider` + 显式排班面」架构。

## 范围

| 事实 | 实现落点 |
|---|---|
| 仅负责 Lv100 PvE，动作表直接声明满级形态 | `BardAiPackageEntry.GetRotations`（`MinLevel = 100` / `MaxLevel = 100`） |
| 同一时刻最多两个焦点目标（A / B）维持双 DoT | `BardState.FocusTargetA/B`、`FocusTargetCount` |
| 超过 2 个可攻击目标时仅按 AoE 覆盖数放大范围技能，不对第 3+ 目标单挂 DoT | `BardState.HostileCount`、`PlanEnemySlot.AoeCoverage`、`GreedyCandidates.Collect` |
| 战斗中死亡/复活按死前爆发相位与复唱网格恢复 | `BardRecoveryController`（见 [recovery.md](recovery.md)） |
| 队友支援抽象为固定周期窗（120s 周期，`[5s, 25s)` 支援窗、`[5s, 30s)` 爆发窗），不读真实队友 buff | `BardObservation.PartyBuffCycleMs/StartMs/DurationMs` |
| 不处理走位；机制停手统一映射为「不可选中 / 锁行动 / 免疫」时间窗 | `BardTimelineAdapter.From` |
| 外部参考语料仅来自 FFLogs v2 | `acr/tools/AEAssist4.BardAI.Trainer/Fflogs/` |

## 非目标

- 不做低等级替换链、爆发药规划器或具体副本走位脚本。
- 不模拟真实队友技能与动态个人团辅分配。
- 不做在线前瞻 N 步搜索；在线每帧只计算当前动作的闭式收益并按排班表强交零威力/窗口动作。
- 不修改宿主契约与模拟世界机制；只通过 `AEAssist4.CombatRoutine.Contracts` 提交动作意图。

## 一帧决策顺序

```text
宿主帧
  ResolverLane.Always   StartOpener（仅显式配置起手时生效，生产默认 none）
  ResolverLane.Gcd      BardResolver.ResolveGcd
  ResolverLane.Ogcd     BardResolver.ResolveOgcd
        每帧共享刷新（帧门 _refreshedAtMs，两车道复用同一份投影）
          → BardControl.Advance + 设置同步（关爆发 / 关 DoT / 禁用名单）
          → BardObservation.Refresh（帧内只读事实）
          → BardStateProjector.Project（CombatFrame → PlannerState）
          → BardConstraintSource.ContributeMerged（硬约束 + 启发式软裁剪）
          → BardRecoveryController.UpdateDeathState（死亡边沿与恢复状态）
          → BardScheduleArbiter.TryForce（排班到点强交：歌轴 / 爆发窗头；受恢复期爆发保持拦截）
          → GreedyCandidates.Collect（BardCatalog 全动作 × 目标 × 合法性 × 约束门 × PitchPerfectHoldRule）
                → BardExpectedGain.Of（直伤 + DoT 差值 + 灵魂之声存量 + 战歌增量 − 鹰眼顶掉代价）
                → IPolicyProvider.TrySelect（默认 GreedyPolicy：依赖偏序 → 软裁少者 → 最大 Gain → 目录序号）
          → BardSafetyPolicy（iron_jaws_safety 触发时覆盖为伶牙俐齿或单补）
  → ResolverResult（IntentBuild.Gcd / IntentBuild.Ogcd，预拉窗内带 prePull）
```

## 术语表

| 术语 | 含义 | 出处 |
|---|---|---|
| GCD 槽 | 基准 2500ms 决策单元；每槽最多织入 2 发 oGCD | `BardResolver.MaxWeavesPerCycle`、`ExecutionWindow.GcdCycle` |
| 快照倍率 | DoT 施加/刷新结算瞬间锁定的增伤与发动率倍率 | `BardSessionMemory`、`PlanStatusSlot.DotSnapshot` |
| 诗心（Repertoire） | 歌曲每 3s 判定与九天连箭产出的层数 | `BardMechanics.MaxRepertoireFor` |
| 灵魂之声（Soul Voice） | 量谱资源（0–100），供绝峰箭/爆裂箭消耗 | `BardMechanics.MaxSoulVoice` |
| 尾声（Coda） | 三首歌各自赋予一种，决定光明神增伤与返场余音威力 | `BardMechanics.CodaCountOf` |
| 爆发窗 `t_w` | 时间轴声明的可爆发区间（未声明即未知） | `BardTimeline.BurstAllowanceAt` |
| DoT 黑名单 | 时间轴声明禁止挂 DoT 的 `DataId`（硬约束） | `BardTimeline.IsDotBlacklisted` |
| 安全冗余 | 用户可调的 DoT 强制续期提前量，非策略优化参数 | `BardSafetyPolicy.DefaultIronJawsSafetyMs`、`iron_jaws_safety` |
| 织入预算 | 每 GCD 周期剩余可提交 oGCD 次数（`MaxWeavesPerCycle` 与宿主 `RemainingWeaveCapacity` 取小） | `BardResolver.IsWeaveBudgetSpent` |
