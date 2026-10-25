## Why

Demo 诗人 ACR 里有两处"作者硬编码了本该由宿主或游戏数据决定的东西"，它们暴露的是同一类问题：ACR 越权持有宿主或用户的决策。

**1. 爆发药 ID 写死在 ACR 里。** `BardActions.cs` 把 Grade2/3/4 Gemdraught 三个物品 ID 直接声明进 catalog，规则与起手序列引用 `Grade4GemdraughtKey`。但"吃哪瓶药"是用户偏好，不是作者能替用户决定的事——用户的库存、版本进度、副本同步等级都可能不同。旧框架（`PotionSetting`）的做法是宿主持有 `Job → 属性`（力/敏/智/意）映射表，用户按属性选物品 ID，ACR 只问"当前职业该吃哪瓶"。

本仓其实埋了半套（`CombatRoutineSettings.PotionAllowlist` + `ICombatRoutineService.RequestPotion`），但：

- **全仓没有任何地方往 `PotionAllowlist` 里写**，`RequestPotion`/`RequestItem` **在生产代码里零调用者**；
- 它们合成 `host.utility.{id}` 当 ActionKey，而 `CombatRoutineService.Freeze` 是按 ActionKey 在 catalog 里查 `ResolvedId` 的——**这个键永远查不到，这条路径本来就是坏的**。

**2. 所有 AoE 技能共用一个锥形。** `BardResolverSetup.AoeShapeFor` 只造一个 `AoeCone(25, ±45°)` 给三处判定共用。但诗人的 AoE 分属两种形状（BossMod 作者已按游戏数据核对并标注）：

| 形状 | 技能 | 参数 |
|---|---|---|
| 锥形（玩家为顶点，朝目标） | QuickNock / Ladonsbite | 12y，±45° |
| 目标中心圆 | WideVolley / Shadowbite、RainOfDeath、ResonantArrow、RadiantEncore | 半径 5y |

游戏文本佐证：Ladonsbite 是 "all enemies in a **cone** before you"，WideVolley/Shadowbite 是 "target and all enemies **nearby it**"。所以现在 Shadowbite 与 RainOfDeath 的判定**形状错**（拿锥形判目标中心圆），Ladonsbite **半径错**（25y 应为 12y）。

**顺带发现的阻断项**：`ConfigWindow` 从未被加进 `WindowSystem`（`CoreEntry.cs` 只 `AddWindow(_mainWindow)`），点 Dalamud 设置按钮只会把 `IsOpen` 置位、窗口永不绘制。因此"设置界面"实际上从不存在。

## What Changes

### 爆发药：作者声明意图，宿主按用户配置解析物品

- **BREAKING（语义）**：`ActionCatalogEntry` 的 `Kind == ActionKind.Potion` 允许 `CanonicalId == 0`，含义是"物品 id 由宿主解析"。其他 `Kind` 仍要求非零。不改 record struct 字段，**不升 `AbiMajor`**——按 Contracts 约定 15，这是语义扩充而非布局变更。
- `MemApiCombatFrameSnapshotSource.TryCopyActionStates` 的物品/药水分支**每帧**解析：`CanonicalId == 0` 时按玩家职业查 `IPotionItemResolver`，解析得到就填 `ResolvedId`，解析不到就报 `null`（沿用虚拟动作那条已确立的约定）。**失败落点是"不吃药"，不是"吃错药"。**
- 新增宿主设施：`Config/PotionStat.cs`（值即游戏 `BaseParam` RowId）、`Framework/MemApiInterface/PotionItemInfo.cs`、`IMemApiData.GetPotionItems()`（按物品表字段筛出真爆发药，非硬编码清单）、`Framework/Services/IPotionItemResolver` + `PotionItemResolver`（职业 → 属性 → 用户选择）。
- `CombatRoutineSettings` 删 `PotionAllowlist`/`ItemAllowlist`，加 `PotionChoices: Dictionary<PotionStat, uint>`。这是**全局**用户偏好，不放进按 `(PackageId, RotationId)` 存的 `host-preferences.json`（作用域不对）。
- `RotationManager` 放宽校验：`Kind == Potion` 时允许 `CanonicalId == 0`；按 `CanonicalId` 分组的一致性校验跳过 0（多个待解析条目之间没有"是不是同一个实体"可言）。
- Demo 侧：三个 Gemdraught key 合并为一个 `PotionKey`（`CanonicalId` 0），引用点全部改过去。

### 删除作者代发药水/物品的宿主路径

- **BREAKING**：删 `ICombatRoutineService.RequestPotion` / `RequestItem`、`CombatRoutineService.RequestUtility` 里的 Potion/Item 分支、`UtilityKind.Potion` / `UtilityKind.Item`。**保留** `RequestSprint`（宿主 UI 在用）。

### AoE 形状按技能声明

- 新增 `Bard/BardAoeShapes.cs`：锥形 12y/±45°、目标中心圆 5y 两组常量与两个可空 struct 工厂。参数是 BossMod 按游戏数据核对过的值，属**手工抄录**，版本更新需复核。
- `BardResolverSetup.IsAoe` 改成泛型 `IsAoe<TShape>(frame, context, TShape?) where TShape : struct, IAoeShape`：形状由调用方传入，`null` 表示"判不了"退回单体。走约束调用，**零装箱**（符合 Contracts 约定 14）。
- 三个调用点各传自己的形状：Ladonsbite → 锥形，Shadowbite / RainOfDeath → 目标中心圆。
- 删 `AoeShapeFor` 与 `BardActions` 里两个全局形状常量。

### 设置窗口真正可用

- `CoreEntry` 补 `AddWindow(ConfigWindow)`——不修则后面所有设置控件都看不见。
- `ConfigWindow` 实现四个属性各一个物品下拉（图标 + 名称 + 品级，按品级降序），选中即落盘（宿主无自动刷盘）。
- `Config/loc/zh-cn.json` 与 `en.json` 补键（中文不得进代码字面量，AEAS0001 强制）。

## Impact

- 受影响 spec：`combat-routine-action-catalog`、`combat-routine-configuration`、`combat-routine-utility-actions`、`combat-routine-package-demo`。
- ACR 作者可见面：药水声明方式变化（**旧写法仍能编译**——`CanonicalId` 非零的 Potion 条目语义不变，只是不再被 Demo 使用）。
- 离线不可验证项（见 design.md "验证边界"）：物品表过滤规则、形状数值、`GetPotionItems` 在 7.3 客户端上的实际结果。
