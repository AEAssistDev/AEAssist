## ADDED Requirements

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
