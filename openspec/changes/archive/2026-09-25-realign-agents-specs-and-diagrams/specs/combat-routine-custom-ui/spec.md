## MODIFIED Requirements

### Requirement: Custom UI tab 接口定义
Contracts SHALL 定义 `ICustomUiTab` 接口，包含 `string TabNameKey { get; }`（i18n key，宿主本地化为显示名）和 `void Draw()`（ACR 在此直接调用 ImGuiNET 绘制）。接口 SHALL NOT 引用 ImGui 类型、接收宿主 context 参数或返回值。`Draw()` 的有效期为单次 ImGui 渲染帧，ACR SHALL NOT 在 `Draw()` 返回后保留 ImGui 资源引用（popup ID、clipper 等）。

#### Scenario: ACR 声明一个调试 tab
- **WHEN** ACR 提供一个实现 `ICustomUiTab` 的类，在 `Draw()` 中调用 `ImGui.Text("Soul Voice: " + state.SoulVoice)`
- **THEN** 宿主在 rotation UI 窗口中渲染该 tab，显示实时 Soul Voice 数值

#### Scenario: TabNameKey 本地化
- **WHEN** ACR 声明 `TabNameKey = "acr.demo.bard.tab.debug"`
- **THEN** 宿主通过 `App.Loc("acr.demo.bard.tab.debug")` 获取本地化显示名作为 ImGui tab 标签
