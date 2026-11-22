# Framework / MemApi — Dalamud 访问适配层

对 Dalamud 数据/状态/对象/纹理/命令/内存的访问只在这里，经 `IMemApiXxx` 暴露。接口是替换点；挡住 Dalamud 的是目录位置，签名允许 `IBattleChara` 这类游戏对象类型。`MemApi/` 与 `MemApiInterface/` 共用命名空间 `AEAssist4.Framework.MemApi`，"只依赖接口"不能靠 `using` 判断，只能看引用的类型名。

## 本目录顶层类型

一个文件一个适配器，除 `MemApiTexture` 外都标 `[Service(typeof(IMemApiXxx))]` + `internal sealed`：

`MemApiClient`（职业、死亡）、`MemApiData`（爆发药清单）、`MemApiTextures` / `MemApiTexture`（取图入口 / 取到的纹理）、`MemApiAction`（冷却/GCD/充能/连击/读条/射程/速度）、`MemApiAura`（战斗/读图/被占用）、`MemApiTarget`（护盾、身位；成员全真实现）、`MemApiCombat`（移动/职能/Boss）、`MemApiDuty`（副本/天气/PvP）、`MemApiIcon`、`MemApiCountdown`、`MemApiJobGauge`（20 职业量谱；唯一做枚举镜像与摊平）、`MemApiCombatFrameSnapshotSource`（帧快照）、`MemApiTargetFacts`（`ITargetFacts` 线上实现）、`RecastAdvanceDetector`、`JobGaugeMapping`、`RecastGroupBaseline`、`RecastGroupSnapshot`。

- `MemApiEnemyActionEffects` 通过 `IMemApiEnemyActionEffects` 提供群攻采集用的有界结算队列。`ActionEffectCaptureMemory` 检查原生入口是否可执行，并有界复制 SDK 动作效果结构。采集状态由宿主战斗帧控制，原生监听在关闭记录或卸载时释放。

只有 `MemApiAction` 实现 `IFrameworkUpdate`（优先级 3）：`AnimationLock`、技能/咏唱速度、暴击/直击/信念最多落后一帧；属性读 `UIState.Instance()->PlayerState.Attributes`（`PlayerAttribute`：CriticalHit 27 / DirectHitRate 22 / Determination 44 / SkillSpeed 45 / SpellSpeed 46），与 `ActionManager` 分开判空。`MemApiDuty` 的 `IPartyList` 只为判人数，`Length` 不含自己。

## 接口层（`MemApiInterface/`）

只有声明、没有实现：17 个 `.cs` 全是接口/枚举/纯值，没有 `unsafe`、没有 FFXIVClientStructs；唯一裸句柄是 `IMemApiTexture.ImGuiHandle` 的 `nint`。接口文件 `IMemApiAction` / `IMemApiAura` / `IMemApiClient` / `IMemApiCombat` / `IMemApiCountdown` / `IMemApiData` / `IMemApiDuty` / `IMemApiIcon` / `IMemApiJobGauge` / `IMemApiTarget` / `IMemApiTargetOutline` / `IMemApiTexture` / `IMemApiTextures` / `ITargetFacts`，纯值 `PlayerInfo` / `PotionItemInfo` / `ActionTarget`。

- 接口 `IMemApiXxx`，值类型不加 `MemApi` 前缀；量谱直接返回契约类型，不另开 `<职业>GaugeData`。具体类型不进容器，Simulator 替换的必须是接口。
- 公开成员写中文 XML 注释，必须说清"读不到"长什么样（null / 默认值 / Unavailable）；纯值里没有就填默认值，不用乐观值伪装可用。
- `IMemApiTexture` 与 `IMemApiTextures` 只差一个 s，是两个不同的东西；`MemApiTexture.Dispose()` 是空实现（包的是共享缓存 wrap，所有权不在调用方）。
- `FrozenDataId` 是"锁定那一刻的同一性佐证"：`ObjectId` 会被回收。`ValidateLive` 在它有值时要求实时 `DataId` 一致，否则报 `TargetUnavailable`——不重新解析、不改打另一个；地面坐标形态留 null。

## 环境面

判据是"这个读数能不能由替身转发"。转发不了的只有四类：`ICombatFrameSnapshotSource`（读世界）、`IMemApiAction`（读写同一子系统，拆两处就会有两个答案）、`IMemApiAura` + `IMemApiClient`（帧外标量，跳帧时也要能判）、`IClock`（唯一时基）。其余 9 个由替身转发或报不可用；别用"会不会随战斗变化"当判据。

## 读不到时取哪一侧：每个调用点各自判

真机窗口期地址是 0；模拟环境里世界实体的 `Address` 恒为 0。返回值不统一：

- `GetRemainingGCDMs` → `600f`（`GcdUnreadableRemainingMs`）：0 放行 GCD lane，只有 `500 < v < 780` 两条 lane 都关。
- `GetCooldownMs` / `GetNextChargeMs` → `+∞`：这里 0 是"现在就能按"的乐观值。
- `GetGCDDurationMs` → `0f`：只与剩余配对才参与判定；只判它一个 0 会敞开 oGCD lane。
- `IsMoving` → null；`IsTargetable` → false；`GetCurrentTerritoryId` → `IClientState.TerritoryType`。

`float.PositiveInfinity` 不能用在 GCD 剩余上：.NET 9 起 float→int 饱和，`int.MaxValue` 让 oGCD lane 反而敞开。

## `Instance()` 的两种读不到

`Instance()` 解析不上报 null，脱离游戏进程时直接抛 `InvalidOperationException`。要区分这两者时用 `MemApiAction.ReadableInstance()`，只喂提交闸门与"还要多久"，不推广到每一处 `Instance()`。

- 甲族（`Instance()` 取不到就抛）：紧跟的 `if (x == null)` 永不成立，是有意保留的死分支——去掉等于把真机的"取不到"变成解引用。
- 乙族（`Address == 0`）：世界实体恒如此，判空是活的，挡住的是可捕获的 NRE。活分支：`MemApiCombat.IsTargetable` / `SetRotation` / `FaceTarget` / `FaceAwayFromTarget`。

## 敌对列表

- 实体表和用户选中目标共用分类：非小队的战斗 NPC 读取游戏的 `StatusFlags.Hostile`，训练木桩仍单独标成可攻击目标；不能把可选中的宠物、召唤物或助战 NPC 算成敌人。
- `MemApiTargetOutline` 根据实例 ID 和 DataId 每帧重查原生模型。清理时只撤下同一模型上由它设置的颜色。目标上方的标记位置按这一帧的活动相机投影，传给浮层绘制的是可空的视口坐标。
- 帧上的敌对列表只从 `UIState.Instance()->Hater` 读（32 槽，每槽只有 `EntityId` 与 `Enmity`）：**没有** `IsTargetable`/距离/血量，所以"这个目标现在能不能打"要回到帧实体分区与 `CheckActionRange` 判。不要用 `AgentHUD` 的 `CurrentTargetId`/`HudPartyMemberEnmity`——那是队友仇恨条 HUD，不是敌方列表。
- 它是 `ICombatFrameSnapshotSource` 的成员（`SupportsEnemyList` + `TryCopyEnemyList`），不是新开接口：替身要能转发，放新接口就会绕开 `SimulatorEnvironment` 的三张表。
- 地址读不到/未登录的语义与其它分区一致：不支持报 `Unavailable`，支持但这一帧失败返回 false → 发布器整帧跳过，绝不发一份"敌人数量为零"的可信帧。
- `MemApiTarget.TrySetHostileTarget` 只按候选的 EntityId 查询一个实时对象，复核 BaseId、敌对性、存活和可选状态，并要求当前硬目标仍与采样一致。写入后读回确认。

## 射程、充能、读条

- `CheckActionRange` 只用 `ActionManager.GetActionInRangeOrLoS` 按返回码分流：566 超距、562 视线被挡，对的是锁定后的提交目标。别自己打 `BGCollisionModule` 射线：那是第二套判定，且 `ErrorCode` 必须把 `OutOfRange` 与 `LineOfSightBlocked` 分开。
- `Elapsed` = 当前攒了多少，用掉一层是扣除而不是清零。等级同步后，组的 `Total` 仍可能按未同步的层数记账。多充能动作的单次复唱用 `GetAdjustedRecastTime`，充能上限用有效等级；普通动作和公共 GCD 继续读组时长。"还要多久能用" = `max(0, 单次复唱 − Elapsed)`，附加复唱组与主冷却取较大者。
- `CastRemainingMs` 对非玩家角色加 0.3 秒（`NPCFinishDelay`，在 `MemApiCombatFrameSnapshotSource.cs`）：NPC 上报一贯短 0.3 秒，按它算打断会落在读条之后。

## 事件与爆发药

- `CopyEvents` 的唯一来源是 `ActionManager.LastUsedActionSequence`；未推进报空批；没有可靠事件源时报 `EventLossKind.Unavailable`，不得合成事件。
- 反查判据两级：`ActionId` 变了；或 `ActionId` 不变但 `Elapsed` 被拉回去。只认一级时"同一动作连续两发"认不出，那发 attempt 会挂满 3000ms；换基线的规则是每帧都换。
- 爆发药：`CanonicalId` 为 0 = 物品 id 由宿主解析；`TryCopyActionStates` 每帧解析，解析不到报 `ResolvedId = null`（不是 0），下游 `Freeze` 返回 `ActionUnavailable`，落点是"不吃药"。

## 窄口子 `ITargetFacts`

`MemApiTarget` 的成员里只有 3 处读会撞墙（`CanUseActionOn` / `ShieldPercent` / `HasPositional`），其余成员（含全部身位几何）只依赖服务接口与标量。口子里只装原始事实、不装结论——答"BaseId 是不是全方位"，不答"有没有身位"；结论进接口等于把算法复制过去。同样的做法不在 `IMemApiAction` 上做：24 处 `ActionManager.*`，抽口子消不掉重复。

## 约定

1. 指针读取封装在 `unsafe` 方法内，接口不暴露指针；`[Service]` 只出现在 `MemApi/`。
2. 适配器 `MemApiXxx`、接口 `IMemApiXxx`，命名空间共用。
3. 接口允许 `IBattleChara` / `IGameObject` 与 Core 纯值；能只传标量就别塞 `IBattleChara`。

## 验证

```powershell
dotnet build src/AEAssist4
```
