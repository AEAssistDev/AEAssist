## ADDED Requirements

### Requirement: 宿主渲染 Custom UI tabs
宿主 SHALL 在 rotation UI 窗口中、Standard 控制面板/设置/热键 tab 之后，为每个已声明的 `ICustomUiTab` 渲染一个独立 ImGui Tab。Tab 标题 SHALL 使用 `App.Loc(tab.TabNameKey)` 本地化。宿主 SHALL 在 UI 窗口不可见或 session 关闭时跳过全部 CustomUi tab 渲染。CustomUi tab 的 `Draw()` 调用 SHALL 受宿主 callback gate 管控，与 resolver/plan/lifecycle callback 使用相同的 session 活跃性检查。

#### Scenario: Custom tab 与 Standard 页面并存
- **WHEN** rotation 声明了 Standard UI 和一个 custom debug tab
- **THEN** 宿主在 rotation UI 窗口中先渲染 Standard 控制面板 tab，再渲染 custom debug tab，用户可自由切换

#### Scenario: 无 CustomUi 声明
- **WHEN** rotation 未声明任何 `ICustomUiTab`
- **THEN** 宿主只渲染 Standard 页面，行为与不使用 custom tab 的已有 rotation 完全一致
