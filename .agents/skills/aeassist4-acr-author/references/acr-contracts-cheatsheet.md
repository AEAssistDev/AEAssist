# AEAssist4 ACR Contracts Cheatsheet

Concise ABI reference for external ACR authors (`AEAssist4.CombatRoutine.Contracts`).

## 1. `ICombatFrame` Surface

### Available Per-Frame Partitions
- `Header`: `SampledAtMs`, `FrameSequence`, `RuntimeSessionId`
- `Player`: `ObjectId`, `Job`, `Level`, `Role`, position/rotation/hitbox, `CurrentHp`/`MaxHp`, `CurrentMp`/`MaxMp`, `IsCasting`/`CastActionId`/`CastRemainingMs`, `IsMoving`, `IsDead`, `InCombat`, `CurrentTargetObjectId`
- `CurrentTarget`: `ObjectId`
- `Party`: `ReadOnlyMemory<PartyMemberSnapshot>` (slot `1..8`, `ObjectId`, `JobId`, `Role`, `Level`, HP/MP, position/hitbox, casting, targetable, dead)
- `Entities`: `ReadOnlyMemory<EntitySnapshot>` (position/hitbox, casting, targetable, hostile, dead, `InCombat`, HP/MP, `CurrentTargetObjectId`, `IsDummy`, `IsBoss`, shield%)
- `Statuses`: `ReadOnlyMemory<StatusSnapshot>` (`TargetObjectId`, `StatusId`, `SourceObjectId`, `RemainingMs`, `Stacks`, dispellable)
- `ActionStates`: `ReadOnlyMemory<ActionStateSnapshot>` (resolved ID, `Availability`, `IsUnlocked`, `IsUsable`, cooldown, charges, recast group, cast/range, `NativeAcceptedTargetObjectId`)
- `frame.IsActionTargetReachable(actionKey, targetObjectId)`: frame-cached native range + LoS check (`null` if unavailable)
- `Encounter`: `InCombat`, `CombatElapsedMs`, `CountdownRemainingMs`, territory/duty ID, `DutyState`, weather, `IsPvp`, `IsHighEndDuty`, `IsLevelSynced`, `SyncedLevel`, boss fight / duty / deep dungeon, `IsBetweenAreas`
- `JobGauge`: `frame.JobGauge?.Bard` / `.Machinist` / `.Warrior` / `.WhiteMage` / etc. (`null` if missing or mismatched)
- `ExecutionWindow`: `CanSubmitGcd`, `CanSubmitOgcd`, `GcdRemainingMs`, `GcdDurationMs`, `AnimationLockMs`, `WeavesThatFit`, `RemainingWeaveCapacity`, `GcdCycle`
- `Events`, `ExecutionHistory`, `PriorityRequestHistory`, `TargetMemory`, `EnemyList`, `BlockedTargets`, `AoeTargeting`, `AutoMitigationEnabled`, `BurstDisabled`, `AoeDisabled`

### Missing Fields (Do Not Branch On)
| Field | Status / Fallback |
|---|---|
| Per-entity `IsMoving` | Only `Player.IsMoving` is populated; entity `IsMoving` is `null` |
| Blue Mage gauge | No Dalamud/game gauge structure (`JobGauge` is `null`) |
| PLD Confiteor step, GNB combo timer max, full DNC dance step array | Not exposed (`DancerGauge` provides core 5 fields) |
| Condition bitflags (mounted/cutscene/bound) | Only `Encounter.IsBetweenAreas`; control effects appear in `Statuses` |
| Interactive sub-kinds, enmity table, ground AoE telegraphs | No source |

## 2. `FrameQuery` & `AEAssist4.ACR.Common` Helpers

- `FrameQuery.IsCurrentTargetInCombat(frame)`
- `FrameQuery.Action(frame, key)` / `ActionReady(frame, key)` / `ActionReadySoon(frame, key, withinMs)` / `ActionReadyForExplicitTarget(frame, key)`
- `FrameQuery.Status(frame, targetId, statusId)` / `OwnedStatusRemaining(frame, targetId, statusId[, secondStatusId])` / `HasOwnedStatus(frame, statusId)`
- `FrameQuery.TryFindEntity(frame, objectId, out entity)` / `TryCurrentEntity(frame, out entity)` / `TryPartyEntity(frame, slot, out member)`
- `FrameQuery.HpPercent(...)` / `MpPercent(...)` / `HitboxDistanceYalms(...)` / `RecentlyUsedAction(frame, key, windowMs)`
- From `AEAssist4.ACR.Common`:
  - `ActionReadyQuery.IsReady(frame, entry)` / `IsOffCooldownForCommand(frame, entry)` / `TryReadyResolved(...)` / `TryReadyByResolved(...)`
  - `TargetQuery.TryAttackTarget(frame, out target, out nativeTargetId, maxRangeYalms)` / `CountHostileInCircle(...)`
  - `PartyQuery`, `RaidBuffQuery`, `RangedMitigationQuery`, `RoutineGuard`

## 3. `ExecutionWindow` & Submission Rules

- **At most 1 action submission per frame**.
- `WeavesThatFit = floor((GcdRemaining - AnimationLock - Latency - SafetyMargin) / 600ms)`.
- During the GCD queue window (`500ms` before GCD end), `CanSubmitOgcd == false`.
- `WeaveTiming.Asap` vs `WeaveTiming.SecondHalf` (wait until `GcdRemaining <= (GcdDuration - animLockEst) / 2`).
- Only `PrePull: true` actions are accepted during countdown before the pull window.

## 4. `RotationUi` 3 Binding Tiers & `ActionCatalogKey`

| BindingKind | Decision Owner | Runtime Behavior |
|---|---|---|
| `PriorityRequest` | Declaration | Fixed pure-value action template + target |
| `Mutation` | Declaration | Writes fixed `SettingValue` to declared setting key (visible next frame) |
| `Command` | Code | Callback reads `ICombatFrame` and returns `Execute` / `Completed` / `Rejected` / `RequestPlan` |
| (`Preset`) | Declaration | Applies an ordered list of declared `NamedSettingMutation` keys |

- **`ActionCatalogKey` vs raw `uint`**: Use `ActionCatalogKey` everywhere in catalog declarations, `IntentBuild`, `ActionReadyQuery`, timelines, and `ExecutionHistory`. Reserve raw `uint` IDs for `CanonicalId` declaration, status IDs, and `CastActionId`.
- **Setting access errors**: `ReadBool`/`ReadInt`/`ReadFloat`/`ReadString`/`ReadOption`/`ReadStringList`/`ReadSteps` throw `SettingAccessException` on undeclared keys or mismatched kinds -> `PackageResultReason.SettingFault` disables the rotation until reload.

## 5. `AEAS0001`–`AEAS0011` Analyzer Rules

| ID | Rule |
|---|---|
| `AEAS0001` | No Chinese characters in string literals; use embedded `loc/zh-CN.json` & `loc/en.json` keys |
| `AEAS0002` | No `[PluginService]`; use `ICombatRoutineHostAbilities` if host services are required |
| `AEAS0003` | No direct `IFramework.Update` subscription |
| `AEAS0004` | No `Dalamud` segment in `AEAssist4.*` namespaces |
| `AEAS0005` | `Window` subclasses restricted to host `AEAssist4.Framework.Windows` |
| `AEAS0006` | `IFrameworkUpdate` restricted to `[Service]` classes |
| `AEAS0007` | `[Module]` restricted to `IModule` / `IModuleStartup` |
| `AEAS0008` | No wall-clock / monotonic clock APIs (`DateTime.Now`, `Stopwatch`, `Environment.TickCount64`); use `frame.Header.SampledAtMs` |
| `AEAS0009` | No raw paired ImGui Begin/End/Push/Pop calls; use `ImRaii` |
| `AEAS0010` | No threads, `Task.Run`, `Timer`, `Channel`, `async void`, or blocking `.Wait()` / `.Result` |
| `AEAS0011` | No `lock`, `Monitor`, `Concurrent*`, `[ThreadStatic]`, `AsyncLocal`, or `ThreadLocal` |
