# CombatRoutine Contracts — ACR 与宿主的 ABI

独立 ABI 程序集（`net10.0`）：放纯值、接口与枚举，加上**只依赖纯值的解析、校验与查询**（`Timeline/TimelineScheduleReader`、`Timeline/TimelineDocumentValidator`、`Timeline/CombatTimeline`）；不引用 Core、Dalamud、ImGui，也不读文件、不读帧。csproj 的 ProjectReference 只有 AEAS 分析器。契约通过 `CombatRoutineContractVersion`（`Current = 1`、`MinSupported = 1`）与 `CombatRoutinePackageAttribute.ContractVersion` 实现包加载时的显式 ABI 版本握手。

## 直属子目录

- `Identity/` — `PackageIdentity`、`CombatRoutineContractVersion`、`CombatRoutinePackageAttribute`（含 `ContractVersion` 握手）、`JobId`、`JobRole`：包与职业身份的纯值。
- `Callback/` — `Contexts.cs`：callback 期上下文 `ICallbackContext` / `IResolverContext` / `INamedCommandContext` / `ICustomUiTabContext`，以及 `ICustomUiTab`、`INamedValueSink`、`ResolverCallback`。
- `CombatFrame/` — 一帧的纯值：`CombatFrame`、`ICombatFrame`、`FrameQuery`、`FrameIndex`、`Availability`、`ActionState`、`ExecutionHistory`、`PriorityRequest`、`Events`、`Encounter`、`HeaderAndSnapshots`、`TargetMemory`。
- `CombatFrame/JobGauge/` — 量谱：`JobGaugeKind`（22 个战斗职业，含青魔）、`JobGaugePayload`、21 个 `XxxGauge` 类型（一职业一文件一类型）。
- `Rotation/` — `Rotation` builder、`RotationFacts`、`RotationMetadata`、`RotationValues`、`RotationPlanValues`、`IntentBuild`；`AoeTargeting.cs` 提供AoE候选、借用上下文、威力模型、决策与可选回调。
- `Plan/` — `Plans.cs`：`PlanDefinition` 与步骤/激活策略纯值。
- `Geometry/` — `Geometry`、`AoeShapes`（`AoeCircle`/`AoeCone`/`AoeRect`）、`AoeShapeExtensions`、`AoeTargetingQuery`（预过滤目标的衰减与持续伤害增量评分）。角度一律用游戏约定：朝向 `f` 对应 `(sin f, 0, cos f)`，即 `Atan2(d.X, d.Z)`。
- `Hosting/` — `ICombatRoutineHostAbilities` 能力门面：`Services`（`ICombatRoutineHostServices.Get<T>()`，未注册或类型身份不一致返回 null）、`Commands`、`Ipc`、`Chat`、`Log`；委托 `ChatCommandHandler`、`IpcMessageHandler`。
- `Timeline/` — 时间轴的数据面、校验面与查询面：纯值 `TimelineSchedule`、`TimelineSegment`、`TimelineTarget`、`TimelineBurstWindow`、`TimelineDotBlacklistEntry`、窗口/角色/模式枚举，只读门面 `ICombatTimeline`，解析器 `TimelineScheduleReader`（`schedule` 段 → `TimelineSchedule`，格式错误一律 `FormatException`），共享校验器 `TimelineDocumentValidator`（schema v3 结构、字段与 `schedule` 语义校验，宿主与离线 `AEAssist4.Timeline.Validator` 共用），以及通用查询基类 `CombatTimeline`（窗口 / 目标表 / DoT 黑名单 / 爆发窗 / 战斗总长；`PlayerDead` 在构造时折算成 `ActionLocked`）。职业包以 `BardTimeline : CombatTimeline` 加自己的查询。**这里不读文件、不读帧、不绑定 live actor**，也不认识 Core 的触发器树。
  同目录还有应对轴契约：`BardResponse`（窗口/歌轴/窗头/绝峰门槛/两个容差 + 指纹）、`BardResponseReader`、`BardResponseHash`、`TimelineResponseWindows`。加载方读文件后把窗口贴回快照，并把应对轴本体挂在 `TimelineSchedule.Response` 上送进包——**文件由宿主读，包只翻译**。
- `Timing/` — `ICombatRoutineClock`：宿主提供的亚帧单调时钟（微秒）。只服务"这次搜索还能花多久"这类**帧内预算**，不替代 `Header.SampledAtMs` 当"现在是什么时候"。

本目录直属 `.cs`：

- `AuthoringContracts.cs` — `RotationUi`、`UiControl`/`UiControlKind`、`UiOption`、`UiDependency`/`UiDependencyOperator`、`Binding`/`BindingKind`、`NamedSettingMutation`、`NamedSettingPreset`、`RotationHotkey`、`HotkeyChord`/`HotkeyConsumePolicy`、`OverlayPane`/`OverlayPaneKind`、`SettingValue`/`SettingValueKind`、`SettingsOwner`、`HostPreferenceKey`/`HostPreferenceRead`/`HostPreferenceReadKind`、`CustomOpenerStep`。声明面上没有委托。
- `SettingsExt.cs` — `CallbackContextSettingsExtensions`（typed reader）、`SettingAccessException`。
- `VirtualKeys.cs` — `VirtualKeys`。

## 作者面

- 一个 DLL 只暴露一个 `IRoutinePackage`，id 与 ABI 版本由程序集级 `[assembly: CombatRoutinePackage("...", ContractVersion = CombatRoutineContractVersion.Current)]` 声明，宿主加载时校验 `ContractVersion` 落在 `[MinSupported, Current]` 范围内。
- `RotationUi(Controls, Settings, Hotkeys, Mutations, PriorityRequests, SchemaVersion)`；`Panes` 是具名 `init`，不动主构造器。
- 绑定只有四类（`BindingKind`）：`Command` / `Mutation` / `PriorityRequest` / `Preset`。mutation 只写固定值，带时长的操作走命令。
- 标签一律是本地化 key，由宿主翻译；Contracts 不引用 ImGui。作者自绘界面走 `ICustomUiTab`，唯一的宿主能力是 `ICustomUiTabContext` 的两条 `Resolve`。
- typed reader：`ReadBool` / `ReadInt` / `ReadFloat` / `ReadString` / `ReadOption` / `ReadStringList` / `ReadSteps`，方法名决定 kind。读没声明过的 key、或用错 reader，都抛 `SettingAccessException`——**没有 fallback**；所以读之前该 key 必须在 `RotationUi` 里声明。
- 设置写入用封闭 `SettingValue`；完整列表（`OrderedUniqueList` / `CustomOpenerSteps`）只能整体原子替换。
- 时间字段用带 `Ms` 的单调 `long`；未知事实用 nullable 与 `Availability`，不写乐观默认值。
- `CanonicalId == 0` 只对药水开放（id 由宿主解析）。
- Hotkey 只绑定声明过的 `Command`/`Mutation`/`Preset`/`PriorityRequestTemplate`；plan 没有对外绑定名。`Rejected` 表示按键没被消费。
- `CombatFrame`、借用集合、callback context 只在当次 callback 内有效：包不得保存、缓存或跨帧使用。
- 宿主服务只经 `Start(host)` 取、`Stop()` 退订，禁止 `static` 持有。

## 量谱（`CombatFrame/JobGauge/`）

- `JobGaugeKind` 覆盖 22 个战斗职业；青魔**没有分区、没有槽位**（`BlueMage` 永远不可用）。
- `JobGaugePayload` 一帧至多一个槽位非空，且与 `Kind` 一致；`SchemaVersion` 固定为 1。
- 加职业只走具名 `init` 属性（当前 20 个），不动主构造器：`Bard` 是唯一的位置参数。

## 验证

```powershell
dotnet build src/AEAssist4.CombatRoutine.Contracts
```

公开面靠编译期、显式 `ContractVersion` 握手与评审：改这里等于同时改宿主与全部 ACR 包的编译面，签名对不上就编译不过。
