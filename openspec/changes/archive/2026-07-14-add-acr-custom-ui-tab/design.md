## Context

Contracts AGENTS.md 第 4 行明确承认自定义 ImGui 作者 tab 尚未实现。当前 `RotationUi` 是封闭 schema（8 种控件类型），ACR 作者无法表达复杂 UI 需求（调试面板、优先级可视化、自定义编辑器）。Contracts 不引用 ImGui（net10.0 portable），但 ACR 在运行时与宿主在同一进程中，可以直接调用 ImGuiNET。

## Goals / Non-Goals

**Goals:**
- 让 ACR 作者能在 Standard 封闭 schema 之外自由绘制 ImGui UI
- 保持 Contracts 零 ImGui 依赖
- 复用已有 callback gate 与异常隔离机制
- CustomUi tab 与 Standard 页面在同一窗口中并排渲染

**Non-Goals:**
- 不为 ImGui 调用提供抽象层（不造 `IAcrUiRenderContext` 之类的 wrapper）
- 不提供 host-managed 设置持久化给 CustomUi（CustomUi 自己管状态）
- 不让 CustomUi 提交游戏动作（仍走统一 resolver/plan/command 路径）
- 不引入 Web UI——ACR 的 UI 统一为 Standard schema + Custom ImGui tabs，不经过 WebServer

## Decisions

### Decision 1: `ICustomUiTab` 接口而非 delegate

```csharp
public interface ICustomUiTab
{
    string TabNameKey { get; }  // i18n key
    void Draw();                 // ACR 直接调用 ImGuiNET.ImGui.*
}
```

**选择接口而非 `Action Draw` delegate 的原因**：接口让 ACR 可以持有状态字段（tab 内部的折叠/过滤/滚动状态），delegate 无法自然地做到这一点。

**备选方案（拒绝）**：定义 `IAcrUiRenderContext` 封装 ImGui 调用——过于庞大、脆弱、限制表达力，且需要 Contracts 引用 ImGui 类型。

### Decision 2: ACR 直接引用 ImGuiNET

ACR 的 `.csproj` 新增 `<Reference Include="ImGui.NET"><Private>false</Private></Reference>` 或 PackageReference（与 Dalamud 一致）。在 `Draw()` 中直接调用 `ImGuiNET.ImGui.Button(...)` 等。

**原因**：ACR 与宿主同进程，ImGui 是静态 API，无需桥接。保持最大表达力。

### Decision 3: Rotation builder 新增 `.CustomUi(params ICustomUiTab[])`

```csharp
var rotation = Rotation.Create()
    .Resolver(...)
    .Ui(BardSettings.Ui)
    .CustomUi(new BardDebugTab(state))  // 新增
    ...;
```

freeze 期深拷贝 tabs 数组，校验 `TabNameKey` 非空且无重复。

### Decision 4: 渲染位置——Rotation UI 窗口中 Standard 之后的额外 Tab

宿主在已有 rotation UI 窗口中渲染：Standard 控制面板/设置/热键 tab 之后追加 CustomUi tabs。每个 `ICustomUiTab` 渲染为一个 ImGui Tab。

### Decision 5: callback gate 与异常隔离

`Draw()` 在宿主 ImGui 渲染阶段调用。宿主用 try-catch 包裹，异常记录日志但不崩溃 ImGui 循环。session 关闭/重载时不再调用 `Draw()`。

### Decision 6: ACR i18n 资源内嵌 + 统一 key 命名空间

ACR DLL 内嵌 `loc/{lang}.json`（`<EmbeddedResource Include="loc\*.json" />`）。宿主在 package 加载时：
1. 扫描 ACR 程序集的 `loc.*.json` 内嵌资源
2. 反序列化为 key→翻译 map
3. **直接注册到宿主全局 i18n 系统，不加前缀、不做 key 变换**
4. 记录该 package 注册的全部 key 集合，卸载时逐 key 注销

ACR 作者自行使用完整命名空间 key（如 `acr.demo.bard.tab.debug`），Standard UI 与 Custom UI tab 使用统一机制。

**备选方案（拒绝）**：
- 宿主添加 `{PackageId}.` 前缀——增加隐式变换，ACR 作者在 Custom UI 中直接调用 `App.Loc(key)` 时需知道前缀规则，增加心智负担
- ACR 通过接口返回翻译 dict——增加 ABI 表面积

#### 示例

ACR 内嵌 `loc/zh-CN.json`：
```json
{ "acr.demo.bard.tab.debug": "吟游诗人调试面板" }
```
ACR 声明 `TabNameKey = "acr.demo.bard.tab.debug"`，宿主渲染时 `App.Loc("acr.demo.bard.tab.debug")` 直接返回翻译。ACR 在 Custom UI 中也直接调用 `App.Loc("acr.demo.bard.debug.soul_voice")`。

## Risks / Trade-offs

- **[风险] ACR 在 Draw() 中调用宿主 API** → 缓解：Draw() 不接收 context 参数，ACR 只能调用 ImGui 静态方法；若需帧数据应从自有 state 读取（state 在 lifecycle/execution callback 中更新）
- **[风险] ACR 引用 ImGui 版本与宿主不匹配** → 缓解：`Private=false`，运行时使用宿主已加载的 ImGui 程序集
- **[风险] ACR Draw() 性能问题** → 缓解：Draw() 只在 UI 窗口可见时调用；异常频繁分配会被 callback gate 记录
