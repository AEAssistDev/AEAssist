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
6. **`train-model` 的产物是开发产物**：`source=dev-uncertified`、`dirtySnapshot=true`，
   报告行印 `certification=none scope=development-only`。不得据此声称外部保真认证或 Top20 收益。
   它**先过 `PlanModelBundleLoader` 再落盘**——装载器是"这份 bundle 能不能用"的唯一判据，
   导出侧另写一套只会出现两套判据。
7. **`train-model` 的两条装置前提写死在代码注释里，别删**：① 每个起点的 `CombatEndMs`
   必须钉在"起点 + 本阶段视界"，否则 `Termination` 恒 `HorizonReached`、一条完整回报都产不出来
   （症状只是"样本太少"）；② 节点预算必须显式给小（`Small` 的 500 000 在真实诗人域上单次标注数十秒）。
   另：三桶任一少于 2 条即 `FailGate`——`ValidationCount=1` 时"验证损失"是单样本冒充测量。
8. **`train-model --scenarios N` 走 `PlanTeacher.LabelAllScenarios`，`--scenarios 0`（默认）走求积。**
   N>0 时每条标签是 N 条独立世界线的均值，`rollouts=` 与 `meanVariance=` 两格必须一起看：
   方差可读的样本数少于样本数，说明那条读数是单世界线猜的，不是"这个局面很稳定"。
   代价是 N 倍标注预算（8 条世界线在 50 000 节点预算下要小时级），所以它不是默认值。

## 验证

```powershell
dotnet build tools/AEAssist4.Planner.Cli
dotnet Output/Tools/Planner.Cli/AEAssist4.Planner.Cli.dll --help
```
