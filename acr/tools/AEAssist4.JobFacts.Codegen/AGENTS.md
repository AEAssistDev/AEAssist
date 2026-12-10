# AEAssist4.JobFacts.Codegen — 职业事实代码生成器

构建期代码生成与校验工具（`net10.0`、`x64`、纯 BCL、无 `ProjectReference`，输出 `Output/Tools/JobFacts.Codegen/`）：读取 `facts.json` 生成诗人职业包的 `Generated/Facts.g.cs`，或以 `--verify` 逐行核对生成物一致性。

## 直属类型

- `Program`：CLI 入口，处理 `--generate`、`--verify`、`--help` 与 `--in=` / `--out=` 参数解析（`Program.Main`）。
- `FactsCodegen`：路径解析、JSON 反序列化、`Facts.g.cs` 纯 LF 渲染与比对；同文件声明 JSON DTO：`FactsFile`、`FactsAction`、`FactsStatus`、`FactsCondition`、`FactsAppliedStatus`、`FactsGaugeEffect`、`FactsGauge`、`FactsRepertoireMax`。

## 约束与失败模式

1. **纯 BCL 依赖边界**：仅依赖运行时 BCL（`System.Text.Json`），禁止添加对 `AEAssist4`、`AEAssist4.Simulation`、`AEAssist.ACR.BardAI` 或 `AEAssist4.CombatRoutine.DataPipeline` 的 `ProjectReference`；生成器只认 JSON schema。
2. **默认路径解析**：以 `AEAssist.ACR.sln` 定位 ACR 根（`FactsCodegen.Root()`）；默认输入 `<ArtifactsRoot>/artifacts/codegen/facts.json`（单仓时回落到宿主仓根 `artifacts/`），默认输出 `<ACR根>/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs`（`FactsCodegen.DefaultInput` / `FactsCodegen.DefaultOutput` / `FactsCodegen.ArtifactsRoot`）。
3. **纯 LF 换行**：`FactsCodegen.AppendLf` 强制以 `\n` 输出，写文件使用无 BOM UTF-8（`FactsCodegen.Generate` 内的 `File.WriteAllText`）；`FactsCodegen.Verify` 将磁盘文件的 `\r\n` 归一为 `\n` 后比对，避免跨平台行尾误判。
4. **数据源边界**：手写动作表源头为 `BardActionTable.BardDefaults`（`acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs`），由 Trainer 的 `facts-export` 导出为 `facts.json`，本工具仅生成其机读投影。

## 命令与退出码

```powershell
dotnet Output/Tools/JobFacts.Codegen/AEAssist4.JobFacts.Codegen.dll --generate --in=artifacts/codegen/facts.json --out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs
dotnet Output/Tools/JobFacts.Codegen/AEAssist4.JobFacts.Codegen.dll --verify --in=artifacts/codegen/facts.json --out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs
```

- `0`：生成成功或校验匹配。
- `1`：`--verify` 时生成物缺失或内容过时（`FactsCodegen.Verify`）。
- `2`：输入文件缺失（`--generate` 与 `--verify` 均退 2，`FactsCodegen.Generate` / `FactsCodegen.Verify` 开头的 `File.Exists(input)` 判断）、JSON 格式非法、未知或重复开关。

## 验证

```powershell
dotnet build acr/tools/AEAssist4.JobFacts.Codegen -c Debug -p:Platform=x64
dotnet Output/Tools/JobFacts.Codegen/AEAssist4.JobFacts.Codegen.dll --verify --in=artifacts/codegen/facts.json --out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs
```
