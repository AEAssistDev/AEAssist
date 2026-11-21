# AEAssist4.Loader — Dalamud 插件壳

Dalamud 插件入口，全仓最薄：对 `AEAssist4` **零编译期依赖**，纯反射加载。契约只有类型名 `"AEAssist4.CoreEntry"`（`CoreBridge.cs:16`）与 `Initialize` 的 Dalamud 类型签名。

## 直属文件

- `Plugin.cs` — `Plugin`：`IDalamudPlugin` 入口，构造注入 17 个 Dalamud 服务（`:13-30`），随即 `Load()`（`:50`）；`Dispose` 只 `Unload()`（`:53-56`）。
- `CoreBridge.cs` — `CoreBridge`：`EntrySignature` 是 17 个类型（`:18-37`），与构造参数逐位同序（`_services`，`:65`）；`Load` 建可回收 ALC 并反射调用 `Initialize`（`:69-110`）。
- `AEAssist4.Loader.json` — 插件清单，`Name` 决定 `InternalName`。
- `AEAssist4.Loader.csproj` — SDK `Dalamud.CN.NET.Sdk`，输出 `Output/{Configuration}/AEAssist4/`，挂 AEAS 分析器。打包器必须开着：它负责生成插件清单（`AEAssist4.Loader.json` 的 `InternalName` 与 `AssemblyVersion` 在构建期补齐），关掉它 Dalamud 就找不到入口。
- `DalamudPackager.targets` — 本地覆盖 SDK 默认打包：同一个 task，`MakeZip="false"`，只产清单不产 `latest.zip`。SDK 的默认目标条件是 `!Exists('$(ProjectDir)DalamudPackager.targets')`，所以本文件存在时三档配置都由它跑；改清单字段不用动这里，改工程根的 `AEAssist4.Loader.json`。
- `packages.lock.json` — 锁文件。

## 反射与 ALC

- Core 只被收集 ALC 加载一次（不进 Default），类型身份唯一；`LoadFromStream` 不锁 DLL（`CoreBridge.cs:179-189`）。
- `OnResolving`（`:134-163`）只把**宿主运行时**的程序集跨 ALC 复用：前缀 `Dalamud`、`Lumina`、`FFXIVClientStructs`、`InteropGenerator.Runtime`、`Serilog`、`TerraFX.Interop.Windows`（`:166-174`）。
- 复用靠 `AppDomain.CurrentDomain.GetAssemblies()` 扫，**不是** `Default.Assemblies`（`:142-145`）：插件宿主可能把共享程序集放在别的 ALC。
- Core 自有依赖（Contracts / ImGuiEx / ME.DI）从 Core 目录重新读入（`:149-160`）；放宽成"任何同名程序集都复用"会让新 Core 绑到上一代 ALC 里的旧 Contracts，新 ACR 全部记 `PrepareFailed`。
- `Initialize` 只含 Dalamud/BCL 类型，所以 Loader 不需要 Core 的类型。

## 17 个服务

- 来源：`IDalamudHost` 的 18 个属性（`src/AEAssist4/IDalamudHost.cs:12-32`）减去 `IUiBuilder`。
- 顺序固定：`IDalamudPluginInterface` 起、`IKeyState` 止（`CoreBridge.cs:18-37`）。**新服务只许加末尾**，否则后面参数静默错位。
- 加服务要同改三处：`Plugin` 构造（`Plugin.cs:13-30`）、`EntrySignature` 与 `_services`（`CoreBridge.cs:18-37`、`:65`）、Core 的 `IDalamudHost` 与 `DalamudServiceHost`。漏一处就是"加载了但什么都没发生"。

## 静默失败

- 签名对不上不抛给 Dalamud：四条路径 `_log.Error` 后 `return`——Core.dll 缺失（`:76-80`）、`CoreEntry` 类型缺失（`:88-92`）、`Initialize` 重载缺失（`:96-100`）、整体 catch（`:106-109`）。
- `Initialize` 的返回值被 `as IDisposable` 吞掉类型检查（`:102`）：不是 `IDisposable` 时得到 null，`Dispose()` 空操作（`:116`），日志照样打 `AEAssist4 loaded successfully`（`:104`），Core 释放没跑。
- 成功判据是日志 `AEAssist4 loaded successfully`，不是"没有异常"。
- `Assembly.Location` 在可卸载 ALC + 流式加载下为空，`Path.GetDirectoryName("")` 为 null：`MainWindow.cs` 判空，`App` 的 `BaseDirectory` / `LogDirectory` 走注入目录。
- Core 的 NuGet 私有依赖必须物理落盘到 Core 输出目录（Core csproj 的 `<CopyLocalLockFileAssemblies>true`），否则运行期 `FileNotFoundException` 停在 `Initialize` 签名解析。

## 约定

1. 不写业务逻辑。
2. 零 Core 类型引用，只走反射 + Dalamud/BCL。
3. **`InternalName` 不可更改**：由 json 的 `Name` 决定。
4. 不使用 `[PluginService]`，一律构造注入（`AEAS0002`）。
5. csproj 不构建 Core：加载 `Output/.../AEAssist4/AEAssist4.dll`（`CoreBridge.cs:74`），Core 没构建就是空气。

## 验证

```powershell
dotnet build AEAssist4.sln -c Release
```

Loader 依赖 Core.dll 就位，单构建没有意义。改签名后要在游戏内实测加载与卸载：Simulator 走另一个重载，测不到这段反射。
