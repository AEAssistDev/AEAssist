# CombatRoutine 性能流程与报告

## 测量方法

Release x64、workstation GC；计时前预热 10,000 帧，再测量 100,000 帧。每个 profile 记录当前线程 `B/frame`、mean、p95 和 p99；初始化、candidate prepare、磁盘 I/O、DI、日志输出和结果落盘不进入计时区间。

```powershell
dotnet run --project test/AEAssist4.CombatRoutine.Benchmarks -c Release -- --output artifacts/CombatRoutineBenchmarks
```

结果写到 `artifacts/CombatRoutineBenchmarks/benchmark-results.json` 和 `benchmark-results.md`。报告必须同时保存 runtime、x64、TieredPGO、Server GC、预热与测量帧数。

机器不同不能只按绝对纳秒比较：先比较同机前后结果和分配，再解释延迟变化。分配是回归信号，延迟不是——同机重跑的 mean 能在 30% 幅度上摆动（`action lookup` 实测在 2701.05 与 2140.87 之间），拿它当阈值就是噪声门禁。

这条命令同时是门禁：它拿 `test/AEAssist4.CombatRoutine.Benchmarks/Assets/benchmark-baseline.json` 里的 `B/frame` 逐档比对，超"相对 +20% 或绝对 +0.05 B/frame"（两条同时满足才算超）即 exit 1，基线文件缺失同样 exit 1。只比分配，不比耗时。判定语义见 [发布与客户端基线](combat-routine-release-baseline.md)；发布集共 13 档（清单见下表）。

## 判读规则

- idle 是下限；frame publisher 是"容量稳定后应回到 `0 B/update`"的对照。
- diagnostics-disabled 与 tracing enabled 是诊断插桩两端的 A/B。
- action lookup 与 status lookup 是"逐 key 查询零分配且不随表长增长"的证据。
- 容量稳定后的 frame publication/read 目标为 `0 B/update`；任何非零分配都应定位到具体 profile，不能用平均值掩盖。
- `priority replacement`（约 1.1 KB）与 `Submitted weave reservation`（约 3 B）每帧建请求、提交与不可变最终时刻历史记录，属于有界变更成本，不是稳态路径。

## 当前基线

.NET 10.0.1、Windows x64、workstation GC，10,000 帧预热 + 100,000 帧测量。

| Profile | B/frame | Mean ns | p95 ns | p99 ns |
|---|---:|---:|---:|---:|
| idle | 0.01 | 2937.41 | 3600 | 6100 |
| frame publisher | 0.00 | 371.47 | 400 | 500 |
| full Bard no-decision | 0.01 | 2813.44 | 3600 | 4800 |
| AoE geometry | 0.00 | 2082.27 | 2500 | 3300 |
| dynamic Plan wait/retry | 0.01 | 611.44 | 700 | 900 |
| priority replacement | 1091.01 | 2725.00 | 3900 | 6200 |
| event correlation | 0.01 | 610.48 | 700 | 900 |
| Submitted weave reservation | 3.15 | 698.76 | 800 | 1100 |
| diagnostics-disabled | 0.01 | 1084.91 | 1100 | 1600 |
| tracing enabled | 0.26 | 1133.17 | 1200 | 1700 |
| action lookup | 0.00 | 2140.87 | 8100 | 9000 |
| status lookup | 0.00 | 4569.36 | 12800 | 13700 |
| timeline tree advance | 0.00 | 274.58 | 300 | 400 |

分配这一列是结论，延迟列不构成回归信号（同机重跑的 mean 能在 30% 幅度上摆动）。

`tracing enabled` 与 `diagnostics-disabled` 是同一负载（64 条全 `NoDecision` 的 resolver）在插桩开关两端的对照：**0.26 B/frame**（同机重跑在 0.24~0.26 之间摆动），约等于 `no-decision` 那行日志每 3 秒一条的成本（33 条 / 10 万帧），换算到 60 fps 约 55 KB/小时。稳态下一条日志都不发，所以量到的就是门控与差分计数。这一档是下界：benchmark 里 `CoreLogger` 没初始化，消息拼出来后被空 sink 吞掉；真实环境还要多付一次 async 入队与后台落盘。

稳态各档的 `0.01` / `0.00` 是显示的两位小数把真实值截短了，不是显示下限，也不是 `GC.GetAllocatedBytesForCurrentThread` 有量化网格——那个 API 是逐字节精确的。用现在的精度看，这些档在 10 万帧上各报了 736 字节（`0.00736 B/frame`）；帧数降到 1 万，总量仍是 736 字节（`0.0736 B/frame`），所以它是跑一趟固定多出来的那 736 字节、不随帧数增长。
