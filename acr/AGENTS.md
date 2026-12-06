# ACR 半边

ACR 包的半边仓库根。自己的解决方案 `AEAssist.ACR.sln`、自己的 `Directory.Build.props`、自己的文档（`docs/`）、数据（`config/`）与规格（`openspec/`）。

**唯一的跨半依赖是宿主工程**：单仓形态下用 `ProjectReference` 引用仓库根 `src/`、`test/`、`tools/` 下的宿主工程（包对宿主 DLL 一律 `Private=false`，不复制进包目录）；抽仓时同一批引用换成宿主编译产物。宿主先构建，ACR 再构建。

## 目录表

| 目录 | 内容 |
|---|---|
| `src/AEAssist.ACR.BardAI` | 默认诗人包：已收纳原 `AEAssist4.CombatRoutine.Ai` 规划内核；候选由约束集生成 + `IPolicyProvider`（默认 `GreedyPolicy`）；策略数据在 `Policy/SchedulePlan` 与 `BardPolicyParameters` |
| `src/AEAssist.ACR.MachinistAI` | 1–100 级 PvE 机工士包：单体与AoE手写循环 |
| `src/AEAssist.ACR.WhiteMageAI` | 1–100 级 PvE 白魔法师包：治疗、团减与输出基线 |
| `src/AEAssist.ACR.WarriorAI` | 1–100 级有效等级 PvE 战士包：单体、AoE、兽魂、爆发与自保 |
| `src/AEAssist4.ACR.Common` | 四个生产 ACR 共享的纯值查询与通用守卫辅助库（`ActionReadyQuery` / `PartyQuery` / `RaidBuffQuery` / `RangedMitigationQuery` / `RoutineGuard` / `TargetQuery`）；随包发布，不引用宿主实现 |
| `src/AEAssist4.JobPack.Bard` | 诗人职业内容：动作表、量谱模型、规则表、事实（`Generated/Facts.g.cs`）、`WORLD` 行职业段；程序集 `BardAI.jobpack` |
| `src/AEAssist4.JobPack.Machinist` | 机工职业内容，手写事实；程序集 `MachinistAI.jobpack` |
| `src/AEAssist4.JobPack.WhiteMage` | 白魔职业动作、量谱与真机读数；程序集 `WhiteMageAI.jobpack` |
| `src/AEAssist4.JobPack.Warrior` | 战士动作、兽魂与真机读数；程序集 `WarriorAI.jobpack` |
| `test/AEAssist4.CombatRoutine.AcrTests` | 诗人/机工/白魔/战士场景、Planning、生命周期与 UI 接线 |
| `test/AEAssist4.CombatRoutine.Fidelity` | 事件级保真度、数据管道门禁、Codegen smoke、ACR 边界测试 |
| `test/AEAssist4.CombatRoutine.Benchmarks` | 发布门禁的每帧分配基准 |
| `tools/AEAssist4.BardAI.Trainer` | 离线训练与评估（episode / scenario / KPI / 保真 / 死亡恢复 / FFLogs），含 `facts-export` |
| `tools/AEAssist4.BardAI.Research` | 从原规划内核剥离的离线研究搜索与截止期规划探索工具库，不随生产包发布 |
| `tools/AEAssist4.JobFacts.Codegen` | 构建期生成：`facts.json` → `src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs`（`--verify` 逐字节对）；只认 JSON，不引用业务程序集 |
| `tools/AEAssist4.CombatRoutine.Training` | 通用训练库：保真测量/对齐/认证、职业 profile，以及 `Host/` 训练宿主与仓库根 |
| `tools/AEAssist4.CombatRoutine.DataPipeline` | 数据管道（纯 BCL）：`axes` / `buffs` / `facts` / `audit` / `score` / `ingest` / `reference` |
| `tools/AEAssist4.Timeline.Validator` | 时间轴离线校验（委托宿主 Contracts 的共享 schema v3 `TimelineDocumentValidator`） |
| `docs/` | ACR 文档，入口 `docs/README.md`；外部资料与 ACR 架构图 |
| `config/` | 门禁数据：`thresholds-7.5.json`、`fidelity-thresholds.json`、`kpi-deviation-ledger.json`、`fflogs-top20.json` |
| `openspec/` | ACR 能力规格：`specs/` 下的 `combat-routine-ai-bard`、`combat-routine-bard-parity`、`job-pack-content` |

## 引用与输出

- 4 个入口包（`BardAI`、`MachinistAI`、`WhiteMageAI`、`WarriorAI`）对宿主 DLL 一律 `Private=false`：运行期由宿主提供同一份 `Contracts` / `JobPack.Contracts` / `ImGuiEx`；共享库 `AEAssist4.ACR.Common` 随入口包发布。
- 4 个职业内容包（`AEAssist4.JobPack.*`）只 `Private=false` 引用宿主的 `Contracts` 与 `JobPack.Contracts`，由各自的入口包 `Private=false` 引用；宿主经可回收 `JobPackAssemblyLoadContext` 流式装载/热重载职业包；事实（`BardJobFacts` / `MachinistJobFacts` / `Generated/Facts.g.cs` 等）住在各自包内。
- ACR 的可执行工程（Trainer、Fidelity、Benchmarks、AcrTests、Timeline.Validator）把宿主 DLL 复制进自己的输出目录（默认 `Private=true`），否则独立跑不起来。
- 包输出落点是宿主仓根的 `Output/<配置>/ACR/<文件夹名>/<文件夹名>.dll`（`BardAI` / `MachinistAI` / `WhiteMageAI` / `WarriorAI`，宿主按文件夹名 + 同名 dll 找入口，两者必须一致）；职业内容是同目录的 `<文件夹名>.jobpack.dll`，`JobPackCatalog` 按这个文件名装载；工具输出在 `Output/Tools/`。
- 宿主夹具（`Profiles/`、`Schedules/`）从 `host-fixtures/` 读，不读宿主源码目录；仓库根以 `AEAssist.ACR.sln` 为标记（`Host/RepositoryRoot.cs`）。
- 真机连击状态按[连击数据来源](docs/ai-acr/workflow.md#连击数据来源)接入宿主战斗帧。
- 所有 ACR 按[攻击目标准入规范](docs/README.md#攻击目标准入)复用宿主检查。职业策略不要重复判定目标可攻击性。

## 验证

```powershell
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Debug -p:Platform=x64
```

门禁清单与拆仓注意（含 `facts-export` 跨半循环）见 `docs/combat-routine-release-baseline.md`。
