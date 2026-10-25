## MODIFIED Requirements

### Requirement: UI mode 由宿主控制
每个 rotation session SHALL 只使用 `Standard`。Contracts、配置和 publication SHALL NOT 声明其他 UI mode；Standard definition 与 published value SHALL 为宿主深拷贝纯值，且不得保存 renderer、predicate 或 package delegate。

#### Scenario: Package 声明未知 UI mode
- **WHEN** candidate 声明 Standard 之外的 UI mode
- **THEN** 完整 package candidate 被拒绝且当前 publication 不变

### Requirement: Production acceptance 是跨层 E2E
acceptance SHALL 覆盖无 timeline 基线、timeline 叠加、Standard 交互、schema 故障、reload 和 rotation/timeline 独立卸载；release gate SHALL 运行 strict validate、Release build 和仓库测试，任一失败即停止。

#### Scenario: 最终验收
- **WHEN** 运行 release gate
- **THEN** 当前 build 与全部配置的 E2E tests 成功才通过

### Requirement: ALC 循环次数由 profile 配置
rotation、Standard 和 timeline reload/collection E2E SHALL 从 profile 读取循环次数，并验证旧 ALC weak reference 可回收和宿主计数回到基线。

#### Scenario: Profile 提供循环次数
- **WHEN** profile 的 cycles 有效
- **THEN** runner 使用并报告该次数

## REMOVED Requirements

### Requirement: FullCustom 是 trusted ABI
**Reason**: Contracts 不暴露 ImGui，现有表面无法兑现 raw renderer 承诺。
**Migration**: Package 使用 Standard closed schema 与 named flow。

### Requirement: UI capability 使用封闭权限
**Reason**: 该 requirement 专属于已删除 renderer context。
**Migration**: Standard mutation 和 named flow 使用既有 host dispatcher。

### Requirement: Stack probe 是可选诊断
**Reason**: 删除 renderer 后不存在 ImGui stack probe。
**Migration**: 无。

### Requirement: Renderer 使用滚动超时预算
**Reason**: 删除 renderer callback 后不存在 renderer budget。
**Migration**: 无。

### Requirement: UI 随 rotation session 关闭
**Reason**: 原 requirement 规定 renderer lease/root；Standard 页面关闭行为并入 session owner。
**Migration**: Standard 页面仅保存宿主纯值并随 publication 移除。
