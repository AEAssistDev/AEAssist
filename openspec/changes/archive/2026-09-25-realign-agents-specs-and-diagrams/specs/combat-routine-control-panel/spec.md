## RENAMED Requirements

- FROM: `### Requirement: ControlValueSnapshot 为 frame-bound immutable typed value`
- TO: `### Requirement: 控件值快照为 frame-bound immutable typed value`

## MODIFIED Requirements

### Requirement: RotationControlPanel 使用强类型 control definitions
每个 definition SHALL 以 `(PackageId, RotationId)` 与它自己声明的控件键标识，并使用与 Private Settings、ACR page 共享的 closed host UI component schema。Toggle、Select、Slider、ordered unique list、bounded structured list SHALL 使用 typed immutable values；Button SHALL 无 value，并绑定当前 publication 里的一个 `Binding`（`BindingKind.Command` 或 `BindingKind.Plan`）。Definitions MAY declare stable visibility/enabled dependencies over other typed setting keys and named flow mutations for complete list/order replacement. They SHALL NOT contain arbitrary ImGui, predicate, renderer, or mutation callbacks, and there SHALL be no third dispatch path.

#### Scenario: Button 被持续按住
- **WHEN** 用户跨 frames 持有 Button
- **THEN** host 仅为 press edge prepare 一次 NamedCommand 或 NamedPlan invocation，且不存储 button value

#### Scenario: Bard song order changes
- **WHEN** a named flow commits a valid unique ordered list of declared songs
- **THEN** the next settings snapshot exposes the complete immutable replacement order and no partially edited list is visible

#### Scenario: Dependent QT is disabled
- **WHEN** a parent QT value makes a child threshold inapplicable
- **THEN** the host evaluates the declared dependency deterministically while preserving the child's persisted typed value

### Requirement: 控件值快照为 frame-bound immutable typed value
Host SHALL 在每个 Update boundary 自动发布一份不可变的作者 UI 快照（`RotationUiSnapshot`，由控件与设定两部分 `SettingSnapshot` 组成），只含 `(PackageId, RotationId)`、publication version 与完整 closed typed values，并将其作为当前 authoring publication 的一部分提供给 resolver、Plan、NamedCommand、BattleUpdate 和 execution-event callback。读取结果只剩 `Found`、`UnknownKey`、`WrongKind(expected, actual)` 三种，不得 coercion、fallback 或读取 mutable registry。

#### Scenario: Resolver 读取刚发布的作者值
- **WHEN** frame N+1 开始且 frame N mutation 已提交
- **THEN** frame N+1 resolver 从 callback publication 读取新 typed value

#### Scenario: Resolver 使用错误 kind
- **WHEN** resolver 将 Select key 作为 Bool 读取
- **THEN** 返回 WrongKind 且 snapshot 与 persisted value 不变

### Requirement: Control registry 遵循 RotationSession lifetime
宿主 SHALL 让控制值、UI 与在途请求只随当前 active session 存活：closing 后 SHALL 拒绝新的 mutation 与 invocation，撤销并排空在途工作，清空注册表与运行期定义，并按替换后的 publication 判定请求（拿旧快照发起的调用一律被拒绝）。宿主 SHALL NOT 保留 package 的 delegate、external object 或对 package 程序集的引用，以便旧 ALC 可回收。

#### Scenario: Reload 后用旧加载的 snapshot 调 NamedPlan / 读值
- **WHEN** caller 拿着旧加载的 snapshot 调 NamedPlan 或读控制值
- **THEN** 请求被拒绝，不调用旧 package，且旧 ALC 可回收
