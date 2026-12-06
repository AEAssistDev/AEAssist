# AEAssist4.Simulator.Mocks — Dalamud/MemApi 离线替身库

纯库，无 `OutputPath`，供 `Simulator`/`CombatRoutine.Tests`/`AcrTests` 共用。引用 Core、Contracts、`Simulation`；Dalamud/Lumina/ImGui/Serilog 为 `Private=false`。无源码子目录；`WorldGameObject.cs` 属 `AEAssist4.Simulation`，其余属 `AEAssist4.Simulator.DalamudMock`。

## 直属类型

- 装配：`SimulatorEnvironment` (`EnvironmentMember`/`AdapterVerdict`/`AdapterLedgerEntry`/`NarrowPortBinding`/`FrameworkUpdateSuppression`), `MockDalamudHost`
- 对象视图 (`WorldGameObject.cs`)：`WorldGameObject`, `WorldCharacter`, `WorldBattleChara`, `WorldPlayerCharacter`, `WorldPartyMember`, `WorldObjects`, `WorldObjectFacts`, `WorldObjectReader`, `WorldCustomizeData`
- Dalamud：`MockBuddyList`, `MockChatGui`, `MockClientState`, `MockCommandManager`, `MockCondition`, `MockDataManager`, `MockDebouncer`, `MockDutyState`, `MockFramework`, `MockGameInteropProvider`, `MockJobGauges`, `MockKeyState`, `MockManifest`, `MockObjectTable`, `MockPartyList`, `MockPlayerState`, `MockPluginInterface` (`MockSanitizer`), `MockPluginLog`, `MockTargetManager`, `MockTextureProvider`, `MockToastGui`, `MockUiBuilder`, `MockWindowHost`
- MemApi：`MockMemApiData`, `MockMemApiDuty`, `MockMemApiIcon`, `MockMemApiJobGauge`, `MockTargetFacts`

## 环境面与替换边界

`SimulatorEnvironment.Apply(services, world)` 为唯一替换入口，按 `Face` → `Ledger` → `Ports` → `ApplySuppressions` 注册 (`SimulatorEnvironment.cs:142-181`)：

- `Face` (`:30-52`)：`ICombatFrameSnapshotSource`/`IMemApiAction`/`IClock` 由世界供给；`IMemApiAura`/`IMemApiClient` 跑生产实现。
- `Ledger` + `Ports` (`:64-139`)：
  - 生产：`IMemApiAura`/`IMemApiClient`/`IMemApiTextures`/`IMemApiTexture`。
  - 窄口子：`IMemApiTarget` 跑生产实现，3 处内存/表读由 `ITargetFacts` (`MockTargetFacts`) 回答。
  - 整体替身：`IMemApiAction`（世界接管并抑制真 `MemApiAction` 每帧槽）, `IMemApiData`/`IMemApiIcon`/`IMemApiJobGauge`/`IMemApiDuty`。
  - 无替身：`IMemApiTargetOutline` (`Address==0` 跳过), `IMemApiEnemyActionEffects`/`IMemApiDamageVfx`/`IMemApiCombat`/`IMemApiCountdown`。
- `IKeyState` 由 `MockDalamudHost.MockKeyState` 单例替换 (`MockDalamudHost.cs:39-41`)。

## 约定与失败模式

1. 可变战斗态仅归 `SimulatedCombatWorld`，替身与对象视图实时转发 (`WorldGameObject.cs:20-27`)。
2. `Address` 恒 0，缺失报默认；`StatusList`/`Statuses`、`MockTargetFacts` 未声明项与 `MockDataManager`/`MockJobGauges`/`MockGameInteropProvider`/`MockTextureProvider` 创建成员抛 `NotSupportedException`/`NotImplementedException` (`MockTargetFacts.cs:19-41`)。
3. `MockFramework.RunOnFrameworkThread` 仅框架线程内联，否则入队至 `TriggerFrame` (`MockFramework.cs:68-105`)；`MockWindowHost` 替代 Dalamud `WindowSystem` 防进程外阻塞 (`MockWindowHost.cs:9-23`)。

## 验证

```powershell
dotnet build test/AEAssist4.Simulator.Mocks -c Debug -p:Platform=x64
```
