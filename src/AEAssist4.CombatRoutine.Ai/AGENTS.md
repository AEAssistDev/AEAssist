# AEAssist4.CombatRoutine.Ai — 公共 AI 工程

独立类库（`net10.0`）：通用规划内核与职业事实的唯一源。不引用 Contracts、Core、Dalamud 或 ImGui；唯一的引用是 AEAS 分析器（编译期）。

## 目录

- `Planning/`：通用战斗规划内核——状态、约束、搜索、期限与风险预算。命名空间 `AEAssist4.CombatRoutine.Ai.Planning`。
- `Generated/`：`Facts.g.cs` 由 `AEAssist4.BardAI.Codegen` 从 `artifacts/codegen/facts.json` 生成，不手改。
- 直属 `BardJobFacts.cs`：诗人职业事实常量（GCD、歌、DoT、威力），命名空间 `AEAssist4.CombatRoutine.Ai`。
- 直属 `MachinistJobFacts.cs`：`MachinistJobFacts`，机工包和单体／群攻跑道共用的动作、资源、范围与计时常量。

## 消费与装载

- Core 以 `ProjectReference` 引用本工程，构建产物 `AEAssist4.CombatRoutine.Ai.dll` 随插件发布到 `Output/<Configuration>/AEAssist4/AEAssist4/`。
- `PackageAssemblyLoadContext` 在静态构造里登记 `typeof(PlannerState).Assembly` 为宿主共享程序集，ACR 包因此直接使用宿主这一份。
- `src/AEAssist.ACR.BardAI` 以 `ProjectReference ... Private="false"` 引用：包目录仍只放 `AEAssist.ACR.BardAI.dll`，不得把本工程 DLL 复制进包。
- `test/AEAssist4.Simulation`、`test/AEAssist4.CombatRoutine.Tests` 与训练/保真工具直接引用本工程；不得再用 `<Compile Include>` 链接源码。

## 约定

- 一个类一个文件；每个顶层类型至少一行中文注释。
- 内核不得依赖职业包或 Core；职业专属内容留在 `src/AEAssist.ACR.BardAI/Bard/`。
- 改动本工程会同时影响宿主、模拟世界与诗人包；跨层行为契约见 `docs/contracts/planner-v1.md`。

## 验证

```powershell
dotnet build src/AEAssist4.CombatRoutine.Ai
dotnet build AEAssist4.sln -c Debug -p:Platform=x64
dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 --filter "FullyQualifiedName~Planning"
```
