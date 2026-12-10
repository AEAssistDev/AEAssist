# Framework / MemApi — Dalamud 访问适配层

所有对 Dalamud 数据、状态、对象、纹理、命令与 FFXIVClientStructs 内存的访问都收敛在本目录，并通过 `IMemApiXxx` 暴露。`MemApi/` 与 `MemApiInterface/` 共用命名空间 `AEAssist4.Framework.MemApi`，业务层“只依赖接口”须按类型名核对，不能只看 `using`。

## 本目录顶层类型

一文件一适配器；除 `MemApiTexture`、原生辅助类与检测器外均标 `[Service(typeof(IMemApiXxx))]`：

- 适配器：`MemApiAction`（冷却/GCD/充能/连击/读条/射程/属性/速度）、`MemApiAura`（战斗/读图/占用）、`MemApiClient`（职业/死亡）、`MemApiCombat`（移动/身位/职能/Boss/木桩）、`MemApiCombatFrameSnapshotSource`（帧快照源）、`MemApiCountdown`（倒计时）、`MemApiDamageVfx`（角色伤害特效捕获）、`MemApiData`（技能/状态/基础职业/爆发药表）、`MemApiDuty`（副本/天气/PvP）、`MemApiEnemyActionEffects`（全队 AoE 结算有界队列）、`MemApiIcon`、`MemApiJobGauge`（21 职业量谱，唯一做枚举镜像与数组摊平）、`MemApiManualActions`（热栏手动按键拦截捕获）、`MemApiTarget`（护盾/身位/目标切换）、`MemApiTargetFacts`（`ITargetFacts` 生产实现）、`MemApiTargetOutline`（非硬目标描边与视口投影）、`MemApiTextures` / `MemApiTexture`。
- 内部辅助：`JobGaugeMapping`、`RecastAdvanceDetector`（含 `RecastGroupBaseline`）、`NativeBattleCast`、`NativeBattleStatuses`、`NativeCaptureMemory`、`NativeTargetMarkers`。

只有 `MemApiAction` 实现 `IFrameworkUpdate`（优先级 3）：`AnimationLock`、技速/咏速及暴击/直击/信念最多落后一帧，属性取 `UIState.Instance()->PlayerState.Attributes`（`PlayerAttribute` 下标：CriticalHit 27 / DirectHitRate 22 / Determination 44 / SkillSpeed 45 / SpellSpeed 46），与 `ActionManager` 分开判空。`MemApiDuty` 中 `IPartyList.Length` 不含玩家自身。

## 接口层（`MemApiInterface/`）

只放接口、枚举与纯值（无 `unsafe`、无 FFXIVClientStructs；唯一裸句柄是 `IMemApiTexture.ImGuiHandle` 的 `nint`）。接口命名 `IMemApiXxx`（另含 `ITargetFacts`），纯值含 `PlayerInfo`、`PotionItemInfo`、`ActionTarget`、`PhantomActionSlots`、`ManualActionPress` 等。

- 值类型不加 `MemApi` 前缀；量谱直接返回契约类型。公开成员 XML 注释须写明不可读返回值（null / 默认值 / `Unavailable`），不得用乐观值伪装可用。
- `MemApiTexture.Dispose()` 为空实现（包装共享缓存 wrap，所有权在缓存）。
- `FrozenDataId` 用于校验 `ObjectId` 回收后的目标同一性：`ValidateLive` 要求实时 `DataId` 一致，否则报 `TargetUnavailable`，绝不静默改打其他目标。

## 环境面

判据为“读数能否由替身转发”。须由运行环境提供的项只有四类：`ICombatFrameSnapshotSource`（帧回填）、`IMemApiAction`（动作读写同一子系统）、`IMemApiAura` + `IMemApiClient`（跳帧期也须可读的帧外标量）、`IClock`（唯一时基）。其余适配器由模拟侧替身或窄口子处理，详见 `test/AEAssist4.Simulator.Mocks/AGENTS.md`。

## 读不到时取哪一侧

真机窗口期原生地址可能为 0，模拟对象 `Address` 恒为 0；各接口按安全方向返回：

- `GetRemainingGCDMs` → `600f`（`MemApiAction.GcdUnreadableRemainingMs`）：0 会误放行 GCD lane，`float.PositiveInfinity` 经 float→int 饱和会误放行 oGCD lane，只有 `500 < v < 780` 同时关闭双 lane。
- `GetCooldownMs` / `GetNextChargeMs` → `float.PositiveInfinity`（0 表示立即可用）。
- `GetGCDDurationMs` → `0f`（仅与剩余时间配对判定）。
- `IsMoving` → `null`（`MemApiCombat.IsMoving`）；`IsTargetable` → `false`；`GetCurrentTerritoryId` → `IClientState.TerritoryType`。

## Instance() 的两种读不到

`Instance()` 在脱离游戏进程时抛 `InvalidOperationException`，解析不到时返回 null。提交闸门与复唱读数通过 `MemApiAction.ReadableInstance()`统一吸收：

- 甲族（`Instance()` 脱离进程直接抛）：紧随其后的 `if (x == null)` 在无头测试中不可达，但属于真机防解引用的保护分支，禁止删除（如 `MemApiCombat.LastGcdRemainingMs`、`MemApiDuty.LevelSyncLevel` / `MemApiDuty.GetCurrentTerritoryId`）。
- 乙族（`Address == 0`）：模拟对象恒命中判空分支，用于防止可捕获 NRE，覆盖 `MemApiCombat.IsTargetable` / `SetRotation` / `FaceTarget` / `FaceAwayFromTarget`。

## 敌对列表、标记与描边

- 实体表与当前目标共用分类：非小队 `BattleNpc` 通过 `CanUseActionOnTarget(7411, target)` 判定敌对，训练木桩（`MemApiCombat.TrainingDummyNameId = 541`）单独标为可攻击目标。原始敌对标志只用于区分副本敌对列表外的机制目标。
- 敌对列表只读 `UIState.Instance()->Hater`（32 槽，仅 `EntityId` 与 `Enmity`，无血量/可选性，需结合实体分区与 `CheckActionRange` 判定）；不用 `AgentHUD` 的队友仇恨条。它归属 `ICombatFrameSnapshotSource`（`SupportsEnemyList` + `TryCopyEnemyList`），采样失败整帧跳过，不发“0 敌人”可信帧。
- `NativeTargetMarkers` 在框架线程借用 `MarkingController` 目标标记表（攻击 1–8 槽位 `[0,1,2,3,4,14,15,16]`，禁止 `[8,9]`）。
- `MemApiTarget.TrySetHostileTarget` 按候选 `ObjectId` 复核实时 `DataId`、敌对/木桩性、存活、可选性与预期当前硬目标一致后再切换，并读回确认。
- `MemApiTargetOutline` 每帧按实例 ID 与 `DataId` 重查原生模型并仅清除自身写入的颜色；浮层标记按当帧活动相机投影为可空视口坐标。

## 充能与复唱组

- `Elapsed` 表示当前已积攒时间，消耗一层是扣除单次复唱而非清零；等级同步下组的 `Total` 可能仍按满层记账。多充能动作单次复唱取 `GetAdjustedRecastTime`、层数上限按有效等级计算；普通动作与公共 GCD 读组时长。剩余可用时间 = `max(0, 单次复唱 − Elapsed)`，附加复唱组与主冷却取较大者。
- `CheckActionRange` 仅按 `ActionManager.GetActionInRangeOrLoS` 返回码分流（566 → `OutOfRange`，562 → `LineOfSightBlocked`），不自建 `BGCollisionModule` 射线。
- `CastRemainingMs` 对非玩家角色加 `0.3s`（`MemApiCombatFrameSnapshotSource.NpcCastFinishDelaySeconds`，对应 BossMod 的 `NPCFinishDelay`），补偿客户端读条短报。
- `NativeBattleCast` 与 `NativeBattleStatuses` 判空后整体有界复制原生结构，缺失时仅缺该角色对应字段而不阻断帧发布。

## 事件、爆发药与窄口子 `ITargetFacts`

- `CopyEvents` 仅以 `ActionManager.LastUsedActionSequence` 为源；未推进报空批，不可用报 `EventLossKind.Unavailable`，不合成事件。`RecastAdvanceDetector` 两级判定（`ActionId` 变更，或同 `ActionId` 但 `Elapsed` 回退）且每帧刷新基线。
- 爆发药 `CanonicalId == 0` 由宿主每帧解析；解析不到报 `ResolvedId = null`，`Freeze` 返回 `ActionUnavailable`。
- `ITargetFacts` 为 `MemApiTarget` 开出三处原始事实窄口子（`CanUseActionOn` / `ShieldPercent` / `HasPositional`），只传事实不传算法结论，使 `MemApiTarget` 其余成员在模拟环境下直接运行真实实现。

## 验证

```powershell
dotnet build src/AEAssist4 -c Debug -p:Platform=x64
```
