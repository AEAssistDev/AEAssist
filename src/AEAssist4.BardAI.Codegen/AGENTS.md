# AEAssist4.BardAI.Codegen — 构建期生成（B0.5 桩，B5 落地）

把 `facts.json` / `prices.json` / `thresholds-*.json` 生成 `*.g.cs` 并核对哈希的构建期工具。**只认 JSON schema，不引用业务程序集**（`docs/ai-acr/target-architecture.md` 的「两条边界」之二）；schema 变了它该编译失败。`net10.0`、`Platforms=x64`、无 ProjectReference（JSON 走 BCL 的 `System.Text.Json`）、输出 `Output/Tools/BardAI.Codegen/`。

## 目录

- 直属 `Program.cs`：入口 `--verify [--in=<dir>]` / `--help`。输入发现与两态退出码都在这里。

## 直属类型

`Program`（`public static`，入口 `Main`）。

## 引用边界

只 BCL（`System.Text.Json` 是运行时的一部分）。**不得**加 ProjectReference 到 `AEAssist4` / `AEAssist4.Simulation` / `AEAssist.ACR.BardAI` / `AEAssist4.BardAI.Data`；生成器读到的是 JSON，不是类型。

## 命令与退出码

```powershell
dotnet Output/Tools/BardAI.Codegen/AEAssist4.BardAI.Codegen.dll --verify
dotnet Output/Tools/BardAI.Codegen/AEAssist4.BardAI.Codegen.dll --verify --in=artifacts/codegen
```

- `--verify` 默认 `--in=artifacts/codegen`（相对当前工作目录，CI 在仓库根跑）。扫描顶层 `facts.json` / `prices.json` / `thresholds-*.json`。
- 目录不存在或没有输入 → 打 `nothing to verify`，退出 **0**（B0.5 的门）。
- 有输入但生成器还没落地（B5 之前）→ 打原因到 stderr，退出 **2**；**不许假绿**。
- 未知开关 / 重复 `--in` / 空 `--in` → 2。
- `--help` → 0。

## B5 的输入根

真实输入分两处，B5 的生成器要同时覆盖：

| 输入 | 路径 |
|---|---|
| thresholds | `config/thresholds-*.json` |
| facts | `artifacts/codegen/facts.json` |
| prices | `artifacts/codegen/prices.json` |

CI 现在的 `Codegen verify` 是**空输入 smoke**（`artifacts/codegen` 在 CI 里不存在）。B5 之后必须显式传 `--in=`（或给 Codegen 加多根参数）同时覆盖 `config/` 与 `artifacts/codegen/`；**不许让它永远空转而不留说明**。

## 验证

```powershell
dotnet build src/AEAssist4.BardAI.Codegen
dotnet Output/Tools/BardAI.Codegen/AEAssist4.BardAI.Codegen.dll --verify
dotnet test test/AEAssist4.BardAI.Fidelity -c Debug -p:Platform=x64 --filter "FullyQualifiedName~CodegenVerifyTests"
```

## 不做什么

- 不生成任何 `*.g.cs`、不定义生成物落点；B5 再定（三份契约：`docs/contracts/brd-facts-v1.md`、`brd-prices-v1.md`、`brd-thresholds-v1.md`）。
- 不读世界、不读 `artifacts/` 里的大序列 / 事件：输入只有那三份 JSON。
