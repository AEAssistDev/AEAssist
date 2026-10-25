## 1. Contracts: HotkeyInvocationActionV1 与 freeze 校验

- [x] 1.1 在 `StrategyTimelineContracts.cs` 新增 `HotkeyInvocationActionV1(string HotkeyKey) : TimelineTriggerActionV1`
- [x] 1.2 `Rotation.ValidateCrossReferences` 新增 hotkey 校验分支：`HotkeyInvocationActionV1.HotkeyKey` 命中 `RotationUi.Hotkeys` key 集合
- [x] 1.3 `TimelineRuntime.ValidateAction` 新增 `HotkeyInvocationActionV1` 分支：校验 `HotkeyKey` 非空
- [x] 1.4 `AbiMinor` +1

## 2. Core: TimelineRuntime hotkey dispatch 与外部加载

- [x] 2.1 `TimelineRuntime.Commit` 处理 `HotkeyInvocationActionV1`：加入 pending dispatch 队列
- [x] 2.2 `TimelineRuntime.DrainNamed`（或新增 `DrainHotkeys`）返回 pending hotkey invocations
- [x] 2.3 `CombatRoutineFrameCoordinator` 或调度层将 pending hotkey 经 `BindingDispatcher` 派发（不检查 Conditions/enabled）
- [x] 2.4 新增 `EncounterTimelineLoader` 服务：从 `Timelines/{territoryId}/{rotationId}.json` 加载，回退 `default/`，校验词表引用
- [x] 2.5 territory 变化时触发 timeline 重新加载与 publish

## 3. Demo: Timeline 拆分与外部示例

- [x] 3.1 `BardTimeline.cs` 移除通用循环 trigger（Soul Voice→burst、无歌→恢复、RS→药水、BV→burst恢复、非高难→auto），这些逻辑确认已在 resolver 中或移入
- [x] 3.2 保留或清空 rotation-embedded timeline（仅保留 boss-neutral encounter trigger 或空）
- [x] 3.3 新增 `Timelines/default/bard.json`：倒计时 opener 触发 + encounter QT 批量设置示例
- [x] 3.4 更新 Demo `AGENTS.md`：timeline 拆分原则与外部加载约定

## 4. 测试与验证

- [x] 4.1 新增 `HotkeyInvocationTests`：freeze 校验 + dispatch 路径（不检查 conditions）
- [x] 4.2 新增 `EncounterTimelineLoaderTests`：JSON 加载、词表校验、territory 回退、无效引用拒绝
- [x] 4.3 新增批量 action 测试：一个 trigger 携带多个 action 的原子 commit
- [x] 4.4 `dotnet build src/AEAssist4.CombatRoutine.Contracts && dotnet build src/AEAssist4 && dotnet build src/AEAssist.ACR.Demo`
- [x] 4.5 `dotnet test test/AEAssist4.CombatRoutine.Tests`
