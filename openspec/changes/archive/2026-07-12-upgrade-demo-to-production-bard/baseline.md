# CombatRoutine v3 Baseline

Recorded on 2026-07-12 before the production Bard ABI migration.

## Contracts

- ABI: `3.0`, pinned by `ContractsAbiPhaseOneTests.PublicSurfaceIsPureValueAndContainsExactCallbacks`.
- Package callback surface: resolver, static Plan step, named command, lifecycle, and execution event.
- Boundary checks: Contracts has no Core reference; frame/context values are callback-borrowed; attempts have one Submitted and four terminal states.
- Output convention: `Output/ACR/AEAssist.ACR.Demo/AEAssist.ACR.Demo.dll`, pinned by `DemoPackageTests.DemoPublishesExactSingleRotationAndOutputLayout`.

## Current Demo

- Package identity: `AEAssist.ACR.Demo`; rotation identity: `demo.bard`.
- Resolver requests action `101` when `use_burst` is true, player job is Bard, the generic Bard gauge row exists, action `101` is ready/unlocked/in range, and hostile target memory is non-zero.
- `demo.command.toggle` disables that decision through package scalar state.
- `demo.plan.utility` is a static Sprint Plan; execution-event handling records one Submitted attempt and its matching terminal state.
- Baseline tests: `DemoPackageTests` and `ProductionAcceptanceTests.ProductionDemoRunsThroughCoordinatorAndConfirmsAttempt`.

## Production Ordering And Reload

- `CombatRoutineFrameCoordinator` is the only production CombatRoutine update owner.
- The current frame path processes reload requests, publishes the frame/settings, evaluates hotkeys and timeline work, then invokes the scheduler and sole action submission path.
- Resolver lane/priority ordering, attempt FIFO correlation, lifecycle ordering, callback revoke/drain/release ordering, make-before-break replacement, failed candidate retention, deleted package cleanup, and collectible unload are covered by `CombatSchedulerTests`, `PackageSessionTests`, and `ProductionAcceptanceTests`.
- Stable fixture profile: `test/AEAssist4.CombatRoutine.Tests/Assets/benchmark-profile.json`, including `alcCyclesPerFixture = 100`.

## Performance

Command:

```powershell
dotnet run --project test/AEAssist4.CombatRoutine.Benchmarks -c Release -- --output artifacts/CombatRoutineBenchmarks
```

Environment: .NET 10.0.1, Windows x64, workstation GC, 10,000 warmup frames, 100,000 measured frames.

| Profile | B/frame | Mean ns | p95 ns | p99 ns |
|---|---:|---:|---:|---:|
| idle | 0.00 | 713.01 | 900 | 1200 |
| frame publisher | 0.00 | 417.60 | 500 | 800 |
| 64 NoDecision resolvers | 64.00 | 3709.12 | 6900 | 9300 |
| 30-step waiting Plan | 0.00 | 248.38 | 300 | 400 |
| event correlation | 0.00 | 233.28 | 400 | 400 |
| Submitted weave reservation | 64.17 | 272.87 | 400 | 500 |
| diagnostics-disabled | 64.00 | 1538.31 | 2000 | 2800 |

Machine-readable and generated Markdown results are written to `artifacts/CombatRoutineBenchmarks/benchmark-results.json` and `benchmark-results.md`.

## Known Baseline Gaps

- The Core-to-Contracts bridge currently fabricates or drops some production facts; the truthful-frame tasks replace this behavior rather than preserving it.
- Resolver action IDs are not connected to the production action-state sampler.
- The package-facing execution window is incomplete.
- The current Demo is only a loader/scheduler smoke package and is not a functional Bard acceptance baseline.

These gaps are intentionally captured as migration targets, not compatibility requirements.
