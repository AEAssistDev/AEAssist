# ACR 发布与门禁基线

ACR 半边（`acr/AEAssist.ACR.sln`）的构建、测试与数据门禁。宿主侧门禁与共同前提（客户端版本、Contracts ABI 信任模型、配置一致性）见 `../../docs/combat-routine-release-baseline.md`。

## 构建顺序

ACR 工程通过 `ProjectReference` 依赖宿主公共工程（宿主程序集 `Private=false`），配置仅包含 `Debug` / `Release`（平台 `x64`）。ACR 包输出到 `Output/<配置>/ACR/<包目录名>/<包目录名>.dll` 与 `<包目录名>.jobpack.dll`，工具输出到 `Output/Tools/`（与配置无关）。

```powershell
# 1) 构建宿主
dotnet build AEAssist4.sln -c Release -p:Platform=x64 -t:Rebuild

# 2) 构建 ACR（-c 必须与宿主一致）
dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64 -t:Rebuild
```

## CI 门禁流水线（`acr` job）

`.github/workflows/gate.yml` 的 `acr` job 定义本半边发布门禁（当前仅 `workflow_dispatch` 手动触发，日常门禁统一在本地跑 `tools/gate/gate-run.ps1 -Subset acr`），按顺序执行：

| 步骤 | 命令 | 判定 |
|---|---|---|
| Build host | `dotnet build AEAssist4.sln -c Release -p:Platform=x64 -t:Rebuild` | 0 error |
| Build ACR | `dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64 -t:Rebuild` | 0 error |
| Timeline schema verify | `dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll --dir test/AEAssist4.Simulation/Schedules` | schema v4 校验通过 |
| Verify ACR | `dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll verify-acr --acr=BardAI --duration-sec=10` | 诗人包校验无告警 |
| Test ACR | `dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Release/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor` | 全部通过 |
| Benchmark gate | `dotnet acr/test/AEAssist4.CombatRoutine.Benchmarks/bin/x64/Release/AEAssist4.CombatRoutine.Benchmarks.dll --output artifacts/CombatRoutineBenchmarks` | 19 档每帧分配达标 |

- `-p:Platform=x64` 在构建与运行中不可省略，用于指向 `bin/x64/Release` 产物。
- 本机串跑入口：`tools/gate/gate-run.ps1 -Subset acr`（支持 `-Tier quick|std|full`）。

## 门禁数据与内容范围

- 时间轴校验配置位于 `acr/config/`，见 `acr/config/README.md`。
- 职业包与 ACR 入口包、共享库 `AEAssist4.ACR.Common`、测试、时间轴校验器，以及 `acr/openspec/` 规格均随 `acr/` 管理。项目列表见 [ACR 半边](../README.md)。
- ACR 包仅通过 `InternalsVisibleTo("AEAssist4.CombatRoutine.AcrTests")` 向 ACR 测试暴露内部成员，对宿主对象一律经 `AEAssist4.HostTestKit` 公开面访问。
