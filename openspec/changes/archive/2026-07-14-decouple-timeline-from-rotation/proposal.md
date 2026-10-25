## Why

当前 Timeline（`BardTimeline.cs`）硬编码在 ACR 内部，包含的是通用战斗逻辑（Soul Voice≥80 开爆发、无歌恢复等），不是 Boss 战定制的时间轴。真正的 Boss timeline 应该是**按 encounter 组织的外部数据**，描述"在特定 Boss 战的特定时间点触发什么框架级操作"。此外 timeline 无法触发 hotkey binding，缺乏批量 action 封装。

## What Changes

- Timeline 与 Rotation 声明解耦：Rotation 只声明**词表**（settings、plans、commands、hotkeys、mutations），Timeline 作为外部数据按 territory/content 加载
- 新增外部 timeline 数据加载：宿主从 `Timelines/{territoryId}/` 目录读取 JSON timeline，校验引用命中当前 Rotation 词表后 publish 到 `TimelineRuntime`
- 新增 `HotkeyInvocationActionV1` trigger action 类型，可在 timeline 中触发已声明的 hotkey binding
- 提供 timeline action 批量 builder，让一个 trigger 方便地携带多个原子 action（批量设置 QT + 触发 plan + 触发 hotkey）
- Demo 的 `BardTimeline.cs` 拆分：通用战斗逻辑移入 resolver/lifecycle，仅保留 boss-neutral 的 timeline 示例
- Rotation 的 `.Timeline()` 方法保留但变为可选——ACR 可选择在代码中声明通用 timeline 或完全依赖外部数据

## Capabilities

### New Capabilities
- `combat-routine-encounter-timeline`: 外部 timeline 数据格式、加载管线、per-encounter 绑定、JSON schema 校验与词表交叉验证

### Modified Capabilities
- `combat-routine-trigger-timeline`: 新增 `HotkeyInvocationActionV1` action；trigger action 批量 builder；freeze 期新增 hotkey→binding 交叉校验
- `combat-routine-fluent-rotation`: Timeline 声明变为可选（已有但实际未被 freeze 强制要求）
- `combat-routine-package-demo`: Demo timeline 拆分，通用逻辑移出，新增外部 timeline 示例文件

## Impact

- **Contracts** (`src/AEAssist4.CombatRoutine.Contracts/StrategyTimelineContracts.cs`): 新增 `HotkeyInvocationActionV1`；`Rotation.ValidateCrossReferences` 新增 hotkey 校验分支
- **Core CombatRoutine Module** (`src/AEAssist4/Modules/CombatRoutine/`): `TimelineRuntime` 处理新 action 类型；新增外部 timeline 加载服务
- **数据**: 新增 `Timelines/` 目录约定与 JSON schema
- **Demo ACR**: `BardTimeline.cs` 重构；新增示例外部 timeline JSON
- **ABI 版本**: 次版本 +1
