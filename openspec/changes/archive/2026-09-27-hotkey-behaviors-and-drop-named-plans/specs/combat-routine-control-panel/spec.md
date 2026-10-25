## MODIFIED Requirements

### Requirement: RotationControlPanel 使用强类型 control definitions
每个 definition SHALL 以 `(PackageId, RotationId)` 与它自己声明的控件键标识，并使用与 Private Settings、ACR page 共享的 closed host UI component schema。Toggle、Select、Slider、ordered unique list、bounded structured list SHALL 使用 typed immutable values；Button SHALL 无 value，并绑定当前 publication 里的一个 `Binding`（`BindingKind.Command` 或 `BindingKind.Mutation`）。Definitions MAY declare stable visibility/enabled dependencies over other typed setting keys and named flow mutations for complete list/order replacement. They SHALL NOT contain arbitrary ImGui, predicate, renderer, or mutation callbacks, and there SHALL be no third dispatch path.

#### Scenario: Button 被持续按住
- **WHEN** 用户跨 frames 持有 Button
- **THEN** host 仅为 press edge prepare 一次 Command 或 Mutation invocation，且不存储 button value

#### Scenario: Bard song order changes
- **WHEN** a named flow commits a valid unique ordered list of declared songs
- **THEN** the next settings snapshot exposes the complete immutable replacement order and no partially edited list is visible

#### Scenario: Dependent QT is disabled
- **WHEN** a parent QT value makes a child threshold inapplicable
- **THEN** the host evaluates the declared dependency deterministically while preserving the child's persisted typed value

### Requirement: Control mutations 在 main thread 上事务性发布
active RotationSession SHALL 仅在 framework main thread 接受完整 candidate transaction。duplicate key、非法 default/layout/dependency、dependency cycle、非法 Select option、非有限或倒置 Slider bounds、default 超界、ordered-list duplicate/unknown item、structured-list schema/capacity error、重复 component identity、未解析 NamedCommand/Mutation 及不兼容 value kind SHALL 拒绝整个 transaction。UI and named-flow mutation SHALL write one pending immutable candidate and SHALL NOT modify the current frame's settings snapshot.

#### Scenario: Slider default 超出范围
- **WHEN** schema 的 Slider default 小于 minimum 或大于 maximum
- **THEN** 完整 schema transaction 被拒绝且最后有效 publication 保持

#### Scenario: Custom opener exceeds capacity
- **WHEN** a Bard custom-opener mutation contains more steps than the declared host bound
- **THEN** the complete mutation is rejected and the prior opener remains published

#### Scenario: QT dependencies form a cycle
- **WHEN** two control definitions depend on each other
- **THEN** candidate preparation rejects the complete control publication

#### Scenario: Button 引用未知 NamedPlan
- **WHEN** schema commit 无法在同一 rotation publication 解析 Button binding 指向的 Command 或 Mutation
- **THEN** transaction 被拒绝且不创建不可执行控件

### Requirement: Control registry 遵循 RotationSession lifetime
宿主 SHALL 让控制值、UI 与在途请求只随当前 active session 存活：closing 后 SHALL 拒绝新的 mutation 与 invocation，撤销并排空在途工作，清空注册表与运行期定义，并按替换后的 publication 判定请求（拿旧快照发起的调用一律被拒绝）。宿主 SHALL NOT 保留 package 的 delegate、external object 或对 package 程序集的引用，以便旧 ALC 可回收。

#### Scenario: Reload 后用旧加载的 snapshot 调 NamedPlan / 读值
- **WHEN** caller 拿着旧加载的 snapshot 调 Command 或 Mutation、或读控制值
- **THEN** 请求被拒绝，不调用旧 package，且旧 ALC 可回收
