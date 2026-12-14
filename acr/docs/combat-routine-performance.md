# CombatRoutine 性能基准与门禁

## 测量方法

基准工程为 `acr/test/AEAssist4.CombatRoutine.Benchmarks`，要求 Release x64、workstation GC（`GCSettings.IsServerGC == false`）。默认每档预热 10,000 帧（环境变量 `AE4_BENCH_WARMUP_FRAMES` 可覆盖），测量 100,000 帧（`AE4_BENCH_FRAMES` 可覆盖）。每档记录当前线程每帧分配 `B/frame`、mean、p95、p99 与 max 耗时；初始化、磁盘 I/O 与结果落盘不计入计时区间。

```powershell
dotnet run --project acr/test/AEAssist4.CombatRoutine.Benchmarks -c Release -p:Platform=x64 -- --output artifacts/CombatRoutineBenchmarks
```

输出写至 `artifacts/CombatRoutineBenchmarks/benchmark-results.json` 与 `benchmark-results.md`，包含 runtime、x64、TieredPGO、Server GC、预热与测量帧数。

## 回归判定规则

基线文件位于 `acr/test/AEAssist4.CombatRoutine.Benchmarks/Assets/benchmark-baseline.json`（可用 `--baseline <path>` 指定、`--update-baseline` 重写）。**门禁只比对 `B/frame` 分配，不比对耗时**（同机重跑的延迟波动可超过 20%）。

1. **profile 集合严格匹配**：基线与本次运行的 profile 名称集合必须完全一致，缺失基线文件或集合不一致直接失败。
2. **双腿相对回归判定**：单档同时满足 `actual - baseline > --min-absolute`（默认 `0.05 B/frame`）且 `actual > baseline * (1 + --max-regression / 100)`（默认 `+20%`）即判回归（exit 1）。
3. **绝对上限（Cap）**：每档在 `Program.cs` 声明硬上限 `caps`，`actual > cap` 直接判失败（防止基线被逐步抬高）；新增档位必须同时声明 cap。
4. 配置或数据格式错误退出码 `2`，超门禁退出码 `1`，通过退出码 `0`。

## 19 档基线与上限

所有 19 档均进入分配门禁，不设豁免分支。

| Profile | Baseline (B/frame) | Cap (B/frame) | 测量对象 |
|---|---:|---:|---|
| `idle` | 0.01272 | 16 | 空调度器每帧下限 |
| `frame publisher` | 0.00 | 32 | `CombatFramePublisher` 稳态发布（容量稳定后 0 B） |
| `full Bard no-decision` | 0.01272 | 16 | 64 条全 `NoDecision` resolver 调度开销 |
| `AoE geometry` | 0.00 | 32 | 32 实体逐帧锥形几何包含判定 |
| `dynamic Plan wait/retry` | 0.01272 | 32 | 30 步等待型 `PlanDefinition` 帧开销 |
| `priority replacement` | 1196.6584 | 1400 | 同模板每帧两次提交的优先级替换与历史记录（非稳态有界成本） |
| `event correlation` | 0.01272 | 64 | `ActionEffect` 关联路径 |
| `Submitted weave reservation` | 0.51504 | 64 | 已提交织入预留路径 |
| `diagnostics-disabled` | 0.01272 | 16 | 诊断关闭下 64 条 `NoDecision`（A/B 对照） |
| `tracing enabled` | 0.2688 | 64 | 诊断开启下 64 条 `NoDecision`（下界：空 logger sink） |
| `action lookup` | 0.00 | 16 | 37 条动作目录全表 `FrameQuery.Action` 查询 |
| `status lookup` | 0.00 | 16 | 512 容量状态表 31 次 `FrameQuery.Status`/`OwnedStatusRemaining` 最坏链查询 |
| `timeline tree advance` | 0.00 | 32 | 并行两轴循环时间轴解释器稳态推进 |
| `rotation ui publish` | 136.00 | 256 | 宿主作者 UI 声明面每帧发布 |
| `hotkeys idle` | 96.00 | 200 | 无按键时热键每帧采样 |
| `bard decisions` | 0.05 | 64 | `BardAiRotationEntry` 冻结循环全 lane 热路径（60 fps GCD 相位） |
| `machinist decisions` | 0.05 | 64 | `MachinistAI` 冻结循环全 lane 热路径（60 fps GCD 相位） |
| `white mage decisions` | 0.05 | 64 | `WhiteMageAI` 冻结循环全 lane 热路径（60 fps GCD 相位，含 4 人小队） |
| `warrior decisions` | 0.05 | 64 | `WarriorAI` 冻结循环全 lane 热路径（60 fps GCD 相位） |

- 稳态档位约 `0.01272 B/frame` 为单次运行固定开销（不随帧数增长），`GC.GetAllocatedBytesForCurrentThread` 按字节精确计量。

## 高压帧与活性统计（Heavy frames and liveness）

四个决策档（`bard decisions`、`machinist decisions`、`white mage decisions`、`warrior decisions`）实现 `IScenarioFrameClass` 与 `IScenarioReport`，在报告中单独列出：

- **高压帧定义**：60 fps（`GcdFramesPerCycle = 156`）下 `GcdRemainingMs == 0` 的帧（占比约 0.64%），避免用大量 idle 帧稀释 p99/max。
- **单列指标**：高压帧数与占比、高压帧 p99/max 延迟、高压帧无方案率（`NoPlanRate`，应为 `0.00%`）以及 `Note` 判据计数。
- 四个决策档均通过可复用 `FrameView` 传递 `CombatFrame`，避免结构体装箱干扰测量。
