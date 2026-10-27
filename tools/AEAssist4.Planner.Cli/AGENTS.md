# AEAssist4.Planner.Cli — 规划器离线 CLI

模型驱动规划器的离线入口：跑教师搜索、生成标签、评估 gap 与实时预算，产物是 JSON。
共享内核（`src/AEAssist.ACR.Shared/Planning/`）以 `<Compile Include>` 链接进来，与 ACR 包同一份源码；
世界（`AEAssist4.Simulation`）提供确定性推演。`net10.0-windows`，输出 `Output/Tools/Planner.Cli/`。

契约：[planner-v1.md](../../docs/contracts/planner-v1.md)；验收口径：[planner-acceptance-v1.md](../../docs/contracts/planner-acceptance-v1.md)。

## 约定

1. **退出码三分**（与 `BardAI.Trainer` / `Benchmarks` 同口径）：0 过、1 门失败、2 用法或数据文件错。
   不用未捕获异常表达失败——CLR 给的 HRESULT 脚本读不懂。
2. **不读墙钟做决策**：`--generated-on=YYYY-MM-DD` 必填；唯一不可逐位复现的字段是墙钟读数本身。
3. **产物拒绝哈希不匹配**：schema / version / factsHash / 产物 hash 全对才装载，否则 `InvalidDataException`。
4. 落点 `artifacts/planner/`，写前 `Directory.CreateDirectory`，JSON 先写 `.tmp` 再 `File.Move`。
5. 不改包行为：CLI 只读世界与内核，不反写 ACR 包的决策。

## 验证

```powershell
dotnet build tools/AEAssist4.Planner.Cli
dotnet Output/Tools/Planner.Cli/AEAssist4.Planner.Cli.dll --help
```
