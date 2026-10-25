## 1. 契约语义：药水的物品 id 由宿主解析

- [x] 1.1 `ActionCatalogEntry` 类型注释写明 `Kind == Potion` 允许 `CanonicalId == 0`，含义是"物品 id 由宿主按用户配置决定"，并说明失败落点是"不吃药"。
- [x] 1.2 `ActionStateSnapshot.CanonicalId` / `ResolvedId` 注释扩充：`ResolvedId` 的 null 既表示"无需变换"也表示"宿主未能解析"。
- [x] 1.3 `IntentBuild.Potion` 注释指向该语义。
- [x] 1.4 Contracts 的 `AGENTS.md` 补约定 17（`CanonicalId == 0` 只对药水开放、失败方向、与容量/去重的关系）。

## 2. 放宽 catalog 校验

- [x] 2.1 `RotationManager.InvalidCatalog`：`Kind is not (Virtual or Potion) && CanonicalId == 0` 才判非法。
- [x] 2.2 同方法里按 `CanonicalId` 分组的一致性校验跳过 `CanonicalId == 0` 的条目（多个待解析条目之间没有"同一实体"可言）。
- [x] 2.3 `CollectDeclaredActionIds` 补注释：药水声明 0 不占 id 去重配额，但仍占 catalog 条目配额。

## 3. 宿主侧药水设施

- [x] 3.1 新增 `Config/PotionStat.cs`：枚举值即游戏 `BaseParam` RowId（1/2/4/5）。
- [x] 3.2 新增 `Framework/MemApiInterface/PotionItemInfo.cs`。
- [x] 3.3 `IMemApiData.GetPotionItems()` + `MemApiData` 实现（按物品表字段筛，结果缓存一次）；Simulator 的 `MockMemApiData` 补实现。
- [x] 3.4 新增 `Framework/Services/IPotionItemResolver.cs` + `PotionItemResolver.cs`：`JobId → PotionStat` 表 + 读 `Configuration.CombatRoutine.PotionChoices`；职业无属性或未配置返回 null。
- [x] 3.5 `CombatRoutineSettings` 删 `PotionAllowlist`/`ItemAllowlist`，加 `PotionChoices`。
- [x] 3.6 `MemApiCombatFrameSnapshotSource` 物品/药水分支按 `IPotionItemResolver` 每帧解析；解析不到报 `ResolvedId = null`。

## 4. 删除作者代发药水/物品的宿主路径

- [x] 4.1 删 `ICombatRoutineService.RequestPotion` / `RequestItem` 与 `CombatRoutineService` 的对应实现。
- [x] 4.2 `RequestUtility` 去掉 Potion/Item 分支与 `kind` 推断；保留 Sprint。
- [x] 4.3 Contracts 的 `UtilityKind` 删 `Potion` / `Item` 成员并注明原因。
- [x] 4.4 测试里 `ICombatRoutineService` 的空实现桩同步删除这两个方法。

## 5. Demo 改用宿主解析的药水

- [x] 5.1 `BardActions` 删三个 Gemdraught 的物品 ID 常量与 catalog key，换成单个 `PotionKey`；`Potion` 工厂改为只收 key、`CanonicalId` 填 0。
- [x] 5.2 引用点全改：`OgcdRuleTable`、`BardPlans`（6 处起手序列）、`BardRequests`（priority request 模板）。
- [x] 5.3 测试里的 key 字面量同步：`BardCoreRotationTests`、`BardInteractiveTests`。

## 6. AoE 形状按技能声明

- [x] 6.1 新增 `Bard/BardAoeShapes.cs`：锥形 12y/±45°、目标中心圆 5y 常量 + `ConeTowardCurrentTarget` / `CircleOnCurrentTarget` 两个可空 struct 工厂；朝向读不到退回玩家自身朝向，玩家位置也没有才返回 null。
- [x] 6.2 `BardResolverSetup.IsAoe` 改泛型收 `TShape?`，删 `AoeShapeFor`。
- [x] 6.3 三个调用点各传自己的形状：Ladonsbite → 锥形；Shadowbite / RainOfDeath → 目标中心圆。
- [x] 6.4 删 `BardActions` 里的全局形状常量。

## 7. 设置窗口

- [x] 7.1 `CoreEntry` 补 `_windowSystem.AddWindow(ConfigWindow)`。
- [x] 7.2 `ConfigWindow` 实现四个属性的物品下拉（图标 + 名称 + 品级，品级降序），选中即 `Configuration.Save`；当前职业对应的属性加标注。
- [x] 7.3 `Config/loc/zh-cn.json` 与 `en.json` 补键。
- [x] 7.4 `Framework/Services/AGENTS.md` 服务表补 `PotionItemResolver`。
- [x] 7.5 `Framework/MemApi/AGENTS.md` 补"爆发药：作者声明意图，宿主解析物品"一节，并标注过滤规则未经客户端核验。
- [x] 7.6 模拟器直接调 `ConfigWindow.Draw()` 内容（自己起窗口壳，不复制布局），并放开 `InternalsVisibleTo("AEAssist4.Simulator")`——否则设置界面在模拟器里也看不到。

## 8. 测试

- [x] 8.1 新增 `PotionItemResolverTests`：职业 → 属性映射（含基础职业）、能工巧匠/未知职业无属性、已配置可解析、未配置返回 null、配 0 视同未配。
- [x] 8.2 新增 `AoeShapeFollowsTheSkillNotTheJob`：同一堆敌人放在玩家背后，Ladonsbite（锥形）退回单体、Shadowbite（目标中心圆）判成 AoE。
- [x] 8.3 新增 `TargetCentredSkillCountsUnitsBehindThePlayer`：RainOfDeath 的判定不受玩家朝向影响。
- [x] 8.4 `HitboxesSelectAoeAtInclusiveThreshold` 按 12y 锥形重摆距离，保留"相切算命中"的断言。
- [x] 8.5 `DemoPackageTests` 的 catalog 断言更新：条目数 43 → 41、药水 3 → 1、药水条目 `CanonicalId` 必须为 0、其余条目仍必须非零。
- [x] 8.6 `HeadlessCombatHarness` 的动作快照按契约解析药水条目（`CanonicalId == 0` → 填一个固定假物品 id），让测试替身与真实来源行为一致。

## 9. 验证

- [x] 9.1 `dotnet build AEAssist4.sln -c Release` 通过（0 警告 0 错误）。
- [x] 9.2 `dotnet test test/AEAssist4.CombatRoutine.Tests -c Release` 307 通过 / 0 失败。
- [ ] 9.3 模拟器里勾上 "Host settings window"，确认四个下拉列出药水、选中后落盘、切职业后"（当前职业）"标注跟着变。（模拟器已能显示该窗口，但需要图形环境；本次未实机跑过）
- [ ] 9.4 上线核验 `GetPotionItems` 的过滤规则在 7.3 客户端下是否筛出正确结果。
- [ ] 9.5 上线核验形状数值（12y/±45°、5y）与游戏表现一致。
