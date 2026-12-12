# AEAssist4.Loader — Dalamud 插件壳

Dalamud 插件入口，对 `AEAssist4` 零编译期依赖，以纯反射方式将 Core 装入可回收 `AssemblyLoadContext`。唯一契约是类型名 `"AEAssist4.CoreEntry"`（`CoreBridge.CoreEntryTypeName`）与 `Initialize` 的 Dalamud 服务签名（`CoreBridge.EntrySignature`）。

## 本目录文件与顶层类型

无直属子目录。

- `Plugin.cs` — `Plugin`：`IDalamudPlugin` 入口，构造注入 20 项 Dalamud 服务并调用 `CoreBridge.Load()`；`Dispose` 调用 `Unload()`。
- `CoreBridge.cs` — `CoreBridge`：`EntrySignature` 与构造参数、`_services` 逐位同序；管理可回收 ALC、程序集解析与反射调用。
- `AEAssist4.Loader.json` — 插件清单源，`Name` 决定 `InternalName`。
- `AEAssist4.Loader.csproj` — 使用 `Dalamud.CN.NET.Sdk`，输出至 `Output/$(Configuration)/AEAssist4/`，接入 `AEAssist4.Analyzers`。
- `DalamudPackager.targets` — 覆盖 SDK 默认打包目标（`MakeZip="false"`），在构建期生成 `AEAssist4.Loader.json` 清单（补全 `InternalName`、`AssemblyVersion`、`DalamudApiLevel`）而不产出 zip。

## 反射加载与 ALC

- Core 以 `LoadFromStream` 从内存字节加载进独立可回收 `AssemblyLoadContext("AEAssist4Core", true)`（`CoreBridge.Load`、`CoreBridge.LoadAssemblyFromFile`），不锁盘、不进 `Default` 上下文。
- Core 路径按 `{loaderDir}/Core/AEAssist4.dll` → `{loaderDir}/AEAssist4/AEAssist4.dll` → `{pluginConfigDir}/Runtime/Core/AEAssist4.dll` 探测，并将解析出的 `runtimeRoot`（默认即 Loader 所在目录；Core、`Resources/`、`TimelineSkills/`、`Timelines/`、`ACR/` 与 `Log/` 均相对此根目录解析）优先经 `EntrySignatureWithRuntimeRoot`（20 项服务 + `string? runtimeRoot`）传给 `CoreEntry.Initialize`。`LegacyEntrySignature` 兼容旧 Core 的 19 项服务，两种签名都支持省略运行目录。
- `CoreBridge.OnResolving`仅对宿主运行时共享程序集前缀复用已加载实例：`Dalamud`、`Lumina`、`FFXIVClientStructs`、`InteropGenerator.Runtime`、`Serilog`、`TerraFX.Interop.Windows`（`CoreBridge.SharedAssemblyPrefixes`）。
- 复用通过扫描 `AppDomain.CurrentDomain.GetAssemblies()` 完成（`CoreBridge.OnResolving` 末段），不局限于 `AssemblyLoadContext.Default.Assemblies`。
- Core 自有依赖（`Contracts` / `ImGuiEx` / `ME.DI` 等）优先从已解析的 `Core` 目录（含文化子目录）与 `runtimeRoot` 流式加载进收集上下文，避免热重载后跨代次绑定旧契约程序集。

## 宿主服务顺序

- 服务列表为 `IDalamudHost` 除 `IUiBuilder` 外的 20 项属性，顺序固定为 `IDalamudPluginInterface` 起至 `IDtrBar` 止（`CoreBridge.EntrySignature`）；追加新服务须置于末尾并同步更新 `Plugin`、`CoreBridge` 与 Core 的 `IDalamudHost` / `DalamudServiceHost` / `CoreEntry`。
- `AEAssist4.sln` 按依赖先建 Core 再建 Loader，保证 Loader 与 `AEAssist4/AEAssist4.dll` 同批落盘。

## 失败路径与诊断

- 加载失败不向外抛给 Dalamud，五条路径记录 `_log.Error` 后返回并由 `finally` 释放半成品 ALC（`CoreBridge.Load` 的 `finally`）：`AEAssist4.dll` 缺失、`CoreEntry` 类型缺失、`Initialize` 签名不匹配、返回值非 `IDisposable`、整体异常捕获（均在 `CoreBridge.Load` 内）。
- 加载成功判据为日志出现 `AEAssist4 loaded successfully`（`CoreBridge.Load`）。
- 可回收 ALC + 流式加载下 `Assembly.Location` 为空，Core 内路径与日志目录一律走注入的 `BaseDirectory` / `LogDirectory`；Core 的私有 NuGet 依赖须物理落盘（`<CopyLocalLockFileAssemblies>true`），否则在签名解析阶段触发 `FileNotFoundException`。

## 约定

1. 零业务逻辑、零 Core 编译引用，仅依赖 Dalamud/BCL 与反射。
2. `InternalName` 不可更改（由 `AEAssist4.Loader.json` 的 `Name` 决定）。
3. 禁止 `[PluginService]`，一律构造注入（`AEAS0002`）。
4. 本工程 csproj 不触发 Core 构建，运行期经 `CoreBridge.TryResolveCorePaths` 按 `Core/` → 旧 `AEAssist4/` → `{pluginConfigDir}/Runtime/Core/` 探测 `AEAssist4.dll`。

## 验证

```powershell
dotnet build AEAssist4.sln -c Release -p:Platform=x64
```

修改 `EntrySignature` 须在游戏内实测加载与卸载（模拟器走 `CoreEntry.Initialize(IServiceCollection, ...)` 重载，不经过本反射链）。
