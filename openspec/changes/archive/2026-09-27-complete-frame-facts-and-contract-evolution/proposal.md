# 补齐帧事实，并把契约演化规则立起来

## Why

三件事凑到一起了。

**一、契约里有字段在说谎。** `CombatFrame` 上有 6 个字段被**声明**了、但生产来源每帧都传 `null`：`PlayerSnapshot.IsMoving`、`EntitySnapshot.IsMoving` / `InCombat`、`EncounterSnapshot.CombatElapsedMs` / `IsLevelSynced` / `SyncedLevel`、`ActionStateSnapshot.RecastGroup`、`ExecutionHistoryEntry.TargetLocationYalms`。作者看到字段以为有，写出来的规则永远走不到那个分支。其中 `CombatElapsedMs` 已经**造成了功能缺陷**：`CombatScheduler` 用 `InCombat` + `CombatElapsedMs` 判 `PlanActivationPolicy.CombatStart`，恒 null 意味着这条起手路径在生产上永不触发；时间轴的 `TimelineEncounterFact.CombatElapsedMs` / `IsLevelSynced` 同理永远读到 null。

**二、作者在抄宿主已经有了的东西。** 最典型的是角色（Tank/Healer/DPS）：`MemApiCombat.Role` 一行 `ClassJob.Value.Role` 就读到，`MemApiParty` 每帧都在读它算 Tanks/Healers/Dps 列表，但契约里 `PartyMemberSnapshot` 只有 `JobId`——于是 `Kit/PartyRoles.cs` 手写了一张 40 项职业表，且**新职业会静默落进 `_ => Dps`**（不报错，但挑错人）。同类还有：队友的位置/朝向/hitbox/读条/可选中全在 `EntitySnapshot` 上而队友快照里没有（作者只能拿 ObjectId 回实体表线性反查）；`Action.CastType` 这类游戏表值被抄成常量；HP 百分比两处各写一遍且写法不一致（一处 `int` 截断乘法、一处 `float` 除法）。

**三、"不会影响旧 ACR DLL"这条约束今天没有守卫。** 实测结论（见 design 的 Decision 1）：`AEAssist4.CombatRoutine.Contracts` 由宿主 ALC 按 simple name 共享**唯一类型身份**，ABI 版本只写日志、**不构成加载门禁**。所以"不破坏旧包"完全靠人工纪律，靠不住：给 record struct 追加主构造参数看起来是无害的，实际会让旧包在 `CreateRotation` 里 `new T(...)` 时炸成整目录 `PrepareFailed`；给作者实现的接口加抽象成员会在 `GetTypes()` 处炸；删任何一个公开成员都是 `MissingMethodException`。这些既没有写下来，也没有测试钉住。

## What Changes

**A. 契约演化规则 + 守卫测试（本次的机制部分）**

- 在 `Contracts/AGENTS.md` 与 `docs/combat-routine-release-baseline.md` 写清两张清单：**加法安全**（新类型、新枚举值、新静态方法/helper、给宿主实现的接口加成员、给"作者只读"的形状加字段）与**破坏**（删/改任何公开签名、给作者实现的接口加抽象成员、改作者会构造的形状的主构造器）。
- 新增 `ContractsSurfaceTests`：反射出契约程序集的**全部公开成员**（含 record 生成的 `Deconstruct`/`Equals`/`PrintMembers`）与仓库内一份基线清单逐行比对。删成员、改签名、给位置参数加/删字段 → 失败；纯加法 → 通过但需要显式把新成员写进基线。**这把"别破坏旧 ACR"从纪律变成可执行断言。**
- `ContractsAbiVersion` 13.0 → **13.1**（加法走 minor：`IsSupportedBy` 是 `Major == && Minor <=`，正好表达"旧包在新宿主上照跑、新包要新宿主"）。

**B. 填上"声明了但恒 null"的（6 项）**

`PlayerSnapshot.IsMoving`、`EncounterSnapshot.CombatElapsedMs`、`EncounterSnapshot.IsLevelSynced` / `SyncedLevel`、`ActionStateSnapshot.RecastGroup`、`ExecutionHistoryEntry.TargetLocationYalms` 全部按真实来源填上。`EntitySnapshot.IsMoving` / `InCombat` 当前**没有**可信来源（游戏只给玩家级的 `AgentMap.IsPlayerMoving`，没有逐实体移动标志），保持 null，但在字段注释里写明"来源不提供，恒 null"，不再让字段看起来像有值。

**C. 补作者要的数据（廉价、来源可信）**

- 新枚举 `JobRole`（值对齐 `ClassJob.Role`，与 Core 既有的 `GetRole()==1/2/3/4/5` 约定一致）；`PlayerSnapshot` 与 `PartyMemberSnapshot` 各加 `Role`。**Demo 的 `Kit/PartyRoles.cs` 40 项表直接删掉**，改读帧。
- `PartyMemberSnapshot` 补齐 `PositionYalms` / `FacingRadians` / `HitboxRadiusYalms` / `IsCasting` / `CastActionId` / `CastRemainingMs` / `IsTargetable`——采样器手里已经有 `ICharacter`，都是同一行的属性读。
- `PlayerSnapshot.HitboxRadiusYalms`（其实规格早就要求 player 带 hitbox，实现漏了）。
- `EntitySnapshot.IsBoss` / `ShieldPercent`（前者复用 `MemApiCombat.IsBoss`，按 `BaseId` 记忆化避免每帧每实体查表）、`StatusSnapshot.CanDispel`。
- `EncounterSnapshot` 补 `InBossBattle` / `InMission` / `InDeepDungeon` / `IsBetweenAreas`——最后一项宿主自己就在用它 gate 整条执行链（`CombatRoutineService.cs:149`），作者却看不到"为什么这帧没动作"。
- 顺带修掉一处**死代码 + 名不符实**：`IMemApiDuty.IsUnrestrictedParty()` 全仓无人调用，实现却是"玩家等级 > 副本同步等级"（等级同步，不是解除限制）。改成诚实的 `byte? LevelSyncLevel()`，`IsLevelSynced` / `SyncedLevel` 就由它算出来。

**D. 派生量改成宿主 helper（作者别各写各的）**

`FrameQuery` 增加 `HpPercent` / `MpPercent`（player / party member / entity 三组）、hitbox-aware `HitboxDistanceYalms`、`TryPartyEntity`（队友 ObjectId → 实体）。全部是 `in TFrame` 泛型静态方法，纯函数、零分配。Demo 里两处手算 HP 百分比改用它。

**E. 修 `PartySlot` 的口径**

`PartyMemberSnapshot.Slot` 注释写"槽位（0-7）"，采样器实际填 `index + 1`（1..8），`ActionTargetResolver` 按等值匹配。也就是说**注释是错的，代码是对的**，但作者照注释写 `ForPartySlot(0)` 会静默拿不到目标。把注释与 `ForPartySlot` 的文档统一成 1-based，并加一条测试钉住。

**明确不做（都记了理由与后续入口）**

- **其余 19 个职业量谱**：`JobGaugePayload` 今天只有诗人；舞者/武僧/龙骑等职业**写不出循环**（Wotou 需求文档 P0 第一条）。这是本次查漏补缺里最大的一块，但它要往 Contracts 搬 20 个 DTO（其中 9 个含 Dalamud 枚举，得先镜像成契约枚举），是决策密集的内容知识活，**单开一个 change**。机制上不需要额外准备：`JobGaugePayload` 加职业就是加法。
- **AoE 形状参数进帧**：`Action.CastType` / `EffectRange` / `XAxisModifier` 可以给，但锥形半角要从 omen 贴图里抠，宿主也未必该懂；已在 `2026-09-25-host-owned-potion-and-per-skill-aoe-shape` 的 design 里记为"本次不做"。
- **条件位集**（受控/骑乘/剧情等）：`ConditionFlag` 成员表本仓没有可信清单，凭印象加一圈枚举正是本次要消掉的那类问题；只加了有仓内证据的 `IsBetweenAreas`。沉默/眩晕是状态不是 condition，作者走 `Statuses`。
- **`ObjectKind` 进帧**：要镜像 FFXIVClientStructs 的枚举，或者发裸字节魔数；现有 `Category` 已覆盖敌/队友/友好三类判断，等有实际需求再说。
- **仇恨 / enmity**：宿主今天也取不到（全仓零命中），要新增 MemApi。
- **`IPlanContext` 暴露 catalog**、**按 catalog key 的已确认计数**：都是真缺口（Demo 用闭包和自写关联循环绕过），但属于 plan/执行历史那两个面，不塞进本次。

## Impact

- 契约（`AEAssist4.CombatRoutine.Contracts`）：新增 `JobRole` 枚举；`PlayerSnapshot` / `PartyMemberSnapshot` / `EntitySnapshot` / `StatusSnapshot` / `EncounterSnapshot` 各加若干字段（**新字段一律用具名 `init` 属性，不进主构造器**，见 design Decision 2）；`FrameQuery` 加若干 helper；ABI 13.0 → 13.1。
- 宿主：`MemApiCombatFrameSnapshotSource` 注入 `IMemApiCombat` / `IMemApiTarget`，逐项填新事实；`IMemApiCombat` 加 `HitboxRadius`、`IMemApiDuty` 加 `LevelSyncLevel`、`IMemApiAction` 加 `RecastGroup` 三个读法；`MemApiParty` 每帧重复算的 `IsBoss` 记忆化；`AttemptLedger` 填 `TargetLocationYalms`。
- ACR：Demo 删 `Kit/PartyRoles.cs`，改读 `member.Role`；两处 HP 百分比改 `FrameQuery.HpPercent`。
- 测试：新增契约面基线清单与 `ContractsSurfaceTests`、`FrameQuery` 派生 helper 测试、采样器填值测试、`PartySlot` 口径测试；`BardHotkeyCommandTests` 的帧构造改成填 `Role`。
- 文档：作者指南加"帧能给你什么"与两条新 helper；`combat-routine-frame.html` 与 `docs/diagrams/` 同步；顺带修上一个 change 遗留的文档漂移（`docs/acr-guide.html` 里还在教 `BindingKind.Plan`、`docs/acr-architecture.html` 与两张 `.mmd` 还写着 `PlanBinding`、`Timeline/AGENTS.md` 说"五个子类"实为四个、Demo csproj 注释里的 plan binding）。
