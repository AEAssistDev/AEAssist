## Why

上一阶段已经完成 CombatRoutine 的基础架构、Slot 调度器、Rotation 加载和 Demo ACR，但当前仍更接近“可编译骨架”，还没有达到“可在运行时验证 ACR 行为”的程度。下一阶段需要优先补齐最小可用运行时闭环：选择/重载 ACR、可观察调度状态、基础目标选择、常用动作入口、倒计时/爆发药/热键/QT 的轻量接口。

旧版 CombatRoutine 的迁移范围很大，包含 `BattleData`、Target selector、QT/Hotkey、Potion、Countdown、Setting UI、Trigger line、Overlay、Cloud ACR 等多个系统。本 change 只推进 runtime usability 阶段，避免一次性迁移所有旧版能力。

## What Changes

- 增强 CombatRoutine UI，使用户可以重载 ACR、查看加载记录、选择当前 rotation，并完成 Demo Bard 的运行时验证。
- 补齐 Rotation runtime control API，包括当前 rotation 选择、reset/reload 后状态清理、可展示的运行时状态。
- 将 `ActionTarget` 的扩展从模型推进到 MemApi 执行路径，覆盖 target target、小队成员、指定 entity id、动态目标和地点目标的可验证行为。
- 增加最小目标选择能力，用于当前目标缺失时为 ACR 提供可选自动目标来源，但不迁移旧版完整 TargetSelector UI 和所有筛选模式。
- 增加常用 utility actions 的公开入口：Sprint、Potion、Item、倒计时预插入、简单 hotkey/queue action，供 UI 和 Demo ACR 验证调度路径。
- 为 Demo Bard 增加更接近真实运行的示例：rotation 选择、oGCD、sequence、potion 或 hotkey 触发示例。
- 保持本阶段不迁移旧版 Trigger line、Cloud ACR、Overlay、完整 QT 编辑器和完整职业 ACR 逻辑。

## Capabilities

### New Capabilities

- `combat-routine-runtime-control`: CombatRoutine 运行时控制、状态可视化、rotation 选择和 reload 验证。
- `combat-routine-target-selection`: 最小自动目标选择能力和 ACR 可消费的目标查询入口。
- `combat-routine-utility-actions`: Sprint、Potion、Item、倒计时预插入、hotkey/queue action 等常用动作入口。

### Modified Capabilities

- `combat-routine-scheduling`: 补充运行时控制、倒计时预插入、utility action 入队和更可观察的调度状态要求。
- `combat-routine-targeting`: 将目标模型扩展要求推进到可执行解析行为，覆盖动态目标和地点目标失败/降级策略。
- `combat-routine-rotation-loading`: 补充 UI 选择 current rotation、reload 后显示加载结果、Demo Bard 可验证要求。

## Impact

- 主要影响 `src/AEAssist4/CombatRoutine/` 下 `Scheduling`、`Rotation`、`Targeting`、`CombatRoutineModule` 和 Demo ACR。
- 可能需要扩展 `Framework/MemApiInterface/IMemApiAction`、`IMemApiTarget`、`IMemApiParty`，并在 `Framework/MemApi/` 中补齐真实适配器行为。
- 需要同步更新 `Config/loc/*.json` 中 CombatRoutine UI 文案。
- 需要保留 Simulator 的 MemApi 替换路线，必要时补 Mock 以支持 runtime 验证。
- 不引入新的外部运行时依赖；不直接在 CombatRoutine 或外部 ACR 中调用 FFXIVClientStructs。
