## ADDED Requirements

### Requirement: Custom UI tab 接口定义
Contracts SHALL 定义 `ICustomUiTab` 接口，包含 `string TabNameKey { get; }`（i18n key，宿主本地化为显示名）和 `void Draw()`（ACR 在此直接调用 ImGuiNET 绘制）。接口 SHALL NOT 引用 ImGui 类型、接收宿主 context 参数或返回值。`Draw()` 的有效期为单次 ImGui 渲染帧，ACR SHALL NOT 在 `Draw()` 返回后保留 ImGui 资源引用（popup ID、clipper 等）。

#### Scenario: ACR 声明一个调试 tab
- **WHEN** ACR 提供一个实现 `ICustomUiTab` 的类，在 `Draw()` 中调用 `ImGui.Text("Soul Voice: " + state.SoulVoice)`
- **THEN** 宿主在 rotation UI 窗口中渲染该 tab，显示实时 Soul Voice 数值

#### Scenario: TabNameKey 本地化
- **WHEN** ACR 声明 `TabNameKey = "bard.tab.debug"`
- **THEN** 宿主通过 `App.Loc("bard.tab.debug")` 获取本地化显示名作为 ImGui tab 标签

### Requirement: Custom UI tab 生命周期受宿主管控
宿主 SHALL 在 rotation session 活跃且 UI 窗口可见时调用 `Draw()`。session 关闭、重载或窗口隐藏时 SHALL NOT 调用 `Draw()`。宿主 SHALL 用 try-catch 包裹 `Draw()` 调用，异常 SHALL 记录日志但不传播到 ImGui 循环外。连续异常时宿主 MAY 禁用该 tab 并在 UI 中显示错误提示。

#### Scenario: Draw 抛出异常
- **WHEN** ACR 的 `Draw()` 抛出 `InvalidOperationException`
- **THEN** 宿主捕获异常、记录日志、继续渲染其他 tabs，当前帧 ImGui 状态不被破坏

#### Scenario: Session 关闭后不调用 Draw
- **WHEN** rotation session 因重载或卸载而关闭
- **THEN** 宿主不再调用已关闭 session 的任何 `ICustomUiTab.Draw()`
