# ACR 半边

本目录承载生产 ACR、对应职业内容包及配套训练、测试和数据工具，独立组织为 `AEAssist.ACR.sln` 与 `Directory.Build.props`。

单仓形态默认启用 `UseHostProjectReferences=true`，经 `ProjectReference` 引用宿主工程；独立构建形态传 `-p:UseHostProjectReferences=false` 并指定 `HostSdkDir` 与 `HostFixturesDir` 指向宿主编译产物与夹具。生产包对宿主 DLL 一律 `Private=false`。

## 目录

| 目录 | 说明 |
|---|---|
| `acr/src/AEAssist.ACR.BardAI` | 100 级 PvE 诗人包 |
| `acr/src/AEAssist.ACR.MachinistAI` | [1–100 级 PvE 机工士包](docs/ai-acr/machinist-baseline.md) |
| `acr/src/AEAssist.ACR.PictomancerAI` | [1–100 级 PvE 绘灵法师包](docs/ai-acr/pictomancer-baseline.md) |
| `acr/src/AEAssist.ACR.WhiteMageAI` | [1–100 级 PvE 白魔法师包](docs/ai-acr/white-mage-baseline.md) |
| `acr/src/AEAssist.ACR.WarriorAI` | [1–100 级 PvE 战士包](docs/ai-acr/warrior-baseline.md) |
| `acr/src/AEAssist4.ACR.Common` | 生产包共享的纯值查询与通用守卫库（随包发布） |
| `acr/src/AEAssist4.JobPack.Bard` | 诗人职业内容包（`BardAI.jobpack`） |
| `acr/src/AEAssist4.JobPack.Machinist` | 机工士职业内容包（`MachinistAI.jobpack`） |
| `acr/src/AEAssist4.JobPack.Pictomancer` | 绘灵法师职业内容包（`PictomancerAI.jobpack`） |
| `acr/src/AEAssist4.JobPack.WhiteMage` | 白魔法师职业内容包（`WhiteMageAI.jobpack`） |
| `acr/src/AEAssist4.JobPack.Warrior` | 战士职业内容包（`WarriorAI.jobpack`） |
| `acr/test/AEAssist4.CombatRoutine.AcrTests` | 职业场景、Planning 内核、生命周期与 UI 接线测试 |
| `acr/test/AEAssist4.CombatRoutine.Fidelity` | 事件级保真度与数据管道测试 |
| `acr/test/AEAssist4.CombatRoutine.Benchmarks` | 每帧分配基准（19 档，含四职业决策热路径） |
| `acr/tools/AEAssist4.BardAI.Trainer` | 离线训练、评估与六阶段无头验收（`ai-run`） |
| `acr/tools/AEAssist4.BardAI.Research` | 离线研究搜索与截止期规划探索工具库 |
| `acr/tools/AEAssist4.CombatRoutine.Training` | 职业无关训练与保真公共库及 `Host/` 训练宿主 |
| `acr/tools/AEAssist4.CombatRoutine.DataPipeline` | 纯 BCL 数据管道 |
| `acr/tools/AEAssist4.JobFacts.Codegen` | 职业事实代码生成器（`facts.json` → `Facts.g.cs`） |
| `acr/tools/AEAssist4.Timeline.Validator` | 时间轴 JSON 离线校验（委托共享 schema v4 `TimelineDocumentValidator`） |
| `acr/docs/` | ACR 现行文档，入口 `docs/README.md` |
| `acr/config/` | 门禁阈值、搜索空间与机制 profile，见 `config/README.md` |
| `acr/openspec/` | ACR 侧能力规格 |

## 构建

先构建宿主（提供宿主编译产物与 `Output/` 落点），再构建 ACR（仅支持 `Debug` / `Release`，平台 `x64`）：

```powershell
dotnet build AEAssist4.sln -c Debug -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
```

生产包输出落点为 `Output/<配置>/ACR/<文件夹名>/<文件夹名>.dll`，同目录附带 `<文件夹名>.jobpack.dll`。宿主按「文件夹名 + 同名 dll」发现入口。工具输出在 `Output/Tools/`。

## 测试与门禁

```powershell
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Debug -p:Platform=x64
```

ACR 包与训练器通过 `InternalsVisibleTo` 向 `AEAssist4.CombatRoutine.AcrTests`（训练器同时向 `AEAssist4.CombatRoutine.Fidelity`）开放内部成员；测试对宿主侧统一经 `HostTestKit` 公开面访问。
