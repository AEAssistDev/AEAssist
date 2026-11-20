# JobPack Contracts — 宿主与职业包的 ABI

独立 ABI 程序集（`net10.0-windows`，命名空间 `AEAssist4.JobPack`）：职业包对宿主暴露的全部类型都在这里——三个接口（`IJobPack` / `IJobWorld` / `IJobClient`）、量谱来源 `IJobGaugeSource`、诊断面 `IJobProbeTracker` 一族、`WORLD` 行的职业中立骨架 `JobProbeLines`、注册表 `JobPackRegistry`，以及从模拟世界搬过来的纯世界数据模型。

不引用 Core、不引用 `test/AEAssist4.Simulation`、不碰 Dalamud：csproj 的两个 `ProjectReference` 只有 `AEAssist4.CombatRoutine.Contracts` 与 AEAS 分析器。契约里**没有版本号**；兼容性靠共享源码与编译期，外加一份公开面快照 `test/AEAssist4.CombatRoutine.Tests/JobPackContractsSurface.txt`（`JobPackContractsSurfaceTests` 钉住，重生成命令见 `test/AEAssist4.CombatRoutine.Tests/AGENTS.md`）。改签名等于改 ABI，同批要改两个职业包、这份快照与 `test/AEAssist4.HostTestKit/TestJobPack.cs`。

逐成员语义见 `docs/contracts/job-pack-v1.md`；加职业的步骤见 `docs/simulation-add-a-job.md`。

## 直属类型

包的身份与取用：

- `JobPackContracts.cs` — `IJobPack`：`Id`、`Job`、`GaugeKind`、`FactsHash`、`World`、`Client` 六个成员。`Id` 的唯一读者是 `JobPackCatalog` 的成功日志（`loaded <Id> (<文件>)`），供排查"目录里是哪个包"。
- `JobPackRegistry.cs` — `JobPackRegistry`：静态注册表，`Register` 是 last-wins（按 `Job` 与 `GaugeKind` 各写一把键，所以包自报的 `GaugeKind` 必须与它造的模型一致——`JobPackCatalog.TryRegister` 在装载期拦这条），`For(JobId)` / `ForGauge(JobGaugeKind)`，`Clear` 只给测试。**测试里注册过包就必须收尾 `Clear`**：注册表是进程级的，留着会让同进程后面创建的 `SimulatedCombatWorld` 拿"别人的"量谱模型，绿灯取决于执行顺序。枚举全部已注册包不是 ABI 的一部分（`All` 没有消费者，已删）：要列包就从磁盘目录或日志走。

世界侧：

- `IJobWorld.cs` — `IJobWorld`：动作表、药水、时间口径、规则表、增伤与速率、威力缩放、命中段数、`CreateGaugeModel`、`TryReadGaugeField`、`ActionsForLevel`、`TryGetActionId`。
- `JobGaugeModel.cs` — `JobGaugeModel`（每个世界一份的可变量谱状态）与 `GaugeTimeScope`。
- `JobWorldTiming.cs` — `JobWorldTiming`：GCD 毫秒与复唱组、DoT 节拍、默认动画锁。

真机侧与诊断：

- `IJobClient.cs` — `IJobClient`、`JobGaugeBound`、`JobStatsDebugField`。
- `IJobGaugeSource.cs` — `IJobGaugeSource`：21 个 typed 量谱读数，宿主实现为 `IMemApiJobGauge`。
- `IJobProbeTracker.cs` — `IJobProbeTracker`、`IJobProbeSink`、`JobProbeTrigger`、`JobProbeContext`。
- `JobProbeLines.cs` — `JobProbeLines`：`WORLD` 行的**职业中立骨架**（行首、`Field`/`Tri`/`Window`、`AppendStatuses`/`AppendActionState`/`AppendCharges`、只写种类的 `AppendGauge`）。宿主与包共用它拼骨架；职业段的字段名归包（诗人 `song/last/remain/soul/rep/codas` 在 `BardProbeTracker.EmitGauge`，`songProc`/`muse`/`link` 的 token 在 `acr/src/AEAssist4.JobPack.Bard/BardProbeLines.cs`）。这里**不许出现职业字段名**。

纯世界数据模型：

- `SimulatedActionSpec.cs` — `SimulatedActionKind`、`SimulatedActionSpec`。
- `SimulatedActionTiming.cs` — `SimulatedActionTiming`：职业中立的时间常量与技能速度换算。
- `SimulatedAppliedStatus.cs` — `SimulatedStatusSide`、`SimulatedProcKind`、`SimulatedAppliedStatus`。
- `SimulatedGaugeEffect.cs` — `SimulatedGaugeEffect`、`SimulatedGaugeEffectKind`。
- `SimulatedGaugeField.cs` — `SimulatedGaugeField`、`SimulatedGaugeFieldId`。
- `SimulatedGaugeRule.cs` — `SimulatedGaugeRule`。
- `SimulatedSkillCondition.cs` — `SimulatedConditionKind`、`SimulatedSkillCondition`。
- `SimulatedDamageModifier.cs` — `SimulatedDamageSide`、`SimulatedDamageModifier`。
- `SimulatedRateModifier.cs` — `SimulatedRateModifier`。
- `SimulatedPotencyScaling.cs` — `SimulatedPotencyTier`、`SimulatedPotencyScaling`。
- `SimulatedLinearPotencyScaling.cs` — `SimulatedLinearPotencyScaling`。
- `SimulatedHitScaling.cs` — `SimulatedHitTier`、`SimulatedHitScaling`。
- `SimulatedProcScript.cs` — `SimulatedProcEvidence`、`SimulatedProcScript`。
- `SimulatedProcSampler.cs` — `SimulatedProcSampler`、`SimulatedProcSource`。

## 不变量

1. **只放契约类型**：任何 `Dalamud` / FFXIVClientStructs / Core 类型都不许出现在公开签名里。`IJobGaugeSource` 的注释写着"只放契约类型、不带 `HasPet` 这类宿主私有读数"。
2. **无状态**：这里只有类型定义；`JobPackRegistry` 是唯一允许有可变静态字段的类型，且只有 `JobPackCatalog` 与测试写它。
3. **`JobProbeLines` 只放职业中立的骨架原语**：行首、`Field`/`Tri`/`Window`、`AppendStatuses`/`AppendActionState`/`AppendCharges`、只写种类的 `AppendGauge`。职业段的 token（字段名、顺序、来源标签）归包——诗人在 `acr/src/AEAssist4.JobPack.Bard/BardProbeLines.cs`（`songProc`/`muse`/`link`）与 `BardProbeTracker.EmitGauge`（`gauge` 字段段）。**这个文件里不许出现任何职业字段名**（`song`/`rep`/`codas`/`soul` 等）；加一条职业诊断行不需要改 ABI。改骨架 token 等于改训练脚本与 `docs/world-probe.md` 的表。
4. **`Simulated*` 前缀表示"世界数据"**，不是"只在测试里用"：宿主的 `test/AEAssist4.Simulation` 与 ACR 的职业包都引用这些类型，所以它们必须留在这里，不能搬回测试工程。
5. 文件是 file-scoped namespace，一个文件一个类型（成族的纯值/枚举可同文件）。

## 验证

```powershell
dotnet build src/AEAssist4.JobPack.Contracts -c Debug -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 --filter "FullyQualifiedName~JobPack"
```

宿主与 ACR 两侧都要建：改这里等于同时改宿主与两个职业包的编译面。
