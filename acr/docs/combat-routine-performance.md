# CombatRoutine 性能流程与报告

## 测量方法

Release x64、workstation GC；计时前预热 10,000 帧，再测量 100,000 帧。每个 profile 记录当前线程 `B/frame`、mean、p95、p99 与 **max**；初始化、candidate prepare、磁盘 I/O、DI、日志输出和结果落盘不进入计时区间。

```powershell
dotnet run --project test/AEAssist4.CombatRoutine.Benchmarks -c Release -- --output artifacts/CombatRoutineBenchmarks
```

结果写到 `artifacts/CombatRoutineBenchmarks/benchmark-results.json` 和 `benchmark-results.md`。报告必须同时保存 runtime、x64、TieredPGO、Server GC、预热与测量帧数。

除全体帧的分布外，报告另有一张 **Heavy frames and liveness** 表：声明了「这一帧是高压帧」的档（当前只有 `scenario decisions`）在这里单列高压帧数、占比、**高压帧 p99 与 max**、无方案率与该档的判据读数。这样分表的理由有两条：不能用大量 idle 帧压低 p99；「无方案率」不是耗时，混进纳秒列会让那一格失去单位。

机器不同不能只按绝对纳秒比较：先比较同机前后结果和分配，再解释延迟变化。分配是回归信号，延迟不是——同机重跑的 mean 能在 30% 幅度上摆动（`action lookup` 实测在 2701.05 与 2140.87 之间），拿它当阈值就是噪声门禁。

这条命令同时是门禁：它拿 `test/AEAssist4.CombatRoutine.Benchmarks/Assets/benchmark-baseline.json` 里的 `B/frame` 逐档比对，超"相对 +20% 或绝对 +0.05 B/frame"（两条同时满足才算超）即 exit 1，基线文件缺失同样 exit 1。只比分配，不比耗时。**每档另有一条绝对上限**（`Program.cs` 的 `caps`，见下表 Cap 列）：上限挡住"基线本身就被抬高了"的情形，相对门禁只看自己跟自己比。判定语义见 `发布与客户端基线`；发布集共 16 档（清单见下表）。

**16 档全部在分配门禁里**（`Program.cs`）。没有"按计算时钟展开节点"的档：决策面的每帧都是确定量（一次投影 + 候选展开 + 策略选择），分配合法地构成回归信号，分配门禁不设豁免分支。如果引入预算型搜索，豁免口径要重新论证，不能直接照抄。新增档时必须同时给出 cap，`Compare` 会拒绝任何没有 cap 的档。

## 判读规则

- idle 是下限；frame publisher 是"容量稳定后应回到 `0 B/update`"的对照。
- diagnostics-disabled 与 tracing enabled 是诊断插桩两端的 A/B。
- action lookup 与 status lookup 是"逐 key 查询零分配且不随表长增长"的证据。
- 容量稳定后的 frame publication/read 目标为 `0 B/update`；任何非零分配都应定位到具体 profile，不能用平均值掩盖。
- `priority replacement`（约 1.26 KB）与 `Submitted weave reservation`（约 0.5 B）每帧建请求、提交与不可变最终时刻历史记录，属于有界变更成本，不是稳态路径。
- `rotation ui publish`（136 B/frame）与 `hotkeys idle`（96 B/frame）是宿主作者面：前者按声明面版本缓存设置/控制/偏好四份视图，只在版本变化时重建；后者缓存热键候选顺序，只在声明面变化时重排。

## 当前基线

.NET 10.0.1、Windows x64、workstation GC、TieredPGO 未设置，10,000 帧预热 + 100,000 帧测量。

| Profile | B/frame | Cap B/frame | Mean ns | p95 ns | p99 ns | Max ns |
|---|---:|---:|---:|---:|---:|---:|
| idle | 0.01 | 16 | 3038.24 | 4600 | 7800 | 357900 |
| frame publisher | 0.00 | 32 | 443.97 | 500 | 700 | 59100 |
| full Bard no-decision | 0.01 | 16 | 2959.21 | 4800 | 6000 | 288300 |
| AoE geometry | 0.00 | 32 | 2101.70 | 2700 | 3400 | 211600 |
| dynamic Plan wait/retry | 0.01 | 32 | 989.89 | 1000 | 1500 | 256100 |
| priority replacement | 1255.68 | 1400 | 4089.72 | 5400 | 8000 | 1457000 |
| event correlation | 0.01 | 64 | 972.07 | 1000 | 1200 | 161400 |
| Submitted weave reservation | 0.52 | 64 | 1253.90 | 1400 | 1900 | 373300 |
| diagnostics-disabled | 0.01 | 16 | 1448.05 | 1500 | 2000 | 209900 |
| tracing enabled | 0.26 | 64 | 1571.85 | 1600 | 2200 | 295800 |
| action lookup | 0.00 | 16 | 2071.13 | 8400 | 9400 | 285000 |
| status lookup | 0.00 | 16 | 4665.84 | 13400 | 14200 | 297000 |
| timeline tree advance | 0.00 | 32 | 356.53 | 400 | 500 | 150700 |
| rotation ui publish | 136.00 | 256 | 95.36 | 100 | 1500 | 148400 |
| hotkeys idle | 96.00 | 200 | 422.21 | 500 | 1000 | 50900 |
| scenario decisions | 324.81 | 500 | 14721.26 | 19200 | 32100 | 2636000 |

分配这一列是结论，延迟列不构成回归信号（同机重跑的 mean 能在 30% 幅度上摆动）。

整体帧的 `max` 一列普遍在十几万到四十万纳秒（0.15–0.4 ms），那是系统的抢占与 JIT 抖动，不是这条路径的固有成本——它恰恰说明**为什么 max 必须与 p99 分开报**：p99 在有界样本上永远看不见尾部，而"偶发一帧慢 0.3 ms"与"每帧慢 0.3 ms"是两件完全不同的事。

### 决策帧：候选展开与策略选择

| Heavy frames | 占比 | 高压帧 p99 | 高压帧 max | 无方案率 | 判据读数 |
|---:|---:|---:|---:|---:|---|
| 641 | 0.64% | 0.047 ms | 0.076 ms | 0.00% | `calls=705`、`candidates=14`、`handedOut=110705`、`weaveRejects=0`、`constraints=0`、`none=109295` |

这一档用真的 `BardResolver` + `BardObservation` + `BardStateProjector` 驱动（不是替身），帧时基 60 fps（一个 GCD 156 帧），`ExecutionWindow` 按 2 500 ms 周期推。帧以 `FrameView`（生产同款的可复用 class 视图）交给 resolver，不再把 `CombatFrame` 装进 `ICombatFrame` 形参——那样两条车道各箱一次，量到的是夹具自己。

- **分配 324.81 B/frame 进门禁**：决策面每帧做的是「一次投影 + 候选展开（28 条目录动作 × 目标 × 合法性 × 约束）+ 策略选择」，没有按计算时钟展开的搜索，所以分配是确定量、可以当回归信号。这 325 字节里主要是 `BardStateProjector.Project` 的 `PlannerState` 拷贝（投影 368 字节量级里的一部分）与 `GreedyCandidates` 的候选数组。
- **高压帧只占 0.64%**：判据是"GCD 真的转好了"（`GcdRemainingMs == 0`），一个 156 帧的周期里只有 1 帧。按全体帧算无方案率会恒为 98%（oGCD 车道在没东西可打时本来就不交），所以这一档只统计高压帧。
- **`weaveRejects=0`**：`candidates=14` 是每个高压帧真正交出的候选数；`none=109295` 全是 oGCD 车道的"最优 ≤ 0 就不发"。
- **无方案率 0.00%**：641 个高压帧里每一次都交出了 GCD。

`tracing enabled` 与 `diagnostics-disabled` 是同一负载（64 条全 `NoDecision` 的 resolver）在插桩开关两端的对照：**0.26 B/frame**（同机重跑在 0.24~0.26 之间摆动），约等于 `no-decision` 那行日志每 3 秒一条的成本（33 条 / 10 万帧），换算到 60 fps 约 55 KB/小时。稳态下一条日志都不发，所以量到的就是门控与差分计数。这一档是下界：benchmark 里 `CoreLogger` 没初始化，消息拼出来后被空 sink 吞掉；真实环境还要多付一次 async 入队与后台落盘。

稳态各档的 `0.01` / `0.00` 是显示的两位小数把真实值截短了，不是显示下限，也不是 `GC.GetAllocatedBytesForCurrentThread` 有量化网格——那个 API 是逐字节精确的。用现在的精度看，这些档在 10 万帧上各报了 736 字节（`0.00736 B/frame`）；帧数降到 1 万，总量仍是 736 字节（`0.0736 B/frame`），所以它是跑一趟固定多出来的那 736 字节、不随帧数增长。
