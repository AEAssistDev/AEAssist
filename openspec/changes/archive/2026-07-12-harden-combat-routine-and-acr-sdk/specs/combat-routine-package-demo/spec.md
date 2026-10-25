## ADDED Requirements

### Requirement: Demo 成品可以直接验证
Demo 构建 SHALL 将 DLL 输出到固定的 package 目录，入口 DLL 名 SHALL 与目录名一致。测试 SHALL 直接读取该目录中的 DLL，验证目录命名、私有依赖解析和宿主实际加载结果；测试不得另写 manifest、hash 或其他 package 元数据替代成品。

#### Scenario: Demo 成品加载
- **WHEN** 测试读取刚构建完成的 Demo package 目录
- **THEN** 宿主按固定 DLL 约定成功加载 package

### Requirement: Demo 是可读的作者示例
Demo SHALL 分别提供清楚的 Standard 和 FullCustom 示例。控件 key、named flow、动作 source 和 renderer key SHALL 使用有名字的常量；每段关键声明 SHALL 有简短简体中文注释说明示例目的。Demo 不得保留未使用动作或无意义的模式开关。

#### Scenario: 作者阅读 Demo
- **WHEN** 作者打开 Demo 的入口和两个 rotation 示例
- **THEN** 可以直接看出 Standard 控件、热键、named flow、FullCustom request 和回调生命周期分别如何使用

### Requirement: 作者文档使用简体中文和流程图
仓库 SHALL 提供简体中文、口语化的 ACR 作者指南，说明 package 项目结构、固定 DLL 加载约定、加载/重载、回调异常表现、作者 UI 和热路径性能限制。加载与重载、每帧执行、作者交互三个复杂流程 SHALL 各有一张 Mermaid 架构图。

#### Scenario: 作者查阅复杂流程
- **WHEN** 作者查看加载、每帧执行或作者交互章节
- **THEN** 可以先通过 Mermaid 图理解参与对象和调用顺序，再阅读简短文字说明
