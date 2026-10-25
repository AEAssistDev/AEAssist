## 上下文

本 change 消费既有 session、NamedCommand、NamedPlan、frame publication 与 timeline 契约，不复制 callback registry 或 timeline schema。

## 决策

### 共享 UI schema

Control Panel、Private Settings 与 ACR 页面使用同一 closed host-rendered component schema。组件只包含稳定 key、本地化描述、typed value schema、布局和可选 command binding，不接受 renderer 或 predicate callback。

### Hotkey

Hotkey 只保存 chord、enabled、priority、consume policy 和 NamedCommand/NamedPlan binding。是否可分派由宿主当前输入与运行时状态判断，不调用 package context callback。

### 四个业务文件与共享存储

保留 `host-preferences.json`、`acr-private-settings.json`、`rotation-control-panel.json`、`rotation-hotkeys.json`。它们共享 `AtomicJsonStore<T>` 的异步单飞、同目录临时文件、原子替换、backup 和恢复实现。

envelope 固定为 `formatVersion`、`revision`、`payload`。payload 自身包含业务 owner 与 schema 信息。每个版本迁移是 `old payload -> new payload` 的无副作用纯函数；迁移失败时使用 backup 或 defaults，不维护 ledger、fingerprint 或 quarantine 证据链。

`timeline-variables.json` 可复用 `AtomicJsonStore`，但其 payload、迁移和访问 API 仍由 G4 拥有。

### 生命周期

目录和 snapshot 只保存宿主值。需要调用 NamedCommand/NamedPlan 时复用既有 invocation registry；不新增 hotkey context callback 或 preference recommendation callback。

## 验证

使用 fake filesystem/input/clock 覆盖原子替换、恢复、迁移、frame snapshot、hotkey 分派与 ALC 回收。发布前直接运行当前 build 与相关 tests。
