> 回答什么问题 / 读者 / 不回答什么：回答死亡 / 复活的状态机、恢复期先做什么、恢复门怎么判、现在读数是多少；读者是改恢复逻辑或验收恢复的人；不回答一般估值（见 [valuation.md](valuation.md)）与目标模型（见 [targets-and-timeline.md](targets-and-timeline.md)）。

> 代码行号锚定两层架构的当前工作树。行号仍会随重构失效；与当前工作树不一致时以符号名为准。

> 死亡 / 复活与恢复期读数归 `BardRecoveryController`；`BardBurstPhase` / `BardDeathSnapshot` 两个纯值类型记录死前相位与资源。它的唯一调用点是 `BardTwoLayerResolver.Refresh`；**恢复期的爆发开关从候选域里剔除**（`HeldBurstSwitch`）。

# 状态机

```text
活 → IsDead 边沿 → 记录死前快照（BardDeathSnapshot）→ 清空计划与搜索缓存
   → 死亡期：两条 lane 都不出手
   → 复活边沿 → 恢复期
        ① 歌：仍由 L2 的 Song 位与候选域的切歌门决定；控制器只判"按循环被推迟"
        ② DoT：仍由 L1 的净威力账决定；复活后 10 秒内不重上已在身上的那条
        ③ 两个焦点都齐 + 歌在唱（或按循环被推迟）→ 恢复完成
   → 正常循环
```

- 边沿识别与实现：`BardRecoveryController.UpdateDeathState`（`BardTwoLayerResolver.Refresh` 每帧调用）。
- 死前快照类型 `BardDeathSnapshot`，记录死亡时刻、相位、窗起点、歌、两条 DoT、资源、三件爆发 buff 剩余。
- 死亡帧的 buff / 量谱已被世界清空，相位分类必须读**上一帧还活着**的状态；没有上一帧（一进场就死）时按「爆发未交」处理（`BardRecoveryController.EnterDeath` 的注释）。
- 死亡期不出手：`BardTwoLayerResolver.ResolveGcd` / `ResolveOgcd` 在刷新后先判 `state.IsDead` 直接返回 `NoDecision`；测试 `ADeadPlayerNeverActs`（`TwoLayerResolverTests`）与 `NoActionIsSubmittedWhileDead`（`DeathRecoveryPolicyTests`）。
- 恢复期保持爆发开关：`BurstSwitchesHeld` 为真时，`ApplySafetyLayer` 把三件爆发开关从候选域里删掉并计 `RecoveryVetoes`——两层只有一个决策者，没有"拒了再换一发"的机会，所以必须是域过滤而不是事后拒绝。
- 恢复期**不自带选招**：控制器不产生歌、也不产生 DoT，两只手都留在 L1 的候选域（切歌门、DoT 净威力账）。它提供的是读数与三条硬规则。

# 死前爆发相位

`BardBurstPhase` 三个值：

| 相位 | 判定 | 恢复行为 |
|---|---|---|
| `BurstJustOpened` | 死亡时三件爆发 buff 仍在，或本窗刚开不到 5 秒 | 到下一个 120 秒周期之前不补开爆发开关 |
| `BurstNotYet` | 没有爆发 buff，但三件开关里至少两件已就绪或 10 秒内就绪 | 当前窗还开着时正常开窗 |
| `BurstPassed` | 爆发已过，复唱还远 | 走普通循环 |

- 分类：`BardRecoveryController.ClassifyBurstPhase`；阈值 `JustOpenedWindowMs` / `BurstSoonMs` 是常量。
- `BurstJustOpened` 的门保持到 `窗起点 + 120 秒`；到点后按复唱正常开下一窗（`BardRecoveryController` 的 `_holdBurstUntilNextWindow` / `_burstReleaseAtMs`）。
- 测试：`DeathEdgeClassifiesTheBurstPhaseFromTheLastLiveFrame`、`JustOpenedBurstIsHeldUntilTheNextCycle`、`PassedBurstDoesNotArmTheHold`、`NotYetBurstReopensInTheWindowThatIsStillAhead`（`DeathRecoveryPolicyTests`）。

# 恢复期的三条硬规则

1. **复活后 10 秒内不重上已经在目标身上的 DoT**（「掉了才补」）：`_dotGuardUntilMs = 复活时刻 + RecoveryDotGuardMs`，`BlocksDotAfterResurrection` 只 mask 已有那条 / 两条都在时的伶牙俐齿；缺哪条仍可补哪条。测试 `ExistingDotsAreNotReappliedInTheFirstTenSecondsAfterResurrection`。
2. **歌按循环里的下一首算，不跳歌**：死在军神时下一首是放浪神；放浪神要等爆发窗，这期间没歌是预期的恢复状态（`RecoverySongDeferred`）。换歌本身仍由 L2 的 Song 位与候选域的切歌门决定；`NextSongInCycle` / `RecoverySongShouldWait` 只回答"恢复完成了吗"；测试 `DeathDuringArmysDefersWanderersUntilTheBurstWindow`。
3. **恢复预算 120 秒**：复活后 120 秒还没回正轨就停止计数（`RecoveryGcds` 返回 -1），不把长期缺口伪装成「恢复慢」。`RecoveryBudgetMs` / `UpdateRecovery`。

DoT 的补法与平时同一条账：L1 的 `BardDotRefreshGate` 净威力账决定这一发值不值，复活后 10 秒的 DoT 门由 `BlocksDotAfterResurrection` 进约束集。`RecoveryGcds` 量的是「复活 → 歌在唱 + 焦点两条 DoT 都在」之间提交了几个 GCD，只作诊断。

# 恢复门与读数

命令：

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll death-recovery `
  --allow-research --out=artifacts/reports/death-recovery
```

矩阵与门（`tools/AEAssist4.BardAI.Trainer/DeathRecovery/`）：

| 项 | 值 | 出处 |
|---|---|---|
| 默认矩阵 | 3 boss（lindwurm / m1s / m2s）× 8 个死亡时刻 × 1/2 目标 = 48 格 | `DeathRecoveryMatrix.cs:40-43`、`:60-61` |
| 跳过规则 | boss 总长 < 死亡时刻 + 死亡窗 + 120 秒恢复预算 → skipped（不算失败） | `DeathRecoveryMatrix.cs:73-88` |
| 门 | 恢复在 120 秒内完成；结束时爆发门已释放；`BurstJustOpened` 的 `reopenedBurst == 0`；`DeathCount == 1 && ResurrectionCount == 1` | `DeathRecoveryReport.cs:43-47` |
| 只作诊断 | 30 秒 post/baseline 比值、`recoveryGcds`、`songDeferred` | `DeathRecoveryReport.cs:47` |
| 退出码 | 任一失败格 = 1 | `DeathRecoveryMatrix.cs:110-115` |

**读数**（本机，命令同上）：

| 量 | 值 |
|---|---|
| 计划格 / 实跑格 / 跳过 / 失败 | 48 / 46 / 2 / 0（PASS） |
| 跳过格 | `lindwurm/t300000/x1`、`lindwurm/t300000/x2`（boss 总长 390 000 ms 装不下恢复预算） |

出处：`artifacts/reports/death-recovery/report.json`（**本地生成的产物，不入库**，用 `--allow-research --out=artifacts/reports/death-recovery` 重跑即得）里的 `planned` / `run` / `skipped` / `failed` 四项，与同目录 `report.md` 的 `cells:` 行。两个跳过的原因逐字见 `report.json` 的 `skipped` 数组。

测试：`DeathRecoveryPolicyTests`（7 条）、`ResurrectionRecoveryTests`（4 条，含 `TwoIdenticalRunsAreBitIdentical`）。安全参数（`iron_jaws_safety`，判据在 `BardSafetyPolicy.TryGetForcedRefresh`）的验收看这里的全格与 DoT 断档，不看 aggregate（[tuning.md](tuning.md)）。
