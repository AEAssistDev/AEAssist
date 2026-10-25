## 1. 命名与目录结构清理

- [x] 1.1 将 CombatRoutine 文件移动到 `Slot`、`Scheduling`、`Execution`、`Rotation`、`Targeting` 子目录。
- [x] 1.2 拆分 `Models.cs`，为 slot、action、context、check result、snapshot 等类型建立独立文件。
- [x] 1.3 将 `CombatSlot` 改名为 `Slot`，并更新 Core 内所有引用。
- [x] 1.4 将 `CombatSlotAction` 改名为 `SlotAction`，并更新 Core 内所有引用。
- [x] 1.5 将 `CombatSlotMode` 改名为 `SlotMode`，并更新 Core 和 Demo ACR 引用。
- [x] 1.6 将 `ICombatSlotResolver` 改名为 `ISlotResolver`，并更新 Core 和 Demo ACR 引用。
- [x] 1.7 更新 `src/AEAssist4/CombatRoutine/AGENTS.md`，记录新的目录树和命名规则。

## 2. 动作执行边界简化

- [x] 2.1 删除 `ICombatActionExecutor`。
- [x] 2.2 删除 `DefaultCombatActionExecutor`。
- [x] 2.3 将 scheduler 的动作执行逻辑改为直接使用 `IMemApiAction`。
- [x] 2.4 从 `CombatRoutineService` 中移除 executor 注册和构造注入。
- [x] 2.5 确认模拟器路线仍然只需要替换 MemApi 实现。

## 3. 目标模型统一

- [x] 3.1 将 `CombatActionTargetKind` 改名为 `TargetType`。
- [x] 3.2 重命名或替换 `SpellTargetType`，确保 `TargetType` 是唯一目标选择枚举。
- [x] 3.3 更新 `SlotAction`，让它持有 `TargetType`。
- [x] 3.4 更新 `IMemApiAction.TryUseAction`，让它接收 `TargetType`。
- [x] 3.5 更新 `MemApiAction.ResolveTarget`，让它使用 `TargetType`。
- [x] 3.6 更新 CombatRoutine UI 的 Sprint 测试入口，改用 `TargetType.Self`。
- [x] 3.7 更新 Demo Bard resolver，改用 `TargetType.CurrentTarget`。

## 4. Slot 行为补齐

- [x] 4.1 添加 `SlotAction.WaitType`，包含无等待、固定延迟、GCD 后半窗口。
- [x] 4.2 在 scheduler 执行逻辑中支持固定延迟动作。
- [x] 4.3 在 scheduler 执行逻辑中支持 GCD 后半窗口等待动作。
- [x] 4.4 添加 `Slot.CompletedAction` 支持。
- [x] 4.5 添加明确的虚拟动作支持，使非游戏动作步骤不需要 action id。
- [x] 4.6 添加 action 级别的失败原因记录。

## 5. 队列与优先级策略

- [x] 5.1 将当前 forced queue 相关概念统一命名为 `ForcedQueue`，并同步 UI 文案。
- [x] 5.2 确保强制队列只通过 scheduler 内部逻辑打断普通当前 slot。
- [x] 5.3 为高优先级队列中的 slot 添加 TTL 处理。
- [x] 5.4 为高优先级队列添加失败次数或重试超时处理。
- [x] 5.5 添加队首失效跳过策略，避免失效高优先级 slot 永久阻塞后续 slot。
- [x] 5.6 添加 ACR hook，用于判断当前是否允许执行某个高优先级 slot。

## 6. SlotSequence 支持

- [x] 6.1 添加 `ISlotSequence`，包含 sequence 构建器、start check、stop check。
- [x] 6.2 在 scheduler 中添加当前 sequence 和 sequence index 状态。
- [x] 6.3 添加 sequence stack，支持嵌套 sequence。
- [x] 6.4 添加 `Slot.AppendSequence` 支持。
- [x] 6.5 确保 sequence slot 的优先级位于 forced/current slot 之后、普通 resolver 之前。

## 7. Rotation 生命周期与元数据

- [x] 7.1 扩展 `IRotationEntry`，加入支持职业、等级范围、ACR 类型等元数据。
- [x] 7.2 添加 Rotation 生命周期事件接口，覆盖 enter、exit、reset、battle update、before action、after action、cast success。
- [x] 7.3 更新 `RotationManager`，让它跟踪当前 rotation。
- [x] 7.4 添加按文件夹/名称/元数据选择 rotation 的 API。
- [x] 7.5 确保切换 rotation 时按顺序调用 exit 和 enter 事件。
- [x] 7.6 确保重载当前激活 ACR 时先退出再卸载，并在可能时选择可用替代 rotation。

## 8. 战斗循环状态

- [x] 8.1 扩展 routine context，加入 in-combat、dead、occupied、has target、PvP、battle elapsed time 等字段。
- [x] 8.2 添加战斗开始和战斗重置检测。
- [x] 8.3 在死亡和战斗重置时清理 scheduler 状态。
- [x] 8.4 通过 Rotation 生命周期事件支持无目标处理。
- [x] 8.5 为后续 UI 和时间轴接入预留 stop/pause 状态 hook。

## 9. 目标与动作模型扩展

- [x] 9.1 扩展目标模型，支持 target target。
- [x] 9.2 扩展目标模型，支持小队成员序号。
- [x] 9.3 扩展目标模型，支持指定 entity id。
- [x] 9.4 添加动态目标 resolver 模型。
- [x] 9.5 添加地点目标支持，用于地面技能。
- [x] 9.6 规划 item 和 potion action 的表达方式，避免继续使用 spell-only 命名。

## 10. Demo ACR 改进

- [x] 10.1 将 `AEAssist.ACR.Demo` 重组为 Bard 子目录，拆分 entry、resolver、spell constants。
- [x] 10.2 更新 Demo ACR，使其适配改名后的 API。
- [x] 10.3 使用新的 `Slot` API 添加一个基础 Bard GCD resolver。
- [x] 10.4 添加一个简单 oGCD resolver，用于验证 oGCD 调度。
- [x] 10.5 在 `ISlotSequence` 存在后，添加一个小型 sequence 示例。

## 11. 验证

- [x] 11.1 构建 Core：`dotnet build src/AEAssist4/AEAssist4.csproj`。
- [x] 11.2 构建 Demo ACR：`dotnet build src/AEAssist.ACR.Demo/AEAssist.ACR.Demo.csproj`。
- [x] 11.3 确认 Demo ACR 输出到 `Output/Debug/ACR/AEAssist.ACR.Demo/AEAssist.ACR.Demo.dll`。
- [ ] 11.4 确认 CombatRoutine UI 能重载全部 ACR，并显示 Demo Bard。
