# AEAssist4.BardAI.Codegen — 构建期生成（B0.5 桩，B5 落地）

把 `facts.json` / `prices.json` / `thresholds-*.json` 生成 `*.g.cs` 并核对哈希的构建期工具。**只认 JSON schema，不引用业务程序集**（`docs/ai-acr/target-architecture.md` 的「两条边界」之二）；schema 变了它该编译失败。`net10.0`、`Platforms=x64`、无 ProjectReference（JSON 走 BCL 的 `System.Text.Json`）、输出 `Output/Tools/BardAI.Codegen/`。

## 目录

- 直属 `Program.cs`：入口 `--generate` / `--verify` / `--help`。
- 直属 `FactsCodegen.cs`：`Facts.g.cs` 模板、JSON DTO 与逐字节校验。

## 直属类型

`Program`、`FactsCodegen`；JSON DTO：`FactsFile`、`FactsAction`、`FactsStatus`、`FactsCondition`、`FactsAppliedStatus`、`FactsGaugeEffect`、`FactsGauge`、`FactsRepertoireMax`。

## 引用边界

只 BCL（`System.Text.Json` 是运行时的一部分）。**不得**加 ProjectReference 到 `AEAssist4` / `AEAssist4.Simulation` / `AEAssist.ACR.BardAI` / `AEAssist4.BardAI.Data`；生成器读到的是 JSON，不是类型。

## 命令与退出码

```powershell
dotnet Output/Tools/BardAI.Codegen/AEAssist4.BardAI.Codegen.dll --generate --in=artifacts/codegen/facts.json --out=src/AEAssist.ACR.Shared/Generated/Facts.g.cs
dotnet Output/Tools/BardAI.Codegen/AEAssist4.BardAI.Codegen.dll --verify --in=artifacts/codegen/facts.json --out=src/AEAssist.ACR.Shared/Generated/Facts.g.cs
```

- 默认输入 `artifacts/codegen/facts.json`、默认输出 `src/AEAssist.ACR.Shared/Generated/Facts.g.cs`。
- 输入不存在 → `nothing to verify`，0；生成物缺失/手改 → 1；未知/重复开关 → 2。

## B5 的输入根

真实输入分两处，B5 的生成器要同时覆盖：

| 输入 | 路径 |
|---|---|
| thresholds | `config/thresholds-*.json` |
| facts | `artifacts/codegen/facts.json` |
| prices | `artifacts/codegen/prices.json`（**D3 已中止、代码已删（R4.3）**，此路径不再是目标输入） |

CI 里 `Codegen verify` 的位置与命令只以 `docs/combat-routine-release-baseline.md` 的「CI」一节为准（本节不抄那份顺序，抄过的两份已经对不上过一次）。它读的是 `Facts export` 写出的 `facts.json`，所以必然排在那一步之后。

## 验证

```powershell
dotnet build src/AEAssist4.BardAI.Codegen
dotnet Output/Tools/BardAI.Codegen/AEAssist4.BardAI.Codegen.dll --verify --in=artifacts/codegen/facts.json --out=src/AEAssist.ACR.Shared/Generated/Facts.g.cs
dotnet test test/AEAssist4.BardAI.Fidelity -c Debug -p:Platform=x64 --filter "FullyQualifiedName~CodegenVerifyTests"
```

## 不做什么

- 不换表：`SimulatedActionSpecs.BardDefaults` 仍是手写源；整表替换是 X3。
- 不读世界、不读 `artifacts/` 里的大序列 / 事件：输入只有 JSON。
