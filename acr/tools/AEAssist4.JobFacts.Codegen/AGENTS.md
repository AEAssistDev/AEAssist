# AEAssist4.JobFacts.Codegen — 构建期生成

把 `facts.json` 生成为诗人职业包的 `Generated/Facts.g.cs` 并核对哈希的构建期工具。**只认 JSON schema，不引用业务程序集**；schema 变了它该编译失败。`net10.0`、`Platforms=x64`、无 ProjectReference（JSON 走 BCL 的 `System.Text.Json`）、输出 `Output/Tools/JobFacts.Codegen/`。

事实是 ACR 的内容，所以导出（Trainer 的 `facts-export`）与生成本工具都在这半边，宿主树里没有第二份。写入目标是 `acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs`；默认路径按 `AEAssist.ACR.sln` 定位 ACR 根（独立成仓后同一个默认值仍然成立），产物树 `artifacts/` 在单仓形态下回落到宿主仓根。

## 目录

- 直属 `Program.cs`：入口 `--generate` / `--verify` / `--help`。
- 直属 `FactsCodegen.cs`：`Facts.g.cs` 模板、JSON DTO 与逐字节校验。

## 直属类型

`Program`、`FactsCodegen`；JSON DTO：`FactsFile`、`FactsAction`、`FactsStatus`、`FactsCondition`、`FactsAppliedStatus`、`FactsGaugeEffect`、`FactsGauge`、`FactsRepertoireMax`。

## 引用边界

只 BCL（`System.Text.Json` 是运行时的一部分）。**不得**加 ProjectReference 到 `AEAssist4` / `AEAssist4.Simulation` / `AEAssist.ACR.BardAI` / `AEAssist4.CombatRoutine.DataPipeline`；生成器读到的是 JSON，不是类型。它只读 ACR 自己的 `facts.json`，不读任何源码。

## 命令与退出码

```powershell
dotnet Output/Tools/JobFacts.Codegen/AEAssist4.JobFacts.Codegen.dll --generate --in=artifacts/codegen/facts.json --out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs
dotnet Output/Tools/JobFacts.Codegen/AEAssist4.JobFacts.Codegen.dll --verify --in=artifacts/codegen/facts.json --out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs
```

- 默认输入 `artifacts/codegen/facts.json`、默认输出 `src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs`；两者都按 `AEAssist.ACR.sln` 的目录解析（`FactsCodegen.Root()` / `ArtifactsRoot`），从任何工作目录跑都落到同一处。
- 输入不存在 → `nothing to verify`，0；生成物缺失/手改 → 1；未知/重复开关 → 2。

## 输入

唯一输入是 `artifacts/codegen/facts.json`，由 Trainer 的 `facts-export` 写出（也在本半边）。

CI 里 `Codegen verify` 的位置与命令只以 `acr/docs/combat-routine-release-baseline.md` 的「CI」一节为准。它读的是 `Facts export` 写出的 `facts.json`，所以必然排在那一步之后。

## 验证

```powershell
dotnet build acr/tools/AEAssist4.JobFacts.Codegen
dotnet Output/Tools/JobFacts.Codegen/AEAssist4.JobFacts.Codegen.dll --verify --in=artifacts/codegen/facts.json --out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs
dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Debug -p:Platform=x64 --filter "FullyQualifiedName~CodegenVerifyTests"
```

## 不做什么

- 不换表：`BardActionTable.BardDefaults`（`acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs:95`）仍是手写源，生成物只是同一份数据的机读投影。
- 不读世界、不读 `artifacts/` 里的大序列 / 事件：输入只有 JSON。
