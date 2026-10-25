## Why

当前 ACR 作者只能使用封闭的 Standard schema（8 种控件类型），无法编写自定义 ImGui UI。Contracts AGENTS.md 第 4 行已明确承认这个缺口（"自由 ImGui 作者 tab 由后续独立 change 处理"）。ACR 作者的需求千变万化——调试面板、动作优先级可视化、复杂列表编辑器、实时状态监控——这些都无法用 Toggle/Select/Slider 表达。必须引入自定义 ImGui tab 作为封闭 schema 的补充逃生舱。

## What Changes

- Contracts 新增 `ICustomUiTab` 接口（`string TabNameKey` + `void Draw()`），不引用 ImGui——ACR 在 Draw 实现中直接调用 ImGuiNET
- `Rotation` builder 新增 `.CustomUi(params ICustomUiTab[] tabs)` 链式方法
- `Rotation.Freeze()` 深拷贝 tab 声明、校验 TabNameKey 非空且唯一
- 宿主（`AcrUiHost` / `RotationUiService`）在 ImGui 渲染阶段收集 tabs，与 Standard 页面并排渲染为独立 Tab 页
- ACR 的 `.csproj` 新增对 Dalamud ImGui 绑定的引用（`Private=false`），在 `Draw()` 中自由绘制
- **ACR i18n 机制**：宿主在加载 ACR package 时，从 DLL 内嵌资源 `loc/{lang}.json` 提取翻译，直接注册到宿主全局 i18n 系统（不加前缀）；卸载时逐 key 注销。ACR 作者使用自带命名空间的完整 key（如 `acr.demo.bard.tab.debug`），Standard UI 与 Custom UI 使用统一 key 命名空间
- Demo 新增一个示例 CustomUi tab（展示 Bard 实时状态面板），作为作者参考
- **BREAKING**: 无——CustomUi 与 i18n 注册均为纯增量能力，不影响已有 Standard schema

## Capabilities

### New Capabilities
- `combat-routine-custom-ui`: ACR 自定义 ImGui tab 的接口定义、声明方式、宿主渲染管线、生命周期与异常隔离规则
- `combat-routine-acr-i18n`: ACR package 翻译文件的内嵌格式、加载注册（统一 key 命名空间，无前缀变换）、卸载注销规则

### Modified Capabilities
- `combat-routine-fluent-rotation`: Rotation builder 新增 `CustomUi` 链式方法；freeze 校验新增 tab 声明验证
- `combat-routine-acr-ui-host`: 宿主在 Standard 页面之外渲染 CustomUi tabs；tab callback 受宿主 callback gate 管控；宿主加载时注册 ACR i18n 资源
- `combat-routine-package-demo`: Demo 新增示例 CustomUi tab + 内嵌 loc 翻译文件

## Impact

- **Contracts** (`src/AEAssist4.CombatRoutine.Contracts/`): 新增 `ICustomUiTab` 接口定义；`Rotation` 类新增字段与方法；`FrozenRotation` 新增 tabs 持有
- **Core CombatRoutine Module** (`src/AEAssist4/Modules/CombatRoutine/`): `AcrUiHost` 收集与渲染 custom tabs；callback 异常在 ImGui 边界捕获；package 加载管线新增 i18n 资源提取与注册
- **Demo ACR** (`src/AEAssist.ACR.Demo/`): csproj 新增 ImGui 引用；新增示例 tab；新增内嵌 `loc/zh-CN.json` 示例翻译文件
- **ABI 版本**: 次版本 +1（`AbiMinor` 5→6），不破坏主版本兼容
- **依赖**: ACR 按需引用 ImGui（`Private=false`），Contracts 本身不引用 ImGui
- **不涉及**: ACR UI 不引入 Web UI 机制——ACR 的 UI 统一为 Standard schema + Custom ImGui tabs
