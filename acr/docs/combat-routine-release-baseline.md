# ACR 发布与门禁基线

ACR 半边自己的门禁。宿主发布流程在宿主仓的 `docs/combat-routine-release-baseline.md`；两边共同的部分（客户端版本、Contracts ABI 的信任模型、包与宿主配置一致性）只看那一份，这里不重复。

## 构建顺序

ACR 的所有工程都只依赖宿主公共面（单仓里是 `ProjectReference`，抽仓后改为对宿主编译产物的引用），所以顺序是硬的：

```powershell
# 1) 宿主先构建：它是 ACR ProjectReference 的提供方
dotnet build AEAssist4.sln -c Release -p:Platform=x64

# 2) ACR 构建：包落点仍是宿主仓根的 Output/ACR/<文件夹名>/<文件夹名>.dll（宿主按文件夹名 + 同名 dll 找入口）
dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64
```

宿主没构建时 ACR 的 `ProjectReference` 会直接编译失败，不会静默产出一半。

## 测试

```powershell
# 场景、生命周期、策略与 ACR 文档网（诗人 + 机工）
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Release -p:Platform=x64

# 事件级保真度、数据管道、Codegen smoke 与 ACR 边界
dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Release -p:Platform=x64
```

ACR 包与 Trainer 的 `AssemblyInfo.cs` 用 `InternalsVisibleTo("AEAssist4.CombatRoutine.AcrTests")`；宿主对象一律经 `HostTestKit` 的公开面。

## 性能与数据门禁

```powershell
# 每帧分配基准（超基线即 exit 1，只比分配不比耗时）
dotnet run --project acr/test/AEAssist4.CombatRoutine.Benchmarks -c Release -- --output artifacts/CombatRoutineBenchmarks

# KPI 只读门禁：阈值与账本在本半边的 acr/config/
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi --suite=reference --thresholds=acr/config/thresholds-7.5.json
```

门禁数据全部在 `acr/config/`：`thresholds-7.5.json`（相对门槛）、`fidelity-thresholds.json`、`kpi-deviation-ledger.json`（逐场账本）与 `fflogs-top20.json`（参考清单的来源）。它们不再住在宿主仓的 `config/`。

## facts 的跨半循环（拆仓时的已知点）

`facts-export` 由 ACR 的 Trainer 产出 `artifacts/codegen/facts.json`，宿主的 `AEAssist4.JobFacts.Codegen` 消费它并写回本半边的 `acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs`（默认输出，见 `tools/AEAssist4.JobFacts.Codegen/FactsCodegen.cs:12`）。生成器留在宿主侧、产物在 ACR 侧，同一次门禁里要跨两半：

- 本仓阶段：CI 先跑 Trainer 的 `facts-export`，再跑 `Codegen --verify`，顺序不能反。
- 拆仓之后：`facts-export` 要么挪进宿主，要么改成「ACR 只读校验已提交的 `facts.json`」，否则两边 CI 会成环。

## 独立成仓的清单

搬 `acr/` 时需要一起带走的东西：本目录的文档与图、`acr/config/` 四份数据、`acr/openspec/` 两个能力规格、`acr/Directory.Build.props`。单仓里 ACR 用 `ProjectReference` 依赖宿主；抽仓时把这批引用换成宿主编译产物（`Contracts` / `JobPack.Contracts` / `ImGuiEx` / `Simulation` / `Simulator` / `HostTestKit` 的 DLL 与夹具），以及 `Output/ACR/` 的安装落点。`JobPack.Bard` 与 `JobPack.Machinist` 两个职业包本就属于本半边，随 `acr/` 一起走。
