## 1. 共享基础设施

- [x] 1.1 实现共享 `AtomicJsonStore<T>`，envelope 仅含 `formatVersion/revision/payload`。
- [x] 1.2 实现异步单飞、coalesce、原子替换、backup 与恢复。
- [x] 1.3 实现无副作用的逐版本 payload migration。

## 2. Authoring 功能

- [x] 2.1 定义共享 closed UI component schema，并用于 Control Panel 和 Private Settings。
- [x] 2.2 实现 frame-bound control/settings snapshot 与稳定 owner identity。
- [x] 2.3 实现封闭 Host Preferences，不提供 recommendation callback。
- [x] 2.4 实现仅绑定 NamedCommand/NamedPlan 的 Hotkey，不提供 context callback。

## 3. 持久化与迁移

- [x] 3.1 将四个业务文件接入共享 store，保持文件名和业务 ownership。
- [x] 3.2 导入可识别的旧 QT、hotkey 和 private setting 值，丢弃旧 action/target 数据。
- [x] 3.3 允许 timeline 文件复用底层 store，但不得复制其 schema、迁移或 API。

## 4. 验证

- [x] 4.1 添加 store crash recovery、纯迁移、snapshot、hotkey、UI schema 和 ALC 测试。
- [x] 4.2 删除旧 contracts，并更新 Demo/Simulator fixture。
- [x] 4.3 运行当前相关 tests、`dotnet build AEAssist4.sln` 和 strict validate。
