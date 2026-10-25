## MODIFIED Requirements

### Requirement: Demo 成品可以直接验证
Demo SHALL 只引用 `AEAssist4.CombatRoutine.Contracts`；入口和私有依赖 SHALL 精确输出到 `Output/ACR/AEAssist.ACR.Demo/`，入口文件 SHALL 为 `AEAssist.ACR.Demo.dll`，不得在其他 ACR 目录复制成品。E2E SHALL 由 production loader 加载该目录。

#### Scenario: Demo 端到端加载运行
- **WHEN** 测试从构建输出目录加载 Demo 并驱动生产 Update
- **THEN** Demo 仅通过 Contracts 接收 frame、提交决策并收到 execution event，关闭后旧 ALC 可回收

### Requirement: Demo 是可读的作者示例
Demo SHALL 只发布一个 Standard rotation，稳定 identity 为 package `AEAssist.ACR.Demo`、rotation `demo.bard`。Toggle `use_burst=true`、Bard player、可用 gauge、非零 hostile target 与声明 action 可提交时 resolver SHALL 输出该具名 Bard action；否则输出 NoAction。`demo.command.toggle` SHALL 改变下一 frame 决策标量，`demo.plan.utility` SHALL 执行 Sprint。execution-event callback SHALL 仅保存同一 attempt 的 Submitted 和 terminal identity/state 标量。所有 key/action SHALL 使用具名常量并有简短简体中文注释。

#### Scenario: Standard 作者值改变决策
- **WHEN** 测试修改 Demo Toggle 并推进到下一 frame
- **THEN** resolver 从新 authoring publication 读取值并产生可观察的不同决策

#### Scenario: Plan 收到动作结果
- **WHEN** Demo Plan 提交动作并收到匹配确认事件
- **THEN** Demo 观察同一 attempt 的 Submitted 与 Confirmed，Plan 随后推进
