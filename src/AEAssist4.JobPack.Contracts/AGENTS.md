# JobPack Contracts — 宿主与职业包的 ABI

独立 ABI 程序集（`net10.0`，命名空间 `AEAssist4.JobPack`）：定义职业包向宿主与模拟世界暴露的全部契约接口、诊断骨架、注册表与纯世界数据模型。仅引用 `AEAssist4.CombatRoutine.Contracts`（`Private=false`）与 `AEAssist4.Analyzers`，不引用 Core、`Simulation` 或 Dalamud。

逐成员语义见 `docs/contracts/job-pack-v1.md`，接入新职业流程见 `docs/simulation-add-a-job.md`。本目录无直属子目录。

## 本目录顶层类型

身份与注册表：

- `JobPackContracts.cs` — `IJobPack`（`Id`、`Job`、`GaugeKind`、`FactsHash`、`World`、`Client`）。
- `JobPackRegistry.cs` — `JobPackRegistry`：进程级静态注册表；读侧走无锁不可变快照 O(1) 直查数组（`For(JobId)` / `Has(JobId)` / `ForGauge(JobGaugeKind)` / `All`），写侧在锁内 Copy-On-Write 发布快照（`Register` 替换同职业或同量谱旧包并清理双向残余索引，`Unregister(string|JobId)` 同步注销，`Clear` 供测试重置）。`JobPackCatalog.TryRegister` 在装载期校验 `pack.GaugeKind == pack.World.CreateGaugeModel().Kind`。
- `AcrCapabilityExporter.cs` — `AcrCapabilityExporter`：`FromRotation`、`FromFrozenRotation`、`ApiDocumentFromRotation`、`ApiDocumentFromFrozenRotation`，汇总 `Rotation` 与可选 `IJobPack` 的 `TimelineGaugeFields` / `GaugeBounds` / `CustomGaugeFields` 导出 `AcrCapabilityManifest` 与 `AcrTimelineApiDocument`。

模拟世界侧：

- `IJobWorld.cs` — `IJobWorld`：动作表、药水、时间口径、量谱规则、增伤/暴击直击/威力/命中段数表、`CreateGaugeModel`、`TryReadGaugeField`、`ActionsForLevel`、`TryGetActionId`，以及默认可选成员 `SimulationHooks`（`IJobSimulationHooks?`）与 `CustomGaugeFields`（`IReadOnlyList<CustomGaugeFieldMetadata>`）。
- `IJobSimulationHooks.cs` — `IJobSimulationHooks`：职业专属模拟钩子（`EvaluateCondition`、`ApplyAfterAction`、`AdjustPotency`、`AdjustRecastMs`）。
- `ISimulatedWorldView.cs` / `ISimulatedWorldMutator.cs` — 钩子使用的只读世界视图与受控写入接口。
- `CustomGaugeFieldMetadata.cs` — `CustomGaugeFieldMetadata`：职业包自管量谱槽位元数据（`Slot` / `Name` / `MinValue` / `MaxValue`）。
- `JobGaugeModel.cs` — `JobGaugeModel`（每世界实例持有的可变量谱状态，含自定义槽位读写）与 `GaugeTimeScope`。
- `JobWorldTiming.cs` — `JobWorldTiming`：GCD 毫秒与复唱组、DoT 节拍、默认动画锁。

真机侧与诊断：

- `IJobClient.cs` — `IJobClient`（`TryReadGauge`、`GaugeBounds`、`CreateProbeTracker`、`TryReadTimelineField`、`StatsDebugFields` 及可选 `TankStance => (uint ActionId, uint StatusId)?`）、`JobGaugeBound(SimulatedGaugeFieldId FieldId, string Field, int Max)`、`JobStatsDebugField`。
- `IJobGaugeSource.cs` — `IJobGaugeSource`：22 个带量谱战斗职业的契约读取面（宿主实现为 `IMemApiJobGauge`）。
- `IJobProbeTracker.cs` — `IJobProbeTracker`、`IJobProbeSink`、`JobProbeTrigger`、`JobProbeContext`。
- `JobProbeLines.cs` — `JobProbeLines`：`WORLD` 行的职业中立骨架原语（行首、`Field`/`Tri`/`Window`、`AppendStatuses`/`AppendActionState`/`AppendCharges`、`AppendGauge`）；严禁写入具体职业字段名。

纯世界数据模型：

- `SimulatedActionSpec.cs`（`SimulatedActionKind`、`SimulatedActionSpec`）、`SimulatedActionTiming.cs`、`SimulatedActionCondition.cs`（`SimulatedConditionKind`、`SimulatedActionCondition`）
- `SimulatedAppliedStatus.cs`（`SimulatedStatusSide`、`SimulatedProcKind`、`SimulatedAppliedStatus`）、`SimulatedStatusProcChannel.cs`（通用脚本化状态 proc 通道）、`SimulatedProcScript.cs`（`SimulatedProcEvidence`、`SimulatedProcScript`）、`SimulatedProcSampler.cs`（`SimulatedProcSampler`、`SimulatedProcSource`）
- `SimulatedGaugeField.cs`（`SimulatedGaugeField`、`SimulatedGaugeFieldId`）、`SimulatedGaugeEffect.cs`（`SimulatedGaugeEffect`、`SimulatedGaugeEffectKind`）、`SimulatedGaugeRule.cs`
- `SimulatedDamageModifier.cs`（`SimulatedDamageSide`、`SimulatedDamageModifier`）、`SimulatedRateModifier.cs`、`SimulatedPotencyScaling.cs`（`SimulatedPotencyTier`、`SimulatedPotencyScaling`）、`SimulatedLinearPotencyScaling.cs`、`SimulatedHitScaling.cs`（`SimulatedHitTier`、`SimulatedHitScaling`）

## 不变量

1. 公开签名禁止出现 Dalamud、FFXIVClientStructs 或 Core 类型；`IJobGaugeSource` 仅承载契约量谱结构。
2. `JobPackRegistry` 是本程序集唯一持有可变静态状态的类型（标注 `AEAS0011` 豁免），仅由 `JobPackCatalog` 与测试写入；测试注册包后须在清理阶段 `Clear()` 并归入 `[Collection(JobPackRegistryCollection.Name)]`。
3. `JobProbeLines` 只含职业中立骨架 token，具体职业段与扩展诊断行完全归各自职业包实现；改动骨架 token 须同步 `docs/world-probe.md` 与训练解析器。
4. `Simulated*` 类型由宿主 `test/AEAssist4.Simulation` 与全部 5 个 ACR 职业包共享同一类型身份；修改公开签名须同步更新 5 个职业包及 `test/AEAssist4.HostTestKit/` 中的测试包。

## 验证

```powershell
dotnet build src/AEAssist4.JobPack.Contracts -c Debug -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet build test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64
dotnet test/AEAssist4.CombatRoutine.Tests/bin/x64/Debug/AEAssist4.CombatRoutine.Tests.dll -automated -noColor -class "*JobPack*" -class "*JobSimulationHooks*"
```
