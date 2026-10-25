## ADDED Requirements

### Requirement: Global configuration 仅保存宿主运行状态
`Configuration.CombatRoutine` SHALL 仅包含 enabled、selected rotation、reload location、diagnostic preference 和 safety permission，不得包含 authoring、hotkey、timeline 或 StrategyControl 数据。

#### Scenario: 保存全局配置
- **WHEN** CombatRoutine configuration 被持久化
- **THEN** 不包含 feature-owned state

### Requirement: 四个业务文件保持独立 ownership
本 change SHALL 拥有 `host-preferences.json`、`acr-private-settings.json`、`rotation-control-panel.json`、`rotation-hotkeys.json`。entry SHALL 以 `(PackageId, RotationId)` 和 definition key 标识。`timeline-variables.json` 的 payload、migration 和 API 仍由 timeline 能力拥有。

#### Scenario: Timeline 与 authoring 同时保存
- **WHEN** 两类数据同时变化
- **THEN** 各自 payload 和 revision 独立

### Requirement: AtomicJsonStore 为共享基础设施
五类文件 MAY 复用同一 `AtomicJsonStore<T>`。envelope SHALL 仅包含 `formatVersion`、单调 `revision` 和 typed `payload`。不得加入 payload hash、migration ledger、fingerprint 或 evidence 字段。

#### Scenario: Envelope 包含未知字段
- **WHEN** loader 读取不符合当前 envelope schema 的文件
- **THEN** 该文件无效并尝试 backup

### Requirement: Store 异步单飞并原子替换
每个文件 SHALL 只有一个 active writer；新 candidate coalesce 为最新 revision。writer SHALL 使用同目录临时文件、flush、原子 replace 和单一 backup。启动时按 main、backup、defaults 恢复；I/O 失败不得改变已发布内存状态。

#### Scenario: Replace 前崩溃
- **WHEN** temp 已写入但 main 未替换
- **THEN** 重启继续使用有效 main

### Requirement: Migration 是纯函数
每个 format version migration SHALL 是无 I/O、无 callback、无全局 mutation 的 `old payload -> new payload` 纯函数。迁移链任一步失败 SHALL 放弃该文件并尝试 backup 或 defaults。旧文件导入 SHALL 只读取允许字段且不得写回旧文件。

#### Scenario: Migration 重复执行
- **WHEN** 相同旧 payload 再次加载
- **THEN** 产生逐字段相同的新 payload

## REMOVED Requirements

### Requirement: CombatRoutine global settings persist runtime state
**Reason**: Feature state 由明确业务文件持有。
**Migration**: 仅保留宿主运行字段。

### Requirement: CombatRoutine configuration remains minimal
**Reason**: 删除 writable ACR setting folder。
**Migration**: 可识别值通过纯函数导入业务文件。

### Requirement: Configuration changes are observable in UI
**Reason**: 改为宿主生成 UI 与 frame snapshot。
**Migration**: 无。

### Requirement: Authoring UI preferences persist globally
**Reason**: Authoring state 按 rotation owner 保存。
**Migration**: 可识别值导入对应业务文件。
