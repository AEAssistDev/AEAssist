# 目标选择器

目标选择器位于 `src/AEAssist4/Modules/TargetSelector/`，配置类型 `TargetSelectorSettings`（`src/AEAssist4/Config/TargetSelectorSettings.cs`），可独立于 ACR 运行。开启 ACR 时，选敌在同帧早于时间轴与调度器执行，后续阶段直接看到已确认的新目标。

## 设置与通用过滤

主窗口左侧「目标选择器」提供以下配置项（默认按场景自动选敌，无单独的智能开关）：

| 设置项 | 属性名 | 默认值 | 说明 |
|---|---|---|---|
| 自动选择敌人 | `Enabled` | `false` | 允许插件自动选中、切换或清除硬目标 |
| 优先选中攻击标记目标 | `PrioritizeAttackMarkers` | `false` | 在允许候选中优先选「攻击 1」–「攻击 8」（按编号升序），再按其他条件排序 |
| 排除带禁止标记的目标 | `ExcludeIgnoreMarkedTargets` | `false` | 从自动选敌与 AoE 选优中排除带「禁止 1」/「禁止 2」的敌人 |
| 排除训练假人 | `ExcludeTrainingDummies` | `false` | 按帧中 `IsDummy` 标记排除训练假人，不强制清除手动选中的训练假人 |
| 当前有目标时不切换 | `KeepCurrentTarget` | `false` | 硬目标槽非空时不切换（含自动选中的目标），清空后恢复自动选敌 |
| 固定选敌优先级 | `Priority` | `Nearest` | 供普通副本场景排序：最近、最大生命值最高/最低、当前生命值最高/最低 |

通用规则与节流：

- **距离与排除**：上限固定为 30 雅尔姆（水平命中圈间距）。已死亡、不可选中、超距、近期视线被阻挡、当前 HP 为 1，以及带有在线无敌名单（`OnlineDataCenter.InvincibleStatus`，来源 `aeassist-acr/Resource/InvincibleStatus.json`，断网沿用缓存；含剩余时间为 0 的常驻效果）状态的敌人均不参与选敌与 AoE 选优。
- **目标失效释放**：自动选中的敌人变为无敌、HP 降为 1、被打上禁止标记或超出当前场景允许范围时，选择器切换至其他候选；无替代目标时释放该自动目标。
- **节流与保留**：默认每 150 ms 评估一次（`TargetSelectorService.EvaluationIntervalMs`）；当前 FATE、排除集合、策略/AoE 提供者变化或深层迷宫自动目标脱战时立即重评。保留玩家手动选中的友方或交互对象；手动切换到有效敌对目标后保留 1.2 秒（`ManualSelectionHoldMs`）。倒计时、PvP、死亡、读图与玩家被占用时暂停切换；读条期间仍可自动获取和切换硬目标。同级优先保留当前目标，其余并列在智能场景按距离、在固定场景按最小实体 ID 决胜。

## 按场景自动选敌

`Enabled` 开启时，`SmartTargetContext.Resolve` 按以下顺序判定场景，距离上限、无敌/1 HP 过滤、标记设置、手动宽限期与「当前有目标时不切换」均生效：

| 顺序 | 场景 | 判定与选敌策略 |
|---|---|---|
| 1 | 深层迷宫 | `InDeepDungeon == true`；仅选已进战敌人（含其他玩家拉进战斗的敌人），同级按距离最近排序。 |
| 2 | FATE | `ActiveFateId > 0`；仅选同 FATE ID 的敌对单位，优先级为敌对列表内 > 正在攻击自己 > 其他，同组按当前生命值最低排序；无候选时等待。 |
| 3 | 普通副本 | `DutyState == InProgress`、`IsDutyStarted.HasValue` 或 `ContentId > 0`；等起始圈解开后选敌，先比较副本机制优先级，再按攻击标记与 `Priority` 排序。战斗中或敌对列表非空时受敌对列表约束；无列表时战斗中仅选已进战敌对实体。 |
| 4 | 野外精英狩猎 | 存在存活且可选中的非 FATE 狩猎怪（`NotoriousMonster` 核对 BaseId 与 NameId）且计入高度差的命中圈间距 ≤ 20 雅尔姆时进入；仅选狩猎怪，当前已选中狩猎怪保留距离放宽至 25 雅尔姆。 |
| 5 | 普通野外与房区 | 优先敌对列表内以自己为目标的敌人，再按距离排序。敌对列表为空且未勾选「排除训练假人」时，可选中 30 雅尔姆内的训练假人（含住宅区训练假人：`MemApiCombat.IsDummy` 按 `NameId == 541` 识别，快照采样与 `MemApiTarget.TrySetHostileTarget` 对其豁免 `StatusFlags.Hostile` 检查）。 |

野外挖宝触发无 `ContentId` 的副本绑定时，带宝箱标记的敌对怪物（`IsTreasureHuntEnemy`）在进入敌对列表前亦可入选。

## 接入副本规则（`IDutyTargetRule`）

1. 在 Core 实现 `IDutyTargetRule` 并标注 `[Service(typeof(IDutyTargetRule))]`，在 `TerritoryIds` 中声明适用区域（同地图多内容时在规则内复核 `frame.Encounter.ContentId`）。
2. `GetPriority` 只读当前帧，返回 `null` 排除、`0` 无偏好、正数提高优先级、负数降低优先级；同地图多条规则的优先级相加，任一返回 `null` 即排除。
3. `GetExclusiveTarget` 可返回当前机制要求唯一考虑的目标 ID（目标暂时不可选时等待）。
4. `IsMechanicTarget` 可将客户端未标 `Hostile` 的可攻击机制单位纳入候选（写入经 `IMemApiTarget.TrySetMechanicTarget` 复核战斗 NPC 类型与身份）。

规则按 `TerritoryId` 预分组，单帧线性遍历复用工作表，通用排序无堆分配。

## 联动 ACR 的 AoE 选优

开启「启用 AoE」后，选择器在副本战斗中（`DutyState == InProgress && InCombat == true`）、玩家未读条、ACR 启用且无活动序列时调用当前 ACR 的可选 `IAoeTargetingProvider`（经 `.AoeTargeting(callback)` 注册）。关闭「自动选择敌人」时，AoE 建议与技能目标描边照常生效：

- 副本排除规则先执行，仅最高副本优先级的候选参与 AoE 主目标比较，其余可攻击敌人计入覆盖统计；
- AoE 建议须覆盖至少 2 个允许攻击的敌人，且不命中任何被过滤的存活敌人（含副本排除、禁止标记、无敌、列表外或视线阻挡单位）；
- 硬目标仍按副本与用户策略排序，AoE 建议独立下发给同帧 ACR 供对应技能使用；
- 候选与覆盖缓冲固定为 256 槽，超容回退通用排序；评估受 150 ms 节流控制。

机工包已接入：开启「启用 AoE」后，按散射/霰弹枪/自动弩/毒菌冲击扇形、回转飞锯直线及掘地飞轮/全金属爆发目标圆形预估下一发 GCD 总威力（含命中圈、次要目标衰减与毒菌增益时长）。

绘灵法师按即将施放的魔法或能力技评估总威力。肖像与彩虹点滴取玩家朝主目标的直线，其余范围输出取目标圆形。详情见 [绘灵法师 PvE ACR](../acr/docs/ai-acr/pictomancer-baseline.md)。

## 内置副本规则

| 规则类 | 适用内容 | 选敌规则 |
|---|---|---|
| `MandragoraCrewTargetRule` | 10 个挖宝副本（区域 558/712/725/794/879/924/1000/1123/1209/1279） | 按 `BNpcName` 连续 ID 顺序独占锁定：洋葱 → 茄子 → 蒜头 → 番茄 → 王后；当前顺位存活期间仅考虑该单位，击破后切下一顺位，清完恢复常规选敌。 |
| `WindurstAlexanderTargetRule` | 温达斯第三巡行（区域 1368，内容 1117） | 戈耳狄系统（`DataId` 19805）带绝对防御状态 5377 时排除，无盾时优先级 +1；亚历山大（`DataId` 19804）带状态 5376 时排除。读取帧内状态（含剩余时间 0），移除后立即恢复。 |
| `PilgrimsTraverseTargetRule` | 朝圣交错路 91–100 层（1290/1041）、卓异的悲寂歼灭战（1333/1065）与深想战（1311/1063） | 卓异的悲寂（`DataId` 18666/18670）要求玩家带光之回音（4560），被侵蚀的食罪灵（18667/18671）要求暗之回音（4559）；不满足或目标停在 1 HP 时排除。 |
| `MesoTerminalTargetRule` | 永久幽界中央终端老二（区域 1292，内容 1028） | 玩家带「罪犯被捕」α/β/γ/δ（4542–4545）期间仅攻击对应处刑人（`DataId` 18576–18579），若其 12 雅尔姆内出现非敌对标记的焦热刑具（`DataId` 18642）则优先击破刑具；获得「破狱」（4550）后恢复攻击所有处刑人；开场未分配且处刑人带「捉拿罪犯」（4546–4549）时暂排。 |
