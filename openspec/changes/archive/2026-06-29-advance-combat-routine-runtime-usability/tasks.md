## 1. Runtime UI 与 Rotation 控制

- [x] 1.1 在 CombatRoutine UI 中添加 pause、stop、reload all、reload folder、select current rotation 的清晰操作区。
- [x] 1.2 扩展 `RotationManagerSnapshot` 或相关 DTO，提供 UI 选择 current rotation 所需的稳定标识。
- [x] 1.3 确保 UI 选择 rotation 时调用 `RotationManager.SelectRotation`，并显示当前 rotation 的 folder、display name、type、level range。
- [ ] 1.4 补齐 reload all 后 Demo Bard 显示验证路径，完成旧 change 遗留的运行时 UI 验证项。
- [x] 1.5 在 `CombatRoutineSnapshot` 中补充 pause、stop、enabled、current rotation、target/action 失败诊断等运行时字段。

## 2. ActionTarget 执行路径补齐

- [x] 2.1 为 `IMemApiAction.TryUseAction` 增加明确失败诊断返回模型，避免只返回 `bool` 时丢失 target/action kind 原因。
- [x] 2.2 在 MemApi 中补齐 `ActionTarget.TargetTarget` 解析失败诊断。
- [x] 2.3 在 MemApi 中补齐 `ActionTarget.PartyMember` 解析失败诊断，并确认 party index 语义为 1-based。
- [x] 2.4 在 MemApi 中补齐 `ActionTarget.EntityId` 解析失败诊断。
- [x] 2.5 在 scheduler 中把动态 `ActionTargetResolver` 结果和失败原因写入 action/snapshot。
- [x] 2.6 为 `ActionTarget.Location` 添加明确 unsupported 或真实执行路径，不允许静默回退到默认目标。

## 3. 最小目标选择服务

- [x] 3.1 新增 CombatRoutine 级目标选择服务接口和实现，保持命名空间 `AEAssist4.CombatRoutine`。
- [x] 3.2 目标选择服务通过 MemApi 查询当前目标、小队和候选目标，不直接调用 Dalamud API 或 FFXIVClientStructs。
- [x] 3.3 实现最小 hostile target 策略：优先当前有效目标，其次可配置 fallback。
- [x] 3.4 将目标选择结果暴露为 `ActionTarget` 或纯 DTO，供 ACR 和 utility actions 使用。
- [x] 3.5 在 UI 中增加最小 auto target 开关和当前选择诊断文案。

## 4. Utility Action API

- [x] 4.1 在 `ICombatRoutineService` 添加统一 utility action 入队 API，覆盖 forced 和 high-priority 来源。
- [x] 4.2 将 UI Sprint 测试改为调用 utility action API，而不是在 UI 内手写 slot 策略。
- [x] 4.3 添加 Potion action 构建入口，使用 `ActionKind.Potion` 和 self target。
- [x] 4.4 添加 Item action 构建入口，支持 item id、HQ 标记预留和 target payload。
- [x] 4.5 添加最小 countdown 预插入入口，允许在指定倒计时秒数入队 utility slot。
- [x] 4.6 添加最小 hotkey/queue action 入口，保留 source 信息用于 snapshot 显示。

## 5. Demo Bard 扩展

- [x] 5.1 Demo Bard 使用 runtime API 展示 GCD、oGCD、sequence 和 utility action 的推荐写法。
- [x] 5.2 Demo Bard 添加 potion 或 item 示例，但不实现生产级爆发逻辑。
- [x] 5.3 Demo Bard 添加动态目标示例，验证 `ActionTargetResolver` 执行时解析。
- [x] 5.4 Demo Bard 的 resolver、sequence、constants 文件保持 Bard 子目录结构。
- [x] 5.5 确保 Demo Bard dispose 时注销所有 resolver、sequence 和事件订阅。

## 6. Simulator 与 Mock 支持

- [x] 6.1 更新 Simulator 或 Mock MemApi，使新的 action result、target selection 和 utility action API 可构建。
- [x] 6.2 如 UI 需要手动验证，记录 Simulator 启动路径和验证步骤。
- [x] 6.3 保持真实 MemApi 与 Mock MemApi 的接口一致，不增加额外 executor 抽象。

## 7. 文案、文档与约定

- [x] 7.1 更新 `src/AEAssist4/CombatRoutine/AGENTS.md`，记录 runtime control、target selection、utility actions 的边界。
- [x] 7.2 更新 `src/AEAssist4/Config/loc/zh-cn.json` 和 `en.json` 的 CombatRoutine 文案。
- [x] 7.3 确认所有新增 `App.Loc` 调用都有中文注释说明 UI 文案。
- [x] 7.4 如新增 Targeting 或 Utility 子目录，补充对应 `AGENTS.md`。

## 8. 验证

- [x] 8.1 构建 Core：`dotnet build src/AEAssist4/AEAssist4.csproj`。
- [x] 8.2 构建 Demo ACR：`dotnet build src/AEAssist.ACR.Demo/AEAssist.ACR.Demo.csproj`。
- [x] 8.3 构建完整解决方案：`dotnet build AEAssist4.sln`。
- [x] 8.4 确认 Demo ACR 输出到 `Output/Debug/ACR/AEAssist.ACR.Demo/AEAssist.ACR.Demo.dll`。
- [ ] 8.5 在运行时 UI 点击 reload all，并确认 `Demo Bard` 显示为可选 current rotation。

## 手动验证记录

- Simulator 启动：`dotnet run --project test/AEAssist4.Simulator`
- 运行时 UI 验证：打开 CombatRoutine 模块，点击 `reload all ACR`，确认加载记录含 `AEAssist.ACR.Demo` 且 selector 中可选择 `Demo Bard`。
