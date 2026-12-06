# 离线性能、并行边界与分配约束

离线工具（`acr/tools/AEAssist4.BardAI.Trainer`）的耗时集中在三处：构建配置（Debug 关闭 JIT 内联与边界消除，实测较 Release 慢约 3.2 倍）、模拟世界推进与逐帧候选求值。

## 构建配置纪律

`Debug` 与 `Release` 共享工具输出目录 `Output/Tools/BardAI.Trainer/`，后一次构建覆盖前一次产物：

- 计时、长跑、`search run` 与矩阵扫描前显式构建 Release：`dotnet build acr/tools/AEAssist4.BardAI.Trainer -c Release -p:Platform=x64`。
- 直接运行产物 DLL，避免 `dotnet run` 默认触发 Debug 构建。

## 并行机制与边界

副本与场景级并行由 `acr/tools/AEAssist4.CombatRoutine.Training/Host/ReplicaReplay.cs` 提供：按索引以 `Parallel.For` 派发，worker 持独立世界/宿主/审计，结果按原下标回填后主线程有序汇总。

| 工作负载 | 并行维度 | 开关（默认逻辑核数） | 确定性 |
|---|---|---|---|
| `eval --suite` | 场景间并行 | `--threads=N` | `--threads=1` 与 `N` 输出逐字节一致 |
| `eval scenario --paired` | parse 间并行（单 parse 内两臂串行） | `--threads=N` | 按 parse 下标回填，顺序不变 |
| `death-recovery` | 孪生轴并行 + 死亡格并行 | `--threads=N` | 按固定格序汇总 |
| `search run` | 候选/副本并行 | `--threads=N` | 固定种子与下标汇总 |

**不可并行边界**：单场世界状态机严格串行；不在候选并行内再嵌套世界内并行。`ReplicaReplay.Run` 通过 `ExceptionDispatchInfo` 重抛原始异常，避免 `AggregateException` 破坏参数错误退出码 2。

## 内存分配约束

- **内联定长状态表**：`PlannerState` 各表采用 `[InlineArray]`（`acr/src/AEAssist.ACR.BardAI/Planning/PlanInlineTables.cs`），状态复制为纯值拷贝、零堆分配。`BardActions.SlotCapacity = 28`（`Valuation/BardActions.cs:23`）须等于 `BardAction` 稠密枚举成员数（静态构造器校验）；`[InlineArray]` 默认 `Equals`/`GetHashCode` 会抛 `NotSupportedException`，比较须逐字段实现。
- **每帧分配门禁**：`acr/test/AEAssist4.CombatRoutine.Benchmarks/Program.cs` 在关闭 Server GC 的 x64 进程中跑 19 档场景（默认 10,000 预热 + 100,000 测量，可用 `AE4_BENCH_WARMUP_FRAMES` / `AE4_BENCH_FRAMES` 覆盖），`scenario decisions` 上限 `500 B/frame`，其余职业决策档上限 `64 B/frame`。
- **硬件适配**：负载为串行状态机 + 小结构体拷贝 + 查表，受延迟与分配约束，不适合 GPU；提速顺序为 `Release 构建 → 降每帧分配与冗余重放 → 多进程按种子分片`。

## 同机配对计时

```powershell
dotnet build acr/tools/AEAssist4.BardAI.Trainer -c Release -p:Platform=x64
$dll = "Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll"
Measure-Command { dotnet $dll eval --suite=selection --allow-research }
Measure-Command { dotnet $dll eval --suite=selection --allow-research --threads=1 }
Measure-Command { dotnet $dll eval --suite=selection --allow-research --rotation=handwritten }
```

`--rotation=handwritten` 为世界推进与调度记账地板；计时仅作同机同配置配对比较。
