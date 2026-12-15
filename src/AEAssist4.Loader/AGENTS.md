# AEAssist4.Loader — Dalamud 插件壳

Dalamud 插件入口，对 `AEAssist4` 零编译期依赖，以纯反射将 Core 装入可回收 `AssemblyLoadContext`。唯一契约是 `"AEAssist4.CoreEntry"`（`CoreBridge.CoreEntryTypeName`）与 `Initialize` 服务签名（`CoreBridge.EntrySignature`）。

## 本目录文件与顶层类型

子目录 `Updater/`：自动更新与分包管理（索引/清单/计划/安装/自举/状态/窗口/HTTP）。

- `Plugin.cs` — `Plugin`：`IDalamudPlugin` 入口，构造注入 20 项 Dalamud 服务；订阅 `UiBuilder.Draw` 显示更新窗口并 `RuntimeUpdateService.Start()`，完成后在框架线程以 `UpdateOutcome.RuntimeRoot` 调 `CoreBridge.Load`（失败重置加载闩锁以允许重试，已释放则拒绝回滚重载）；`Dispose` 退订并 `Unload()`。
- `CoreBridge.cs` — `CoreBridge`：`EntrySignature` 与构造参数、`_services` 逐位同序；管理可回收 ALC、程序集解析与反射调用；`Load(runtimeRoot)` 传入运行目录时不再自行探测。
- `Updater/RuntimeUpdateService.cs` — 状态机：配置 → 清理自举残余 → 回滚残留 → 读索引与目标版本清单巡检 → 自动执行 Loader 单向自举升级（仅对照 `latest`）→ 进入 `Ready` 管理面板（Core 与各可选包独立安装/更新/卸载，或一键更新已装组件）→ 加载 Core → 确认/回滚；失败保留窗口。所有操作由 `_workflowGate` 串行化并经 `_activeOperationId` 淘汰过期进度。
- `Updater/LoaderSelfUpdater.cs` — Loader 自举更新器：读取 `AssemblyMetadata("LoaderReleaseVersion")` 只升不降；支持 Windows 内存映射 DLL 占用的同目录改名旁路（`*.loader-old-*`）与启动自动清理。
- `Updater/UpdateInstaller.cs` — 下载临时文件（`SyncProgress` + 首错联动取消）、SIZE/SHA-256 校验、`File.Move` 替换、备份（含被删旧文件与首次迁入 `Core/` 的平铺旧副本）、分作用域事务槽（Core 写 `pendingApply` 待加载确认；可选包写 `pendingModuleApply` 应用后即刻确认）、回滚与清理。
- `Updater/UpdatePlanner.cs` — 按大小/SHA-256 与 `state.ManagedFiles` 计算 `ToDownload` / `StaleManagedFiles`；提供全量（`Create`）、仅 Core（`CreateCorePlan`）、单可选包安装/更新（`CreateOptionalModulePlan`）、单可选包卸载（`CreateOptionalModuleUninstallPlan`）与本地巡检（`Inspect`）。
- `Updater/UpdateManifest.cs` / `UpdatePathRules.cs` — 清单模型（含 `optionalModules` 与 `loader` 自举包）、JSON 解析（`module` 缺省按路径推断、`releaseId` 校验防备份逃逸）、有界异步读取与路径安全规则。
- `Updater/RuntimeLayout.cs` — `RuntimeLayout.Resolve`：探测 Loader 目录写权限，可写则就地更新，否则回退 `{PluginConfigDir}/Runtime`；`Core/`、`Resources/`、`TimelineSkills/`、`Timelines/`、`ACR/` 固定为运行时根下同名子目录。
- `Updater/UpdateState.cs` / `LoaderConfig.cs` / `UpdateLog.cs` / `HttpContentClient.cs` / `UpdateClock.cs` — 持久状态（含各可选包版本号 `moduleVersions` 与 `pendingModuleApply`）、配置、文件日志、带读取不活跃超时与分块进度的 HTTPS 客户端及（`AEAS0008` 豁免的）时钟。
- `Updater/UpdateWindow.cs` / `Updater/LoaderTheme.cs` / `LoaderLocalization.cs` / `loader-loc.json` — 浮岛风格更新管理窗口（独立 `LoaderTheme`，纯 `ImGui` + `ImRaii`，不依赖 Core / `AEAssist4.ImGuiEx`）与 JSON 文案；中文禁写 C# 字面量（`AEAS0001`）。
- `AEAssist4.Loader.json` / `AEAssist4.Loader.csproj` / `DalamudPackager.targets` — 清单源（`Name` 决定 `InternalName`）、`Dalamud.CN.NET.Sdk` 工程（输出 `Output/$(Configuration)/AEAssist4/`，写入 `LoaderReleaseVersion`，接入 `AEAssist4.Analyzers`）与不产 zip 的清单生成目标。

## 反射加载与 ALC

- Core 以 `LoadFromStream` 从内存字节装入可回收 `AssemblyLoadContext("AEAssist4Core", true)`（`CoreBridge.Load`、`CoreBridge.LoadAssemblyFromFile`），不锁盘、不进 `Default` 上下文。
- Core 路径按 `{loaderDir}/Core/AEAssist4.dll` → `{loaderDir}/AEAssist4/AEAssist4.dll` → `{pluginConfigDir}/Runtime/Core/AEAssist4.dll` 探测，将 `runtimeRoot` 优先经 `EntrySignatureWithReleaseVersion`（20 项服务 + `runtimeRoot` + `releaseVersion`）传给 `CoreEntry.Initialize`，旧版依次回退 `EntrySignatureWithRuntimeRoot` 与 19 项 `LegacyEntrySignature`。
- 自动更新在 Core 加载前完成：`Start()` 读 `versions.json` 与所选版本 `manifest.json` 巡检本地状态并停在管理窗口；可先单独安装/更新/卸载可选包或仅更新 Core，确认启动后在框架线程调 `CoreBridge.Load(runtimeRoot, releaseVersion)`。失败保留窗口，不自动加载旧 Core。
- `CoreBridge.OnResolving` 仅对宿主共享前缀（`Dalamud`、`Lumina`、`FFXIVClientStructs`、`InteropGenerator.Runtime`、`Serilog`、`TerraFX.Interop.Windows`）在 `AppDomain.CurrentDomain.GetAssemblies()` 中复用非动态且非可回收（`!IsCollectible`）实例，未命中则回落到 `Core` 目录探测。
- Core 自有依赖（`Contracts` / `ImGuiEx` / `ME.DI` 等）优先从已解析 `Core` 目录（含文化子目录）与 `runtimeRoot` 流式加载，避免热重载跨代次绑定旧契约。

## 宿主服务顺序

- 服务列表为 `IDalamudHost` 除 `IUiBuilder` 外的 20 项属性，自 `IDalamudPluginInterface` 起至 `IDtrBar` 止（`CoreBridge.EntrySignature`）；新增须追加末尾并同步 `Plugin`、`CoreBridge`、`IDalamudHost`、`DalamudServiceHost`、`CoreEntry`。
- `AEAssist4.sln` 先建 Core 再建 Loader。

## 运行时自动更新

- 版本索引默认来自 COS `.../AEAssist4/Release/versions.json`，版本目录全量存放；契约见 [auto-update-manifest-v1.md](../../docs/contracts/auto-update-manifest-v1.md)，流程见 [runtime-auto-update.md](../../docs/runtime-auto-update.md)。
- 启动先读索引与清单并停在管理窗口（默认选中 `latest`，已是最新也不自动加载；`selectedVersion` 记录上次选择）；Core 与各可选包独立更新，确认启动后才加载 Core。
- 运行时根唯一判定点为 `RuntimeLayout.Resolve`（可写就地更新，否则 `{PluginConfigDir}/Runtime`）。Core 固定落 `{运行时根}/Core`：旧平铺受管文件在备份进 `pendingApply` 后迁入 `Core/`，读取侧仍兼容根目录与旧 `AEAssist4/`。官方时间轴只管理 `Timelines/_baseline/`。
- 只替换/删除当前操作作用域（Core 或指定可选包）内且受 `runtime-state.json` 管理的文件；含 `.acr-source.json` 的外部 ACR 包整包跳过。
- Core 替换/删除前写 `pendingApply`（备份落 `{ConfigDir}/RuntimeBackup/<releaseId>`，严格校验防越界），Core 加载成功后清理；可选包独立操作使用 `pendingModuleApply`，应用成功即刻清理。失败或崩溃残留由 `Rollback` / `RollbackModule` 恢复。
- 配置 `{ConfigDir}/loader.config.json`（`autoUpdate`、`indexUrl`、`selectedVersion`、`backupBeforeUpdate`、`keepBackupsDays`），Debug 强制跳过在线更新且不写共享配置；支持 `AEASSIST4_INDEX_URL`、`AEASSIST4_SKIP_UPDATE=1`，兼容迁移 `AEASSIST4_MANIFEST_URL`/`manifestUrl`。
- 网络/哈希在后台任务执行并以 `[SuppressMessage]` 豁免 `AEAS0010`/`AEAS0011`，禁新增每帧同步 IO。

## 失败路径与约定

- 加载失败不外抛，五条路径记 `_log.Error` 并由 `CoreBridge.Load` 的 `finally` 释放半成品 ALC（DLL 缺失、`CoreEntry` 缺失、签名不匹配、返回非 `IDisposable`、异常捕获）；成功判据为日志 `AEAssist4 loaded successfully`。
- 流式加载下 `Assembly.Location` 为空，Core 路径与日志一律走注入目录；私有 NuGet 依赖须 `<CopyLocalLockFileAssemblies>true` 落盘。
- 约定：零业务逻辑与 Core 编译引用；`InternalName` 不可改；禁 `[PluginService]`（`AEAS0002`）；csproj 不触发 Core 构建。

## 验证

```powershell
dotnet build src/AEAssist4.Loader -c Debug -p:Platform=x64
dotnet build tools/AEAssist4.ReleaseTool -c Debug -p:Platform=x64
powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host
```

单测位于 `test/AEAssist4.CombatRoutine.Tests/Loader/` 与 `ReleaseTool/`；改 `EntrySignature` 须进游戏实测加载与卸载。
