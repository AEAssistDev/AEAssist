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

`.github/workflows/gate.yml` 的 `acr` job 定义本半边发布门禁，按顺序执行：

| 步骤 | 命令 | 判定 |
|---|---|---|
| Build host | `dotnet build AEAssist4.sln -c Release -p:Platform=x64 -t:Rebuild` | 0 error |
| Build ACR | `dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64 -t:Rebuild` | 0 error |
| Timeline schema verify | `dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll --dir test/AEAssist4.Simulation/Schedules` | schema v3 校验通过 |
| Facts export | `dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll facts-export --out=artifacts/codegen/facts.json` | 导出只读动作表 |
| Codegen verify | `dotnet Output/Tools/JobFacts.Codegen/AEAssist4.JobFacts.Codegen.dll --verify --in=artifacts/codegen/facts.json --out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs` | 逐字节一致 |
| KPI read-only | `dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi --allow-research --suite=reference --thresholds=acr/config/thresholds-7.5.json --json=artifacts/reports/kpi/ci.json` | 只读报告 |
| Gate summary | `tools/gate/Summarize-Gate.ps1`（`GATE_NO_FAIL=1`） | 汇总 KPI JSON |
| Test ACR | `dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Release -p:Platform=x64 --no-build` | 全部通过 |
| Fidelity | `dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Release -p:Platform=x64 --no-build` | 全部通过 |
| AI run | `dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll ai-run --config=Release` | 诗人六阶段端到端无头验收 |
| Benchmark gate | `dotnet run --project acr/test/AEAssist4.CombatRoutine.Benchmarks -c Release -p:Platform=x64 --no-build -- --output artifacts/CombatRoutineBenchmarks` | 19 档每帧分配达标 |

- `-p:Platform=x64` 在 `--no-build` 测试中不可省略，用于指向 `bin/x64/Release` 产物。
- 本机串跑入口：`artifacts/gate-run.ps1 -Subset acr`（支持 `-Tier quick|std|full`）。

## Facts 导出与生成契约

- `AEAssist4.BardAI.Trainer` 的 `facts-export` 只读职业包动作表并输出 `artifacts/codegen/facts.json`。
- `AEAssist4.JobFacts.Codegen` 消费该 JSON 生成或校验 `acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs`。
- 门禁顺序固定为先 `facts-export`、后 `Codegen --verify`。路径按 `AEAssist.ACR.sln` 根定位（`FactsCodegen.Root()`）。

## 门禁数据与内容范围

- 门禁配置文件位于 `acr/config/`：`thresholds-7.5.json`（相对门槛）、`fidelity-thresholds.json`、`kpi-deviation-ledger.json`、`fflogs-top20.json` 与搜索空间配置 `search-space*.json`。
- 四个职业包（`JobPack.Bard` / `JobPack.Machinist` / `JobPack.Warrior` / `JobPack.WhiteMage`）、四个 ACR 入口包（`BardAI` / `MachinistAI` / `WarriorAI` / `WhiteMageAI`）、共享库 `AEAssist4.ACR.Common`、三套测试工程、六个离线工具工程及 `acr/openspec/` 规格均随 `acr/` 管理。
- ACR 包与 Trainer 仅通过 `InternalsVisibleTo("AEAssist4.CombatRoutine.AcrTests")` 向 ACR 测试暴露内部成员，对宿主对象一律经 `AEAssist4.HostTestKit` 公开面访问。
