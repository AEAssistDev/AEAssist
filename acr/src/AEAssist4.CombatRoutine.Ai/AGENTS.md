# AEAssist4.CombatRoutine.Ai — 通用规划内核

独立类库（`net10.0`）：战斗规划内核的唯一源。**归属 ACR 半边**（最终住在 `acr/src/`），随包发布；不引用 Contracts、Core、Dalamud 或 ImGui；唯一的引用是 AEAS 分析器（编译期）。职业事实已独立到两个职业包（`AEAssist4.JobPack.Bard` / `AEAssist4.JobPack.Machinist`），本工程不再含任何职业常量。

## 目录

- `Planning/`：通用战斗规划内核——状态、约束、搜索、期限与风险预算。命名空间 `AEAssist4.CombatRoutine.Ai.Planning`。

## 消费与装载

- 宿主**不引用**本工程：Core 与 Simulation 只吃 `AEAssist4.CombatRoutine.Contracts` 与 `AEAssist4.JobPack.Contracts`；职业内容在 ACR 侧的职业包里。
- `src/AEAssist.ACR.BardAI` 以 `ProjectReference ... Private="false"` 引用：包目录只放 `BardAI.dll`（入口）与 `AEAssist4.CombatRoutine.Ai.dll`（本工程），不得把宿主 DLL 复制进包。程序集名不用短名 `Ai`——包入口是 `<文件夹>.dll`，短名会和名为 `Ai` 的包目录在大小写不敏感的文件系统上撞成同一个文件。
- `PackageAssemblyLoadContext` 不再登记本程序集为宿主共享；`SharedAssemblyPrefixes` 的 `AEAssist4` 前缀会在宿主已加载同名 dll 时复用，否则从包目录侧解析。
- ACR 侧测试、Fidelity、Trainer 直接引用本工程；不得再用 `<Compile Include>` 链接源码。

## 约定

- 一个类一个文件；每个顶层类型至少一行中文注释。
- 内核不得依赖职业包或 Core；职业专属内容留在 `src/AEAssist.ACR.BardAI/Bard/`。
- 改动本工程只影响 ACR 半边；跨层行为契约见 `docs/contracts/planner-v1.md`。
- `Planning/PlanDeadlineSearch.cs` 是预算型搜索的参考实现：**生产链路不调用**，只由 AcrTests 的开局期望/账本用例驱动。改它只影响那些测试基线，不影响线上决策；要接进内核得先论证预算语义与确定性。

## 验证

```powershell
dotnet build acr/src/AEAssist4.CombatRoutine.Ai
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Debug -p:Platform=x64 --filter "FullyQualifiedName~Planning"
```
