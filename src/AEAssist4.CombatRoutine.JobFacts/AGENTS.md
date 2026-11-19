# AEAssist4.CombatRoutine.JobFacts — 职业事实（宿主侧）

独立类库（`net10.0`）：诗人 / 机工职业事实常量与 codegen 产物的**唯一源**，随 Core 发布并由宿主 ALC 与 ACR 包共享（同名 dll 复用同一份类型身份）。不引用 Contracts、Core、Dalamud 或 ImGui；唯一的引用是 AEAS 分析器（编译期）。

## 目录

- 直属 `BardJobFacts.cs`：诗人职业事实常量（GCD、歌、DoT、威力）。命名空间 `AEAssist4.CombatRoutine.JobFacts`。
- 直属 `MachinistJobFacts.cs`：机工动作、资源、范围与计时常量。
- `Generated/Facts.g.cs`：由 `AEAssist4.JobFacts.Codegen` 从 `artifacts/codegen/facts.json` 生成，不手改。

## 消费与装载

- `src/AEAssist4` 与 `test/AEAssist4.Simulation` 以 `ProjectReference` 引用（世界模型、量谱映射与诊断读同一份事实）。
- ACR 包（`AEAssist.ACR.BardAI` / `.MachinistAI`）以 `Private="false"` 引用宿主这一份，包目录不放本工程 DLL。
- `PackageAssemblyLoadContext` 的 `AEAssist4` 前缀分支保证宿主已加载时跨 ALC 复用。
- 本工程只搬常量与生成物，不搬规划内核；内核在 `AEAssist4.CombatRoutine.Ai`（ACR 半边）。

## 约定

- 一个类一个文件；每个顶层类型至少一行中文注释。
- 事实表变动必须与消费者（`SimulatedActionSpecs`、`BardActionTable`、动作目录）同批改。
- 新增职业事实先确认宿主真的有消费者，否则不加。

## 验证

```powershell
dotnet build src/AEAssist4.CombatRoutine.JobFacts
dotnet build AEAssist4.sln -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Debug -p:Platform=x64 --filter "FullyQualifiedName~AiSharedBoundary"
```
