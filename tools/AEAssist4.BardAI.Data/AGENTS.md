# AEAssist4.BardAI.Data — 数据管道（B0.5 桩，B2/B5 落地）

把 FFLogs v2 事件归一、推导 facts 草案、生成共识轴与参考集清单的离线管道。**不引用世界**：facts 与轴不能用我们自己的模拟器当证据，否则是循环论证（`docs/ai-acr/target-architecture.md` 的「两条边界」之一）。`net10.0`（不是 windows TFM）、`Platforms=x64`、输出 `Output/Tools/BardAI.Data/`。

## 目录

- 直属 `Program.cs`：入口 `data --help` / `data <subcommand>`。四个子命令 `ingest` / `facts` / `axes` / `reference`。

## 直属类型

`Program`（`public static`，入口 `Main`）。

## 引用边界

只允许 BCL。**不得**引用 `AEAssist4` / `AEAssist4.Simulation` / `AEAssist.ACR.BardAI`（也不得引用 `Contracts` / `Codegen` / `Shared`）。这条边界由 `test/AEAssist4.BardAI.Fidelity` 的 `DataBoundaryTests` 两道断言钉住：程序集引用 ⊆ BCL 白名单；csproj 里没有 ProjectReference、没有指向自己目录外的 `Compile Include`。在 csproj 里加引用之前先想清楚是不是在拿世界当证据。

## 命令与退出码

```powershell
dotnet Output/Tools/BardAI.Data/AEAssist4.BardAI.Data.dll data --help   # 0
dotnet Output/Tools/BardAI.Data/AEAssist4.BardAI.Data.dll data facts    # 2（B2/B5 落地）
```

四个子命令只打印「lands with B2/B5」并退出 **2**：还没实现的管道不许打 0，否则 CI 与脚本会以为数据已经产出。未知命令 / 未知子命令同样退出 2。

参数形状与目标架构一致：`--corpus` / `--report` / `--fight` / `--min-parses`（`data --help` 里按子命令列出）。

## 验证

```powershell
dotnet build tools/AEAssist4.BardAI.Data
dotnet Output/Tools/BardAI.Data/AEAssist4.BardAI.Data.dll data --help
dotnet test test/AEAssist4.BardAI.Fidelity -c Debug -p:Platform=x64 --filter "FullyQualifiedName~DataBoundaryTests"
```

## 不做什么

- 不引用 `Simulation` / `BardAI` / Core / Contracts：数据推导不能读"我们自己的模型"。
- 不实现 `ingest` / `facts` / `axes` / `reference` 的正文；B2/B5 再落。
- 不写 `*.g.cs`：生成物归 `src/AEAssist4.BardAI.Codegen`。
