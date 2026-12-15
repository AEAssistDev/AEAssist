# ACR 发布与门禁基线

ACR 半边（`acr/AEAssist.ACR.sln`）的构建、测试与数据门禁。宿主侧门禁与共同前提（客户端版本、Contracts ABI 信任模型、配置一致性）见 `../../docs/combat-routine-release-baseline.md`。

## 构建顺序

ACR 工程通过 `ProjectReference` 依赖宿主公共工程（宿主程序集 `Private=false`），配置仅包含 `Debug` / `Release`（平台 `x64`）。ACR 包输出到 `Output/<配置>/ACR/<包目录名>/<包目录名>.dll`，不随包复制宿主的 `AEAssist4.Jobs.dll`，工具输出到 `Output/Tools/`（与配置无关）。

```powershell
# 1) 构建宿主
dotnet build AEAssist4.sln -c Release -p:Platform=x64 -t:Rebuild

# 2) 构建 ACR（-c 必须与宿主一致）
dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64 -t:Rebuild
```

## CI 门禁流水线（`.github/workflows/gate.yml` `acr` job）

`.github/workflows/gate.yml` 的 `acr` job 定义本半边发布门禁（当前仅 `workflow_dispatch` 手动触发），按以下顺序串行执行（`Test ACR` 在自建 CI runner 上走 `.agents/scripts/run-tests.ps1` 分片执行，`Benchmark gate` 使用 `dotnet run --no-build`）：

| 步骤 | CI 命令（`gate.yml`） | 判定 |
|---|---|---|
| Build host | `dotnet build AEAssist4.sln -c Release -p:Platform=x64 -t:Rebuild` | 0 error |
| Build ACR | `dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64 -t:Rebuild` | 0 error |
| Timeline schema verify | `dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll --dir test/AEAssist4.Simulation/Schedules` | schema v4 校验通过 |
| Test ACR | `powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/run-tests.ps1 -Dll acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Release/AEAssist4.CombatRoutine.AcrTests.dll` | 分片并行全部通过 |
| Verify ACR | `dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll verify-acr --acr=BardAI --duration-sec=10` | 诗人包校验无告警 |
| Benchmark gate | `dotnet run --project acr/test/AEAssist4.CombatRoutine.Benchmarks -c Release -p:Platform=x64 --no-build -- --output artifacts/CombatRoutineBenchmarks` | 40 档每帧分配与 GC 代次达标 |

## 本机等价门禁（`tools/gate/gate-run.ps1 -Subset acr`）

日常本机验证统一跑 `tools/gate/gate-run.ps1 -Tier quick|perf|std|full -Subset acr`（与 `gate.yml` 等价，但测试改用 xUnit v3 in-process runner `dotnet <测试程序集>.dll -automated -noColor`，`Benchmark gate` 直接执行 `dotnet .../AEAssist4.CombatRoutine.Benchmarks.dll`，并按依赖关系分组并行）：

1. **串行构建**：`Build host` → `Build ACR`（均为 `-c Release -p:Platform=x64 -t:Rebuild`）。
2. **第一组并行**（仅依赖构建产物，`-Tier quick|std|full`）：`Timeline schema verify`、`Test ACR`（`dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Release/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor`）；`-Subset all` 时与 `Test host` 并行。
3. **第二组**（`-Tier std|full`）：`Verify ACR`（`verify-acr --acr=BardAI --duration-sec=10`）。
4. **第三组**（`-Tier perf|std|full`）：`-Subset host|all` 运行宿主 `Perf & GC gate`；`-Subset acr|all` 运行权威全量 `Benchmark gate`（`10000`/`100000` 帧，`dotnet acr/test/AEAssist4.CombatRoutine.Benchmarks/bin/x64/Release/AEAssist4.CombatRoutine.Benchmarks.dll --output artifacts/CombatRoutineBenchmarks`）。

- `-p:Platform=x64` 在构建与运行中不可省略，用于指向 `bin/x64/Release` 产物。

## 门禁数据与内容范围

- 时间轴校验配置位于 `acr/config/`，见 `acr/config/README.md`。
- ACR 入口包、共享库 `AEAssist4.ACR.Common`、测试、时间轴校验器，以及 `acr/openspec/` 规格均随 `acr/` 管理。项目列表见 [ACR 半边](../README.md)。
- ACR 包仅通过 `InternalsVisibleTo("AEAssist4.CombatRoutine.AcrTests")` 向 ACR 测试暴露内部成员，对宿主对象一律经 `AEAssist4.HostTestKit` 公开面访问。
