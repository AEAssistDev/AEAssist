# Combat Execution Benchmark

- UTC: 2026-07-11T16:43:35.1157410+00:00
- Runtime: .NET 10.0.1
- Process: x64
- TieredPGO: 1
- Server GC: False
- Warmup: 10,000 frames
- Measurement: 100,000 frames

| Profile | B/frame | Mean (ns) | p95 (ns) | p99 (ns) |
|---|---:|---:|---:|---:|
| idle | 176.00 | 642.41 | 900.00 | 2300.00 |
| 64 NoDecision resolvers | 544.00 | 2741.96 | 7200.00 | 9900.00 |
| 30-step waiting Plan | 240.00 | 244.82 | 400.00 | 900.00 |
| event correlation | 272.00 | 211.78 | 300.00 | 900.00 |
| Submitted weave reservation | 176.42 | 438.22 | 600.00 | 1200.00 |
| diagnostics-disabled | 544.00 | 1565.64 | 2100.00 | 2700.00 |