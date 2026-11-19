# AEAssist4.CombatRoutine.Benchmarks — 每帧分配基准

独立 exe，`CombatScheduler` 每帧热路径的手工基准。只比每帧分配 `B/frame`，不比耗时。

```powershell
dotnet run --project acr/test/AEAssist4.CombatRoutine.Benchmarks -c Release -- --output artifacts/CombatRoutineBenchmarks
```

`overshoot > --min-absolute`(0.05) 且 `actual > 基线 × (1 + --max-regression/100)`(20) 才算回归；基线 `Assets/benchmark-baseline.json`（14 档，从仓库源路径读），profile 增删后跑 `--update-baseline`，集合对不上就红。退出码 0 达标 / 1 超阈值或基线缺失 / 2 用法或格式错误。

`scenario decisions` 这一档量的是**决策面在自己的决策点上**的每帧成本（`BardResolver` + `BardObservation` + `BardStateProjector`，60 fps 的 GCD 相位）。它的分配是确定量，**已进分配门禁**；报告里另单列高压帧 p99/max 与无方案率，那一列只看不设门。

无头 harness 来自 `AEAssist4.HostTestKit`（单仓里是 `ProjectReference`，抽仓后是 DLL），不再跨目录 `Compile Include` 宿主测试源码。
