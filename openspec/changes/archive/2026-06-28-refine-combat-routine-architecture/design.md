## Context

当前 CombatRoutine 仍处于早期原型阶段，已经具备可运行的调度器、基于 MemApi 的动作执行、`RotationManager` DLL 加载，以及一个 Demo Bard ACR。由于原型阶段优先跑通链路，当前代码存在一些结构问题：模块内部类型名带有冗余 `Combat` 前缀，文件全部平铺，`ICombatActionExecutor` 与 `IMemApiAction` 职责重复，目标类型也存在重复建模。

下一轮迭代的重点不是继续堆功能，而是先把架构整理到适合长期 review 和扩展的状态。旧版 AEAssist CombatRoutine 中有不少值得保留的核心概念，例如 `Slot`、`SlotAction`、`SlotResolver`、`SlotSequence`、强制队列、高优先级 GCD/oGCD 队列、Rotation Entry 加载和 Rotation 生命周期事件。AEAssist4 应保留这些概念，但边界需要更清晰：Core 模块代码依赖公开 MemApi 接口，模拟器通过替换 MemApi 实现来模拟行为，外部 ACR 只依赖公开 CombatRoutine 契约。

## Goals / Non-Goals

**Goals:**

- 将 CombatRoutine 内部类型改成更简洁的领域命名。
- 将 CombatRoutine 文件按职责拆分到子目录，降低 review 成本。
- 移除 `ICombatActionExecutor`，统一通过 `IMemApiAction` 作为动作执行边界。
- 用统一的 `TargetType` 替代重复的目标类型枚举。
- 保留当前可运行的 Demo ACR，并同步迁移到新 API。
- 按阶段补齐旧版 CombatRoutine 能力：先做架构清理，再补 Slot 行为、Sequence、事件、Rotation 元数据、当前 Rotation、战斗状态和更完整的目标/动作模型。

**Non-Goals:**

- 不在本次变更中实现完整生产级 Bard 逻辑。
- 不在一次实现里补齐旧版 CombatRoutine 的所有能力。
- 不为当前 pre-release 外部 ACR API 做兼容层。
- 不允许外部 ACR DLL 或 CombatRoutine 调度代码直接调用 FFXIVClientStructs。

## Decisions

1. 模块内部使用简洁领域命名。

   `CombatSlot`、`CombatSlotAction`、`CombatSlotMode`、`ICombatSlotResolver` 将改为 `Slot`、`SlotAction`、`SlotMode`、`ISlotResolver`。这些类型已经位于 `AEAssist4.CombatRoutine` 命名空间下，继续保留 `Combat` 前缀只会增加噪声。`CombatRoutineModule`、`CombatRoutineService` 这类模块入口类型可以暂时保留当前命名，因为它们会出现在 DI、UI 和日志中。

   备选方案是保留所有 `Combat*` 前缀以增强全局可读性。该方案不采用，因为 reviewer 大部分时间是在 CombatRoutine 命名空间内阅读这些类型，额外前缀无法提供足够价值。

2. 移除动作执行器抽象。

   调度器将直接通过 `IMemApiAction` 查询动作可用性、GCD 状态、动作队列状态、目标执行和动作元数据。模拟器已经可以替换 `IMemApiAction`，这符合项目已有的 MemApi 边界。额外的 `ICombatActionExecutor` 只是把同一职责再包装一层。

   备选方案是保留 `ICombatActionExecutor` 用于单元测试。该方案不采用，因为测试能力应来自 fake `IMemApiAction` 和调度器状态测试，而不是额外执行器抽象。

3. 统一目标模型为 `TargetType`。

   `CombatActionTargetKind` 和 `SpellTargetType` 的职责重叠。后续统一使用 `TargetType` 表达 SlotAction 和 MemApi 动作执行的目标选择。第一阶段只保留 `Auto`、`Self`、`CurrentTarget`，后续再扩展目标的目标、小队序号、指定 EntityId、动态目标和地点目标。

   备选方案是继续使用 `SpellTargetType`。该方案不采用，因为后续目标模型不只服务 spell，还会服务 item、potion、虚拟动作和地点动作。

4. 按职责拆分文件结构。

   `Models.cs` 将被移除。建议目录结构如下：

   ```text
   CombatRoutine/
   ├── CombatRoutineModule.cs
   ├── CombatRoutineService.cs
   ├── Slot/
   ├── Scheduling/
   ├── Execution/
   ├── Rotation/
   └── Targeting/
   ```

   这样每个 review 范围都更明确。除非确实是很小且强相关的 DTO 组，否则优先使用小文件而不是聚合模型文件。

5. 旧版能力按阶段补齐。

   第一批实现只做结构清理和 API 简化。后续再依次加入 `SlotAction.WaitType`、强制/高优先级队列策略、`SlotSequence`、Rotation 生命周期事件、当前 Rotation 选择、战斗状态处理、更完整的目标模型，以及更接近真实 ACR 的 Demo Bard。这样可以避免把大规模行为变化和命名/目录迁移混在一个 review 里。

## Risks / Trade-offs

- 外部 ACR API 会被破坏 -> 当前 API 仍处于 pre-release，且目前只有 Demo 项目依赖它，可以接受直接破坏式调整。
- `TargetType` 可能与其他命名空间类型冲突 -> 将其放在明确命名空间下；若后续出现冲突，调用处使用显式 using alias。
- `RotationManager` 卸载不彻底 -> 每个 ACR 文件夹使用独立 collectible `AssemblyLoadContext`，卸载前先 dispose entries，并要求 ACR 在 `Dispose` 中注销自身事件/Resolver。
- 调度器可能过度依赖 MemApi -> 调度器只依赖 `IMemApiAction`，所有 FFXIVClientStructs 调用仍封装在 `Framework/MemApi`。
- 功能补齐范围可能失控 -> 按任务清单分阶段实现，不在架构清理阶段实现生产级 Bard 行为。

## Migration Plan

1. 先改名和移动文件，保持现有行为不变。
2. 删除 executor 抽象，让调度器直接使用 `IMemApiAction`。
3. 统一目标枚举并更新 Core、MemApi、Demo ACR 调用点。
4. 构建 Core 和 Demo ACR。
5. 按任务清单继续补齐旧版能力。
