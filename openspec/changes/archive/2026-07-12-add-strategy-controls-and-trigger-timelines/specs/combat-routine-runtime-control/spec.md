## MODIFIED Requirements

### Requirement: Runtime snapshot is observable
runtime snapshot SHALL 在既有状态上累积 execution epoch、`TimelineSessionId`/binding version、Combat identity、显式 Encounter identity、所属 Encounter 的 Phase identity、strategy/control publication version、active/pending activation counts、pending command/direct NamedPlan counts、variable schema/storage version 和各固定容量 overflow counter。`TimelineSessionId` SHALL 唯一标识一次 timeline 加载，不另设 generation。snapshot 仅含宿主值，不含 callback、lease、frame/batch、session 或包对象，且不新增 UI。

#### Scenario: 查询 phase identity
- **WHEN** simulator 读取 snapshot
- **THEN** 可区分 Combat、Encounter、Phase 及父子 identity，而不从目标存在性推断 encounter

### Requirement: Runtime stop and pause are explicit
既有 stop/pause SHALL 累积时间线语义：pause 继续 frame/batch、identity、scope/deadline、condition/debounce/cooldown 和 Submitted correlation 观察，但抑制 activation swap、command dispatch、Plan/resolver/new submission；不得重放，唯有当前 WhileTrue 区间从未提交时可补一次。stop SHALL 在后续 package callback 前恰好一次关闭 activation、control、direct NamedPlan request、pending command、consumption 与 transient variable state，撤销 lease eligibility 并创建新 epoch；仅 Persistent timeline values 保留。

#### Scenario: stop 后 restart
- **WHEN** stop 期间产生 event 后 restart
- **THEN** 新 epoch 不重放 event/control/activation，Persistent value 按 schema 恢复

## ADDED Requirements

### Requirement: Combat Encounter Phase identity 彼此独立
Combat identity SHALL 表示连续战斗周期。Encounter identity 仅由当前 timeline 显式 AST definition 转换并 MAY 跨 Combat；Phase identity SHALL 含父 Encounter identity 且只能在其内单调推进。转换 SHALL 在新 identity trigger evaluation 前完成旧子 scope 清理；target loss、不可选中、普通离战不得隐式推进 Encounter/Phase。

#### Scenario: 同 encounter 二次进入战斗
- **WHEN** Combat identity 更新而显式 encounter condition 未转换
- **THEN** Encounter/Phase identity 保持，Combat scope 工作关闭
