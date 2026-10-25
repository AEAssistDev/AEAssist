## ADDED Requirements

### Requirement: Runtime snapshot exposes ACR page and renderer health
运行时快照 SHALL 将所选轮换声明的 UI 模式、页面可用性、活动渲染器键、渲染器健康状态、安全回退状态和最近一次渲染器故障作为宿主拥有的值公开，且不暴露渲染器或会话对象。

#### Scenario: Standard publication is rejected
- **WHEN** Standard closed schema 事务验证失败
- **THEN** 运行时状态报告 publication 被拒绝，同时保留最后一个有效 Standard 页面和战斗运行时，且不报告 renderer fault

#### Scenario: FullCustom host enters fallback
- **WHEN** FullCustom 渲染器被禁用
- **THEN** 运行时状态报告安全回退已激活，并公开宿主返回、诊断和重新加载动作

### Requirement: Renderer failure does not alter combat runtime control
禁用 FullCustom 作者渲染器 SHALL NOT 隐式暂停、停止、禁用、清除、重新加载或更改 CombatRoutine 的执行纪元；Standard 不存在作者渲染器。

#### Scenario: Visible renderer throws during combat
- **WHEN** FullCustom 作者渲染器在 CombatRoutine 已启用且运行期间抛出异常
- **THEN** 仅渲染器健康状态发生变化，现有战斗运行时状态和调度器推进继续进行

#### Scenario: User explicitly reloads after UI fault
- **WHEN** 用户从安全回退中调用宿主拥有的重新加载动作
- **THEN** 重新加载遵循正常的轮换会话关闭和选择语义，而非渲染器特定的绕过方式
