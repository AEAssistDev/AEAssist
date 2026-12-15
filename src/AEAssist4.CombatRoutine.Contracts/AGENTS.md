# CombatRoutine Contracts — ACR 与宿主的 ABI

独立 ABI 程序集（`net10.0`）：提供纯值、接口、枚举及只依赖纯值的时间轴解析、校验与查询类型。不引用 Core、Dalamud、ImGui，不读文件、不读实时帧；唯一 `ProjectReference` 是 `AEAssist4.Analyzers`。加载期通过 `CombatRoutineContractVersion`（`Current = 2`、`MinSupported = 1`）与 `CombatRoutinePackageAttribute.ContractVersion` 完成显式 ABI 版本握手。

## 本目录顶层类型

- `AuthoringContracts.cs` — `RotationUi`、`UiControl` / `UiControlKind`、`UiOption`、`UiDependency` / `UiDependencyOperator`、`Binding` / `BindingKind`、`NamedSettingMutation`、`NamedSettingPreset`、`RotationChangelogEntry`、`RotationHotkey`、`HotkeyChord` / `HotkeyConsumePolicy`、`OverlayPane` / `OverlayPaneKind`、`SettingValue` / `SettingValueKind`、`SettingsOwner`、`HostPreferenceKey` / `HostPreferenceRead` / `HostPreferenceReadKind`、`CustomOpenerStep`（声明面无委托）。
- `FrameworkBurst.cs` — `FrameworkBurst`（`burst.on` / `burst.off` 框架级爆发控制键）。
- `SettingsExt.cs` — `CallbackContextSettingsExtensions`（强类型设置读取）、`SettingAccessException`。
- `VirtualKeys.cs` — `VirtualKeys`。

## 直属子目录

- `Identity/` — `PackageIdentity`、`CombatRoutineContractVersion`、`CombatRoutinePackageAttribute`（含 `ContractVersion`）、`JobId`、`JobRole`。
- `Callback/` — 回调上下文 `ICallbackContext`（`TrySetFact` / `SetFact`）/ `IResolverContext` / `INamedCommandContext` / `ICustomUiTabContext` / `IAcrPanelContext`、`ICustomUiTab`、`IAcrStandalonePanel`、`INamedValueSink`、`ResolverCallback`。
- `CombatFrame/` — 帧纯值：`CombatFrame`、`ICombatFrame`（含 `HoldCasts` 禁读条防抖/机制锁与 `HasAnyDispellableStatus` 驱散预聚合提示）、`FrameQuery`（含 `CannotHardcast` 综合禁硬读条判定）、`FrameIndex`、`Availability`、`ActionState`、`BlockedTargets`、`EnemyList`、`ExecutionHistory`、`PriorityRequest`、`Events`、`Encounter`、`HeaderAndSnapshots`（`EntitySnapshot.IsOmnidirectional` 标识全向无身位目标）、`TargetMemory`、`TargetSelection`。
- `CombatFrame/JobGauge/` — `JobGaugeKind`（23 个战斗职业，含青魔与驯兽师）、`JobGaugePayload`、22 个非托管 `XxxGauge` 结构。
- `Rotation/` — `Rotation` builder、`RotationFacts`、`RotationMetadata`、`RotationValues`（含 `ActionCatalog.TryGetEntry` 按键 O(1) 查表）、`RotationPlanValues`、`IntentBuild`、`CommandSpec` / `CommandParameterSpec`、`AcrCapabilityManifest`、`AcrTimelineApiDocument`、`MitigationRequest` / `DamageMarkerKind` / `MitigationAction` / `MitigationCallback`、`AoeTargeting`（AoE 候选、上下文、威力模型与决策）。
- `Plan/` — `PlanDefinition` 及步骤/激活策略纯值。
- `Geometry/` — `Geometry`、`AoeShapes`（`AoeCircle`/`AoeCone`/`AoeRect`）、`AoeShapeExtensions`、`AoeTargetingQuery`。朝向角 `f` 遵循游戏约定 `(sin f, 0, cos f)`，即 `Atan2(d.X, d.Z)`。
- `Hosting/` — `ICombatRoutineHostAbilities`（`Services` / `Commands` / `Ipc` / `Chat` / `Log`）及 `ChatCommandHandler` / `IpcMessageHandler`；`Services.Get<T>()` 在未注册或类型身份不一致时返回 null。
- `Timeline/` — 时间轴数据、校验与查询面：`TimelineSchedule`、`TimelineSegment`、`TimelineTarget`、`TimelineTargetRole`、`TimelineBurstWindow`、`TimelineBurstMode`、`TimelineDotBlacklistEntry`、`TimelineEncounterEvent`（含 `TimelineEncounterEventKind` / `TimelineDamageType` / `TimelineEventSeverity`）、`TimelinePhaseGraph`（含 `TimelinePhase` / `TimelinePhaseTrigger` 等）、`TimelinePhaseState`、`TimelineValue`（含 `TimelineValueKind`）、`TimelineInterval`、`TimelineWindowFlags`、`TimelineScheduleHash`、`TimelineResponseWindows`、`TimelineResponsePayload`（职业无关原始应对轴 JSON + 副本轴哈希）、`ICombatTimeline`、`TimelineScheduleReader`（格式错误抛 `FormatException`）、`TimelineDocumentValidator`（宿主与 `AEAssist4.Timeline.Validator` 共用的 schema v4 校验器）、`CombatTimeline`（通用查询基类，`PlayerDead` 在构造时折算为 `ActionLocked`；`IsInside` 提供含 `TimelinePhaseState` 的阶段重载以兼查顶层与活跃阶段窗口）。
- `Timeline/Scripting/` — 受控 C# 脚本扩展契约：`ITimelineScript`、`ITimelineScriptContext`、`TimelineScriptMetadata`。
- `Timing/` — `ICombatRoutineClock`（亚帧微秒单调时钟，仅用于规划器帧内预算，不替代 `Header.SampledAtMs`）。

## 作者面契约

- 每个入口 DLL 暴露唯一 `IRoutinePackage`，以程序集级 `[assembly: CombatRoutinePackage("...", ContractVersion = CombatRoutineContractVersion.Current)]` 声明包 ID 与 ABI 版本。
- `RotationUi` 扩展字段走具名 `init`（如 `Panes`），保持主构造器签名稳定。
- `BindingKind` 含 `Command` / `Mutation` / `PriorityRequest` / `Preset`；mutation 只写固定值，带时长的动作走命令。
- 面向用户的标签一律使用 i18n key；作者自绘页签走 `ICustomUiTab`，仅依赖 `ICustomUiTabContext` 的两个 `Resolve`。
- 包内嵌 `loc/en.json` 与 `loc/zh-CN.json` 两张文案表（`LogicalName = <程序集>.loc.<lang>.json`）：宿主按界面语言选表，显式设置（`Configuration.UiLanguage`）优先、空串跟随游戏客户端，设置里切换时 `Reload()` 当场重扫全部外部源，作者不需要监听语言变化，也不要跨帧缓存 `Resolve` 结果。只有 `en.json` 的包在任何语言下都回退英文；单条 key 缺失时原样显示 key（宿主打 `Missing ACR localization key` 告警）。
- 强类型设置读取（`ReadBool`/`ReadInt`/`ReadFloat`/`ReadString`/`ReadOption`/`ReadStringList`/`ReadSteps`）严格校验声明与类型，缺失或类型不匹配直接抛 `SettingAccessException`，无静默回退；列表类型（`OrderedUniqueList`/`CustomOpenerSteps`）整表原子替换。
- 单调时间均用带 `Ms` 的 `long`；未知事实用 nullable 与 `Availability`；`CanonicalId == 0` 仅用于由宿主解析的药水。
- `ICallbackContext.TrySetFact` / `CallbackContext.TrySetFact` 在已挂载 `INamedValueSink` 时写入命名事实并返回 `true`，未挂载时静默返回 `false`；`SetFact` 在未挂载时仍抛 `InvalidOperationException`。
- `CombatFrame`、借用集合与 callback context 仅在当次回调内有效，严禁跨帧缓存；宿主服务仅在 `Start(host)` 获取并在 `Stop()` 退订，禁止 `static` 持有。

## 量谱载荷（`CombatFrame/JobGauge/`）

- `JobGaugeKind` 覆盖 23 个战斗职业；青魔无槽位（`HasSlotForKind` 恒为 false）。
- `JobGaugePayload` 采用 `[StructLayout(LayoutKind.Explicit)]` 联合体 `JobGaugeUnion` 叠加 22 个非托管职业量谱 + `_filledMask` 位掩码（`Unsafe.SizeOf<JobGaugePayload>() <= 64` 字节），单帧至多一个槽位非空且与 `Kind` 一致；`SchemaVersion` 固定为 `1`。
- `Bard` 保留在三参数构造器与 `Deconstruct` 中，其余 21 个职业槽位走具名 `init` 属性。

## 验证

```powershell
dotnet build src/AEAssist4.CombatRoutine.Contracts -c Debug -p:Platform=x64
dotnet build test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64
dotnet test/AEAssist4.CombatRoutine.Tests/bin/x64/Debug/AEAssist4.CombatRoutine.Tests.dll -automated -noColor -class "*Contracts*" -class "*HotPathAndRegistryTests"
```
