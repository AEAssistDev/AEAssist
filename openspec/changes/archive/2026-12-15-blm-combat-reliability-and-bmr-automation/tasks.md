## 1. Phase 1 — 黑魔实战问题速修、宿主基础即修与错题沉淀

> **协作编排**：任务 `1.1`、`1.2`、`1.3` 文件所有权严格互斥，由主 Agent 派发 3 名并行执行子 Agent 同步实施；完成后由独立验收子 Agent 执行 `1.4` 签收门禁。

- [x] 1.1 **黑魔 ACR 实战缺陷修复（P0-1~P0-3、P1-1~P1-4）**
  - **执行角色**：黑魔 ACR 执行子 Agent（`acr-blm-dev`）
  - **互斥文件所有权**：`acr/src/AEAssist.ACR.BlackMageAI/`、`acr/test/AEAssist4.CombatRoutine.AcrTests/BlackMageCombatRunTests.cs`
  - **改动要点**：
    - `P0-1` 参照 `IsManafontEffectPending` 与 `_iceMpRestorePendingUntilMs` 增加 `IsTransposeEffectPending` 切态宽限，消除 UI3→AF1 次帧抢发旧冰态 GCD（`HighFireII` / `Paradox` / `FireIII`）。
    - `P0-2` 在 `!iceReadyToLeave` 分支为 Lv58–100 `UmbralIceStacks < ElementStackCap` 补齐 `BlizzardIII`/`Blizzard` 升层出口；在 `Observe` 与 `PickOgcd` 的 `!TryAttackTarget` 分支增加 `>= 1_500ms` 连续失目标防抖，防止瞬时切目标/不可选炸毁火阶段与星极魂层数。
    - `P0-3` 将 `hasReadyInstantForMovement` 全部 `Ready(...)` 改为传 `forecast: true`，并在 `Swiftcast`/`Triplecast` 前瞻下一发真实要出的 GCD 是否确实需要读条（`CastTimeMs > 0`）。
    - `P1-1` 无属性移动开怪优先织入 `Swiftcast`（次选 `Triplecast`）配合 `FireIII`/`HighFireII` 进火，对齐 `PickPrecombatGcd` 满冰群怪与 `PickGcd` 策略，禁止连续抢发 `Scathe`。
    - `P1-2` 无属性 `FireIII` 增加最低安全 MP 门控（低蓝战复 2,000 MP 直接走 `BlizzardIII → BlizzardIV`）。
    - `P1-3` & `P1-4` 冰态移动通用补雷增加 `dotRemainingMs <= 12_000` 上限；无轴 4 人本 Boss 极残血（`<= 5%` HP）跳过 `LeyLines` 与爆发 `Triplecast`。
    - 在 `BlackMageCombatRunTests.cs` 补充上述全部场景的回归用例。
  - **验收命令**：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope acr -Project acr/src/AEAssist.ACR.BlackMageAI -Class AEAssist4.CombatRoutine.AcrTests.BlackMageCombatRunTests`

- [x] 1.2 **宿主基础即修（P0-4 通关契约、自动醒梦排除黑魔、LoS 选敌联动、suppressed 诊断）**
  - **执行角色**：宿主基础修复子 Agent（`host-core-fix-dev`）
  - **互斥文件所有权**：`src/AEAssist4/Framework/MemApi/MemApiDuty.cs`、`src/AEAssist4/Modules/Actions/FrameworkActionDecision.cs`、`src/AEAssist4/Modules/CombatRoutine/Scheduling/FrameView.cs`、`src/AEAssist4/Modules/CombatRoutine/Scheduling/CombatRoutineService.cs`、`src/AEAssist4/Modules/CombatRoutine/Scheduling/CombatRoutineService.Telemetry.cs`、`src/AEAssist4/Modules/TargetSelector/TargetSelectorService.cs`、`test/AEAssist4.CombatRoutine.Tests/Hosting/FrameworkActionTests.cs`、`test/AEAssist4.CombatRoutine.Tests/Hosting/TargetSelectorIntegrationTests.cs`
  - **改动要点**：
    - `P0-4` 修复 `MemApiDuty.IsOver()` 基于 `_dutyState.IsDutyCompleted` 判定，恢复 `DutyState.Complete` 契约以阻断通关后误触发 `Pull`。
    - `P1` `FrameworkActionDecision.SelectLucidDreaming` 显式排除 `JobId.BlackMage`。
    - `P2` 打通 `FrameView.IsActionTargetReachable` 观测到 `ActionRangeCheck.LineOfSightBlocked` 时向 `_rejections` 实时写入拒绝记忆，并在 `TargetSelectorService` 感知到拒绝集合更新或当前目标被拒绝时旁路 150ms 节流立即重选。
    - `P2` 在 `CombatRoutineService.cs` 的 `gateBits` 与 `ACR state:`（及心跳）补充 `suppressed={actionsSuppressed}`。
    - 补充对应单元测试。
  - **验收命令**：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host -Class AEAssist4.CombatRoutine.Tests.Hosting.FrameworkActionTests; powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host -Class AEAssist4.CombatRoutine.Tests.Hosting.TargetSelectorIntegrationTests`

- [x] 1.3 **ACR 错题集 P-12 ~ P-15 沉淀**
  - **执行角色**：文档沉淀子 Agent（`acr-docs-writer`）
  - **互斥文件所有权**：`acr/docs/ai-acr/acr-pitfalls.md`
  - **改动要点**：
    - 严格按 `acr/docs/ai-acr/acr-pitfalls.md` 第三节模板在 `P-11` 后追加 `P-12`（切态 oGCD 回包宽限）、`P-13`（oGCD 前瞻下一发 GCD 必传 `forecast: true` 与读条核验）、`P-14`（阶段门控完备性与失目标切态防抖）、`P-15`（无属性低蓝/跑位开怪门控）。
  - **验收命令**：`git grep -n "#### P-1[2-5]" -- acr/docs/ai-acr/acr-pitfalls.md`

- [x] 1.4 **Phase 1 独立验收子 Agent 签收门禁**
  - **执行角色**：独立验收子 Agent（`phase1-verifier`，只读审计与命令验证，不参与 `1.1–1.3` 代码编写）
  - **验收范围**：逐条核对 `combat-routine-blm-reliability`、`combat-routine-combat-snapshot`（`DutyState.Complete`）、`combat-routine-configuration`（醒梦排除黑魔）、`framework-target-selector`（LoS 即时联动）及 `P-12 ~ P-15`；确认零 `AEAS0001`/`AEAS0010` 违例及黑魔无回退。
  - **验收命令**：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope all -Fast; dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --headless-smoke`

---

## 2. Phase 2 — 宿主读条稳定性、断条归因与动画锁元数据补强

> **协作编排**：任务 `2.1` 与 `2.2` 按文件所有权拆分并可并行执行（`2.1` 负责 `Jobs` 动作动画锁与窗口估算，`2.2` 负责配置、断条防抖、失效目标断条、归因投影与 `AttemptLedger` 早结案）；完成后由独立验收子 Agent 执行 `2.3` 签收门禁。

- [x] 2.1 **动作级精确动画锁元数据与窗口锁预算对齐**
  - **执行角色**：职业事实与窗口估算子 Agent（`jobs-animlock-dev`）
  - **互斥文件所有权**：`src/AEAssist4.Jobs/`、`src/AEAssist4/Modules/CombatRoutine/Scheduling/ExecutionWindowGates.cs`、`test/AEAssist4.CombatRoutine.Tests/Scheduling/CombatRoutineServiceWindowTests.cs`
  - **改动要点**：
    - 参照 BMR `ActionDefinition.InstantAnimLock` 在 `AEAssist4.Jobs` 动作表补全位移/跳跃技（如黑魔 `BetweenTheLines`/`AetherialManipulation` 等 `800ms`）与极限技（`3_100–8_100ms`）固有动画锁元数据。
    - 调整宿主窗口估算使位移技提交后的剩余锁预算准确反映动作固有锁时长，避免紧接动作触发 `RequestNotAccepted` 或卡 GCD。
    - 补充窗口预算单元测试。
  - **验收命令**：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host -Class AEAssist4.CombatRoutine.Tests.Scheduling.CombatRoutineServiceWindowTests`

- [x] 2.2 **读条防抖窗、`CancelCastOnDeadTarget`、断条归因与 `AttemptLedger` 早结案**
  - **执行角色**：宿主读条与账本可靠性子 Agent（`host-cast-ledger-dev`）
  - **互斥文件所有权**：`src/AEAssist4/Config/CombatRoutineSettings.cs`、`src/AEAssist4/Config/loc/`、`src/AEAssist4/Modules/CombatRoutine/CombatRoutineSettingsView.cs`（或对应设置面板文件）、`src/AEAssist4/Modules/CombatRoutine/Scheduling/CombatRoutineService.cs`、`src/AEAssist4/Modules/CombatRoutine/Scheduling/CombatScheduler.cs`、`src/AEAssist4/Modules/CombatRoutine/Scheduling/AttemptLedger.cs`、`src/AEAssist4/Modules/CombatRoutine/Scheduling/DebugVerdicts.cs`、`src/AEAssist4/Modules/CombatRoutine/Diagnostics/CombatRoutineDebugStateProvider.cs`、`test/AEAssist4.CombatRoutine.Tests/Scheduling/AttemptLedgerTests.cs`、`test/AEAssist4.CombatRoutine.Tests/Scheduling/CombatSchedulerTests.Settlement.cs`、`test/AEAssist4.CombatRoutine.Tests/DebugRpcProjectionTests.cs`、`test/AEAssist4.CombatRoutine.Tests/Ui/ActionSettingsTests.cs`
  - **改动要点**：
    - 在 `CombatRoutineSettings` 与设置面板增加 `CastSettleHoldMs`（默认 `500`）与 `CancelCastOnDeadTarget`（默认 `true`）及中英 `loc` 键（遵守 `AEAS0001`）。
    - 在 `CombatRoutineService` / `CombatScheduler` 实现移动断条触发 `CastSettleHold` 防抖窗（经 `CastSubmissionGate` 暂缓新读条并放行瞬发 GCD/oGCD）。
    - 实现 `CancelCastOnDeadTarget` 与重复复活自动断条（`200ms` 节流、忽略坐骑/任务道具；非复活目标死亡断条；复活目标存活或带 `148`/`1140` 状态断条）。
    - 扩展 `DebugVerdicts` 与 `CombatRoutineDebugStateProvider` 输出断条归因（移动/目标死亡/重复复活/机制强断/其他）。
    - 在 `AttemptLedger` 与 `CombatScheduler` 对已中断、被新 GCD 接管或因过场/死亡作废的在途 `Submitted` attempt 提前静默转为 `Cancelled`，消除 5s `TimedOut` 噪音告警。
    - 补充全部单元测试。
  - **验收命令**：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host -Class AEAssist4.CombatRoutine.Tests.Scheduling.AttemptLedgerTests; powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host -Class AEAssist4.CombatRoutine.Tests.Scheduling.CombatSchedulerTests; powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host -Class AEAssist4.CombatRoutine.Tests.DebugRpcProjectionTests`

- [x] 2.3 **Phase 2 独立验收子 Agent 签收门禁**
  - **执行角色**：独立验收子 Agent（`phase2-verifier`，只读审计与命令验证）
  - **验收范围**：逐条核对 `combat-routine-scheduling`（`CastSettleHold`、自动断条、`AttemptLedger` 早结案、动作级动画锁）、`combat-routine-configuration`（新配置默认值与双语本地化）与 `debug-rpc`（断条归因投影）；验证无 `AEAS0001` 违例及 0 噪音告警。
  - **验收命令**：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host; dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --combat-smoke`

---

## 3. Phase 3 — BMR 深度机制协同与只读契约层 `WorldHints`

> **协作编排**：因 `3.2` 与 `3.3` 依赖 `3.1` 落地的 `Contracts` 公共 `WorldHints` 契约类型，先执行 `3.1`，再由两位子 Agent 并行执行 `3.2`（黑魔消费）与 `3.3`（宿主 IPC/共通自动化消费），最后由独立验收子 Agent 执行 `3.4` 签收门禁。

- [x] 3.1 **Contracts 只读 `WorldHints` 契约与 ABI 兼容扩展**
  - **执行角色**：契约 ABI 子 Agent（`contracts-worldhints-dev`）
  - **互斥文件所有权**：`src/AEAssist4.CombatRoutine.Contracts/`、`src/AEAssist4/Modules/CombatRoutine/Scheduling/FrameView.cs`、`test/AEAssist4.CombatRoutine.Tests/Contracts/`
  - **改动要点**：
    - 在 `Contracts` 新增纯值只读结构体 `WorldHints`（含 `IsAvailable`、`MaxCastTimeMs`、`NextDowntimeInMs`、`NextDowntimeEndInMs`、`NextVulnerableInMs`、`NextVulnerableEndInMs`、`ImminentSpecialMode`、`ForbiddenDirectionsActive`、`IsDashSafe`、`IsFixedDashSafe`、`IsBackdashSafe`、`IsPositionSafe`）。
    - 在 `ICombatFrame` 以默认接口实现暴露 `WorldHints`，在 `CombatFrame` 以 `init` 属性暴露并在 `FrameView.Update` 同步拷贝，确保主构造器签名不变与 `0 B/update`。
    - 补充契约与序列化/默认值单元测试。
  - **验收命令**：`dotnet build src/AEAssist4.CombatRoutine.Contracts -c Debug -p:Platform=x64; powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host -Class AEAssist4.CombatRoutine.Tests.Contracts.TargetSelectionTests`

- [x] 3.2 **扩展 `BossModRebornIpc` 与宿主共通自动化（`AutoCleanse`、`AutoAutos`、`SpecialMode`）**
  - **执行角色**：宿主 BMR 协同子 Agent（`host-bmr-automation-dev`）
  - **互斥文件所有权**：`src/AEAssist4/Modules/CombatRoutine/Scheduling/BossModRebornIpc.cs`、`src/AEAssist4/Modules/CombatRoutine/Scheduling/CombatRoutineService.cs`、`src/AEAssist4/Modules/CombatRoutine/Scheduling/CombatScheduler.cs`、`src/AEAssist4/Modules/CombatRoutine/Scheduling/ActionExecutionHost.cs`、`src/AEAssist4/Modules/Actions/FrameworkActionDecision.cs`、`src/AEAssist4/Config/CombatRoutineSettings.cs`、`src/AEAssist4/Config/loc/`、`test/AEAssist4.CombatRoutine.Tests/Scheduling/BossModRebornIpcTests.cs`、`test/AEAssist4.CombatRoutine.Tests/Hosting/FrameworkActionTests.cs`
  - **改动要点**：
    - 在 `BossModRebornIpc` 新增读取 `Timeline.NextDowntimeIn` / `NextDowntimeEndIn` / `NextVulnerableIn` / `NextVulnerableEndIn`、`Hints.SpecialModeType`（含 `NoMovement=2`/`Freezing=3`）、`Hints.ShouldCleansePlayers`、`Hints.ForbiddenDirectionsCount` 及 `Hints.IsDashSafe` / `IsFixedDashSafe` / `IsBackdashSafe` / `IsPositionSafe`，每帧零分配组装为 `WorldHints` 写入发布帧（无 BMR 时安全降级）。
    - 新增配置开关 `AutoCleanse` 与 `AutoAutos`（含默认关闭与双语 `loc`），在 `FrameworkActionDecision` 接入 `ShouldCleansePlayers` 自动康复调度，在 `CombatRoutineService` / `MemApiAction` 接入倒计时与反伤/热病停平 A 抑制；严格守住不引入 `AnimationLockTweak`/`RemoveCooldownDelay`/`AIBehaviour` 的红线。
    - 补充 `BossModRebornIpcTests` 与 `FrameworkActionTests` 用例。
  - **验收命令**：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host -Class AEAssist4.CombatRoutine.Tests.Scheduling.BossModRebornIpcTests; powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host -Class AEAssist4.CombatRoutine.Tests.Hosting.FrameworkActionTests`

- [x] 3.3 **黑魔 ACR 优先消费 `WorldHints`**
  - **执行角色**：黑魔 ACR 协同子 Agent（`acr-blm-worldhints-dev`）
  - **互斥文件所有权**：`acr/src/AEAssist.ACR.BlackMageAI/`、`acr/test/AEAssist4.CombatRoutine.AcrTests/BlackMageCombatRunTests.cs`
  - **改动要点**：
    - 在 `BlackMagePolicy` 读取 `frame.WorldHints`：当 `MaxCastTimeMs` 有限且小于候选法术读条时间时，主动选择瞬发 GCD 或在 oGCD 窗口提前织入 `Swiftcast`/`Triplecast`；在无自定义时间轴的副本中以 `WorldHints.NextDowntimeInMs` 作为停手依据，临近停手时停发 `LeyLines` 并倾泻通晓等资源。
    - 补充 `WorldHints` 可用与降级（无 BMR）对照单元测试，确保维持零分配与基准无退化。
  - **验收命令**：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope acr -Project acr/src/AEAssist.ACR.BlackMageAI -Class AEAssist4.CombatRoutine.AcrTests.BlackMageCombatRunTests`

- [x] 3.4 **Phase 3 最终独立验收子 Agent 签收门禁（全仓规范、零分配与发布级校验）**
  - **执行角色**：独立验收子 Agent（`phase3-final-verifier`，只读审计与全量门禁验证）
  - **验收范围**：核对全部分 phase 契约一致性、`Non-goals` 红线未越界（无 `AnimationLockTweak`/`RemoveCooldownDelay`/`AIBehaviour`）、稳态帧 `0 B/update` 基准零退化、黑魔全量基准无退化、以及 `AEAS0001`–`AEAS0011` 分析器零报错。
  - **验收命令**：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope all -Full -Configuration Release; powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope acr -Class AEAssist4.CombatRoutine.AcrTests.BlackMageStrategyBenchmarkTests`
