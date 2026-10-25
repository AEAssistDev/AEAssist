## ADDED Requirements

### Requirement: Demo 展示 Custom UI tab
Demo SHALL 实现至少一个 `ICustomUiTab` 示例，在 `Draw()` 中展示 Bard 实时状态（如当前歌曲、Soul Voice、Repertoire、已确认 burst 技能数等只读诊断信息），作为 ACR 作者编写自定义 UI 的参考。Demo 的 `.csproj` SHALL 引用 ImGui 绑定程序集且 `Private=false`。示例 tab SHALL 只读取 Demo 自有 state，SHALL NOT 在 `Draw()` 中查询 frame、提交动作或修改 rotation 设置。

#### Scenario: 作者参考 Demo custom tab
- **WHEN** 作者打开 Demo 的 custom tab 源码
- **THEN** 能看到 `ICustomUiTab` 实现模式、ImGui 调用方式、`Private=false` 引用配置和从自有 state 读取数据的约定

### Requirement: Demo 提供内嵌翻译文件
Demo SHALL 在 `.csproj` 中声明 `loc/*.json` 为 EmbeddedResource，并提供至少 `loc/zh-CN.json` 包含 Demo 全部 UI key（custom tab 名、Standard schema label key、hotkey label key 等）的中文翻译。翻译文件 SHALL 使用完整命名空间 key（如 `"acr.demo.bard.tab.debug"`），与宿主全局 i18n 系统统一，无前缀变换。

#### Scenario: Demo 翻译文件可加载
- **WHEN** 宿主加载 Demo package 并扫描内嵌资源
- **THEN** `loc/zh-CN.json` 被提取并原样注册到全局 i18n，Demo UI key（如 `"acr.demo.bard.tab.debug"`）在中文环境下正常显示
