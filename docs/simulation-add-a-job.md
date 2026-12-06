# 新增职业包操作清单

`test/AEAssist4.Simulation` 与宿主核心均不认识具体职业，职业内容（动作表、量谱模型、时间口径、探针行与时间轴量谱字段）通过职业包工程接入。逐成员 ABI 语义与降级规则见 [contracts/job-pack-v1.md](contracts/job-pack-v1.md)。

## 0. 适用范围

- 仅需传递既有 21 职业之一的量谱载荷（不解析字段）：无需新建职业包，`SetGauge` 对未注册职业原样保存载荷。
- 需完整支持动作结算、量谱演化、时间轴 `jobGauge` 与真机探针：按第 1–7 步新建职业包（无需改动宿主契约）。
- 游戏推出新职业且 `JobGaugeKind`/`JobGaugePayload`/`IJobGaugeSource` 尚未覆盖：先扩展宿主契约与 `MemApiJobGauge`，再执行第 1–7 步。

## 1. 创建职业包工程

在 `acr/src/AEAssist4.JobPack.<Job>/` 下新建工程：

```text
acr/src/AEAssist4.JobPack.<Job>/
    AEAssist4.JobPack.<Job>.csproj
    <Job>JobPack.cs            IJobPack 实现
    <Job>JobWorld.cs           IJobWorld 实现
    <Job>JobClient.cs          IJobClient 实现
    <Job>ActionTable.cs        动作表
    <Job>GaugeModel.cs         JobGaugeModel 实现
    <Job>ProbeTracker.cs       IJobProbeTracker 实现
```

`.csproj` 关键属性（参照 `acr/src/AEAssist4.JobPack.Bard/AEAssist4.JobPack.Bard.csproj`）：
- `<AssemblyName>` 必须为 `<包目录名>.jobpack`；
- `<OutputPath>` 必须落到 `$(AcrOutputDir)<包目录名>\`；
- 仅 `Private="false"` 引用 `AEAssist4.CombatRoutine.Contracts` 与 `AEAssist4.JobPack.Contracts`，并挂载 `AEAssist4.Analyzers`（`OutputItemType="Analyzer"`）；不得引用 Core 或 `AEAssist4.Simulation`。
- 将工程加入 `acr/AEAssist.ACR.sln`。

## 2. 实现 `IJobWorld`

实现 `src/AEAssist4.JobPack.Contracts/IJobWorld.cs`：
- 提供 `Actions`、`ActionsForLevel`、`Potion`、`Timing`（`JobWorldTiming` 含 `GcdRecastMs`、`GcdRecastGroup`、`DotTickMs`、`DefaultAnimationLockMs`、`HasteStatusId`、`HasteMultiplier`）、`GaugeRules`、`DamageModifiers`、`RateModifiers`、`PotencyScalings`、`LinearPotencyScalings`、`HitScalings`、`TryReadGaugeField`、`TryGetActionId`。
- 若通用动作表无法表达特殊职业机制，覆写 `SimulationHooks`（`IJobSimulationHooks`）；若需自定义量谱槽位，声明 `CustomGaugeFields`（`CustomGaugeFieldMetadata`）并在 `JobGaugeModel` 中实现 `TryReadCustomField` / `TryWriteCustomField`。
- `CreateGaugeModel()` 每次调用必须返回独立新实例，禁止返回共享实例。

## 3. 实现 `IJobClient`

实现 `src/AEAssist4.JobPack.Contracts/IJobClient.cs`：
- `TryReadGauge(IJobGaugeSource, out JobGaugePayload)`：从宿主原始量谱构造本职业 `JobGaugePayload`。
- `GaugeBounds`：按官方技能表声明 `JobGaugeBound(FieldId, Field, Max)` 供钳位诊断使用。
- `CreateProbeTracker()`：返回本职业 `IJobProbeTracker`（每个探针独立实例）；使用 `JobProbeLines` 拼装行首与通用字段，不自造分隔符；`gauge` 行若已由 tracker 输出则宿主不重复补打。
- `TryReadTimelineField`：按不透明字段名回答时间轴 `jobGauge` 条件。
- `StatsDebugFields`：暴露调试面板 `stats` section 附加字段。
- `TankStance`：坦克职业返回 `(ActionId, StatusId)` 供框架统一自动盾姿使用，非坦克保持默认 `null`。

## 4. 实现 `IJobPack`

实现 `Id`、`Job`、`GaugeKind`、`FactsHash`、`World`、`Client`。`IJobPack` / `IJobWorld` / `IJobClient` 实例均不得持有可变状态；`GaugeKind` 必须与 `World.CreateGaugeModel().Kind` 一致，否则装载期被 `JobPackCatalog.TryRegister` 拒绝。

## 5. 职业事实与 `FactsHash`

两种既定模式：
- **生成物模式**（参考诗人）：通过 `AEAssist4.BardAI.Trainer.dll facts-export` 导出 `facts.json`，再由 `AEAssist4.JobFacts.Codegen.dll --generate` 生成 `Generated/Facts.g.cs`（`GeneratedFacts.FactsHash` 喂给 `IJobPack.FactsHash`），门禁用 `--verify` 逐字节核对。
- **手写常量模式**（参考机工/白魔/战士）：在 `<Job>JobFacts.cs` 中定义常量并计算 SHA-256 哈希。

## 6. 自动发现与热重载

无需修改宿主注册代码。`JobPackCatalog` 在启动、全量重载与单包重载时扫描 `<ACR 根>/<目录名>/<目录名>.jobpack.dll`，以独立可回收 `JobPackAssemblyLoadContext` 流式加载并注册；目录删除或原地重编时自动注销并卸载旧代次。

## 7. 补齐测试

| 覆盖面 | 建议位置 |
|---|---|
| 世界动作/威力/量谱结算与多世界隔离 | `acr/test/AEAssist4.CombatRoutine.AcrTests/World/` |
| 探针行与时间轴 `jobGauge` 字段 | `acr/test/AEAssist4.CombatRoutine.AcrTests/` |
| 真机量谱映射 | `test/AEAssist4.CombatRoutine.Tests/Contracts/JobGaugeMappingTests.cs` |
| 事实哈希一致性 | `acr/test/AEAssist4.CombatRoutine.Fidelity/FactsReconciliationTests.cs` |

宿主机制测试的最小合成参考见 `test/AEAssist4.HostTestKit/TestJobPack.cs`。

## 8. 验证命令

```powershell
dotnet build AEAssist4.sln -c Debug -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Debug -p:Platform=x64
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --headless-smoke
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll ai-run --config=Debug
```

实物参考：`acr/src/AEAssist4.JobPack.Bard/`、`Machinist/`、`WhiteMage/`、`Warrior/`。
