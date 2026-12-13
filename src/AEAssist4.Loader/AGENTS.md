# AEAssist4.Loader — Dalamud 插件壳

Dalamud 插件入口，对 `AEAssist4` 零编译期依赖，以纯反射方式将 Core 装入可回收 `AssemblyLoadContext`。唯一契约是类型名 `"AEAssist4.CoreEntry"`（`CoreBridge.CoreEntryTypeName`）与 `Initialize` 的 Dalamud 服务签名（`CoreBridge.EntrySignature`）。

## 本目录文件与顶层类型

子目录 `Updater/`：自动更新（版本索引/版本选择/清单/计划/安装/状态/窗口/本地化/HTTP）。

- `Plugin.cs` — `Plugin`：`IDalamudPlugin` 入口，构造注入 20 项 Dalamud 服务；构造时订阅 `UiBuilder.Draw` 显示更新窗口并 `RuntimeUpdateService.Start()`，更新成功后在框架线程以 `UpdateOutcome.RuntimeRoot` 调 `CoreBridge.Load`；`Dispose` 取消订阅并 `Unload()`。
- `CoreBridge.cs` — `CoreBridge`：`EntrySignature` 与构造参数、`_services` 逐位同序；管理可回收 ALC、程序集解析与反射调用；`Load(runtimeRoot)` 在传入运行目录时不再自行探测。
- `Updater/RuntimeUpdateService.cs` — 状态机：配置 → 回滚残留 → 读索引 → 用户选版本/勾选可选内容包 → 版本清单 → 计划 → 安装 → 加载 Core → 确认/回滚；失败保留窗口。可选包选择存 `runtime-state.json` 的 `enabledOptionalModules`，首次遇到 `optionalModules` 清单按「本地已存在或 `defaultSelected`」迁移。
- `Updater/UpdateInstaller.cs` — 下载临时文件、SIZE/SHA-256 校验、`File.Move` 替换、备份（含被删旧版本文件）、`pendingApply` 落盘、回滚与清理。
- `Updater/UpdatePlanner.cs` — 按大小/SHA-256 与 `state.ManagedFiles` 计算 `ToDownload` / `ToKeep`；只删除受管且不再发布的文件；未勾选的可选包整包跳过下载并清理其旧受管文件。
- `Updater/UpdateManifest.cs` / `UpdatePathRules.cs` — 清单模型（含可选包 `optionalModules`）、JSON 解析（`module` 缺省按路径推断）与路径安全规则。
- `Updater/RuntimeLayout.cs` — `RuntimeLayout.Resolve`：Loader 目录可写则就地更新，否则回退 `{PluginConfigDir}/Runtime`；`Core/`、`Resources/`、`TimelineSkills/`、`Timelines/`、`ACR/` 固定为运行时根下的同名子目录。
- `Updater/UpdateState.cs` / `LoaderConfig.cs` / `UpdateLog.cs` / `HttpContentClient.cs` / `UpdateClock.cs` — 持久状态、配置、文件日志、带重定向/上限的 HTTPS 客户端与（AEAS0008 豁免的）时钟。
- `Updater/UpdateWindow.cs` / `LoaderLocalization.cs` / `loader-loc.json` — 更新窗口（纯 `ImGui` + `ImRaii`，不依赖 Core）与 JSON 文案；中文文案不得写成 C# 字面量（`AEAS0001`）。
- `AEAssist4.Loader.json` — 插件清单源，`Name` 决定 `InternalName`。
- `AEAssist4.Loader.csproj` — 使用 `Dalamud.CN.NET.Sdk`，输出至 `Output/$(Configuration)/AEAssist4/`，接入 `AEAssist4.Analyzers`。
- `DalamudPackager.targets` — 覆盖 SDK 默认打包目标（`MakeZip="false"`），构建期生成补全 `InternalName`/`AssemblyVersion`/`DalamudApiLevel` 的清单，不产出 zip。

## 反射加载与 ALC

- Core 以 `LoadFromStream` 从内存字节加载进独立可回收 `AssemblyLoadContext("AEAssist4Core", true)`（`CoreBridge.Load`、`CoreBridge.LoadAssemblyFromFile`），不锁盘、不进 `Default` 上下文。
- Core 路径按 `{loaderDir}/Core/AEAssist4.dll` → `{loaderDir}/AEAssist4/AEAssist4.dll` → `{pluginConfigDir}/Runtime/Core/AEAssist4.dll` 探测，并将解析出的 `runtimeRoot`（默认即 Loader 所在目录；Core、`Resources/`、`TimelineSkills/`、`Timelines/`、`ACR/` 与 `Log/` 均相对此根目录解析）优先经 `EntrySignatureWithReleaseVersion`（20 项服务 + `string? runtimeRoot` + `string? releaseVersion`）传入实际发布版本，旧版回退到 `EntrySignatureWithRuntimeRoot`（20 项服务 + `string? runtimeRoot`）传给 `CoreEntry.Initialize`。`LegacyEntrySignature` 兼容旧 Core 的 19 项服务，两种签名都支持省略运行目录。
- 自动更新在 Core 加载前完成：`RuntimeUpdateService.Start()` 先读 `versions.json` 并停在选择窗口；用户确认后下载/应用，完成时在框架线程以 `UpdateOutcome.RuntimeRoot` 调用 `CoreBridge.Load(runtimeRoot, releaseVersion)`。任何失败都保留窗口，不自动加载旧 Core（用户可重试或点「使用已安装版本」）。
- `CoreBridge.OnResolving` 只对宿主运行时共享程序集前缀（`Dalamud`、`Lumina`、`FFXIVClientStructs`、`InteropGenerator.Runtime`、`Serilog`、`TerraFX.Interop.Windows`）在 `AppDomain.CurrentDomain.GetAssemblies()` 中复用已加载实例，不局限于 `AssemblyLoadContext.Default`。
- Core 自有依赖（`Contracts` / `ImGuiEx` / `ME.DI` 等）优先从已解析的 `Core` 目录（含文化子目录）与 `runtimeRoot` 流式加载进收集上下文，避免热重载后跨代次绑定旧契约程序集。

## 宿主服务顺序

- 服务列表为 `IDalamudHost` 除 `IUiBuilder` 外的 20 项属性，顺序固定为 `IDalamudPluginInterface` 起至 `IDtrBar` 止（`CoreBridge.EntrySignature`）；追加新服务须置于末尾并同步更新 `Plugin`、`CoreBridge` 与 Core 的 `IDalamudHost` / `DalamudServiceHost` / `CoreEntry`。
- `AEAssist4.sln` 按依赖先建 Core 再建 Loader，保证 Loader 与 `AEAssist4/AEAssist4.dll` 同批落盘。

## 运行时自动更新

- 版本索引来自 COS（默认 `https://aeassist-4-1257185819.cos.ap-hongkong.myqcloud.com/AEAssist4/Release/versions.json`），版本目录全量存放；契约见 [auto-update-manifest-v1.md](../../docs/contracts/auto-update-manifest-v1.md)，流程见 [runtime-auto-update.md](../../docs/runtime-auto-update.md)。
- 启动时先读索引并停在版本选择窗口（默认选中 `latest`，即使已是最新也不自动加载；`selectedVersion` 只记录上次选择）；用户确认后才下载/应用并加载 Core。
- 运行时根：Loader 目录可写则就地更新（`Core/` 等与 Loader 同目录），否则回退到 `{PluginConfigDir}/Runtime`；`RuntimeLayout.Resolve` 是唯一判定点。Core 的落点固定为 `{运行时根}/Core`：全新安装不再把 `Core/*` 平铺到 Loader 旁边，旧平铺受管文件在更新成功后由安装器迁入 `Core/`，读取侧（`CoreBridge` / `RuntimePathLayout`）仍回退根目录与旧 `AEAssist4/`。不得更新 `Timelines/`。
- 只替换/删除「所选版本清单内文件」与「`runtime-state.json` 记录的 `managedFiles`」；含 `.acr-source.json` 的 ACR 包整包跳过（不下载、不删除）。
- 每次替换/删除前把 `pendingApply` 写入 `runtime-state.json`（备份目录 `{ConfigDir}/RuntimeBackup/<releaseId>`，含被删除旧版本文件的副本与切换前版本信息），成功加载 Core 后确认清理；失败或崩溃残留由 `Rollback` 恢复。
- 配置 `{ConfigDir}/loader.config.json`（`autoUpdate`、`indexUrl`、`selectedVersion`、`backupBeforeUpdate`、`keepBackupsDays`），Debug 强制跳过在线更新且不写共享配置、Release 默认开启；`AEASSIST4_INDEX_URL` 覆盖索引地址，`AEASSIST4_SKIP_UPDATE=1` 本次强制跳过，旧 `AEASSIST4_MANIFEST_URL`/`manifestUrl` 自动迁移。
- 中文文案放 `Updater/loader-loc.json`（嵌入资源），代码里只允许英文 `App.Loc` 键（`AEAS0001`）；所有网络/哈希在 `Task.Run` 内执行，`[SuppressMessage]` 显式豁免 `AEAS0010`，不得新增每帧同步 IO。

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
dotnet build src/AEAssist4.Loader -c Debug -p:Platform=x64
dotnet build tools/AEAssist4.ReleaseTool -c Debug -p:Platform=x64
powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host
```

Loader 单元测试在 `test/AEAssist4.CombatRoutine.Tests/Loader/`（路径规则/清单/计划/状态/安装器），发布工具在 `test/AEAssist4.CombatRoutine.Tests/ReleaseTool/`。

修改 `EntrySignature` 须在游戏内实测加载与卸载（模拟器走 `CoreEntry.Initialize(IServiceCollection, ...)` 重载，不经过本反射链）。
