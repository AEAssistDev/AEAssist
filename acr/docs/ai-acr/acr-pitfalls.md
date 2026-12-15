# ACR 实战与工程错题集

沉淀全仓 23 个生产 ACR 包的高频故障模式、共享原语接入规范与巡检清单，规则与宿主边界见 [strategy-optimization-playbook.md](strategy-optimization-playbook.md)、[negative-results.md](negative-results.md) 与 [acr/docs/README.md](../README.md)。

---

## 一、错题条目

### 维度 A：脱战过渡与接战衔接

#### P-01 脱战准备未接入 `ResolverLane.Pull` 或空闲 oGCD 缺 `AllowIdleOgcd`
- **根因与规则**：`CombatScheduler` 在脱战且非倒计时期仅扫描 `ResolverLane.Pull`；脱战能力技须设 `AllowIdleOgcd = true` 并注册 `ResolverLane.Always` 兜底，叠加 `InCombat != true`、`TargetSelection.PhaseOf(frame) != TargetSelectionPhase.Countdown`、`Player.IsDead != true`、`Encounter.IsBetweenAreas != true`、`Encounter.DutyState != DutyState.Complete` 守卫（按下一波净收益裁决转换，战斗中短暂停手由 `MotionStateTracker` 防抖）。
- **公共原语**：`RoutineGuard`、`MotionStateTracker`、`SettingQuery.ReadBoolOrDefault`。
- **最小断言**：脱战触发 `Pull` 转换并在回满后返回 `NoDecision`；`DutyState.Complete` 与开关关闭时不误触发。

#### P-02 接战窗口（`PickPrecombatGcd`）状态卡死或硬编码单体目标数
- **根因与规则**：队友开怪而自身未入战时，先刷新 `AcrTimelineView` 并按实际群体命中数分流单/群攻；已有脱战预备态时平稳出手，禁止直接 `NoDecision` 卡死或重复读已完成的进态技。
- **公共原语**：`AoeTargetingHelper.CountCircleHits`、`TargetQuery.CountHostileInCircle`。
- **最小断言**：满层脱战预备态且 `target.InCombat == true` 时首 GCD 立即出手；多目标进战首 GCD 命中群攻。

---

### 维度 B：4 人本场景感知、阵地站定与资源经济

#### P-03 / P-15c 无时间轴小怪残血与 4 人本 Boss 极残血长冷却浪费
- **根因与规则**：4 人本无时间轴（`FightRemainingMs == long.MaxValue`），开启保留开关时须识别非 Boss/高难/训练假人的残血小怪波次，保留长 CD 爆发、产资源技与低余量 DoT（高难/团本/Boss/训练假人自动放行）；无轴 4 人本 Boss `<= 5%` HP 同样保留长 CD 阵地与非应急大招。团队爆发窗、迷宫补仇恨与小队治疗快照统一复用公共原语。
- **公共原语**：`DungeonTrashQuery.IsDungeonTrash` / `Measure().IsDyingPack()`、`SettingQuery.ReadBoolOrDefault`、`PartyBurstWindow`、`TankDungeonEnmity`、`HealerPartySnapshot`。
- **最小断言**：`IsDungeon = true, InBossBattle = false` 残血小怪与 `<= 5%` HP 无轴 Boss 保留长 CD；`InBossBattle = true` 或训练假人正常释放。

#### P-04 阵地/站桩爆发缺站定窗口、零资源落阵或双充能未留层
- **根因与规则**：阵地/站桩爆发须校验持续静止时长（小怪波次 `StationaryDurationMs >= 1_500`）与后续可用输出资源，避免跑图急停或空资源落阵；4 人本小怪 2 层充能技仅在 `CurrentCharges >= 2 || NextChargeRemainingMs <= 15_000` 时交出第 2 层，常驻留 1 层给 Boss。
- **公共原语**：`MotionStateTracker`（`Observe` / `StationaryDurationMs` / `Reset`）、`FrameQuery.Action`。
- **最小断言**：移动中、静止 `< 1_500ms` 或零资源不落阵；小怪 2 层交 1 留 1，Boss 1 层即放。

---

### 维度 C：防溢出、移动瞬发与阶段前置保护

#### P-05 计时/充能防溢出漏检 `RemainingMs` 导致刚满层即泄空
- **根因与规则**：计时/充能型资源防溢出须同时检查剩余计时器（`stacks >= max && remainingMs is > 0 and <= OvercapWindowMs`，或 `charges >= max || (charges == max - 1 && nextChargeRemainingMs <= NearCapMs)`），禁止仅凭满层在长计时剩余时于团辅外泄空。
- **公共原语**：`FrameQuery.Action`、`PartyBurstWindow`。
- **最小断言**：满层但剩余计时长时在团辅外保留并打常规高威力循环；进入溢出窗立即释放。

#### P-06 / P-13 移动恐慌抢交瞬发增益与 oGCD 缺少 `forecast: true` 前瞻
- **根因与规则**：`PickOgcd` 查询手头瞬发 GCD 必传 `forecast: true`（走 `ActionReadyQuery.TryReadyByResolved(..., GcdRemainingMs, ...)` 前瞻转好时刻），避免 GCD 复唱期误判无瞬发而抢交 `Swiftcast` / `Triplecast`。已有可用瞬发或残血小怪不交瞬发增益；单发走位优先轻量 `Swiftcast`；站定释放瞬发增益前须用 `PickGcd(..., forecast: true)` 核验下发确实 `CastTimeMs > 0`。
- **公共原语**：`ActionReadyQuery`、`FrameQuery.CannotHardcast`。
- **最小断言**：GCD 复唱期移动且下发为瞬发 GCD 时不交 `Swiftcast`/`Triplecast`；站定下发为瞬发 GCD 时 oGCD 跳过瞬发增益。

#### P-07 / P-14 / P-15ab 阶段前置、中间层升层、失目标防抖与战复低蓝门控
- **根因与规则**：前置未完备时禁止提前退阶段或在零资源收尾消耗跨循环触发；`!readyToLeave` 须补全中间层升层出口（防满资源卡死 `NoDecision`）；战斗内失目标切态经 `MotionStateTracker` 防抖 `>= 1_500ms`，与脱战 `Pull` 即时重置区分；战复低蓝进态前校验安全 MP 下限，移动补 DoT 限余量 `<= 12_000ms`。
- **公共原语**：`MotionStateTracker`（`TargetLostDurationMs` / `Reset`）、`RoutineGuard`。
- **最小断言**：中间层满资源输出升层技；单帧失目标不切态，连续 `>= 1_500ms` 才放行；低蓝战复走回蓝分支。

---

### 维度 D：队列让位、目标预测与外部世界守卫

#### P-08 多目标威力边界、`IdleOgcd` 让位与 `forecast` 预测解耦
- **根因与规则**：按现行威力区分 2 目标顺劈与 3+ 目标群怪边界；需通过 `AllowIdleOgcd = true` 能力技切态再打 AoE 时，`PickGcd` 在 `!forecast` 返回 `NoDecision` 让位，在 `forecast: true` 返回期望 AoE 技供选敌复用。
- **公共原语**：`AoeTargetingHelper`、`TargetQuery`。
- **最小断言**：满足切态条件时实发 `Gcd` 让位、`IdleOgcd` 返回切态技，且 AoE 选敌仍选出最佳聚怪目标。

#### P-09 非自动替换低阶技缺少上限等级守卫
- **根因与规则**：所有不会自动升级替换的独立低阶技在兜底分支须加 `level < NextTierLevel` 上限守卫，防满级因蓝量或目标闪烁瞬时不可用时退化提交低阶技报 `RequestNotAccepted`。
- **公共原语**：`RoutineGuard.EffectiveLevel` / `RoutineGuard.TryActiveLevel`。
- **最小断言**：高阶技瞬时不可用或空资源的满级帧下，`Gcd` 永不返回低阶兜底技。

#### P-10 热路径设置读取未做空字典回退导致 `SettingAccessException`
- **根因与规则**：禁止热路径直接调 `context.ReadBool`（轻量单测 `new ResolverContext(1, default)` 会抛 `SettingAccessException`），统一经安全读取原语回退与 `RotationUi` 一致的默认值。
- **公共原语**：`SettingQuery.ReadBoolOrDefault` / `ReadIntOrDefault` / `ReadOptionOrDefault`。
- **最小断言**：空 `ResolverContext` 与显式关闭开关的 `ResolverContext` 均不抛异常且行为符合预期。

#### P-11 技能射程、原生可达性与自身/目标圆错配
- **根因与规则**：禁止 `withinRange || IsActionTargetReachable(...) == true` 短路放行原生 `false`；禁止经 `Self` 条目提交敌对技；短于入口射程的技能逐项校验；`.WithoutResolverFallback()` 起手超距须 `Complete`；区分自身圆 `AoeTargetingHelper.CountCircleHits` 与目标圆 `TargetQuery.CountHostileInCircle`。
- **公共原语**：`TargetQuery.CanReach`、`TargetQuery.CountHostileInCircle`、`AoeTargetingHelper.CountCircleHits`。
- **最小断言**：几何在近战距内但 `IsActionTargetReachable == false` 时降级远程；`15–25m` 跳过 `12m`/`15m`/`3m` 短程技。

#### P-12 切态 oGCD 回包宽限期未屏蔽旧态分支
- **根因与规则**：提交切态/瞬间回满 oGCD 后至量谱刷新前，用冷却起转建立有界宽限（`CooldownDurationMs - CooldownRemainingMs <= GraceMs`），量谱翻转即提前解除并屏蔽旧态抢发；禁止无条件固定帧等待。
- **公共原语**：`FrameQuery.Action`、`FrameQuery.RecentlyUsedAction`。
- **最小断言**：量谱未翻转但切态 oGCD 刚进冷却宽限窗时不抢发旧态 GCD，翻转后立刻恢复。

#### P-16 禁读条保护与无轴停手前瞻（`CannotHardcast` / `WorldHints`）
- **根因与规则**：移动、`frame.HoldCasts` 与 `frame.WorldHints.MaxCastTimeMs is <= 0` 均阻断硬读条，统一用 `FrameQuery.CannotHardcast(frame)` 替代零散 `IsMoving` 判断；无轴时若 `WorldHints.IsAvailable` 且 `NextDowntimeInMs >= 0`，按停手前瞻倾泻资源并止损长铺垫读条，`default(WorldHints)` 安全降级。
- **公共原语**：`FrameQuery.CannotHardcast`、`WorldHints`（`MaxCastTimeMs` / `NextDowntimeInMs`）。
- **最小断言**：`HoldCasts` 或 `MaxCastTimeMs == 0` 站定不交硬读条；`NextDowntimeInMs` 临近时停交阵地并倾泻瞬发。

#### P-17 通道引导与减伤互斥（`ChannelGuard`）
- **根因与规则**：处于通道引导状态（武装戍卫、命运之轮、默想、火焰喷射器、即兴表演）时，在 `Gcd`、`Ogcd` 与 `SelectMitigation` 入口统一检测引导状态并返回 `StopLane` 或 `null`，防常规技或减伤打断引导。
- **公共原语**：`ChannelGuard.HoldIfChanneling` / `ChannelGuard.IsChanneling`。
- **最小断言**：携带引导状态帧时 `Gcd`/`Ogcd` 返回 `StopLane`，`SelectMitigation` 返回 `null`。

#### P-18 位移与突进安全门控（`WorldHints`）
- **根因与规则**：自动突进、固定距离位移或后跳前校验 `ImminentSpecialMode != WorldSpecialMode.NoMovement` 与对应安全标志（`IsDashSafe` / `IsFixedDashSafe` / `IsBackdashSafe` `!= false`）；来源不可用（`null`）时按安全放行。
- **公共原语**：`WorldHints`。
- **最小断言**：`IsDashSafe == false` 或 `ImminentSpecialMode == NoMovement` 时跳过自动突进；`default(WorldHints)` 放行。

---

## 二、ACR 横向巡检清单

1. - [ ] 需跨波次准备的职业已注册 `ResolverLane.Pull` 与 `ResolverLane.Always`，脱战能力技设 `AllowIdleOgcd = true`，并拦截 `DutyState.Complete` / `Countdown` / `IsBetweenAreas` / `IsDead`。
2. - [ ] 接战预备分支按 `AoeTargetingHelper` 实际命中区分单群，持有预备态不发呆、不重读进态技。
3. - [ ] 4 人本小怪接入 `DungeonTrashQuery`（放行 Boss、高难与训练假人）并与 `DungeonSaveBurst` 联动。
4. - [ ] 阵地与双充能大招经 `MotionStateTracker` 校验站定窗（`>= 1_500ms`）与可用资源，小怪 2 层留 1 层给 Boss。
5. - [ ] 计时/充能防溢出同步检查 `RemainingMs` / `NextChargeRemainingMs`，非 `stacks >= max` 单边判断。
6. - [ ] `PickOgcd` 查询瞬发 GCD 必传 `forecast: true`，站定交瞬发增益前经 `PickGcd(..., forecast: true)` 核验需读条。
7. - [ ] 硬读条统一经 `FrameQuery.CannotHardcast(frame)` 门控，自动突进/后跳校验 `WorldHints` 位移安全标志。
8. - [ ] 通道引导技能在 `Gcd`、`Ogcd` 与 `SelectMitigation` 入口均接入 `ChannelGuard`。
9. - [ ] `!readyToLeave` 补全中间层升层出口，战斗失目标切态经 `MotionStateTracker` 防抖 `>= 1_500ms`，拦截低蓝战复误进高耗蓝态。
10. - [ ] 切态 oGCD 具备基于冷却起转的宽限与量谱翻转提前解除；`IdleOgcd` 让位区分 `forecast` 与实发。
11. - [ ] 射程与原生可达性统一经 `TargetQuery.CanReach`（禁 `||` 短路），短程技逐项核验，非替换低阶技补上限等级守卫（`RoutineGuard`）。
12. - [ ] 设置统一经 `SettingQuery` 安全读取（空 `ResolverContext` 不抛异常），代码零汉字字面量（`AEAS0001`）。
13. - [ ] 热路径保持零堆分配（`Benchmarks` 全 23 职 `<= 64 B/frame`），跨帧状态在 `Reset()` 清零，且具备对应单测与训练假人/高难验证。
