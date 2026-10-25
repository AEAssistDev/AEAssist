## ADDED Requirements

### Requirement: ACR 翻译资源内嵌于 DLL
ACR package SHALL 将翻译文件以 `loc/{lang}.json` 格式内嵌为程序集 EmbeddedResource（如 `loc/zh-CN.json`、`loc/en-US.json`）。每个文件 SHALL 是合法 JSON，结构为扁平的 `{ "key": "翻译" }` map。ACR 作者 SHALL 使用自带命名空间的完整 key（如 `"acr.demo.bard.tab.debug"`），宿主直接注册到全局 i18n 系统，SHALL NOT 添加任何前缀或变换。ACR 作者自行保证 key 的全局唯一性（约定使用 `{命名空间}.{职业}.{控件}` 形式）。

#### Scenario: ACR 提供中文翻译
- **WHEN** ACR `AEAssist.ACR.Demo` 内嵌 `loc/zh-CN.json` 包含 `{ "acr.demo.bard.tab.debug": "调试面板" }`
- **THEN** 宿主加载后 `App.Loc("acr.demo.bard.tab.debug")` 返回 `"调试面板"`

### Requirement: 宿主在 package 加载时注册翻译
宿主 SHALL 在成功加载 ACR package 后、创建 rotation session 前，扫描程序集内嵌的 `loc.*.json` 资源，反序列化并直接注册到宿主全局 i18n 系统（`ILocalization`），不加前缀。宿主 SHALL 记录每个 package 注册的全部 key 集合，在 package 卸载时逐 key 注销。已注册的翻译 SHALL 随当前语言切换自动生效。

#### Scenario: 加载时注册
- **WHEN** 宿主加载 `AEAssist.ACR.Demo` 且该 DLL 内嵌 `loc/zh-CN.json`
- **THEN** 所有翻译 key 原样注册到全局 i18n 系统，ACR 的 UI key 可通过 `App.Loc(key)` 正常解析

#### Scenario: 卸载时注销
- **WHEN** ACR package 被卸载或重载
- **THEN** 宿主逐 key 注销该 package 注册的全部翻译，旧 key 不再可解析

### Requirement: i18n key 在 ACR 声明中使用完整形式
ACR 在 `ICustomUiTab.TabNameKey`、`UiControl.LabelKey`、`RotationHotkey.LabelKey` 等声明中 SHALL 使用完整的、自带命名空间的 key（如 `"acr.demo.bard.tab.debug"`）。宿主在渲染时 SHALL 直接使用 `App.Loc(key)` 查找翻译，不做任何拼合或变换。ACR 的 Standard UI 控件与 Custom UI tab SHALL 使用统一的 key 命名空间，无机制差异。

#### Scenario: TabNameKey 解析
- **WHEN** ACR 声明 `TabNameKey = "acr.demo.bard.tab.debug"`
- **THEN** 宿主渲染时直接使用 `App.Loc("acr.demo.bard.tab.debug")` 获取本地化显示名

#### Scenario: Standard UI 与 Custom UI 使用统一 key
- **WHEN** ACR 的 `UiControl.LabelKey = "acr.demo.bard.use_burst"` 且 custom tab 中 `ImGui.Text(App.Loc("acr.demo.bard.debug.soul_voice"))`
- **THEN** 两者经同一 i18n 机制解析，无前缀差异

#### Scenario: 无翻译时回退
- **WHEN** 某个 key 在当前语言中无翻译条目
- **THEN** 宿主显示原始 key 字符串（如 `"acr.demo.bard.tab.debug"`），不崩溃
