# AEAssist4.Analyzers — 诊断 + 源生成（Roslyn）

`netstandard2.0`、`IsRoslynComponent=true`；以 `<ProjectReference ... OutputItemType="Analyzer" ReferenceOutputAssembly="false" />` 接入 Core、ImGuiEx、Contracts、JobPack.Contracts、Loader 与全部 4 个生产 ACR 包。不产出运行时程序集。11 条诊断全部是 `Error`，没有"先当 warning 放着"的中间态；分析器不挂 `test/`（测试里的并发写法不误伤）。

## 诊断（一文件一个 `DiagnosticAnalyzer`）

| Id | 规则 |
|---|---|
| `AEAS0001` | 字符串字面量不得含中文；中文文案经 i18n 取 `Config/loc/*.json` |
| `AEAS0002` | Core 内禁用 `[PluginService]`；服务走 DI 构造注入或 MemApi |
| `AEAS0003` | 禁直接订阅 `IFramework.Update`；每帧逻辑实现 `IFrameworkUpdate`，唯一入口 `AEAssist4.App` |
| `AEAS0004` | `AEAssist4.*` 命名空间段不得为 `Dalamud`（否则 CS0234/CS0118） |
| `AEAS0005` | `Window` 类必须在 `AEAssist4.Framework.Windows`、`internal sealed`、标 `[Service]` |
| `AEAS0006` | `IFrameworkUpdate` 实现类必须标 `[Service]` |
| `AEAS0007` | `[Module]` 只能标 `IModule` / `IModuleStartup` 实现类 |
| `AEAS0008` | 禁直接取时间：帧内 `frame.Header.SampledAtMs`，帧外 `IClock`，白名单 `Clock` |
| `AEAS0009` | Core 内禁手写成对 ImGui 调用（Begin/End、Push/Pop、TreeNode）；走 `ImRaii` 或 `AEAssist4.ImGuiEx`，豁免面 `AEAssist4.ImGuiEx.*` |
| `AEAS0010` | 生产侧禁线程与阻塞等待：`Task.Run`/`StartNew`/`Parallel`/`ThreadPool`/`new Thread`/`Timer`/`Channel`/`CTS`、返回裸 `Task` 或 `void` 的 `async`；以及 `Task.Wait`、`Task<T>.Result`、`GetAwaiter().GetResult()`、`Thread.Sleep`、`Task.Delay(...).Wait()` |
| `AEAS0011` | 生产侧禁互斥原语：`lock`、`Monitor`、`System.Collections.Concurrent.*`、`[ThreadStatic]`、`AsyncLocal`/`ThreadLocal`。**不含** `Volatile`/`Interlocked`（宿主用它们整体发布不可变快照，是热重载换表手段） |

## 源生成器（3 个 `IIncrementalGenerator`）

| 类型 | 产出 |
|---|---|
| `DalamudHostServiceGenerator` | `IDalamudHost` 属性 → `AddGeneratedDalamudServices` |
| `ServiceRegistrationGenerator` | `[Service]` → `AddGeneratedServices`；`IFrameworkUpdate` 补 `TryAddEnumerable`；工厂复用容器里的单例 |
| `ModuleStartupGenerator` | `[Module]` → `AddGeneratedModules`；`IModule` 直接注册，`IModuleStartup` 调 `ConfigureServices` |

生成器只用元数据名匹配、不引用 Core。

- **前缀不能省**：`FullyQualifiedFormat` 带 `global::`，漏了恒 false。
- **嵌套类型必须支持**：两份 `TypeName.From` 同口径，显示 `Outer.Inner`，否则 CS0246。

## 中文判定（`AEAS0001`）

`IsChinese`（`NoChineseInStringLiteralsAnalyzer.cs:66-72`）判五个区间：U+4E00–9FFF、U+3400–4DBF、U+F900–FAFF、U+3000–303F、U+FF00–FFEF；最后一段含全角 ASCII 与半角片假名。

判定边界（**不是规则本意**）：全角 ASCII/半角片假名算中文（`Ａ`/`１`/`ｱ`）；`/// 中文` XML doc 不报（不是字面量）；字符字面量 `'中'` 不报。

## AEAS0010 / AEAS0011：单线程约束

宿主与生产级 ACR 只跑在框架线程（`App` 是唯一 `IFramework.Update` 订阅点）。两条规则把"不许引入线程"变成编译期约束，豁免只有一种写法：

```csharp
// 豁免理由写中文注释；Justification 只能用 ASCII（AEAS0001 禁中文字面量）
[SuppressMessage("AEAssist4", "AEAS0010", Justification = "Loopback HTTP server accepts on the thread pool by design.")]
public sealed class Whatever
```

- 类型级豁免给"这类东西本身就是后台 IO 接缝"的类型：`AtomicJsonStore`、`DebugRpcServer`、`OnlineDataCenter`、`OnlineJsonResource`、`EnemyAoeRecorder`、`MemApiEnemyActionEffects`、`FrameworkDispatcher`、`JobPackCatalog`、`PackageAssemblyLoadContext`（以及 `JobPackRegistry` 的 AEAS0011）。
- 方法级豁免给"等一次"的生命周期接缝：`ContextFreeAwaiter.GetResult`、`RotationUiStore.ApplyRecoveredValues`；单处等待用 `#pragma warning disable AEAS0010` 夹住（`RotationManager` 的卸载路径）。
- 不按命名空间放行——那等于把白名单藏进分析器代码。
- 离线工程（`acr/tools`、`acr/test`）不受这两条规则约束，反而应尽量用满核；确定性靠"按索引回写、主线程合并"。
- 门禁的构建步骤带 `-t:Rebuild`：增量构建不会重跑分析器，只改代码时违规会被跳过。本地验规则要不要红，也别信没改工程的增量构建。

## 工程约定

- `NoWarn`：`AEAS0001`、`RS1033`、`RS2008`、`RS1036`；`PackageReference Microsoft.CodeAnalysis.CSharp` 4.8.0（`PrivateAssets="all"`）。
- 生成器内不用 `record`，用私有 `readonly struct` 承载数据。
- 诊断 Id 递增并登记；豁免用 `#pragma warning disable` 或 `[SuppressMessage]`，不改默认启用。
- 看产物：消费方 csproj 加 `<EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>`，看 `obj/.../generated/`。
- Simulator 的中文 mock 走 JSON 资源。

## 验证

```powershell
dotnet build src/AEAssist4.Analyzers
dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 --filter "FullyQualifiedName~AnalyzerTests"
```

11 条诊断均配有自动化单元测试，位于 `test/AEAssist4.CombatRoutine.Tests/Analyzers/`（`AnalyzerTestHarness`、`HostRulesAnalyzerTests`、`ConcurrencyAndSharedStateAnalyzerTests`），覆盖正反用例与豁免语义。

## 直属类型

- 诊断：`FrameworkUpdateServiceAnalyzer`、`ModuleAttributeTargetAnalyzer`、`NoChineseInStringLiteralsAnalyzer`、`NoConcurrencyInProductionAnalyzer`（AEAS0010）、`NoDalamudNamespaceSegmentAnalyzer`、`NoDirectClockAnalyzer`、`NoFrameworkUpdateSubscriptionAnalyzer`、`NoManualImGuiPairingAnalyzer`、`NoPluginServiceAttributeAnalyzer`、`NoSharedMutableStateAnalyzer`（AEAS0011）、`WindowClassConventionAnalyzer`。
- 生成器：`DalamudHostServiceGenerator`、`ServiceRegistrationGenerator`、`ModuleStartupGenerator`。
