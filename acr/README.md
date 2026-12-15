# ACR 半边

本目录承载生产 ACR 包及配套时间轴校验、基准与自动化测试，独立组织为 `AEAssist.ACR.sln` 与 `Directory.Build.props`。职业事实（动作表、量谱模型）不在这里，见宿主 `src/AEAssist4.Jobs/`。

`acr/` 下全部 `.csproj` 无条件通过 `<ProjectReference>` 引用宿主工程；生产入口包对宿主 DLL（`AEAssist4.CombatRoutine.Contracts` / `AEAssist4.Jobs`）一律 `Private=false`（不复制进包目录）。`AcrTests.csproj` 支持经 `HostFixturesDir` 覆盖宿主战斗夹具目录；生产 ACR 工程均启用 `GenerateTimelineApiDocs=true`，编译期在包输出目录自动生成 `timeline-api.md` 与 `timeline-api.json`（与 `<文件夹名>.dll` 同级）。

## 目录

| 目录 | 说明 |
|---|---|
| `acr/src/AEAssist.ACR.BardAI` | [100 级 PvE 诗人包](docs/ai-acr/bard-baseline.md) |
| `acr/src/AEAssist.ACR.MachinistAI` | [1–100 级 PvE 机工士包](docs/ai-acr/machinist-baseline.md) |
| `acr/src/AEAssist.ACR.PictomancerAI` | [1–100 级 PvE 绘灵法师包](docs/ai-acr/pictomancer-baseline.md) |
| `acr/src/AEAssist.ACR.WhiteMageAI` | [1–100 级 PvE 白魔法师包](docs/ai-acr/white-mage-baseline.md) |
| `acr/src/AEAssist.ACR.WarriorAI` | [1–100 级 PvE 战士包](docs/ai-acr/warrior-baseline.md) |
| `acr/src/AEAssist.ACR.PaladinAI` / `DarkKnightAI` / `GunbreakerAI` | 1–100 级 PvE 骑士/暗黑骑士/绝枪战士坦克包 |
| `acr/src/AEAssist.ACR.ScholarAI` / `AstrologianAI` / `SageAI` | 1–100 级 PvE 学者/占星术士/贤者治疗包 |
| `acr/src/AEAssist.ACR.DancerAI` / `BlackMageAI` / `SummonerAI` / `RedMageAI` | 1–100 级 PvE 舞者/黑魔法师/召唤师/赤魔法师包 |
| `acr/src/AEAssist.ACR.MonkAI` / `DragoonAI` / `NinjaAI` / `SamuraiAI` / `ReaperAI` / `ViperAI` | 1–100 级 PvE 武僧/龙骑士/忍者/武士/钐镰客/蝰蛇剑士近战包 |
| `acr/src/AEAssist.ACR.BlueMageAI` / `BeastmasterAI` | 限定职业策略包：青魔法师（1–80 级）与驯兽师（1–50 级） |
| `acr/src/AEAssist4.ACR.Common` | 生产包共享的纯值查询与通用守卫库（随包发布） |
| `acr/test/AEAssist4.CombatRoutine.AcrTests` | 职业场景、纯优先级规则、生命周期、时间轴与 UI 接线测试 |
| `acr/test/AEAssist4.CombatRoutine.Benchmarks` | 每帧分配基准（40 档，覆盖全部 23 个职业决策热路径与 17 档公共调度/高密度场景） |
| `acr/tools/AEAssist4.Timeline.Validator` | 时间轴 JSON 离线校验与无头 ACR 验证（委托共享 schema v4 `TimelineDocumentValidator`） |
| `acr/docs/` | ACR 现行文档，入口 `docs/README.md` |
| `acr/config/` | 职业能力档案与高难时间轴配置，见 `config/README.md` |
| `acr/openspec/` | ACR 侧能力规格 |

## 构建

先构建宿主（提供宿主编译产物与 `Output/` 落点），再构建 ACR（仅支持 `Debug` / `Release`，平台 `x64`）：

```powershell
dotnet build AEAssist4.sln -c Debug -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
```

生产包输出落点为 `Output/<配置>/ACR/<文件夹名>/<文件夹名>.dll`。宿主按「文件夹名 + 同名 dll」发现入口。工具输出在 `Output/Tools/`。

## 测试与门禁

```powershell
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Debug/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor
```

ACR 包通过 `InternalsVisibleTo` 向 `AEAssist4.CombatRoutine.AcrTests` 开放内部成员；测试对宿主侧统一经 `HostTestKit` 公开面访问。
