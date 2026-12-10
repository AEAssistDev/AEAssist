# ACR 半边

ACR 包半边仓库根，包含独立解决方案 `AEAssist.ACR.sln`、`Directory.Build.props`、文档（`docs/`）、数据（`config/`）与能力规格（`openspec/`）。配置为 `Debug` / `Release`，平台 `x64`。

**跨半依赖**：默认单仓形态（`UseHostProjectReferences=true`）通过 `ProjectReference` 引用宿主工程；独立构建形态传 `-p:UseHostProjectReferences=false` 并经 `HostSdkDir` / `HostFixturesDir` 指向宿主 SDK 与夹具产物。`AcrProfilesDir` 指向 `acr/config/profiles/`。

## 目录表

| 目录 | 职责 |
|---|---|
| `src/AEAssist.ACR.BardAI` | 100 级 PvE 诗人包（`BardAI.dll`）：内置 `Planning/` 规划内核、约束集候选生成 + `IPolicyProvider`（默认 `GreedyPolicy`）、策略数据 `Policy/SchedulePlan` 与 `BardPolicyParameters` |
| `src/AEAssist.ACR.MachinistAI` | 1–100 级 PvE 机工士包（`MachinistAI.dll`）：单体与 AoE 循环、倒计时起手、减伤与目标评分 |
| `src/AEAssist.ACR.WhiteMageAI` | 1–100 级 PvE 白魔法师包（`WhiteMageAI.dll`）：治疗、驱散、团减与输出 |
| `src/AEAssist.ACR.WarriorAI` | 1–100 级 PvE 战士包（`WarriorAI.dll`）：单体、AoE、兽魂、仇恨、爆发与自保 |
| `src/AEAssist4.ACR.Common` | 五个生产包共享的纯值查询与通用守卫库（`ActionReadyQuery` / `PartyQuery` / `RaidBuffQuery` / `RangedMitigationQuery` / `RoutineGuard` / `TargetQuery`），随包发布 |
| `src/AEAssist4.JobPack.Bard` | 诗人职业包（`BardAI.jobpack.dll`）：动作表、量谱模型、规则与生成事实（`Generated/Facts.g.cs`）、应对轴、动画锁档位与 `WORLD` 探针 |
| `src/AEAssist4.JobPack.Machinist` | 机工士职业包（`MachinistAI.jobpack.dll`）：动作表、量谱模型、手写事实与 AoE 复盘探针 |
| `src/AEAssist4.JobPack.WhiteMage` | 白魔法师职业包（`WhiteMageAI.jobpack.dll`）：动作表、量谱模型、事实与真机读数 |
| `src/AEAssist4.JobPack.Warrior` | 战士职业包（`WarriorAI.jobpack.dll`）：动作表、兽魂量谱、真机读数与 `WarriorJobClient.TankStance`（绑定内部 `WarriorActions.Defiance`） |
| `test/AEAssist4.CombatRoutine.AcrTests` | 四职业端到端场景、Planning 内核、数据集、死亡恢复、生命周期与 UI 接线测试 |
| `test/AEAssist4.CombatRoutine.Fidelity` | 事件级保真度、数据管道、Codegen、优先模型与自对弈测试 |
| `test/AEAssist4.CombatRoutine.Benchmarks` | 每帧分配基准（含 19 档，覆盖四职业决策热路径） |
| `tools/AEAssist4.BardAI.Trainer` | 离线训练、评估与六阶段无头验收（`ai-run` / `eval` / `search` / `solve` / `analyze` / `fidelity` / `death-recovery` / `facts-export`） |
| `tools/AEAssist4.BardAI.Research` | 离线研究搜索与截止期规划探索工具库，不随生产包发布 |
| `tools/AEAssist4.JobFacts.Codegen` | 纯 BCL 构建期生成：`facts.json` → `src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs` 与 `--verify` 校验 |
| `tools/AEAssist4.CombatRoutine.Training` | 职业无关训练与保真公共库：`Fidelity*`、`Profiles/` 与 `Host/` 训练宿主 |
| `tools/AEAssist4.CombatRoutine.DataPipeline` | 纯 BCL 数据管道：`ingest` / `facts` / `axes` / `buffs` / `audit` / `score` / `reference` / `align` |
| `tools/AEAssist4.Timeline.Validator` | 时间轴 JSON 离线校验（委托宿主 Contracts 的共享 schema v3 `TimelineDocumentValidator`） |
| `docs/` | ACR 现行参考文档，入口 `docs/README.md` |
| `config/` | 门禁阈值、搜索空间与机制 profile（`profiles/brd-research-7x-l100.json` 等），见 `config/README.md` |
| `openspec/` | ACR 能力规格：`combat-routine-ai-bard`、`combat-routine-bard-parity`、`job-pack-content` |

## 引用与输出约定

- 五个入口包（`BardAI` / `MachinistAI` / `PictomancerAI` / `WhiteMageAI` / `WarriorAI`）对宿主 DLL 一律 `Private=false`；共享库 `AEAssist4.ACR.Common` 随入口包发布。外部开源开发者可从仓库根 `templates/ExternalAcr/` 直接以 `ProjectReference` 引用宿主契约与公共库开发，并通过 `tools/package-acr-repo.ps1` 生成符合 `acr-repo.json` v1 规范的 GitHub/Gitee Release 仓库。
- 五个职业内容包（`AEAssist4.JobPack.*`）只 `Private=false` 引用宿主的 `Contracts` 与 `JobPack.Contracts`；入口包以 `Private=false` 引用对应职业包；宿主经可回收 `JobPackAssemblyLoadContext` 按目录装载/卸载 `<文件夹名>.jobpack.dll`。
- 可执行工程（`Trainer`、`Fidelity`、`Benchmarks`、`AcrTests`、`Timeline.Validator`）复制宿主运行时 DLL 至输出目录（`Private=true`）。
- 生产包输出落点：`Output/<配置>/ACR/<文件夹名>/<文件夹名>.dll`（`BardAI` / `MachinistAI` / `WhiteMageAI` / `WarriorAI`，目录名与入口程序集名一致），同目录并列 `<文件夹名>.jobpack.dll`；工具输出在 `Output/Tools/`。
- 宿主战斗夹具（`Schedules/`）经构建期复制到 `host-fixtures/` 读取，机制 profile 来自 `acr/config/profiles/`；仓库根以 `AEAssist.ACR.sln` 标识（`Host/RepositoryRoot.cs`）。
- 真机连击状态按[连击数据来源](docs/ai-acr/workflow.md#连击数据来源)接入宿主战斗帧；攻击目标准入复用宿主检查，见[攻击目标准入](docs/README.md#攻击目标准入)。

## 验证

```powershell
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Debug -p:Platform=x64
```

完整发布门禁清单见 `docs/combat-routine-release-baseline.md`。
