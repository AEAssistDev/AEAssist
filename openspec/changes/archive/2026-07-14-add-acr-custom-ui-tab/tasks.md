## 1. Contracts: ICustomUiTab 接口与 Rotation builder

- [x] 1.1 在 `PackageContracts.cs` 新增 `ICustomUiTab` 接口（`string TabNameKey { get; }` + `void Draw()`），附简体中文 XML 注释
- [x] 1.2 `Rotation` 类新增 `List<ICustomUiTab>` 字段与 `CustomUi(params ICustomUiTab[])` 链式方法
- [x] 1.3 `Rotation.Freeze()` 深拷贝 tabs 数组；校验 `TabNameKey` 非空、非空白、无重复；将 tabs 传入 `FrozenRotation`
- [x] 1.4 `FrozenRotation` 新增 `IReadOnlyList<ICustomUiTab> CustomUiTabs` 属性
- [x] 1.5 `AbiMinor` 0→1
- [x] 1.6 更新 `Contracts/AGENTS.md`：删除第 4 行"自由 ImGui 作者 tab 由后续独立 change 处理"，改为已实现的约定

## 2. Core: 宿主渲染管线与 i18n 注册

- [x] 2.1 `PackageRotationProxy` 暴露 `CustomUiTabs` 给宿主 UI 层
- [x] 2.2 `IRotation` 接口新增 `CustomUiTabs` 默认成员
- [x] 2.3 rotation UI 窗口渲染逻辑：Standard 页面之后追加 custom tabs（ImGui.BeginTabItem），tab 标题使用 `App.Loc(tabNameKey)`
- [x] 2.4 `Draw()` 调用包裹 try-catch；异常记录 `IPluginLog`（CoreLogger）；连续异常计数与可选 tab 禁用提示
- [x] 2.5 session 关闭/重载时清空 custom tabs 引用（FrozenRotation.ClearDelegates 清空；LoadedRotation 随 session 释放）
- [x] 2.6 新增 ACR i18n 加载逻辑：package 加载后扫描程序集内嵌 `loc.*.json`，原样注册到全局 `ILocalization`（不加前缀），记录已注册 key 集合
- [x] 2.7 package 卸载时逐 key 注销该 package 注册的全部翻译

## 3. Demo: 示例 CustomUi tab + i18n

- [x] 3.1 Demo `.csproj` 新增 ImGui 绑定引用（`Private=false`）+ `<EmbeddedResource Include="loc\*.json" />`
- [x] 3.2 新增 `Bard/BardDebugTab.cs`：实现 `ICustomUiTab`，展示实时歌曲/Soul Voice/Repertoire/confirmed burst 计数
- [x] 3.3 新增 `loc/zh-CN.json`：包含 Demo 全部 UI key 的中文翻译，使用完整命名空间 key（如 `"acr.demo.bard.tab.debug"`）
- [x] 3.4 `BardRotationEntry.Create()` 链式调用 `.CustomUi(new BardDebugTab(state))`
- [x] 3.5 更新 Demo `AGENTS.md`：custom tab + i18n 约定

## 4. 测试与验证

- [x] 4.1 新增 `CustomUiTabTests`：freeze 校验（空 TabNameKey、重复 TabNameKey 拒绝）
- [x] 4.2 `CustomUiTabTests`：FrozenRotation 存储 tabs、ClearDelegates 清空、Metadata 携带 tabs（覆盖 session 生命周期数据流）
- [x] 4.3 `CustomUiTabTests`：Draw 调用计数验证（通过 TestTab.DrawCount 验证回调可达性）
- [x] 4.4 新增 `AcrI18nTests`：注册/注销/重复注册/未知源注销
- [x] 4.5 `dotnet build src/AEAssist4.CombatRoutine.Contracts && dotnet build src/AEAssist4 && dotnet build src/AEAssist.ACR.Demo`
- [x] 4.6 `dotnet test test/AEAssist4.CombatRoutine.Tests`（192 passed, 0 failed）
