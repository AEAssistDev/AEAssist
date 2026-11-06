# CombatRoutine 性能流程与报告

## 测量方法

Release x64、workstation GC；计时前预热 10,000 帧，再测量 100,000 帧。每个 profile 记录当前线程 `B/frame`、mean、p95、p99 与 **max**；初始化、candidate prepare、磁盘 I/O、DI、日志输出和结果落盘不进入计时区间。

```powershell
dotnet run --project test/AEAssist4.CombatRoutine.Benchmarks -c Release -- --output artifacts/CombatRoutineBenchmarks
```

结果写到 `artifacts/CombatRoutineBenchmarks/benchmark-results.json` 和 `benchmark-results.md`。报告必须同时保存 runtime、x64、TieredPGO、Server GC、预热与测量帧数。

除全体帧的分布外，报告另有一张 **Heavy frames and liveness** 表：声明了「这一帧是高压帧」的档（当前只有 `two-layer decisions`）在这里单列高压帧数、占比、**高压帧 p99 与 max**、无方案率与该档的判据读数。这样分表的理由是审查 §6.5 的两条硬要求——不能用大量 idle 帧压低 p99，且「无方案率」不是耗时、混进纳秒列会让那一格失去单位。

机器不同不能只按绝对纳秒比较：先比较同机前后结果和分配，再解释延迟变化。分配是回归信号，延迟不是——同机重跑的 mean 能在 30% 幅度上摆动（`action lookup` 实测在 2701.05 与 2140.87 之间），拿它当阈值就是噪声门禁。

这条命令同时是门禁：它拿 `test/AEAssist4.CombatRoutine.Benchmarks/Assets/benchmark-baseline.json` 里的 `B/frame` 逐档比对，超"相对 +20% 或绝对 +0.05 B/frame"（两条同时满足才算超）即 exit 1，基线文件缺失同样 exit 1。只比分配，不比耗时。判定语义见 [发布与客户端基线](combat-routine-release-baseline.md)；发布集共 14 档（清单见下表）。

**14 档全部在分配门禁里**（`Program.cs`）。T4 之后没有"按计算时钟展开节点"的档了：两层的每步都是确定量（一次投影 + 一次位判定 + 遍历 28 条候选），分配合法地构成回归信号，所以原来的豁免分支（`SpeedBoundProfile`）连同它服务的 `replan high-pressure frames` 档一起删除。如果将来再引入预算型搜索，豁免的口径要重新论证，不能直接照抄。

## 判读规则

- idle 是下限；frame publisher 是"容量稳定后应回到 `0 B/update`"的对照。
- diagnostics-disabled 与 tracing enabled 是诊断插桩两端的 A/B。
- action lookup 与 status lookup 是"逐 key 查询零分配且不随表长增长"的证据。
- 容量稳定后的 frame publication/read 目标为 `0 B/update`；任何非零分配都应定位到具体 profile，不能用平均值掩盖。
- `priority replacement`（约 1.1 KB）与 `Submitted weave reservation`（约 3 B）每帧建请求、提交与不可变最终时刻历史记录，属于有界变更成本，不是稳态路径。

## 当前基线

.NET 10.0.1、Windows x64、workstation GC、TieredPGO 未设置，10,000 帧预热 + 100,000 帧测量。

| Profile | B/frame | Mean ns | p95 ns | p99 ns | Max ns |
|---|---:|---:|---:|---:|---:|
| idle | 0.00 | 3062.80 | 5400 | 6900 | 404400 |
| frame publisher | 0.00 | 496.70 | 700 | 800 | 229700 |
| full Bard no-decision | 0.00 | 2832.54 | 4400 | 5200 | 284300 |
| AoE geometry | 0.00 | 2069.60 | 3600 | 4500 | 345900 |
| dynamic Plan wait/retry | 0.00 | 846.33 | 1400 | 1500 | 152300 |
| priority replacement | 1119.13 | 2833.32 | 5000 | 6200 | 168900 |
| event correlation | 0.00 | 873.70 | 1400 | 1500 | 150400 |
| Submitted weave reservation | 0.50 | 1073.20 | 1700 | 2200 | 172100 |
| diagnostics-disabled | 0.00 | 1195.47 | 1300 | 2000 | 146400 |
| tracing enabled | 0.26 | 1280.15 | 1300 | 1600 | 215900 |
| action lookup | 0.00 | 2393.76 | 8300 | 9700 | 304500 |
| status lookup | 0.00 | 4605.60 | 13200 | 13500 | 244900 |
| timeline tree advance | 0.00 | 318.22 | 400 | 400 | 210000 |
| two-layer decisions | 4333.00 | 12192.58 | 24000 | 53200 | 6406000 |

分配这一列是结论，延迟列不构成回归信号（同机重跑的 mean 能在 30% 幅度上摆动）。

整体帧的 `max` 一列普遍在十几万到四十万纳秒（0.15–0.4 ms），那是系统的抢占与 JIT 抖动，不是这条路径的固有成本——它恰恰说明**为什么 max 必须与 p99 分开报**：p99 在有界样本上永远看不见尾部，而"偶发一帧慢 0.3 ms"与"每帧慢 0.3 ms"是两件完全不同的事。

### 两层决策帧（T4）

| Heavy frames | 占比 | 高压帧 p99 | 高压帧 max | 无方案率 | 判据读数 |
|---:|---:|---:|---:|---:|---|
| 641 | 0.64% | 0.34 ms | 0.58 ms | 0.00% | `calls=111412`、`handedOut=2117`、`weaveRejects=108588`、`bits=626`、`constraints=0` |

这一档用真的 `BardTwoLayerResolver` + `BardObservation` + `BardStateProjector` 驱动（不是替身），帧时基 60 fps（一个 GCD 156 帧），`ExecutionWindow` 按 2 500 ms 周期推。

- **分配 4333 B/frame 进门禁**：两层每帧做的是「一次投影 + 一次位判定 + 遍历 28 条候选」，没有按计算时钟展开的搜索，所以分配是确定量、可以当回归信号。这 4.3 KB 里主要是 `BardStateProjector.Project` 的 `PlannerState` 拷贝与 `GreedyCandidates` 的候选数组。
- **高压帧只占 0.64%**：判据是"GCD 真的转好了"（`GcdRemainingMs == 0`），一个 156 帧的周期里只有 1 帧。按全体帧算无方案率会恒为 98%（oGCD 车道在没东西可打时本来就不交），所以这一档只统计高压帧。
- **`weaveRejects=108588`**：绝大多数帧 `RemainingWeaveCapacity = 0`（宿主只在 GCD 后的织入窗里给容量），这是正确行为，不是拒绝错误。
- **无方案率 0.00%**：641 个高压帧里每一次都交出了 GCD。`none=109295` 全是 oGCD 车道的"最优 ≤ 0 就不发"。

`tracing enabled` 与 `diagnostics-disabled` 是同一负载（64 条全 `NoDecision` 的 resolver）在插桩开关两端的对照：**0.26 B/frame**（同机重跑在 0.24~0.26 之间摆动），约等于 `no-decision` 那行日志每 3 秒一条的成本（33 条 / 10 万帧），换算到 60 fps 约 55 KB/小时。稳态下一条日志都不发，所以量到的就是门控与差分计数。这一档是下界：benchmark 里 `CoreLogger` 没初始化，消息拼出来后被空 sink 吞掉；真实环境还要多付一次 async 入队与后台落盘。

稳态各档的 `0.01` / `0.00` 是显示的两位小数把真实值截短了，不是显示下限，也不是 `GC.GetAllocatedBytesForCurrentThread` 有量化网格——那个 API 是逐字节精确的。用现在的精度看，这些档在 10 万帧上各报了 736 字节（`0.00736 B/frame`）；帧数降到 1 万，总量仍是 736 字节（`0.0736 B/frame`），所以它是跑一趟固定多出来的那 736 字节、不随帧数增长。
