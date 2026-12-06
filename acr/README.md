# ACR 半边

这里是诗人、机工士、白魔法师和战士 ACR 包的半边。它与宿主（本仓根目录的 `AEAssist4.sln`）共用同一个仓库，但按可整体抽出的形状组织：自己的解决方案 `AEAssist.ACR.sln`、自己的 `Directory.Build.props`、自己的文档、契约、测试与数据。

**唯一的跨半依赖是宿主工程**：单仓形态下用 `ProjectReference` 引用宿主的 `src/`、`test/` 工程（`Contracts`、`JobPack.Contracts`、`ImGuiEx`、`Simulation`、`Simulator.Mocks`、`Simulator`、`HostTestKit`、分析器），包对宿主 DLL 一律 `Private=false`。不读宿主源码，也不把宿主 DLL 复制进包目录；抽仓时整批换成对宿主编译产物的引用。职业内容（动作表、量谱、事实）在本半边的 `src/AEAssist4.JobPack.*` 4 个职业包里。

## 目录

| 目录 | 内容 |
|---|---|
| `acr/src/AEAssist.ACR.BardAI` | 默认诗人包（已收纳原规划内核） |
| `acr/src/AEAssist.ACR.MachinistAI` | 机工士包 |
| `acr/src/AEAssist.ACR.WhiteMageAI` | [白魔法师 PvE 治疗与输出](docs/ai-acr/white-mage-baseline.md) |
| `acr/src/AEAssist.ACR.WarriorAI` | [战士 PvE 输出与减伤](docs/ai-acr/warrior-baseline.md) |
| `acr/src/AEAssist4.ACR.Common` | 四个生产 ACR 共享的纯值查询与通用守卫库（随包发布） |
| `acr/src/AEAssist4.JobPack.Bard` | 诗人职业内容包（`BardAI.jobpack`） |
| `acr/src/AEAssist4.JobPack.Machinist` | 机工士职业内容包（`MachinistAI.jobpack`） |
| `acr/src/AEAssist4.JobPack.WhiteMage` | 白魔法师职业内容包（`WhiteMageAI.jobpack`） |
| `acr/src/AEAssist4.JobPack.Warrior` | 战士职业内容包（`WarriorAI.jobpack`） |
| `acr/test/AEAssist4.CombatRoutine.AcrTests` | 职业场景、生命周期与策略 |
| `acr/test/AEAssist4.CombatRoutine.Fidelity` | 事件级保真度与数据管道门禁 |
| `acr/test/AEAssist4.CombatRoutine.Benchmarks` | 每帧分配基准 |
| `acr/tools/AEAssist4.BardAI.Trainer` | 离线训练与评估 |
| `acr/tools/AEAssist4.BardAI.Research` | 从原规划内核剥离的离线研究搜索与截止期规划探索工具库 |
| `acr/tools/AEAssist4.CombatRoutine.Training` | 通用训练库与训练宿主 |
| `acr/tools/AEAssist4.CombatRoutine.DataPipeline` | 数据管道（纯 BCL） |
| `acr/tools/AEAssist4.JobFacts.Codegen` | 职业事实代码生成器（`facts.json` → `Facts.g.cs`） |
| `acr/tools/AEAssist4.Timeline.Validator` | 时间轴离线校验（委托共享 schema v3 `TimelineDocumentValidator`） |
| `acr/docs/` | ACR 文档入口 `README.md`：AI 诗人、契约、门禁与外部资料 |
| `acr/config/` | ACR 门禁与数据管道的数据：`thresholds-7.5.json`、`fidelity-thresholds.json`、`kpi-deviation-ledger.json`、`fflogs-top20.json` |
| `acr/openspec/` | ACR 侧能力规格 |

## 构建

先构建宿主（ACR 的 `ProjectReference` 需要宿主编译产物与 `Output/` 落点），再构建 ACR：

```powershell
dotnet build AEAssist4.sln -c Debug -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
```

ACR 包的输出落点是宿主仓根的 `Output/<配置>/ACR/<文件夹名>/<文件夹名>.dll`（`BardAI`、`MachinistAI`、`WhiteMageAI`、`WarriorAI` 四个目录，各自同目录附带 `<文件夹名>.jobpack.dll`）；宿主按「文件夹名 + 同名 dll」找入口，所以目录名与入口程序集名必须一致。工具输出在 `Output/Tools/`。

## 测试与门禁

```powershell
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Debug -p:Platform=x64
```

ACR 包与训练器的 `AssemblyInfo.cs` 用 `InternalsVisibleTo("AEAssist4.CombatRoutine.AcrTests")`（训练器另有 `AEAssist4.CombatRoutine.Fidelity`）；宿主侧源码一律通过 `HostTestKit` 的公开面访问。

独立成仓时只需要把宿主 SDK 换成宿主发布物，`acr/` 这一整棵树即可搬走。
