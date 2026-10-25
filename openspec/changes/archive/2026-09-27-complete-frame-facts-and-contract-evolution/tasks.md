> 落地顺序即依赖顺序。每步结束都应能单独编译通过。契约面改动全部是加法（新字段具名 `init` 属性、新类型、新静态方法），ABI 走 minor。
>
> 全部条目已落地（`dotnet build AEAssist4.sln -c Release` 0 错误；`dotnet test test/AEAssist4.CombatRoutine.Tests -c Release` 406 通过 / 0 失败；`--bard-smoke` exit=0；benchmark 各档分配与 2026-09-26 那轮一致；`openspec validate --strict` 通过）。与计划有出入的三处记在末尾。

## 0. 顺带清理：上一个 change 的文档漂移

- [x] 0.1 `docs/acr-guide.html`：热键那节还在教 `BindingKind.Plan`（示例 + prose + 数据流图 + freeze 校验表），改成三档绑定（`PriorityRequest` / `Mutation` / `Command`）；timeline action 那节还写着 `NamedPlanRequest` 与 `StrategyControlMutation`，改成实际四类（`NamedCommandInvocation` / `SettingMutation` / `TimelineVariableMutation` / `HotkeyInvocation`）。
- [x] 0.2 `docs/acr-architecture.html` 与 `docs/diagrams/acr-architecture.mmd`：`PlanDefinition + PlanBinding` 改成"plan 只能由 ACR 代码按 key 请求"；重新渲染 `.svg` 并内联回 HTML。
- [x] 0.3 `docs/diagrams/combat-routine-frame.mmd`：「提交后反馈：plan 绑定或失败」改成 plan 步进状态机；重新渲染并内联回 HTML。
- [x] 0.4 `src/AEAssist4/Modules/CombatRoutine/Timeline/AGENTS.md:16`：五个子类 → 四个（去掉 `NamedPlanRequestAction`），与反射断言一致。
- [x] 0.5 `src/AEAssist4/Modules/CombatRoutine/Timeline/EncounterTimelineLoader.cs:50` 与 `src/AEAssist.ACR.Demo/AEAssist.ACR.Demo.csproj:31` 的注释去掉 "plan binding"。

## 1. 契约：新类型与字段

- [x] 1.1 新增 `Identity/JobRole.cs`：`enum JobRole : byte { None = 0, Tank = 1, MeleeDps = 2, RangedDps = 3, Healer = 4, MagicDps = 5 }`，注释写明值对齐 `ClassJob.Role`、与 Core `ICharacterExtensions` 的既有约定一致、**不提供 JobId→JobRole 的手写映射表**（值由帧给）。
- [x] 1.2 `PlayerSnapshot` 加 `JobRole? Role` / `float? HitboxRadiusYalms`；`PartyMemberSnapshot` 加 `Role` / `PositionYalms` / `FacingRadians` / `HitboxRadiusYalms` / `IsCasting` / `CastActionId` / `CastRemainingMs` / `IsTargetable`；`EntitySnapshot` 加 `IsBoss` / `ShieldPercent`；`StatusSnapshot` 加 `CanDispel`；`EncounterSnapshot` 加 `InBossBattle` / `InMission` / `InDeepDungeon` / `IsBetweenAreas`；`ActionAttempt` 加 `TargetLocationYalms`。**全部是具名 `init` 属性，主构造器一个都没动**——既有位置实参调用点（测试、benchmark、simulator）零改动即通过编译。
- [x] 1.3 修正既有字段的语义注释：`PartyMemberSnapshot.Slot` 改成 1-based（1..8）；`EntitySnapshot.IsMoving` / `InCombat` 注明"当前来源不提供，恒 null"；`EncounterSnapshot.IsLevelSynced` / `SyncedLevel` 注明推导来源与不覆盖的范围；`PlayerSnapshot.IsMoving` / `EncounterSnapshot.CombatElapsedMs` / `ActionStateSnapshot.RecastGroup` / `ExecutionHistoryEntry.TargetLocationYalms` 注明真实来源。
- [x] 1.4 `FrameQuery` 加派生 helper（全部 `in TFrame` 泛型静态、纯函数、零分配）：`HpPercent` / `MpPercent` 三组重载、`HitboxDistanceYalms`（三种组合，中心距减双方 hitbox 半径、下限 0）、`TryPartyEntity`、`HasDispellableDebuff`。`HpPercent` 在 `MaxHp` 缺失或 `<= 0` 时返回 `null` 而不是 0。验证：`FrameQueryTests` 新增 7 条。
- [x] 1.5 `ContractsAbiVersion` 13.0 → 13.1（`AbiMinor = 1` + 版本说明一行），同步 `docs/combat-routine-release-baseline.md:5`、`AbiVersionTests`（改名 `CurrentIsMajorThirteenMinorOne` 并补"旧 minor 仍受支持 / 新 minor 不被旧宿主支持"两条）与 `ContractsAbiPhaseOneTests:28`。

## 2. 契约：演化规则与守卫

- [x] 2.1 `src/AEAssist4.CombatRoutine.Contracts/AGENTS.md`：第 15 条重写为"演化只做加法；加法升 minor，删改升 major"，含机制依据（宿主 ALC 按名共享唯一类型身份、ABI 只写日志）与安全/破坏两张清单；新增第 18 条（新字段用具名 `init` 属性）、第 19 条（每个字段要么有可信来源要么写明没有；派生量进 helper）、第 20 条（不要为内容知识手写表）。
- [x] 2.2 `docs/combat-routine-release-baseline.md`：ABI 13.1 + 一段"ABI 版本的用法"（加法 minor / 删改 major；真兜底是两张清单加表面快照测试）。
- [x] 2.3 生成 `test/AEAssist4.CombatRoutine.Tests/ContractsSurface.txt` 基线（1788 行；公开类型 + 全部公开成员，**含 `ctor` / `Deconstruct` / `Equals` / `op_Equality` 与枚举成员的值**），由测试内的 `AEASSIST4_REGENERATE_CONTRACTS_SURFACE=1` 重新生成。
- [x] 2.4 `ContractsSurfaceTests` + 渲染器 `ContractSurface`：逐行比对并输出可读 diff 与重生成指令。**实测过守卫本身**：临时给 `PartyMemberSnapshot` 追加一个位置参数 → 测试红在 `ctor(...)` 与 `Deconstruct(...)` 两行上（正是旧 IL 会炸的地方）；撤回后恢复绿。

## 3. 宿主：填事实

- [x] 3.1 `MemApiCombatFrameSnapshotSource` 注入 `IMemApiCombat` 与 `IMemApiTarget`；`PlayerSnapshot` 填 `IsMoving` / `Role` / `HitboxRadiusYalms`；`PartyMemberSnapshot`（含单人兜底那条）填 `Role` / `PositionYalms` / `FacingRadians` / `HitboxRadiusYalms` / 读条三项 / `IsTargetable`。
- [x] 3.2 `EntitySnapshot` 填 `IsBoss`（`MemApiCombat.IsBoss`，其中 BNpcBase.Rank 那半按 `BaseId` 记忆化——顺手把 `MemApiParty` 每帧每 T 重算的那份也收进同一个缓存）与 `ShieldPercent`；`StatusSnapshot` 填 `CanDispel`（按 `StatusId` 记忆化，稳态只在遇到新 id 时插入）。
- [x] 3.3 `EncounterSnapshot` 填 `CombatElapsedMs`（宿主按 `InCombat` 上升沿记开怪时刻）、`InBossBattle` / `InMission` / `InDeepDungeon` / `IsBetweenAreas`、`IsLevelSynced` / `SyncedLevel`（按决策 7 推导）。同时把 `IMemApiDuty.IsUnrestrictedParty()`（全仓无人调用的死代码，名字与实现不符：实现算的是等级同步）改成 `byte? LevelSyncLevel()`，mock 同步。
- [x] 3.4 `ActionStateSnapshot.RecastGroup` 填上：`IMemApiAction` 加 `ushort? RecastGroup(uint)`（`MemApiAction` 内部已有同一调用），动作分支填、物品/虚拟动作分支保持 null。
- [x] 3.5 `ActionAttempt` 加 `TargetLocationYalms` 具名 `init` 属性；`CombatScheduler` 建 attempt 时从锁定目标取坐标，`AttemptLedger` 的两处 `Record` 把它写进执行历史。

## 4. 宿主与 Demo：用起来

- [x] 4.1 Demo 删 `src/AEAssist.ACR.Demo/Kit/PartyRoles.cs`（连同那张 40 项职业表）；`BardHotkeyCommands.PickPaeanTarget` 改成读帧内 `member.Role`，只留"坦克 → 治疗 → 输出"的排序策略；判据升级为三级（角色次序 → 身上真带可驱散减益 → 血少），因为 `StatusSnapshot.CanDispel` 让"驱散类判定"不再需要状态 id 表。`Kit/AGENTS.md` 与 `AGENTS.md` 同步。
- [x] 4.2 Demo 两处手算 HP 百分比（`Resolvers/OgcdUtilityRules.cs`、`BardHotkeyCommands.cs`）改用 `FrameQuery.HpPercent`。

## 5. 测试与验收

- [x] 5.1 新增 `FrameQueryTests` 7 条（百分比取整与"算不出来报 null"、hitbox 距离扣半径且下限 0、位置缺失报 null、`TryPartyEntity`、`HasDispellableDebuff` 只认 `true`）。**调整**：原计划的"采样器填值测试"在本仓做不了——真实采样器 `MemApiCombatFrameSnapshotSource` 依赖 Dalamud 的 `IObjectTable` 等接口，测试工程里没有这层 mock（本仓的 mock 都在 `ICombatFrameSnapshotSource` 这一层）。改为由 simulator 场景补上新事实 + 契约层用例覆盖语义，并在报告里说明。
- [x] 5.2 `CombatRoutineServiceTargetTests.PartySlotIsOneBased`：`ForPartySlot(1)` / `(2)` 命中对应成员，`ForPartySlot(0)` 报 `TargetMissing`（不静默落到 1 号槽位）。
- [x] 5.3 更新受影响的既有测试与 fixture：`BardHotkeyCommandTests`（帧构造改成显式给 `Role` 与状态表的 `CanDispel`，判据换三级后重写 8 条）、`AbiVersionTests`、`ContractsAbiPhaseOneTests`、`Simulator/DalamudMock/BardScenarioController`（小队补角色/位置/hitbox/读条，实体补 `IsBoss` / `ShieldPercent`，状态补 `CanDispel`，`MockMemApiDuty` 换 `LevelSyncLevel`）。`Benchmarks/Program` 无需改（它的假来源不产小队成员）。
- [x] 5.4 `dotnet build AEAssist4.sln -c Release`：0 错误（28 个警告全是测试工程里既有的 xUnit 分析器提示）。
- [x] 5.5 `dotnet test test/AEAssist4.CombatRoutine.Tests -c Release`：406 通过 / 0 失败。
- [x] 5.6 零分配复测：`dotnet run --project test/AEAssist4.CombatRoutine.Benchmarks -c Release -- --output artifacts/CombatRoutineBenchmarks`——`frame publisher` 0.00 B/frame、`full Bard no-decision` 0.01、`idle` 0.01，与 2026-09-26 那轮逐档一致；`priority replacement` 1106 与 `weave reservation` 3.15 也是既有值。
- [x] 5.7 `dotnet run --project test/AEAssist4.Simulator -c Release -- --bard-smoke`：exit=0。

## 6. 文档与规范

- [x] 6.1 `docs/combat-routine-package-authoring.md`：新增"帧能给你什么"一节（六组分区逐条列事实）、"派生量走 helper"一段、"今天拿不到的"表（逐实体移动/战斗状态、其余 19 个量谱、条件位集、互动物件种类、仇恨、地面效果）；边界一节补"契约只做加法"。
- [x] 6.2 `docs/combat-routine-frame.html` 与 `docs/diagrams/`：核对后**无需改**——帧面字段不在图或正文里枚举，图描述的是发布与回调时序（本次只改了 0.3 那一句措辞）。
- [x] 6.3 `docs/combat-routine-capacity-and-overflow.md`：新增字段都是标量或 `Nullable<标量>`，不涉容量；文档未枚举帧字段，**无需改**。（顺带发现 `docs/combat-routine-timeline-format.md` 早就把 `CombatElapsedMs` 写成可用的 timeline fact，而它一直是 null——本次改动让文档与实现对齐，无需改文档。）
- [x] 6.4 `src/AEAssist.ACR.Demo/AGENTS.md`、`Kit/AGENTS.md`、`src/AEAssist4.CombatRoutine.Contracts/AGENTS.md`、`test/AEAssist4.CombatRoutine.Tests/AGENTS.md` 按仓规约定 3 同步。
- [x] 6.5 spec delta：`combat-routine-combat-snapshot`（改"公共 DTO…"这条，逐字保留既有 11 个 scenario 标题，新增 3 条）、`combat-routine-rotation-loading`（新增"契约演化只做加法"）、`combat-routine-targeting`（`PartySlot` 1-based）、`combat-routine-authoring-helpers`（新增派生量 helper 一条）。
- [x] 6.6 `openspec validate complete-frame-facts-and-contract-evolution --strict` 通过。

## 与计划的三处出入

1. **`IsUnrestrictedParty` → `LevelSyncLevel`（3.3）**：计划里要先看能不能直接复用 `IMemApiDuty.IsUnrestrictedParty()`，落地时发现它是死代码且名不符实（实现算的是等级同步），于是改成诚实的读法，`IsUnrestrictedParty` 不再进契约。
2. **队友保护判据（4.1）**：上一版 Demo 用血量阈值，因为状态 id 是内容知识、不该臆测。本次 `CanDispel` 进帧之后这个障碍消失了——判据升级成"角色次序 → 真有可驱散减益 → 血少"，正是用户最初那个"对有负面 buff 的队友使用技能 A"的场景，且不带任何状态 id 表。
3. **采样器单测不可行（5.1）**：见上。
