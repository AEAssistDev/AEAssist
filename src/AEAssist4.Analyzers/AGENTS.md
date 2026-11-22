# AEAssist4.Analyzers — 诊断 + 源生成（Roslyn）

`netstandard2.0`、`IsRoslynComponent=true`；以 `<ProjectReference ... OutputItemType="Analyzer" ReferenceOutputAssembly="false" />` 接入 Core、ImGuiEx、Contracts、Loader 与三个 ACR 包。不产出运行时程序集。9 条诊断全部是 `Error`，没有"先当 warning 放着"的中间态。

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

## 工程约定

- `NoWarn`：`AEAS0001`、`RS1033`、`RS2008`、`RS1036`；`PackageReference Microsoft.CodeAnalysis.CSharp` 4.8.0（`PrivateAssets="all"`）。
- 生成器内不用 `record`，用私有 `readonly struct` 承载数据。
- 诊断 Id 递增并登记；豁免用 `#pragma warning disable` 或 `[SuppressMessage]`，不改默认启用。
- 看产物：消费方 csproj 加 `<EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>`，看 `obj/.../generated/`。
- Simulator 的中文 mock 走 JSON 资源。

## 验证

```powershell
dotnet build src/AEAssist4.Analyzers
```

分析器目前没有自动化测试：改规则靠构建，以及拿手写的违规样例在消费方工程里看诊断有没有报。

## 直属类型

- 诊断：`FrameworkUpdateServiceAnalyzer`、`ModuleAttributeTargetAnalyzer`、`NoChineseInStringLiteralsAnalyzer`、`NoDalamudNamespaceSegmentAnalyzer`、`NoDirectClockAnalyzer`、`NoFrameworkUpdateSubscriptionAnalyzer`、`NoManualImGuiPairingAnalyzer`、`NoPluginServiceAttributeAnalyzer`、`WindowClassConventionAnalyzer`。
- 生成器：`DalamudHostServiceGenerator`、`ServiceRegistrationGenerator`、`ModuleStartupGenerator`。
