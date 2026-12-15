# AEAssist4.Analyzers — 诊断与增量源生成（Roslyn）

`netstandard2.0`、`IsRoslynComponent=true`，不产出运行时程序集。以 `<ProjectReference ... OutputItemType="Analyzer" ReferenceOutputAssembly="false" />` 接入宿主全部生产工程（Core、ImGuiEx、Contracts、Jobs、Timeline.Scripting、Loader）以及 `acr/src/` 下全部生产 ACR 包与 `AEAssist4.ACR.Common`。不接入 `test/` 与离线工具工程。11 条诊断默认均为 `Error`。

## 本目录顶层类型

无直属源码子目录。

- 诊断分析器（11 个）：`NoChineseInStringLiteralsAnalyzer`（`AEAS0001`）、`NoPluginServiceAttributeAnalyzer`（`AEAS0002`）、`NoFrameworkUpdateSubscriptionAnalyzer`（`AEAS0003`）、`NoDalamudNamespaceSegmentAnalyzer`（`AEAS0004`）、`WindowClassConventionAnalyzer`（`AEAS0005`）、`FrameworkUpdateServiceAnalyzer`（`AEAS0006`）、`ModuleAttributeTargetAnalyzer`（`AEAS0007`）、`NoDirectClockAnalyzer`（`AEAS0008`）、`NoManualImGuiPairingAnalyzer`（`AEAS0009`）、`NoConcurrencyInProductionAnalyzer`（`AEAS0010`）、`NoSharedMutableStateAnalyzer`（`AEAS0011`）。
- 增量源生成器（3 个 `IIncrementalGenerator`）：`DalamudHostServiceGenerator`、`ServiceRegistrationGenerator`、`ModuleStartupGenerator`。
- 内部支撑：`EquatableArray`、`TypeName`、`IsExternalInit`。

## 诊断规则

| Id | 规则 |
|---|---|
| `AEAS0001` | 字符串字面量禁含中文；中文文案经 i18n 取 `Config/loc/*.json` |
| `AEAS0002` | 禁 `[PluginService]`；服务走 DI 构造注入或 MemApi |
| `AEAS0003` | 禁直接订阅 `IFramework.Update`；每帧逻辑实现 `IFrameworkUpdate`，唯一订阅点 `AEAssist4.App` |
| `AEAS0004` | `AEAssist4.*` 命名空间段不得含 `Dalamud` |
| `AEAS0005` | `Window` 子类（含 `record class`）须落在 `AEAssist4.Framework.Windows`、`internal sealed`、标 `[Service]` |
| `AEAS0006` | `IFrameworkUpdate` 实现类（含 `record class`）须标 `[Service]` |
| `AEAS0007` | `[Module]` 仅可标注 `IModule` / `IModuleStartup` 实现类（含 `record class`） |
| `AEAS0008` | 禁直接取墙钟/单调时钟（含 `DateTime.Today`、`Stopwatch.GetElapsedTime` 与条件成员访问）；帧内用 `frame.Header.SampledAtMs`，帧外用 `IClock`，白名单仅 `Clock` |
| `AEAS0009` | 禁手写成对 `ImGui`/`ImGuiP`/`ImDrawListPtr`/`ImPlot` 调用（Begin/End、Push/Pop、TreeNode、Columns、ClipRect 等）；走 `ImRaii` 或 `AEAssist4.ImGuiEx`（豁免面 `AEAssist4.ImGuiEx.*`） |
| `AEAS0010` | 生产侧禁线程与阻塞等待：`Task.Run`/`new Task`/`Start`/`RunSynchronously`/`StartNew`/`AsParallel`/`Parallel`/`ThreadPool`/`new Thread`/`Timer`/`Channel`/`CTS`、返回裸 `Task` 或 `void` 的 `async`、`Task.Wait`/`Task<T>.Result`/`ValueTask<T>.Result`/`GetAwaiter().GetResult()`/`Thread.Sleep`（含条件访问与方法组委托转换） |
| `AEAS0011` | 生产侧禁互斥原语与跨会话可变静态状态：`lock`、`Monitor`、`Lock`、`SpinLock`、`System.Collections.Concurrent.*`（含数组/泛型参数/方法参数）、`[ThreadStatic]`、`AsyncLocal`/`ThreadLocal`、可变 `static` 字段及运行期改写的静态 `Dictionary`/`HashSet`/`List`/`Queue`/`Stack`（允许 `Volatile`/`Interlocked` 快照发布与只读私有静态查找表） |

## 源生成器

- `DalamudHostServiceGenerator`：经 `SyntaxProvider` 匹配 `IDalamudHost` 接口声明 → `AddGeneratedDalamudServices`。
- `ServiceRegistrationGenerator`：`[Service]`（`class` / `record class`）→ `AddGeneratedServices`；实现 `IFrameworkUpdate` 时追加 `TryAddEnumerable` 并复用单例。
- `ModuleStartupGenerator`：`[Module]`（`class` / `record class`）→ `AddGeneratedModules`；`IModule` 注册单例，`IModuleStartup` 调用 `ConfigureServices`。
- 生成器只按元数据名匹配、不引用 Core：所有类型统一输出 `global::` 完全限定名（保留嵌套类型与泛型类型参数），消除跨命名空间 `using` 歧义。

## 中文判定边界（`AEAS0001`）

`NoChineseInStringLiteralsAnalyzer.IsChinese` 匹配五个区间：U+4E00–9FFF、U+3400–4DBF、U+F900–FAFF、U+3000–303F、U+FF00–FFEF（末段包含全角 ASCII 与半角片假名）。XML 注释与字符字面量 `'中'` 不触发。

## 单线程约束与豁免（`AEAS0010` / `AEAS0011`）

宿主与生产 ACR 运行于框架线程。后台 IO 与生命周期接缝仅允许通过 `[SuppressMessage("AEAssist4", "AEAS0010|AEAS0011", Justification = "...")]`（`Justification` 仅用 ASCII）或局部 `#pragma warning disable` 豁免，不按命名空间放行：

- 类型级豁免：`AtomicJsonStore`（0010/0011）、`DebugRpcServer`（0010）、`OnlineDataCenter`（0010）、`OnlineJsonResource`（0010/0008）、`GitHubContributorsService`（0010/0008）、`EnemyAoeRecorder`（0010）、`MemApiEnemyActionEffects`（0010）、`AcrRepositoryService`（0010/0011/0008）、`TimelineRepositoryService`（0010/0011/0008）、`FrameworkDispatcher`（0011）、`CollectiblePluginLoadContextBase`（0011）、`JobCatalog`（0011）、`TimelineScriptHost`（0008）、`RuntimeUpdateService`（0010/0011）、`HttpContentClient`（0010）、`LoaderSelfUpdater`（0010/0011）、`UpdateInstaller`（0010/0011）。
- 方法/语句级豁免：`ContextFreeTask`（`ContextFreeAwaiter.GetResult` / `ContextFreeAwaiter<T>.GetResult`）、`RotationUiService.Session`（`RotationUiService.cs` 的 `_loadCts`/`Close`/`DisposeAsync` 与 `RotationUiStore.cs` 的 `ApplyRecoveredValues`，0010）、`RotationManager.TryCreateCandidate` 卸载回调（`#pragma warning disable AEAS0010`）、`TimelineSessionCoordinator.AsyncScriptCompileCoordinator`（0010）、`TimelineRepositoryInstaller.PruneStaleFolders`（0008）、`UpdateClock`（0008）、`UpdateManifest.ReadAllBytesBoundedAsync`（0010）、`LoaderTheme`（`UpdateWindowScope`/`LoaderDisabledScope`，0009）、`SimulatedGaugeField`（`#pragma warning disable AEAS0001`）。
- 验证规则命中须使用 `-t:Rebuild`（增量构建会跳过未变更工程的分析器）。

## 工程约定与验证

- `NoWarn`：`AEAS0001`、`RS1033`、`RS2008`、`RS1036`；引用 `Microsoft.CodeAnalysis.CSharp` 4.8.0（`PrivateAssets="all"`）。
- 消费方排查生成产物可临时设 `<EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>`。
- 自动化单元测试位于 `test/AEAssist4.CombatRoutine.Tests/Analyzers/`（`AnalyzerTestHarness`、`HostRulesAnalyzerTests`、`ConcurrencyAndSharedStateAnalyzerTests`、`IncrementalGeneratorsTests`）。

```powershell
dotnet build src/AEAssist4.Analyzers -c Debug -p:Platform=x64
dotnet build test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64
dotnet test/AEAssist4.CombatRoutine.Tests/bin/x64/Debug/AEAssist4.CombatRoutine.Tests.dll -automated -noColor -class "*Analyzer*" -class "*IncrementalGeneratorsTests"
```
