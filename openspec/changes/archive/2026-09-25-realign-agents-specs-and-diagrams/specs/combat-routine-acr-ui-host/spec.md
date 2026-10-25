## MODIFIED Requirements

### Requirement: 宿主渲染 Custom UI tabs
宿主 SHALL 在 rotation UI 窗口中、Standard 控制面板/设置/热键 tab 之后，为每个已声明的 `ICustomUiTab` 渲染一个独立 ImGui Tab。Tab 标题 SHALL 使用 `App.Loc(tab.TabNameKey)` 本地化。宿主 SHALL 在 UI 窗口不可见或 session 关闭时跳过全部 CustomUi tab 渲染。宿主 SHALL 只用当前发布快照里的 rotation/UI 绘制；重载或关闭之后 SHALL NOT 再用旧快照里的 package 对象（含 CustomUi tab）绘制，作废 SHALL 在触发它的那一帧立即生效。

#### Scenario: Custom tab 与 Standard 页面并存
- **WHEN** rotation 声明了 Standard UI 和一个 custom debug tab
- **THEN** 宿主在 rotation UI 窗口中先渲染 Standard 控制面板 tab，再渲染 custom debug tab，用户可自由切换

#### Scenario: 无 CustomUi 声明
- **WHEN** rotation 未声明任何 `ICustomUiTab`
- **THEN** 宿主只渲染 Standard 页面，行为与不使用 custom tab 的已有 rotation 完全一致

#### Scenario: 点完重载按钮后本帧不再绘制作者面
- **WHEN** 用户在当前帧点击「重载全部 ACR」或「重载指定 ACR」按钮（内部会同步关闭会话并 `Unload`）
- **THEN** 方法立刻 `return`、本帧不再绘制作者面，`ICustomUiTab.Draw` SHALL NOT 在已卸载的 ALC 上执行；选择器之后重新取一份快照

## REMOVED Requirements

### Requirement: UI mode 由宿主控制
**Reason**: 该 Requirement 描述的是"宿主把 session 收窄到唯一 UI mode"这一内部机制——`src/` 中不存在任何 UI mode 类型或枚举，宿主也没有"拒绝非 Standard mode"的分支，作者侧从来没有表达 UI mode 的入口。此机制整个换掉、换成任意其他实现，作者与宿主观测到的行为都不变，因此不属于规格。它后半句仍有价值的内容（Standard definition 与 published value 为宿主深拷贝纯值、不保存 renderer/predicate/package delegate）已由同能力规格的 `Standard 复用共享宿主 schema` Requirement 完整覆盖，删除不损失行为约束。
**Migration**: 无需迁移。作者面不可表达 UI mode，包加载协议与 ABI 均不涉及该概念；依赖"唯一 Standard"这一说法的读者改为读 `Standard 复用共享宿主 schema`。若将来真的支持多 UI mode，应作为新行为重新引入 Requirement，而不是恢复这条机制描述。
