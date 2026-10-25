## 1. Contracts And Boundaries

- [x] 1.1 扩展 `RotationContext`，加入 runtime data、QT、hotkey slot、diagnostics 等 authoring services 引用
- [x] 1.2 新增 rotation-scoped authoring service 接口和 DTO，保持 ACR 可引用类型不包含 Dalamud/FCS 对象
- [x] 1.3 更新 `src/AEAssist4/CombatRoutine/AGENTS.md`，记录 authoring services、QT、hotkey slot 和 diagnostics 边界

## 2. Runtime Data Surface

- [x] 2.1 定义只读 runtime data snapshot，覆盖 combat context、player/job/level、targets 和 duty action ids 的最小字段
- [x] 2.2 通过 MemApi/CombatRoutine 服务聚合 runtime data，并在缺失数据时返回明确 diagnostic
- [x] 2.3 更新 simulator mocks，提供可验证的 runtime data 样例

## 3. QT State

- [x] 3.1 实现 rotation-scoped QT toggle registry，支持 key、display name、default value、order、tooltip
- [x] 3.2 将 QT values 持久化到 `RotationContext.SettingFolder` 下的 rotation 私有 JSON 文件
- [x] 3.3 在 rotation reload/unload 时恢复、清理或停用 QT registrations
- [x] 3.4 在 CombatRoutine UI 渲染当前 rotation 的 QT toggles，并允许用户修改保存

## 4. Hotkey Slots

- [x] 4.1 实现 rotation-scoped hotkey slot registry，支持 slot key、metadata、action payload、target、forced/high-priority 默认值
- [x] 4.2 将 rotation-defined hotkey slot binding 和 enabled state 持久化到 rotation setting folder
- [x] 4.3 接入现有 `ICombatHotkeyInput` 和 `ICombatRoutineService.EnqueueHotkeyAction`，触发时保留 slot source 信息
- [x] 4.4 在 CombatRoutine UI 渲染当前 rotation hotkey slots、binding、enabled state 和最近触发状态

## 5. Diagnostics

- [x] 5.1 新增 authoring diagnostics snapshot，记录 resolver、sequence、QT、hotkey、lifecycle counters、recent action results
- [x] 5.2 将 `RotationManager` lifecycle、scheduler action events 和 registration events 写入 diagnostics
- [x] 5.3 在 CombatRoutine UI 增加 developer diagnostics 折叠区，展示 selected rotation authoring 状态
- [x] 5.4 确保 diagnostics 失败只记录日志，不影响调度执行

## 6. Demo ACR And Docs

- [x] 6.1 扩展 Demo Bard，注册至少一个 QT toggle，并在 resolver 中消费其值
- [x] 6.2 扩展 Demo Bard，注册至少一个 hotkey slot 并通过 UI/输入路径触发 utility action
- [x] 6.3 扩展 Demo Bard settings/diagnostics 展示，验证 `RotationContext` 新 services 可用
- [x] 6.4 更新相关 i18n 文案，所有 `App.Loc` 调用保留中文注释

## 7. Verification

- [x] 7.1 运行 `dotnet build src\AEAssist4\AEAssist4.csproj`
- [x] 7.2 运行 `dotnet build src\AEAssist.ACR.Demo\AEAssist.ACR.Demo.csproj`
- [x] 7.3 运行 `dotnet build AEAssist4.sln`
- [ ] 7.4 手动运行 `dotnet run --project test/AEAssist4.Simulator`，验证 reload/select/QT/hotkey/diagnostics 路径
