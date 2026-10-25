## Context

现状事实（都有代码位置佐证，用来支撑 Decisions）：

- **契约是共享唯一身份**：`PackageAssemblyLoadContext.cs:49-50` 对 `AEAssist4.CombatRoutine.Contracts` 按 simple name 直接返回宿主那份；`docs/combat-routine-release-baseline.md:25` 规定包目录不得私带 Contracts.dll。所以不存在"两份布局共存"——旧 DLL 运行时绑定的就是宿主的新契约。
- **ABI 版本不是门禁**：`RotationManager.cs:236-247` 唯一的消费点是 `CoreLogger.Warning(...)`，不受支持也照样继续加载；`ContractsAbiVersion.IsSupportedBy` = `Major == host.Major && Minor <= host.Minor`（`PackageIdentity.cs:41`）。`ContractsAbiVersion` 在 `src/` 下的全部命中只有定义、那条日志与两个 Demo 的 `[assembly:]`。
- **宿主加载期会 `assembly.GetTypes()` + `IsAssignableFrom` + `Activator.CreateInstance`**（`RotationManager.cs:248-249`），任何 `TypeLoadException` 都会被 `:295-307` 接住 → 整目录 `PrepareFailed`、ALC 回收。**不是跳过、不是降级。**
- **作者会构造契约里的值**：`RotationInfo` / `HotkeyChord` / `PriorityRequestTemplate` / `RotationHotkey` / `SettingValue` 等都在包自己的 `CreateRotation` 里 `new` 出来。帧里的形状（`PlayerSnapshot` / `PartyMemberSnapshot` / …）反过来只由宿主构造、作者只读。
- **6 个字段声明了但生产恒 null**：`MemApiCombatFrameSnapshotSource.cs:52-55`（`PlayerSnapshot.IsMoving`）、`:306`/`:310`（`EntitySnapshot.IsMoving` / `InCombat`）、`:194`/`:196`（`EncounterSnapshot.CombatElapsedMs` / `IsLevelSynced` / `SyncedLevel`）、`:253-258`（`ActionStateSnapshot.RecastGroup`）、`AttemptLedger.cs:139/143`（`TargetLocationYalms`）。
- **`CombatElapsedMs` 恒 null 已经是功能缺陷**：`CombatScheduler.cs:679-681` 用它判 `PlanActivationPolicy.CombatStart`，所以这条起手路径生产上永不触发；`TimelineConditionEvaluator.cs:258` 的 `IsLevelSynced` 同理永远 `Unknown`。
- **角色数据宿主本来就有**：`MemApiCombat.cs:126-127` 的 `Role(ICharacter?)` 就是 `ClassJob.Value.Role`；`MemApiParty.cs:103` 每帧都在读它；`Framework/Extension/ICharacterExtensions.cs:9-22` 已经固化了 `1=Tank 2=Melee 3=Ranged 4=Healer 5=Caster` 的约定。契约侧 `PartyMemberSnapshot` 只有 `JobId`。
- **`PartySlot` 注释与实现不一致**：`HeaderAndSnapshots.cs:71` 注释写"0-7"，采样器 `:91` 填 `index + 1`（1..8），`ActionTargetResolver.cs:28-34` 按等值匹配。
- **契约今天自我矛盾**：`combat-routine-combat-snapshot` 的"公共 DTO…"这条规格早就要求 player/entity 都带"有限位置/朝向/hitbox"，但 `PlayerSnapshot` 没有 `HitboxRadiusYalms`。

## Goals / Non-Goals

**Goals**

- 作者**看得到的字段都是真的**：要么有可信来源，要么在注释里明确写着"来源不提供"。
- 作者不必再抄宿主已有的内容知识（职业→角色是范本），也不该被迫把派生量各写一遍。
- "新增信息不破坏旧 ACR DLL"从纪律变成**成文规则 + 可执行断言**。

**Non-Goals**

- 其余 19 个职业量谱（见 Decision 8）。
- AoE 形状参数进帧、条件位集、`ObjectKind`、仇恨、`IPlanContext` 暴露 catalog、按 key 的已确认计数（理由与入口都记在 proposal 的"明确不做"）。

## Decisions

### 1. 先把"什么会破坏旧 ACR"按机制查清，再据此定规则

查到的判定链条只有两条：旧 DLL 的 IL 还能不能解析到它引用过的成员；旧 DLL 里的类型还能不能完成接口映射。据此：

| 改动 | 对已编译旧 ACR |
|---|---|
| 加新类型 / 新枚举值 / 新静态方法与重载 | 安全（旧 IL 不引用它） |
| 给**宿主实现、作者只消费**的接口加成员（`ICombatFrame` / `ICombatRoutineHostAbilities` / `ICallbackContext` / 静态扩展） | 安全（旧包不调用新成员） |
| 给**作者实现**的接口加抽象成员（`IRoutinePackage` / `ICombatRoutinePackageHost` / `ICustomUiTab`） | **破坏**：`GetTypes()` 抛 `TypeLoadException` → 整目录 `PrepareFailed` |
| 删/改任何公开成员签名、改 delegate 的 `Invoke` 签名 | **破坏**：`MissingMethodException`，加载期路径整目录失败、回调期路径该 rotation `Faulted` |
| 给 record struct **追加位置参数** | **破坏**（条件性）：旧 IL 若 `new T(...)` 或 `Deconstruct` 则炸；只是读属性则安全 |
| 加/删 enum 成员的值语义（改值而不是加值） | **破坏**：旧包声明的字节变成 `Enum.IsDefined` 不认 → `InvalidDefinition` |

结论要写进 `Contracts/AGENTS.md` 与 `docs/combat-routine-release-baseline.md`，并让 ABI minor/major 的用法对应上：**加法走 minor，删改走 major**。

### 2. 给"作者只读"的形状加字段，一律用具名 `init` 属性，不进主构造器

这是本次唯一一个会影响以后所有新增的形状决定。

追加带默认值的位置参数（`EntitySnapshot(... bool? IsDummy = null)` 那种先例）对**只读**形状在实践中是安全的，但它同时改变了主构造器的 arity 与生成的 `Deconstruct`。只要某个旧包曾经 `new PartyMemberSnapshot(...)` 或解构过它，就会在加载期炸成整目录失败——这是"看起来无害"的经典形态。

改成体属性：

```csharp
public readonly record struct PartyMemberSnapshot(byte Slot, ulong ObjectId, JobId? JobId, ...)
{
    // 新增事实：具名 init 属性，不进主构造器，旧的构造函数与 Deconstruct 签名一字不动。
    public JobRole? Role { get; init; }
    public Vector3? PositionYalms { get; init; }
}
```

- 旧 IL 引用不到不存在的成员 → 安全；构造与解构 arity 不变 → 安全。
- 宿主侧写成 `new PartyMemberSnapshot(...) { Role = ..., PositionYalms = ... }`，可读性没有损失。
- 代价：同一张表里两种声明风格（老字段位置参数、新字段体属性）。**接受**，并在类型的 XML 注释里写一句"新事实加在体属性里，别动主构造器"，让下一个人不需要重新推导。

*备选*：直接追加带默认值的位置参数。否掉——安全依赖"作者从没构造过这个形状"这个未经验证的假设，而体属性的安全不依赖任何假设。

### 3. 守卫是一条反射快照测试，不是一句规范

`ContractsSurfaceTests` 把契约程序集的公开面（类型 + 全部公开成员签名，**包含 record 生成的 `Deconstruct` / `Equals` / `PrintMembers` / `op_Equality`**）渲染成稳定文本，与仓库内 `ContractsSurface.txt` 逐行比对。

- 删成员、改签名 → 失败，且 diff 直接指出少了哪一行（含"主构造器多了个参数所以 `Deconstruct` 变了"这种形态）。
- 纯加法 → 基线要显式更新，于是"我加东西"这件事在 diff 里可见，不会被顺手带过去。
- 生成成员一定要收进快照：它们正是旧 IL 会碰的那部分。

### 4. 派生量走 `FrameQuery` 而不是占 ABI 字段

HP 百分比、hitbox-aware 距离、队友 ObjectId → 实体反查都是**从已有字段算得出来**的，不是新事实。给它们开字段会让 ABI 面变宽、让宿主每帧多填一遍、还让"谁是权威"变模糊。

放进 `FrameQuery` 的额外好处：加静态方法是**最安全的一类加法**（Decision 1 第一行），且所有 ACR 共享同一份实现——现在 Demo 里两处 HP 百分比一个用 `int` 截断乘法、一个用 `float` 除法，正是"没有统一来源就会各写各的"的证据。

`HpPercent` 的语义要定死：`MaxHp <= 0` 或字段缺失 → `null`（不是 0 —— 0 会被读成"濒死"）。返回 `int?`（0-100，向下取整）而不是 `float`，因为作者拿它跟阈值比，整数没有浮点比较的隐式约定问题。

### 5. 角色按游戏的 5 档给，不按 ACR 的 3 档给

游戏 `ClassJob.Role` 是 1Tank / 2近战 / 3远程 / 4治疗 / 5法系。需求里那句"Tank > Heal > DPS"是**排序策略**，不是数据。契约给 5 档（`JobRole` 值对齐游戏列，与 `ICharacterExtensions` 现有约定一致），"Tank 优先于 Healer 优先于 DPS"留在 ACR：

```csharp
// JobRole 是帧给的，这里只剩"先照顾谁"这个策略。
private static int Priority(JobRole? role) => role switch
{
    JobRole.Tank => 0, JobRole.Healer => 1, _ => 2
};
```

这样"近战/远程/法系"这些信息不会在契约层被抹掉（远程队友优先、法系绑舞伴这类需求迟早要来），而 Demo 里那张 40 项职业表连同它"新职业静默落进 Dps"的隐患一起删掉。

### 6. `IsMoving` / `InCombat` 这类没有来源的：保持 null，但把"没有来源"写进契约

逐实体的移动与战斗状态，游戏侧没有可信读法（只有玩家级的 `AgentMap.IsPlayerMoving`）。按本仓"不可用事实 SHALL NOT 伪装为零/true/false"的既有规范，字段继续报 null，但**注释里写明来源不提供**，并在作者指南里列一份"今天拿不到的"清单——否则作者会像今天一样，写一条永远不会进去的分支。

### 7. 等级同步按副本的同步等级推导，并标明是推导

`MemApiDuty.IsUnrestrictedParty` 已经在读 `ContentFinderCondition.ClassJobLevelSync`（`MemApiDuty.cs:94`），语义在仓里有先例。`IsLevelSynced = 在副本内 && 玩家等级 > 同步等级`，`SyncedLevel` = 该同步等级；不满足条件或读不到 → null（不猜）。

已知不覆盖：FATE、深层迷宫之类不走 `ContentFinderCondition` 的同步源。这个局限写进字段注释与作者指南。

### 8. 19 个职业量谱单开一个 change

它是本次盘点里最大的一块（Wotou 需求 P0：没有 Dancer gauge，舞者循环整个写不出来），但它是**决策密集的内容知识**：20 个 DTO 里 9 个含 Dalamud 枚举（`Song` / `BeastChakra` / `Nadi` / `Kaeshi` / `DreadCombo` / `SerpentCombo` / `DismissedFairy` / `CardType` / `DrawType`），进契约前要先镜像成契约枚举并保证值对齐；`BeastChakra[]` / `CardType[]` 这类数组在帧里还要摊平成定长槽（现有 `BardGauge` 用 `Coda1/2/3` 就是这个做法）。每个字段错了都会静默地让某个职业的循环错，值得单独 review。

机制上不需要为它做任何准备：`JobGaugePayload` 加职业就是加法（Decision 1 第一行），`JobGaugeKind` 里 22 个职业名早就占好了。

## Risks / Trade-offs

- [体属性打破了"同一文件一种风格"] → 在类型注释里写明规则；快照测试会拦住"顺手改成位置参数"。
- [`CanDispel` / `IsBoss` 每帧对每条状态、每个实体查游戏表] → 两者都按 id 记忆化（`Dictionary<uint, bool>`，稳态只查表不插入）。`MemApiParty` 每帧每 T 重算一遍 `IsBoss` 的既有浪费一并收进同一个缓存。
- [字段变多让 `CombatFrame` 这个 800+ 字节的结构体继续变大] → 帧以 `ICombatFrame` 接口传递、宿主只持有一个复用视图（规格"零托管分配"那条已有约束），按值拷贝只发生在宿主内部与测试里；新增字段都是标量或 `Nullable<标量>`。零分配要由 benchmark 复测兜底。
- [新加的事实里有一项是推导（等级同步）] → 边界写进注释与指南；读不到就 null。
- [快照基线是一份需要维护的大文本文件] → 它只在加成员时更新，且更新动作本身就是 review 的抓手；相比"旧包在用户机器上炸成整目录失败"，维护成本可接受。

## Migration Plan

依赖顺序落地，每步都能单独编译：

1. **契约**：`JobRole`；各 snapshot 的体属性；6 项恒 null 字段的填法（宿主侧）；`FrameQuery` helper；修 `Slot` 与 `ForPartySlot` 的 1-based 说明；ABI 13.0 → 13.1。
2. **守卫**：生成 `ContractsSurface.txt` 基线 + `ContractsSurfaceTests`。
3. **宿主**：`MemApiCombatFrameSnapshotSource` 注入 `IMemApiCombat` / `IMemApiTarget` 并逐项填；`IMemApiCombat.HitboxRadius`、`IMemApiDuty.LevelSyncLevel`、`IMemApiAction.RecastGroup` 三个读法；`IsBoss` / `CanDispel` 缓存；`AttemptLedger` 填 `TargetLocationYalms`。
4. **ACR**：Demo 删 `Kit/PartyRoles.cs`、改读帧内 `Role`；两处 HP 百分比换 helper。
5. **测试与文档**：采样器填值测试、helper 测试、`PartySlot` 测试、Demo 测试改帧构造；作者指南 / 图 / 容量文档 / 上一 change 遗留的文档漂移。

回滚：单一未发布 change，回滚即 revert；因为 ABI 是加法（minor），回滚后旧包仍然可加载，但**回滚要重新构建两个 ACR 包**（它们若用了新字段，编不过旧契约）。

## Open Questions

- 条件位集（受控/骑乘/剧情）要不要做：需要一份可信的 `ConditionFlag` 清单；本仓今天只用了 6 个。等有明确清单再加，加法安全。
- `ObjectKind` 进帧的形态：镜像 FFXIVClientStructs 的枚举（有漂移风险）还是发裸字节 + 文档（作者要记魔数）。现有 `Category` 覆盖常见判断，先不加。
- 已确认计数（按 catalog key 累计 Confirmed 次数）该由宿主聚合还是继续让 ACR 自己遍历 `ExecutionHistory`：两个 Demo 各写了一套关联循环，且都要把结果当命名事实报回宿主给时间轴读。
- `IPlanContext` 要不要暴露 catalog 与步骤预算：Demo 现在靠闭包带进去。
