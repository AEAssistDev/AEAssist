# ACR 发布与门禁基线

ACR 半边自己的门禁。宿主发布流程在宿主仓的 `docs/combat-routine-release-baseline.md`；两边共同的部分（客户端版本、Contracts ABI 的信任模型、包与宿主配置一致性）只看那一份，这里不重复。

## 构建顺序

ACR 的所有工程都只依赖宿主公共面（单仓里是 `ProjectReference`，抽仓后改为对宿主编译产物的引用），所以顺序是硬的：

```powershell
# 1) 宿主先构建：它是 ACR ProjectReference 的提供方
dotnet build AEAssist4.sln -c Release -p:Platform=x64

# 2) ACR 构建：包落点 Output/<配置>/ACR/<文件夹名>/<文件夹名>.dll（宿主按文件夹名 + 同名 dll 找入口；
#    这里的 -c 必须与第 1 步一致，宿主只认同配置的 ACR 目录）
dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64
```

宿主没构建时 ACR 的 `ProjectReference` 会直接编译失败，不会静默产出一半。

## 测试

```powershell
# 场景、生命周期与策略（诗人 + 机工）
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Release -p:Platform=x64

# 事件级保真度、数据管道、Codegen smoke 与 ACR 边界
dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Release -p:Platform=x64
```

ACR 包与 Trainer 的 `AssemblyInfo.cs` 用 `InternalsVisibleTo("AEAssist4.CombatRoutine.AcrTests")`；宿主对象一律经 `HostTestKit` 的公开面。

## 性能与数据门禁

```powershell
# 每帧分配基准（超基线即 exit 1，只比分配不比耗时）
dotnet run --project acr/test/AEAssist4.CombatRoutine.Benchmarks -c Release -- --output artifacts/CombatRoutineBenchmarks

# KPI 只读门禁：阈值与 ledger 在本半边的 acr/config/
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi --suite=reference --thresholds=acr/config/thresholds-7.5.json
```

门禁数据全部在 `acr/config/`：`thresholds-7.5.json`（相对门槛）、`fidelity-thresholds.json`、`kpi-deviation-ledger.json`（逐场 ledger）与 `fflogs-top20.json`（参考清单的来源）。它们不再住在宿主仓的 `config/`。

## CI 里本半边那一条

`.github/workflows/gate.yml` 的 `acr` job 就是本半边的门禁：`Build host`（单仓形态下先编宿主；抽仓后换成宿主 SDK 产物）→ `Build ACR` → `Facts export` → `Codegen verify` → `KPI read-only` → `Test ACR` → `Fidelity` → `AI run` → `Benchmark gate`。**没有实验配置构建**：本半边只声明 `Debug;Release`（`acr/Directory.Build.props` 的 `<Configurations>`），`-c Experimental` 在 ACR sln 上是无效配置，第 9 条只存在于宿主那条 job。本机等价物是 `artifacts/gate-run.ps1 -Subset acr`（`-Tier quick|std|full` 仍管测多深）。抽仓时这一整个 job 的步骤跟着 `acr/` 走，宿主那一条 `host` job 不需要任何改动。命令与取舍的权威清单在宿主 `docs/combat-routine-release-baseline.md` 的「CI」一节。

## facts 的归属（已闭环）

`facts-export` 由 Trainer 产出 `artifacts/codegen/facts.json`，`acr/tools/AEAssist4.JobFacts.Codegen` 消费它并写回 `acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs`（默认输出见 `acr/tools/AEAssist4.JobFacts.Codegen/FactsCodegen.cs:18`）。**导出与生成都在本半边**，宿主的 `AEAssist4.sln` 里没有这两个工程，也没有任何步骤写 ACR 源码：

- 门禁顺序：先 `facts-export`，再 `Codegen --verify`，顺序不能反（`--verify` 读前者写出的 JSON）。
- 拆仓之后：这一对步骤跟着 `acr/` 走，不需要换方向、也不会成环。
- 默认路径按 `AEAssist.ACR.sln` 定位（`FactsCodegen.Root()`）；单仓形态下 `artifacts/` 落在宿主仓根，独立成仓后落在 ACR 仓根——同一份代码，两种落点。

## 独立成仓的清单

搬 `acr/` 时需要一起带走的东西：本目录的文档与图、`acr/config/` 四份数据、`acr/openspec/` 两个能力规格、`acr/Directory.Build.props`。单仓里 ACR 用 `ProjectReference` 依赖宿主；抽仓时把这批引用换成宿主编译产物（`Contracts` / `JobPack.Contracts` / `ImGuiEx` / `Simulation` / `Simulator` / `HostTestKit` 的 DLL 与夹具），以及 `Output/<配置>/ACR/` 的安装落点。`JobPack.Bard` 与 `JobPack.Machinist` 两个职业包本就属于本半边，随 `acr/` 一起走。
