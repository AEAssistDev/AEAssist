# combat-routine-package-demo Delta Specification

## MODIFIED Requirements

### Requirement: Demo 是可读的作者示例
Demo SHALL 只发布一个 Standard rotation，稳定 identity 为 package `AEAssist.ACR.Demo`、rotation `demo.bard`，并通过 v5 `Rotation.Create()` delegate-first builder 组合。Toggle `use_burst=true`、Bard player、可用 gauge、非零 hostile target 与声明 action 可提交时 resolver SHALL 输出该具名 Bard action；否则输出 NoAction。`demo.command.toggle` SHALL 改变下一 frame 决策标量，`demo.plan.utility` SHALL 执行 Sprint。execution-event callback SHALL 仅保存同一 attempt 的 Submitted 和 terminal identity/state 标量。所有动作 key SHALL 以 `static readonly ActionCatalogKey` 常量声明并被跨文件引用；歌曲短名映射 SHALL 收敛到单一静态 helper 而非在多处重复。Demo SHALL NOT 包含未声明 handler 的 command、字符串哨兵 step action、`"custom."` 前缀解析或裸整数热键 VK 码。从未被 resolver 或 plan 引用的 catalog 项 SHALL 被删除或在源码注释中给出保留理由。每个 resolver 决策方法、状态转换与约定 SHALL 附带简短简体中文注释。

#### Scenario: Standard 作者值改变决策
- **WHEN** 测试修改 Demo Toggle 并推进到下一 frame
- **THEN** resolver 从新 authoring publication 读取值并产生可观察的不同决策

#### Scenario: Plan 收到动作结果
- **WHEN** Demo Plan 提交动作并收到匹配确认事件
- **THEN** Demo 观察同一 attempt 的 Submitted 与 Confirmed，Plan 随后推进

#### Scenario: Author renames a catalog key
- **WHEN** an author renames the `static readonly ActionCatalogKey IronJawsKey` field
- **THEN** every resolver, plan, request, and timeline reference updates via the constant and no bare `"iron-jaws"` literal can drift out of sync

### Requirement: 作者文档使用简体中文和流程图
仓库 SHALL 提供简体中文、口语化的 ACR 作者指南 `docs/acr-guide.html`（详见 `acr-authoring-guide` capability），说明 package 项目结构、固定 DLL 加载约定、加载/重载、回调异常表现、作者 UI 和热路径性能限制。指南 SHALL 内联 mermaid.min.js 以支持完全离线渲染，并 SHALL 至少包含四组 Mermaid 图示：每帧时序与回调管线、Plan 全状态机、Settings/Hotkey/Timeline 数据流、目标冻结与执行事件回环。指南内全部代码示例 SHALL 使用 v5 delegate-first builder API，不含字符串 switch。现有 `docs/combat-routine-package-authoring.md` 顶部 SHALL 加跳转到 HTML 指南的链接。

#### Scenario: 作者查阅复杂流程
- **WHEN** 作者查看加载、每帧执行、Plan 状态机或作者交互章节
- **THEN** 可以先通过 Mermaid 图理解参与对象和调用顺序，再阅读简短文字说明

#### Scenario: 作者离线打开指南
- **WHEN** 作者在无网络环境下双击 `docs/acr-guide.html`
- **THEN** 全部 Mermaid 图渲染为图示而非源码，且所有章节可读
