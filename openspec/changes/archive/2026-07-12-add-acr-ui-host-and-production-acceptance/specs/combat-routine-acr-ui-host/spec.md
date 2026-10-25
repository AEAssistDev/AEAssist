## ADDED Requirements

### Requirement: UI mode 由宿主控制
每个 rotation session SHALL 声明 `Standard` 或 trusted `FullCustom`。活动 session 不得原地切换模式；切换需要 reload。

#### Scenario: 活动 session 切换模式
- **WHEN** session 尝试从 Standard 改为 FullCustom
- **THEN** transaction 被拒绝且当前页面保持

### Requirement: Standard 复用共享宿主 schema
Standard SHALL 使用 G5 定义的 shared closed UI component schema。宿主 SHALL 先渲染通用页面，再渲染 author components；definition 和 published value 均为宿主深拷贝纯值，不得保存 renderer、predicate 或 package delegate。

#### Scenario: Transaction 含无效组件
- **WHEN** 任一组件 key、value、binding 或 permission 无效
- **THEN** 完整 transaction 被拒绝

### Requirement: FullCustom 是 trusted ABI
FullCustom SHALL 仅接受显式 trusted package 的一个 raw ImGui renderer。宿主 SHALL 在作者区域外提供返回、诊断和 reload，并优先处理安全导航。该 ABI 不是安全边界，不能保证从阻塞或任意 ImGui 状态破坏中恢复。

#### Scenario: Renderer 抛出异常
- **WHEN** visible FullCustom renderer 抛出
- **THEN** renderer 被禁用并显示宿主 fallback，combat execution 继续

### Requirement: UI capability 使用封闭权限
context SHALL 只提供读取 published values，以及 control、setting、hotkey、host preference、reload、diagnostics 的 closed request。request 在下一帧验证应用；context 仅在当前 `SessionId`、主线程和 invocation lease 内有效。

#### Scenario: 保留旧 context
- **WHEN** renderer 返回后再次使用其 context
- **THEN** 请求快速失败且不改变状态

### Requirement: Metadata 和资源是宿主值
action、localization、input 与 icon SHALL 使用 closed DTO 和 host-issued handle。公共 contract SHALL NOT 接受路径、URI、bytes、stream、native/GPU handle、WndProc、clipboard、service provider 或通用提交能力。

#### Scenario: Package 提交外部 icon
- **WHEN** component 包含路径、URI 或 bytes
- **THEN** transaction 被拒绝

### Requirement: Stack probe 是可选诊断
FullCustom host MAY 在调用前后采集 ImGui stack probe 并报告 mismatch。probe 关闭、不可用或 mismatch SHALL NOT 被用作正确性保证或 release gate；异常边界和宿主 fallback 仍必须工作。

#### Scenario: Probe 被关闭
- **WHEN** profile 禁用 stack probe
- **THEN** FullCustom 正常调用且 release gate 不因此失败

### Requirement: Renderer 使用滚动超时预算
宿主 SHALL 使用注入的单调时钟和 profile 配置的滚动窗口，按 renderer key 记录近期调用持续时间与超时次数。窗口超过阈值时 SHALL 从下一帧禁用 renderer 至 reload。contract SHALL NOT 固定单次 2 ms、预热次数或样本数。

#### Scenario: 滚动窗口超限
- **WHEN** 近期调用超过 profile 的次数和持续时间预算
- **THEN** 下一帧进入宿主 fallback

### Requirement: UI 随 rotation session 关闭
关闭 SHALL revoke 新 lease、拒绝 publication/command、移除页面并使 handle 失效。renderer 内 reload/close SHALL deferred 至最外层 invocation 返回；Standard 不得存在 package callback root。

#### Scenario: 页面选中时 reload
- **WHEN** rotation session 开始关闭
- **THEN** 页面立即切换为安全宿主内容且旧 renderer 不再调用

### Requirement: Production acceptance 是跨层 E2E
acceptance SHALL 覆盖无 timeline 基线、timeline 叠加、Standard、FullCustom、交互、renderer 故障、reload、过期 context 和 rotation/timeline 独立卸载。release gate SHALL 直接运行当前 strict validate、Release build 和仓库测试；任一命令失败即停止发布。

#### Scenario: 最终验收
- **WHEN** 运行 release gate
- **THEN** 当前 build 与所有配置的 E2E tests 均成功才通过

### Requirement: ALC 循环次数由 profile 配置
rotation、Standard、FullCustom 和 timeline 的 reload/collection E2E SHALL 从 profile 读取循环次数，并验证旧 ALC weak reference 可回收和宿主计数回到基线。spec SHALL NOT 固定次数。

#### Scenario: Profile 设置较小循环数
- **WHEN** 测试 profile 配置有效 cycles
- **THEN** runner 使用该值并报告实际次数
