# AEAssist4.Timeline.Scripting — 受控时间轴 C# 脚本编译与沙箱

独立编译与隔离加载库（`net10.0`，命名空间 `AEAssist4.Timeline.Scripting`）：在加载期用 Roslyn 动态编译时间轴 `scripts[]` 中的 `.cs` 文件、执行编译期安全扫描并按内容 SHA-256 缓存产物，随后以流式读取装入可回收 `AssemblyLoadContext`。本目录无直属子目录。

引用 `Microsoft.CodeAnalysis.CSharp`（5.6.0）、`AEAssist4.CombatRoutine.Contracts`、`AEAssist4.Jobs` 与编译期分析器 `AEAssist4.Analyzers`；不引用 `AEAssist4` Core、Dalamud 或 Lumina。

## 本目录顶层类型

- `CompiledTimelineScript.cs` — `CompiledTimelineScript`（`IDisposable`）：持有可回收 `TimelineScriptLoadContext`、`ITimelineScript[]`、`TimelineScriptMetadata`、`Warnings`、`CacheDllPath` 与 `FromCache`；`CreateLoadContextWeakReference()` 供卸载回归验证，`Dispose()` 清空实例引用并调用 `Unload()`。
- `TimelineScriptCompiler.cs` — `TimelineScriptCompiler`：`ComputeSourceHash` 与 `CompileOrLoadFromCache`（支持 `CancellationToken`）；按 `SHA256(SecurityRuleVersion + Contracts/Jobs/Scripting/Roslyn MVID + 源码)` 在 `Timelines/.cache/{hash}.dll/.pdb` 原子落盘并流式装载，冷编译与缓存命中均按 `StringComparer.Ordinal` 稳定排序类名，不锁定磁盘 DLL。
- `TimelineScriptDiagnostic.cs` — `TimelineScriptDiagnosticSeverity`（`Info` / `Warning` / `Error`）、`TimelineScriptDiagnostic`、`TimelineScriptSource`、`TimelineScriptCompileResult`。
- `TimelineScriptExecutionGuardRewriter.cs` — `TimelineScriptExecutionGuardRewriter`：编译期语法改写注入方法调用深度/循环回边执行燃料预算守卫与数组/`stackalloc`/集合预分配上限，超预算抛 `TimeoutException`/`InvalidOperationException`。
- `TimelineScriptLoadContext.cs` — `TimelineScriptLoadContext`（`isCollectible: true`）：共享宿主已加载的 `AEAssist4.CombatRoutine.Contracts` 与 `AEAssist4.Jobs`，确保跨 ALC 的 `ITimelineScript` 类型身份一致。
- `TimelineScriptMetadataReferences.cs` — `TimelineScriptMetadataReferences`（`Resolve`）：仅放行白名单 BCL（`TRUSTED_PLATFORM_ASSEMBLIES`）与两份契约程序集；兼容 Loader `LoadFromStream` 导致 `Assembly.Location` 为空时从核心目录字节镜像读取。
- `TimelineScriptSecurityAnalyzer.cs` — `TimelineScriptSecurityAnalyzer`（`SecurityRuleVersion = "sec-v4"`，`Analyze`）：Roslyn 语法/语义扫描禁用 `unsafe`、`fixed`、指针、`DllImport`/`LibraryImport`/`UnmanagedCallersOnly`、`System.IO`/`Net`/`Reflection`/`Threading`/`Runtime.InteropServices`/`Runtime.Loader`、`Process`/`Environment`/`AppDomain`/`GC`/`Activator`/`Delegate`/`MulticastDelegate`/运行时句柄/`TimelineRepositoryLayout` 及 `System.Type`/`TypeInfo` 反射成员（`SEC001`–`SEC006`），强制所有 `ITimelineScript` 实现类型（含 `record`）均为带公共无参构造的 `public sealed class` 且至少存在一个（`SEC007`–`SEC008`）。

## 本地约定

1. 编译或安全扫描任一步产出错项即拒绝加载，不生成缓存；缓存写入失败不影响本次内存编译产物运行。
2. 禁止在脚本编译上下文暴露宿主 Core、Dalamud、Lumina、IO、网络或线程程序集；运行时异常处理与超时熔断归宿主 `TimelineScriptHost`。
3. 释放旧脚本时必须调用 `CompiledTimelineScript.Dispose()` 清空引用并卸载 ALC，防止卸载泄漏。

## 验证

```powershell
dotnet build src/AEAssist4.Timeline.Scripting -c Debug -p:Platform=x64
dotnet build test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64
dotnet test/AEAssist4.CombatRoutine.Tests/bin/x64/Debug/AEAssist4.CombatRoutine.Tests.dll -automated -noColor -class AEAssist4.CombatRoutine.Tests.TimelineScriptingTests
```
