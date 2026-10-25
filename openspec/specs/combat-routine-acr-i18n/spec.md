# combat-routine-acr-i18n Specification

## Purpose


规定 ACR 包的翻译资源格式、宿主的加载与注册机制、键命名约定，以及卸载时的注销。它覆盖的是一条完整的生命周期：两份语言表怎么打包、键集合怎么对齐、包重载时旧翻译又怎么整份撤掉。
## Requirements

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
ACR 在 `ICustomUiTab.TabNameKey`、`UiControl.LabelKey`、`RotationHotkey.LabelKey` 等声明中 SHALL 使用完整的、自带命名空间的 key（如 `"acr.demo.bard.tab.debug"`）。宿主在渲染这些声明时 SHALL 直接使用 `App.Loc(key)` 查找翻译，不做任何拼合或变换。Custom UI tab 的正文文案不属于声明面——作者在 `ICustomUiTab.Draw(context)` 里经 `context.Resolve(textId)` 查同一张表（详见 `combat-routine-authoring-ui` 的 `ICustomUiTabContext`），它 SHALL 与声明面共用同一命名空间、同一张词条表，无机制差异。作者引用不到宿主承载翻译的门面，所以除这两条路之外没有第三种取文案的方式。

#### Scenario: TabNameKey 解析
- **WHEN** ACR 声明 `TabNameKey = "acr.demo.bard.tab.debug"`
- **THEN** 宿主渲染时直接使用 `App.Loc("acr.demo.bard.tab.debug")` 获取本地化显示名

#### Scenario: Standard UI 与 Custom UI 使用统一 key
- **WHEN** ACR 的 `UiControl.LabelKey = "acr.demo.bard.use_burst"` 且 custom tab 中 `ImGui.Text(context.Resolve("acr.demo.bard.debug.song", song))`
- **THEN** 两者经同一张词条表解析（前者由宿主渲染时查、后者由作者在 Draw 中查），无前缀差异

#### Scenario: 无翻译时回退
- **WHEN** 某个 key 在当前语言中无翻译条目
- **THEN** 宿主显示原始 key 字符串（如 `"acr.demo.bard.tab.debug"`），不崩溃

### Requirement: ACR 语言表覆盖包内声明的每个标签键
ACR package 内嵌的语言表 SHALL 覆盖该包在自己声明面（`RotationUi.Controls` / `RotationUi.Settings` 的控件标签与候选项标签、`RotationUi.Hotkeys` 的热键标签、`ICustomUiTab.TabNameKey`）里用到的每一个标签键，且该包提供的各语言表之间 SHALL 键集合一致。宿主在键查不到时只回退成原样显示该键、不打日志也不抛异常，因此"漏词条"必须由包自身的测试拦住，SHALL NOT 依赖运行期症状暴露。

Demo reference package SHALL 用一条走公开声明（而不是源码扫描）的测试钉住这一点，使新增控件、更换动作时自动要求补词条。

#### Scenario: 声明的键缺词条
- **WHEN** Demo 的 `UiControls` 链新增一个控件，而包内 `loc/zh-CN.json` 与 `loc/en.json` 都没加对应词条
- **THEN** `DemoLocalizationCoverageTests` 失败并指出缺哪个键，不是等用户看到控件标题显示成 `bard.xxx`

#### Scenario: 只有一份语言表加了词条
- **WHEN** 只往 `loc/zh-CN.json` 加词条而漏了 `loc/en.json`
- **THEN** 测试因"两份表键集合不一致"失败

#### Scenario: 键查不到时的既有回退不变
- **WHEN** 某个 key 在当前语言中确实没有词条（例如非 Demo 的第三方包）
- **THEN** 宿主显示原始 key 字符串，不崩溃
