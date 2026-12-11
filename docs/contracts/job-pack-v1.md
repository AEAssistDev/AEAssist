# 职业包 ABI 契约（job-pack v1）

本文定义宿主与职业内容包之间的 ABI：`IJobPack`、`IJobWorld`、`IJobClient`、`IJobGaugeSource`、`IJobSimulationHooks`、`JobGaugeModel` 与装载/降级协议。五个生产职业（诗人、机工士、绘灵法师、白魔法师、战士）的动作表、量谱模型、事实与探针字段均在各自职业包内，宿主不认识具体职业。修改本 ABI 成员时须同步全部职业包、`test/AEAssist4.HostTestKit/TestJobPack.cs` 与本文。

## 落点与装载

```text
src/AEAssist4.JobPack.Contracts/               ABI 工程（命名空间 AEAssist4.JobPack；零 Core/Simulation/Dalamud 依赖）
acr/src/AEAssist4.JobPack.Bard/                程序集 BardAI.jobpack
acr/src/AEAssist4.JobPack.Machinist/           程序集 MachinistAI.jobpack
acr/src/AEAssist4.JobPack.Pictomancer/         程序集 PictomancerAI.jobpack
acr/src/AEAssist4.JobPack.WhiteMage/           程序集 WhiteMageAI.jobpack
acr/src/AEAssist4.JobPack.Warrior/             程序集 WarriorAI.jobpack

Output/<配置>/ACR/<包目录名>/<包目录名>.dll          ACR 入口程序集（RotationManager 加载）
Output/<配置>/ACR/<包目录名>/<包目录名>.jobpack.dll  职业包程序集（JobPackCatalog 加载）
```

- 职业包 DLL 必须命名为 `<包目录名>.jobpack.dll`（`JobPackCatalog.Suffix`），以 `Private=false` 引用 `CombatRoutine.Contracts` 与 `JobPack.Contracts`，运行期复用宿主默认加载上下文中的契约类型身份。
- 宿主在启动（`CoreEntry`）、`RotationManager.ReloadAll` 与单包 `RotationManager.Reload(folderName)` 时通过 `JobPackCatalog`（`src/AEAssist4/Framework/JobPack/JobPackCatalog.cs`）加载或刷新职业包。
- 每个包目录拥有独立可回收 `JobPackAssemblyLoadContext`（`LoadFromStream` 流式加载 DLL 与可选 PDB，不锁盘）。刷新或删除目录时先调用 `JobPackRegistry.Unregister` 注销映射并执行 `alc.Unload()`，再流式加载新代次；入口 ALC 通过 `JobPackCatalog.TryResolvePackAssembly` 按目录复用同代次职业包程序集。
- **装载期自洽门**：`JobPackCatalog.TryRegister` 调用 `pack.World.CreateGaugeModel().Kind` 校验与 `pack.GaugeKind` 一致；不匹配时记录告警并跳过注册。

## `IJobPack`

定义于 `src/AEAssist4.JobPack.Contracts/JobPackContracts.cs`：

| 成员 | 语义 | 消费方 |
|---|---|---|
| `Id` | 稳定包标识 | `JobPackCatalog` 加载/卸载日志与 `JobPackRegistry.Unregister` |
| `Job` | 对应 `JobId` | `JobPackRegistry.For(JobId)` 主键；`JobGaugeMapping`、`WorldProbe`、`FrameworkActionDecision`、`SimulatedCombatWorld` |
| `GaugeKind` | 对应 `JobGaugeKind` | `JobPackRegistry.ForGauge(JobGaugeKind)` 次键；`CombatFramePublisher`、`TimelineConditionEvaluator`、`PlayerStatsDebugStateProvider` |
| `FactsHash` | 职业事实 SHA-256（64 位十六进制） | 宿主运行期不校验；由 `AcrTests` 中的职业事实哈希一致性测试校验 |
| `World` | `IJobWorld` 实例 | `SimulatedCombatWorld` 与 ACR 测试 |
| `Client` | `IJobClient` 实例 | 框架层（量谱、钳位诊断、探针、时间轴、统计面板、自动盾姿） |

## `IJobWorld`

定义于 `src/AEAssist4.JobPack.Contracts/IJobWorld.cs`（仅用于模拟世界与保真测试，不参与真机施法）：

| 成员 | 语义 |
|---|---|
| `Actions` / `ActionsForLevel(byte level)` | 完整动作表 / 按等级过滤的动作表（`SimulatedActionSpec`） |
| `Potion` | 该职业爆发药规格（可为 `null`） |
| `Timing` | `JobWorldTiming`：GCD 复唱（默认 2500）、复唱组（57）、DoT 间隔（3000）、默认动画锁（600）、`HasteStatusId` 与 `HasteMultiplier`（默认 1f）；世界在 setup 阶段读取一次 |
| `GaugeRules` | 量谱累积规则（`SimulatedGaugeRule`） |
| `DamageModifiers` / `RateModifiers` | 增伤与暴直率修正 |
| `PotencyScalings` / `LinearPotencyScalings` / `HitScalings` | 分档威力、线性威力与命中段数表 |
| `CreateGaugeModel()` | 每次调用新建一份 `JobGaugeModel`（每世界独立实例） |
| `TryReadGaugeField(in JobGaugePayload, SimulatedGaugeFieldId, out int)` | 纯值读取指定载荷中的字段（不触碰可变模型） |
| `TryGetActionId(string catalogKey, out uint? actionId)` | 目录 key → 动作 ID 映射 |
| `SimulationHooks` | 可选 `IJobSimulationHooks?`（默认 `null`）：提供 `EvaluateCondition`、`ApplyAfterAction`、`AdjustPotency`、`AdjustRecastMs` |
| `CustomGaugeFields` | 可选 `IReadOnlyList<CustomGaugeFieldMetadata>`（默认空表）：声明职业包自管槽位（`Slot`、`Name`、`MinValue`、`MaxValue`），无需扩展封闭枚举 |

## `IJobClient`

定义于 `src/AEAssist4.JobPack.Contracts/IJobClient.cs`：

| 成员 | 语义 | 消费方 |
|---|---|---|
| `TryReadGauge(IJobGaugeSource, out JobGaugePayload)` | 从宿主 22 个 typed 原始量谱属性构建 `JobGaugePayload` | `JobGaugeMapping.TryBuildCore`（优先于宿主兜底） |
| `GaugeBounds` | `IReadOnlyList<JobGaugeBound>`（`FieldId`、`Field`、`Max`） | `CombatFramePublisher` 钳位诊断（越界记录 `GaugeAnomaly`，不拦帧） |
| `CreateProbeTracker()` | 为单个 `WorldProbe` 创建独立 `IJobProbeTracker` | `WorldProbe` |
| `TryReadTimelineField(in JobGaugePayload, string field, out long value)` | 解释时间轴 `jobGauge` 不透明字段名 | `TimelineConditionEvaluator` |
| `StatsDebugFields` | `IReadOnlyList<JobStatsDebugField>`（`Key` + 读取委托） | `PlayerStatsDebugStateProvider` |
| `TankStance` | 可选 `(uint ActionId, uint StatusId)?`（默认 `null`） | `FrameworkActionDecision.SelectTankStance`（无包时回落宿主基础职业表） |

## 无状态约束

`IJobPack`、`IJobWorld`、`IJobClient` 均为单例，**禁止持有可变实例字段或跨会话可变静态状态**。合法跨帧状态落点仅两处：

1. `JobGaugeModel`（`src/AEAssist4.JobPack.Contracts/JobGaugeModel.cs`）：每世界实例独立持有，`Clone()` 用于世界分叉。支持 `TimeScope`（`None`/`Timers`）、`TimersRequireCombat`、`MinimumTimerLevel`、`ActionSpeedMultiplier`、`TryTakeRecastAdvance` 与自定义槽位 `TryReadCustomField`/`TryWriteCustomField`。
2. `IJobProbeTracker`（`src/AEAssist4.JobPack.Contracts/IJobProbeTracker.cs`）：每 `WorldProbe` 实例独立持有；另提供默认 `HasChargePool(uint actionId) => false` 供 `WORLD use` 判断单层充能池。

## 量谱映射方向

```text
游戏内存 ──► IMemApiJobGauge : IJobGaugeSource (22 个 typed 属性)
                    │
                    ▼
    IJobClient.TryReadGauge(source, out JobGaugePayload)   ← 职业包优先
                    │ (返回 false 或未注册包时)
                    ▼
    JobGaugeMapping 非包兜底分支 (PayloadSchemaVersion = 1)
```

`JobGaugeMapping.TryBuildCore`（`src/AEAssist4/Framework/MemApi/JobGaugeMapping.cs`）先查 `JobPackRegistry.For(job)`；诗人、机工士、白魔法师无宿主分支，其余 19 个带量谱战斗职业（含战士、绘灵法师、驯兽师）保留宿主无包兜底分支。

## `WORLD` 探针行与时间轴条件

- **`WORLD` 骨架**：职业中立格式原语统一在 `JobProbeLines`（`src/AEAssist4.JobPack.Contracts/JobProbeLines.cs`），行首 `WORLD <kind> | t=<ms>`，`AppendGauge` 仅输出 `gauge=<Kind>`。`WorldProbe` 在首帧或量谱种类变化时输出种类行；若同帧职业包 tracker 已输出 `gauge` 通道则不重复补打。
- **时间轴条件**：`{"kind":"jobGauge","fact":"<字段名>","op":"...","value":...}` 解析为 `TimelineJobGaugeCondition`，求值交给 `IJobClient.TryReadTimelineField`；包缺席、载荷缺失或字段未识别一律返回 `Unknown`（`"bardGauge"` 作为兼容别名解析为同一类型）。

## 装载失败与降级

| 情形 | 宿主行为 |
|---|---|
| ACR 根目录不存在 | 返回 0 并告警，插件正常启动 |
| 子目录无 `<目录名>.jobpack.dll` | 卸载该目录旧句柄（若有），静默跳过 |
| DLL 无 `IJobPack` 实现 | 告警（常见于契约跨 ALC 身份不匹配），卸载 ALC |
| `GaugeKind` 与 `CreateGaugeModel().Kind` 不一致 | 告警并跳过注册 |
| 加载或构造抛异常 | 回滚该目录已注册项、卸载 ALC、记录告警，不影响其余包 |
| 职业无包 | 量谱走宿主兜底（无兜底则缺失）；时间轴 `jobGauge` 为 `Unknown`；统计面板无职业附加字段；`WorldProbe` 仅输出种类行；模拟世界无动作表且量谱为空 |

## 结构性宿主边界说明

以下条目属于宿主侧有意保留的边界，而非漏迁职业逻辑：

- `SimulatedPlayer.Default` 默认职业为 90 级诗人，作为模拟世界的测试便利默认值。
- `PotionItemResolver.StatForJob`（`src/AEAssist4/Framework/Services/PotionItemResolver.cs`）维护职业→主属性映射，为未装包职业提供全局爆发药选择兜底。
- `SimulatedGaugeField` / `SimulatedGaugeFieldId`（`src/AEAssist4.JobPack.Contracts/SimulatedGaugeField.cs`）定义共享量谱槽位标识与显示名；新职业扩展可直接使用 `CustomGaugeFieldMetadata` + `TryReadCustomField`/`TryWriteCustomField` 避免改枚举。
- `JobGaugeModel.SongProcCount`（默认 0）为模拟侧探针虚属性，不进入 `CombatFrame`。
- `MemApiJobGauge` 包含全部 22 个带量谱战斗职业的 Dalamud/FFXIVClientStructs 到契约结构体转换（仅结构映射，不含职业规则）。

## 验证

```powershell
dotnet build AEAssist4.sln -c Debug -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet test/AEAssist4.CombatRoutine.Tests/bin/x64/Debug/AEAssist4.CombatRoutine.Tests.dll -automated -noColor -class "*JobPack*" -class "*JobGaugeMapping*"
dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Debug/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --headless-smoke
```
