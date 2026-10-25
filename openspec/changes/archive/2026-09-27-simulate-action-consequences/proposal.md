# 让提交的动作在模拟世界里产生后果

## Why

**世界会走时间了，但动作仍然没有后果。** 承接 `establish-simulated-combat-world` 之后，时间能推进，可 `BardScenarioController.TryUseAction`（`test/AEAssist4.Simulator/DalamudMock/BardScenarioController.cs:268-278`）做的仍然只有两件事：推一下 `_actionSequence`、把药丢进 `_itemsOnRecast`。技能永远可用、GCD 永远恒定、动画锁恒为 0：

| 读数 | 今天 | 出处 |
|---|---|---|
| `IsActionOffCooldown` | `=> true` | `:242` |
| `GetCooldownMs` | `=> 0` | `:246` |
| `GetNextChargeMs` | `=> 0` | `:248` |
| `GetRecastTime` | `TimeSpan.Zero` | `:249` |
| `MaxCharges` | `=> 1` | `:251` |
| `AnimationLock` | `=> 0` | `:238` |
| `GetGCDDurationMs` | `=> 2_500` | `:244` |
| `GetRemainingGCDMs` | 按场景给 `1_000` 或 `0` | `:245` |
| `IsReady` / `IsUnlocked` / `IsLevelEnough` / `IsResourceSufficient` | `=> true` | `:239` / `:240` / `:241` / `:243` |

**这一条决定了三件事今天验证不了。**

1. **`ActionReady` 的 false 分支没有来源。** ACR 里所有"这个 GCD 先打那个""等 CD""等充能"的规则，在模拟器里永远走的是同一个分支。`docs/wotou-acr-requirements.md:1097` 起的验收基准里"Proc/Aura 和 gauge 实时变化"、"step timeout 后 skip 或 abort"正是这一面。
2. **attempt 的超时路径走不到。** 即使有了时钟，`IActionExecutionHost.ValidateLive`（`Modules/CombatRoutine/Scheduling/CombatRoutineService.cs:354-388`）依赖的 `IsReady`/`IsUnlocked`/`IsLevelEnough` 全返回 true，除道具之外没有会失败的门。
3. **`combat-routine-package-demo` 的既有义务只算名义满足。** 那条要求 fixture "deterministically provide ... action replacement/cooldowns/charges"——今天 cooldowns/charges 是常量，"提供"的是恒就绪。

**为什么现在做。** 世界上一步只立了骨架；骨架里没有"用了之后世界变了"这条规则，模拟就永远停在"能跑通、画得出、复现得出交互"这一档，到不了"战斗流程可以完全模拟"。这是到那个目标之间最短的一段。

## What Changes

**A. 动作机制进世界**

`SimulatedCombatWorld` 实现 `IMemApiAction`（**22 个成员**：`AnimationLock` 一个属性 + 21 个方法，`Framework/MemApiInterface/IMemApiAction.cs`），`BardScenarioController` 不再实现它。理由不是搬家，是**后果必须写在同一个状态上**：今天 controller 同时实现 `ICombatFrameSnapshotSource` 与 `IMemApiAction`（`:29`），两个接口本来就是同一个子系统的两个视图；把它们合到一个持有者上，读写才不会各算各的。

**B. 提交动作产生后果**

`TryUseAction` 之后：复唱起转、动画锁置位、GCD 起转、资源扣除、道具/药水进复唱、动作序号推进（这一条今天已有，保留）。**失败的动作不改状态**——世界返回失败结果并且什么都没发生，与真实适配器"没发出去就是没发出去"一致。

**C. 时间推进让这些状态演化**

推进 `deltaMs` 之后：GCD 剩余递减并在归零后重新可用、复唱按"资源条"语义恢复、充能层数回复、动画锁递减、咏唱推进、状态 `RemainingMs` 递减并在到期后消失、血量按场景声明的变化量增减、血量归零的实体在帧上变成已死亡/不可选中。

**D. 复唱的口径照抄真实适配器**

世界的复唱读数 SHALL 与 `Framework/MemApi/AGENTS.md:90-98`（改造前的位置）记的那套"资源条"语义同口径：`Total` = 单次复唱 × 满充能层数，`Elapsed` 用掉一层扣单次复唱，"还要多久能用" = `max(0, Total / 满充能层数 − Elapsed)`。**同一个 ACR 在两个环境下读到的"还要多久"必须是同一个算法**，否则模拟器给出的结论在真机上不成立。

**E. 动作规格由场景声明，世界不做游戏表推断**

世界需要知道每个动作的复唱时长、充能层数、资源消耗、射程、连击替换关系。这些在模拟环境里没有 Lumina 可查（见 `establish-simulated-combat-world` 的三面墙），所以 SHALL 由环境显式声明。**未声明的动作 SHALL 报不可用，SHALL NOT 假定就绪**——"假定就绪"正是本变更要修掉的那个毛病。默认值给到能跑 Bard 的程度（GCD 2500ms 之类），场景按需覆盖。

**F. 确定性**

同一 setup + 同一推进序列 SHALL 产生逐帧一致的结果。世界 SHALL NOT 引入随机数、墙钟或线程依赖；"看起来随机"的变化（如 Proc 触发）由场景**显式声明的替换关系**给出——声明是静态的，世界没有"某个时点触发"这个维度（见 spec 里那条口径）。

## Capabilities

### New Capabilities

- `combat-simulation-dynamics`: 模拟世界里"动作提交产生什么后果、复唱与状态怎样随时间演化、这些规则的数据从哪里来"的契约。

### Modified Capabilities

无。本变更只往模拟环境里加行为，不改任何既有 capability 的要求。

## Impact

- **模拟世界**：`SimulatedCombatWorld` 加动作机制状态与规则（复唱组、充能、GCD、动画锁、咏唱、状态计时、血量、动作规格表），实现 `IMemApiAction`。
- **模拟器**：覆盖回调里 `IMemApiAction` 改为指向世界；`BardScenarioController` 去掉 `IMemApiAction` 实现，只留场景 setup 与交互注入。
- **场景**：10 个 Bard 场景各要声明它用到的动作规格（**本变更最大的落地成本**）；`MockMemApiData` 里的技能/物品名字典不动。
- **测试**：新增世界动态单测（提交 → 读数变化 → 推进 → 恢复就绪、复唱语义与真实适配器同口径断言、确定性断言）；`SimulatorBardScenarioTests` 仍应全绿（场景行为应当不变，除非某场景本来就依赖"恒就绪"）。
- **文档**：`test/AEAssist4.Simulation/AGENTS.md`、`test/AEAssist4.Simulator/AGENTS.md`、`DalamudMock/AGENTS.md`、`docs/combat-routine-simulator-fixtures.md`。
- **不受影响**：线上路径一行不改；真实适配器、`ServiceRegistrar`、帧契约都不动。

## Roadmap

1. `establish-simulated-combat-world`（阶段 0，已完成的前置）：世界与虚拟时钟。
2. **本变更**（阶段 1）：动作产生后果。
3. `simulate-dalamud-game-objects`（阶段 2）：世界支撑的 Dalamud 对象层 + 环境面清单；末尾留阶段 3（录制与回放）的 Future 计划。
