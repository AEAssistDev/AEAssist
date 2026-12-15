# ACR 实战与工程错题集

本文档沉淀自生产 ACR（以 `AEAssist.ACR.BlackMageAI` 4 人本实战日志排查、全量重构及国服 7.58 实战日志复盘为蓝本，覆盖 `P-01`–`P-15`）的高频故障模式与修复范式，用于指导全仓 23 个 ACR 包的横向巡检、策略升级与回归测试建设。

规则与宿主边界参见 [strategy-optimization-playbook.md](strategy-optimization-playbook.md)、[negative-results.md](negative-results.md) 与 [acr/docs/README.md](../README.md)。

---

## 一、错题条目（按六大维度归类）

### 维度 A：脱战过渡与接战衔接

#### P-01 脱战准备未接入 `ResolverLane.Pull`，导致波次间隙资源停滞
- **症状与日志特征**：4 人本每波小怪结束进入脱战跑图阶段后，续战准备技能（如 `Transpose`、`UmbralSoul`、`Meditation`、`Soulsow`、画作等）完全不触发；下一波开怪顶着 0 MP 或空状态硬吃前摇。
- **根因模式**：宿主调度器 `CombatScheduler` 在脱战且非倒计时状态下只扫描 `ResolverLane.Pull` 队列，不调用 `Gcd` / `Ogcd` / `Always`（`IsProactiveAttack` 仅针对主动攻击）；仅在 `Gcd` / `Ogcd` 里处理无目标分支无法在脱战跑图期间执行。此外，脱战时 GCD 空闲但 `ExecutionWindow.CanSubmitOgcd` 为 `false`，未标注 `AllowIdleOgcd = true` 的能力技意图会被提交门拦截。
- **修复范式**：
  - 在 `*PackageEntry` 的构建链中显式注册 `.Resolver(ResolverLane.Pull, ...)`，排在 `Always` / `Gcd` / `Ogcd` 之前（参照 `BlackMagePackageEntry`、`PictomancerPackageEntry`、`MonkPackageEntry`）。
  - 脱战能力技（如 `BlackMagePolicy.PickPull` 中的 `Transpose`）必须设置 `AllowIdleOgcd = true`，并在 `CanSubmitOgcd || CanSubmitIdleOgcd` 时提交。
  - 必须加完整守卫：`InCombat != true`、`TargetSelection.PhaseOf(frame) != TargetSelectionPhase.Countdown`、`Player.IsDead != true`、`Encounter.IsBetweenAreas != true`、`Encounter.DutyState != DutyState.Complete`，以及玩家可控的功能开关。
  - 脱战转换收益裁决按**下一波净收益最高**原则决定，而非机械保留旧态（例如黑魔 100 级脱战即使持有 6 层 `AstralSoul`，`Transpose` + `UmbralSoul` 回满冰 3、3 灵极心与 10,000 MP 跳过 2 个战斗内冰 GCD 的收益仍高于保留 0 MP 耀星；仅在**战斗中短暂停手** `!TryAttackTarget` 时保留 6 层防目标闪烁误清）。
- **适用职业**：`BlackMage`、`Monk`、`Reaper`、`Pictomancer`、`Summoner`、`Dancer`、`Samurai` 及所有带脱战姿态/量谱/画作维护的职业。
- **回归测试要点**：覆盖脱战 `Pull` 转换链路、回满后返回 `NoDecision`、`DutyState.Complete` 不误触发、开关关闭不触发。

#### P-02 接战窗口 (`PickPrecombatGcd`) 状态卡死或硬编码单体目标数
- **症状与日志特征**：队友或坦克已开怪（`target.InCombat == true`）而玩家自身尚未进入战斗（`Encounter.InCombat != true`）的最初几帧内，角色原地发呆不出手；或者面对多目标小怪群却打出单体 DoT / 单体填充技。
- **根因模式**：`PickPrecombatGcd` 假设玩家必为无属性或固定起手态：一旦脱战准备（如 `UmbralSoul` / 蓄力 / 舞步）已赋予初始状态，未匹配该分支时直接返回 `NoDecision`；或在预战分支中对 `ThunderFor` 等方法硬编码 `hits = 1`。
- **修复范式**：
  - 在 `PickPrecombatGcd` 中先刷新 `_timeline`，并通过 `CircleHits` 计算实际集群目标数 `hits`，按 `aoe` / `cleave2` 分别选择群怪或单体技能。
  - 按当前已持有的资源状态（如冰态是否已满心满蓝、火态是否有可用输出或触发）平滑出招，禁止在已有预备态且无特定触发时直接 `NoDecision` 卡死，也禁止对已进火状态重复咏唱进火技能（保持倒计时预读后不连读两发 `FireIII` 的契约）。
- **适用职业**：所有通过 `PickPrecombatGcd` 处理「队友先开怪、自身尚未入战」窗口的远程/法系/近战 ACR。
- **回归测试要点**：携带满层脱战预备状态且无额外触发时 `target.InCombat == true` 必须立即合法出手；多目标进战首 GCD 命中群体技能而非单体技能。

---

### 维度 B：4 人本场景感知与冷却资源经济

#### P-03 无时间轴时 `FightRemainingMs` 恒为无穷大，长冷却与 DoT 砸在垂死小怪上
- **症状与日志特征**：4 人本没有副本时间轴，`AcrTimelineView.FightRemainingMs` 恒为 `long.MaxValue`；导致最后 1 只残血小怪（3–5 秒内死亡）时依然交出 100–120 秒核心大招（`Manafont` 等）、倾泻全部层数资源或补满跳 DoT，随后进 Boss 战全程进入空窗。
- **根因模式**：策略仅依赖 `_timeline.FightRemainingMs` 与 `_timeline.NextDowntimeInMs` 判断终战与停手；在无时间轴且非高难/木桩的 4 人本小怪波次中，缺少基于帧快照的「小怪 vs Boss」与「怪群健康度」感知。
- **修复范式**：
  - 利用宿主契约字段零分配区分小怪波次：`IsDungeonTrash` 判定为 `frame.Encounter.IsDungeon == true && frame.Encounter.InBossBattle != true && target.IsBoss != true && target.IsDummy != true`，保证高难副本、8/24 人团本、副本 Boss 与木桩均不受小怪留资源规则影响。
  - 单遍 `for` 遍历 `frame.Entities.Span`（禁止 LINQ/堆分配），统计进战可攻击存活敌人数 `aliveCombatEnemies` 与平均血量占比 `packAvgHpPercent`、当前目标血量占比 `targetHpPercent`，划分健康怪群 `hasHealthyPack` 与残血收尾 `packDying`。
  - 残血收尾阶段（`packDying`）在开启保留开关（如 `DungeonSaveBurst`）时：保留长冷却个人爆发、保留临近上限之外的资源层数与 `Amplifier` 等产资源能力技，并跳过单体/群体低余量 DoT（如单体 ≤ 25%、群体平均 ≤ 30%）。
- **适用职业**：全 23 个 PvE ACR（尤其长 CD 爆发、攒量谱大招与带长 DoT 职业）。
- **回归测试要点**：构造 `IsDungeon = true, InBossBattle = false` 的残血小怪帧验证长 CD/DoT 被保留；同时构造 `InBossBattle = true` 或 `IsBoss = true` 帧验证 Boss 战正常释放。

#### P-04 阵地/站桩爆发缺站定窗口、零资源落阵、且双充能未给 Boss 留层
- **症状与日志特征**：坦克拉第一波怪途中短暂急停或调整站位时，角色立刻原地交出地面阵法或站桩爆发（随后继续跟着坦克跑出圈外）；或火阶段 0 MP 即将切冰时落地 `LeyLines`；或小怪收尾用光最后 1 层充能，Boss 开场无阵可用。
- **根因模式**：`LeyLines` 等阵地技能仅判断 `!moving && InAstralFire`，未检查**持续静止时长**、**当前可用攻击资源**以及**4 人本多层充能的 Boss 预留策略**。
- **修复范式**：
  - 在 `Observe` 中零分配维护 `_stationarySinceMs`（移动时置为 `long.MaxValue`，静止后记录首帧时间，并在 `Reset()` 重置），小怪波次要求 `StationaryDurationMs(frame) >= 1_500`。
  - 落地前强制校验后续输出窗口（如 `hasFireCastAhead || mp >= DespairMinMp || AstralSoulStacks >= AstralSoulCap`），杜绝 0 MP 切冰前空放。
  - 在 2 层充能等级（`MaximumCharges >= 2`）且处于 4 人本小怪时，仅当 `CurrentCharges >= 2 || WillCap(..., 15_000)` 时交出第 2 层，常驻保留 1 层给 Boss；单层充能等级（`MaximumCharges == 1`）则在健康站定小怪群正常交出。
- **适用职业**：`BlackMage`（`LeyLines`）、`Pictomancer`（小怪画作/星空留层）、`Scholar`（`SacredSoil`）、`Astrologian`（`EarthlyStar`）等所有阵地或双充能大招职业。
- **回归测试要点**：验证移动中与静止不足 1.5s 不落阵、0 MP 不落阵、小怪 2 层交 1 留 1、Boss 1 层即放。

---

### 维度 C：资源防溢出、移动瞬发与触发保护

#### P-05 资源防溢出漏检计时器 (`RemainingMs`) 导致刚满层即泄空
- **症状与日志特征**：多槽位/计时积累型资源（如 `Polyglot`）一旦达到上限（如 3/3），即便距离下一次自然产出还有近 30 秒，仍立即在团辅外甚至小怪收尾阶段打掉，无法囤满层进团辅或带入下一波。
- **根因模式**：防溢出条件只写了 `stacks >= maxPoly`（等价于假设满层立刻溢出），连带使依赖 `ampSoon` 的二次防溢出分支变成死代码。
- **修复范式**：
  - 所有计时积累型资源防溢出必须同时检查剩余计时器：`gauge.PolyglotStacks >= maxPoly && gauge.EnochianRemainingMs is > 0 and <= PolyglotOvercapWindowMs`（如 `6_000ms`）；充能型能力技同样使用 `CurrentCharges >= MaximumCharges || (CurrentCharges == MaximumCharges - 1 && NextChargeRemainingMs <= NearCapMs)`。
  - 注意检查原有测试用例的假定计时值与战斗时长，确保测试既验证防溢出又验证长计时保留。
- **适用职业**：`BlackMage`（通晓）、`Bard`（九天/碎心箭）、`Machinist`（双将/钻头）、`Warrior`（猛攻/战嚎）等所有充能或计时产资源职业。
- **回归测试要点**：满层但计时器剩余 `20_000ms` 时在团辅外保留并优先打常规高威力循环；剩余 `<= 6_000ms` 时触发防溢出释放。

#### P-06 移动时恐慌抢交瞬发能力技，忽视手头已就绪的瞬发 GCD
- **症状与日志特征**：角色移动一瞬间，即便手里已经握着现成的瞬发高威力 GCD（`Xenoglossy`、`Foul`、`Paradox`、100 级瞬发 `Despair`、可用 `Thunderhead` 或未满冰 `UmbralSoul`），依然第一时间交出 `Triplecast` 或 `Swiftcast`；或在仅需单发瞬发跑路的冰/切冰场景先交了 3 层的 `Triplecast`。
- **根因模式**：`PickOgcd` 中 `if (moving) return SelfOgcd(Triplecast)` 优先级高于移动瞬发检查，完全没有先查询当前 GCD 队列是否已经有「无需消耗瞬发能力技即可在移动中打出的合法 GCD」。
- **修复范式**：
  - 在 `PickOgcd` 中增加零分配的 `hasReadyInstantForMovement` 判定，覆盖当前阶段真正合算的瞬发 GCD（可用雷系 DoT、可用悖论、当前不需优先群怪核爆时的瞬发通晓、100 级瞬发绝望、AF1/2 的火苗爆炎、以及小怪冰期未满心时的 `UmbralSoul`）。
  - 移动中若 `hasReadyInstantForMovement` 为真，或处于残血收尾小怪阶段，禁止交出 `Triplecast` / `Swiftcast`。
  - 确实需要靠能力技换取瞬发移动、且当前并非多段火系读条连段（`!hasFireCastAhead`）时，优先交单发 `Swiftcast`，保留 3 层的 `Triplecast` 用于火阶段爆发。
  - 站定时若下一发本身就是瞬发触发（如持有 `Firestarter` 且处于 AF1/2），跳过 `Swiftcast`，避免白白浪费瞬发窗口。
- **适用职业**：`BlackMage`、`Summoner`、`RedMage`、`Pictomancer`、`WhiteMage` / `Scholar` / `Astrologian` / `Sage` 等所有有即刻/三连等瞬发转化能力技的法系与治疗职业。
- **回归测试要点**：持有可用瞬发 GCD 移动时不交 `Triplecast` / `Swiftcast`；非多段读条移动优先 `Swiftcast`。

#### P-07 移动兜底与阶段切换漏检前置条件，烧毁高价值触发或提前退阶段
- **症状与日志特征**：
  1. 绝望清空 MP 后（AF3、0 MP）移动时，把留给下轮「冰 3 → 星灵移位 → 火 1 火苗爆炎」的 `Firestarter` 直接烧在 0 MP 的火 3 里。
  2. 冰阶段尚未回满 3 灵极心和蓝量时移动，直接用 `Firestarter` `FireIII`（或普通切火技能）提前退出灵极冰，导致后续火阶段缺心缺蓝。
- **根因模式**：移动兜底链和冰阶段切火分支直接复用「有火苗即瞬发」条件，未校验「当前状态是否允许消耗该触发」与「前置资源（灵极心/魔力）是否已完备」。
- **修复范式**：
  - 显式抽离阶段完备条件 `iceReadyToLeave`（冰 3 且满灵极心且 `mp >= 9_000 || iceMpPending`），未完备前禁止在常规分支或移动兜底中通过 `FireIII` / `Fire` / `HighFireII` 提前退冰（终战/停手除外）。
  - 冰阶段未完备且移动时，移动兜底优先使用瞬发 `UmbralSoul` 补心补蓝，严禁退化到 `Scathe`。
  - 禁止在 AF3 且 `mp < DespairMinMp` 时把 `Firestarter` 消耗在移动兜底中；AF3 有蓝移动时也优先考虑临期可用的 `Thunder`，再评估是否保留跨循环火苗。
- **适用职业**：`BlackMage`、`RedMage`（赤火炎/赤飞石触发覆盖保护）、`Bard`（九天/诗心与触发时序）、`Monk`（身形/功力前置）等。
- **回归测试要点**：0 MP AF3 移动不交 `fire-iii`；冰 2 缺心移动打 `umbral-soul` 而非 `fire-iii`。

---

### 维度 D：循环威力演进、队列让位与目标预测一致

#### P-08 多目标循环过时，且 `IdleOgcd` 切阶段被 GCD 抢跑或破坏 `AoeTargeting` 预测
- **症状与日志特征**：
  1. 7.x 满冰满心进火时仍硬读低威力 `HighFireII`，或在 3–5 目标冰期与 2 目标顺劈火期打单体 `Paradox`，拉低群体每 GCD 期望威力。
  2. 当期望在 GCD 空闲期通过 `IdleOgcd`（如 `Transpose`）切火再打 `Flare` 时，如果 `PickGcd` 在实发分支仍返回别的 GCD，`CombatScheduler` 会先出 GCD 把 `Transpose` 挤延；而若直接返回 `NoDecision` 且不区分 `forecast`，又会导致 `BlackMageTargeting` 拿不到 AoE 技能去做聚怪选点。
- **根因模式**：未随版本数值重算「省去低威力前置读条 + 跨阶段能力技切换」的收益边界；同时未把 `forecast` 预测路径与实发让位路径解耦。
- **修复范式**：
  - 按最新职业动作威力核对多目标边界（如 3+ 目标及 100 级 2 目标顺劈在冰 3 + 3 灵极心下走 `Transpose → Flare → Flare → FlareStar`，仅将单体 `Paradox` 留作移动兜底）。
  - 在 `PickOgcd` 高优先级（如 `Manafont` 之后、常规增伤/移动技之前）处理阶段切换型 `Transpose` 并设 `AllowIdleOgcd = true`。
  - 在 `PickGcd` 中利用 `forecast` 参数区分：**实发（`!forecast`）时返回 `NoDecision` 让位给 `IdleOgcd`/`Ogcd` 切态，预测（`forecast`）时返回期望 AoE 技能（如 `Flare`）**，保证 `BlackMageTargeting` 正确选出命中数最高的主目标。
- **适用职业**：`BlackMage`、`Summoner`、`Pictomancer`、`Machinist`、`Dancer` 等所有存在「oGCD 切阶段 + `*Targeting` 预测」的职业。
- **回归测试要点**：3+ 目标 UI3 + 3 UH 状态下实发 `Gcd` 让位、`Ogcd`/`IdleOgcd` 返回 `transpose`（`AllowIdleOgcd = true`），且 `*Targeting` 仍能选出最佳 AoE 目标。

---

### 维度 E：射程判定、等级边界与框架契约安全

#### P-09 低阶技能回退分支缺少上限等级守卫，导致满级报 `RequestNotAccepted`
- **症状与日志特征**：日志出现 `ACR submit failed: code=RequestNotAccepted action=blizzard` 等低级技能提交失败告警。
- **根因模式**：动作条上不会自动替换成高阶技能的独立低级技能（如 `Blizzard` / `Fire` / `BlizzardII` / `FireII`），在策略分支末尾作为兜底出现时只检查了「可释放」而没有写**上限等级守卫**（例如 `level < BlizzardIIILevel`）。一旦满级高阶技能因切目标、蓝量临界或打断瞬时不可用，策略就会退化去提交 1 级技能。
- **修复范式**：
  - 为所有非自动替换的过渡/低阶技能补齐显式等级区间守卫（如 `Blizzard` 仅在 `level < BlizzardIIILevel` 兜底，`BlizzardII` 仅在 `level < HighBlizzardIILevel`，`FireII` 仅在 `level < HighFireIILevel`，`Fire` 按阶段分别限定 `level < FireIIILevel` 或 `level < DespairLevel`）。
- **适用职业**：全 23 个职业（尤其存在独立技能 ID 而非游戏内自动升级替换的职业）。
- **回归测试要点**：构造高阶技能瞬时不可用（或 0 MP）的满级帧，断言 `Gcd` 永不返回 1 级技能。

#### P-10 Resolver 热路径直接调用 `context.ReadBool` 在轻量单测下抛 `SettingAccessException`
- **症状与日志特征**：真实游戏内运行正常，但使用 `new ResolverContext(1, default)` 构造轻量帧的单元测试直接抛出 `SettingAccessException`（键未声明）。
- **根因模式**：`CallbackContextSettingsExtensions.ReadBool` 要求设置键必须在当前上下文中显式声明，否则直接抛异常；轻量单测通常不挂载完整 `RotationUi` 设置字典。
- **修复范式**：
  - 在 Policy 中封装零分配安全读取辅助方法：通过 `context is not null && context.TryGetSetting(key, out var value) && value.Kind == SettingValueKind.Bool ? value.Bool : fallback`，保证默认值与 `RotationUi` 的 `defaultValue` 一致。
  - 在需要验证开关关闭行为的测试中，通过 `ResolverContext` 显式传入声明好的设置字典即可覆盖真/假两态。
- **适用职业**：所有在 `Pull` / `Gcd` / `Ogcd` 规则中读取 UI 开关的 ACR。
- **回归测试要点**：同时覆盖 `new ResolverContext(1, default)` 默认行为与显式关闭开关的 `ResolverContext` 测试。

#### P-11 技能射程被宿主底层判定不足，导致释放持续被 OutOfRange 拦住卡死
- **症状与日志特征**：角色站定却完全不出招或整条 GCD/oGCD 队列停滞，诊断探针/日志持续出现 `OutOfRange`（游戏 `ActionManager.GetActionInRangeOrLoS` 返回码 `566`）或 `LineOfSightBlocked`（`562`）。因宿主 `CombatRoutineService.ValidateLive` 明确不对 `OutOfRange` 写入目标拒绝表（避免靠近途中自锁），ACR 每帧重复提交同一超距技能时会陷入无限拦截死锁，远距离替代技与低优先级技能全部饿死。
- **根因模式**：
  1. **目录/提交目标兼容性错配**：原生射程 0m 的自身技误标 `ActionTargetCompatibility.Hostile`（如早期诗人三歌 `RealCatalogRangeGateTests`），或经 `Self` 声明的替换基技能提交敌对攻技（如 `ReaperActions.Soulsow` → `HarvestMoon`），`Freeze` 错锁目标被 `CheckActionRange` 永久拦截。
  2. **入口宽射程与短程目标技脱节**：入口按 15–25m 通过 `TryAttackTarget`，但对更短射程技能（如舞者 15m `FanDanceIV`、机工缓存 `AoeTargeting` 跳过 12m 复核、赤魔 `.WithoutResolverFallback()` 起手 3m 近战剑）未门控真实射程与原生可达性，处于中间距离时死磕短程技。
  3. **几何距离短路覆盖原生不可达**：近战 ACR 将 `CanReach` 误写为 `withinRange || frame.IsActionTargetReachable(...) == true`（或 `DragoonPolicy.CanReach` 运算符优先级错误），当几何 `HitboxDistanceYalms <= range` 成立但游戏原生返回 `false`（高低差/地形/大体型边缘/遮挡）时短路放行，无法降级到远程技。
  4. **自身圆与目标中心 AoE 圆心/半径错配**：用自身 5m 圈替代 20–25m 目标中心 AoE 计数（如忍者火遁/双蛙），或对自身中心圆用 `HitboxDistanceYalms` 多扣玩家自身碰撞箱半径（如舞者 15m 结束舞步）。
- **修复范式**：
  - 统一调用 `TargetQuery.CanReach`（即 `frame.IsActionTargetReachable(actionKey, target.ObjectId) ?? (HitboxDistanceYalms <= maxRangeYalms)`）：原生 `true` 放行大体型、原生 `false` 立即拦截并降级替代技、仅原生返回 `null` 时回退几何距离。
  - 禁止经 `Self` 目录条目提交敌对攻技；所有短于入口射程的技能逐项按自身真实射程校验；起手 `.WithoutResolverFallback()` 对近战步超距必须 `Complete` 交回常规循环；严格区分自身圆 `AoeCircle(playerPos, radius)` 与目标圆 `TargetQuery.CountHostileInCircle`。
- **适用职业**：全 23 个 PvE ACR。
- **回归测试要点**：构造 `IsActionTargetReachable == false`（即使几何距离在 3m 内）验证跳过短程技并降级远程；构造 15–25m 目标验证舞者跳过 `FanDanceIV`、机工跳过 12m 扇形、赤魔起手不卡 3m 剑。

---

### 维度 F：切态回包竞态、前瞻核验与状态门控

#### P-12 切态 oGCD 回包宽限期未屏蔽旧态分支，导致次帧抢发旧态 GCD
- **症状与日志特征**：在灵极冰 III（3 灵极心、满蓝）刚提交 `Transpose` 切入星极火 I，或刚交 `Manafont` / `BlizzardIV` / `Freeze` 回蓝切态后的紧邻几帧内，由于服务器回包尚未刷新客户端职业量谱与 MP，量谱仍短暂报告 `InUmbralIce` 或低 MP，导致 `PickGcd` 抢发 `HighFireII`、`Paradox` 或旧 `FireIII` 等切态前技能，打乱火阶段循环。
- **根因模式**：状态机仅读取当前帧瞬时 `JobGauge` 分支，未针对「切态 oGCD 已提交并进入冷却、但服务器回包尚未翻转量谱」的竞态窗口做隔离；若改用无条件固定帧等待，则在能力技未真实发出或被队列拒绝时会造成卡死。
- **修复范式**：
  - 参照 `IsManafontEffectPending` 模式，利用冷却起转建立有界回包宽限：读取 `FrameQuery.Action(frame, action.Key) is { CooldownDurationMs: > 0, CooldownRemainingMs: > 0 } state && state.CooldownDurationMs - state.CooldownRemainingMs <= GraceMs`（或由 `Observe` 在刚提交切态后记录短时宽限，如 `500–800ms`），判定为 `IsTransposeEffectPending` 过渡中。
  - 一旦量谱真实翻转为新姿态（如 `InAstralFire == true`）立即提前解除宽限；宽限期内屏蔽 `PickGcd` 中切态前旧冰态分支（如 `shouldAoETranspose`、单体/2 目标 `cleave2 && shouldAoETranspose` 与旧态 `Paradox` 抢发），仅等待新态落地或放行目标新态技能。
- **适用职业**：`BlackMage`（`Transpose` UI3→AF1、`Manafont`、`BlizzardIV`/`Freeze`）、`RedMage`、`Summoner`、`Pictomancer`、`Samurai` 及所有依赖 oGCD 切换姿态或回满核心资源的职业。
- **回归测试要点**：构造 `InUmbralIce == true`、`UmbralIceStacks == 3`、`UmbralHearts == 3`、满 MP 且 `Transpose` 刚进入冷却（处于宽限窗内）的帧，分别覆盖群体 3+ 目标与单体持 `Firestarter` 场景，断言 `PickGcd` 不抢发 `HighFireII`、`Paradox` 或 `FireIII`。

#### P-13 oGCD 前瞻下一发 GCD 未传 `forecast: true` 与读条核验，导致移动抢交与站定空交瞬发
- **症状与日志特征**：
  1. 移动中手里已有高价值瞬发 GCD（`Xenoglossy`、`Foul`、`Paradox`、100 级瞬发 `Despair`、可用 `Thunderhead`、火苗 `FireIII` 或未满心 `UmbralSoul`），但因当前帧处于 GCD 复唱转圈期，`PickOgcd` 误判手里无可用瞬发，从而提前抢交 `Triplecast` 或 `Swiftcast`。
  2. 站定输出时，常规循环下一发实际候选 GCD 本身无需读条（如 `Paradox`、`Xenoglossy`、`Foul`、100 级 `Despair` 或触发雷），oGCD 窗口却仍提前空交 `Swiftcast` 或 `Triplecast`。
- **根因模式**：`PickOgcd` 中的 `hasReadyInstantForMovement` 复用默认 `forecast: false` 的 `Ready(frame, action, native)`，在 GCD 复唱期间底层对所有 GCD 报告 `IsUsable == false`，导致 `hasReadyInstantForMovement` 恒为 `false`。同时站定释放瞬发增益仅检查粗粒度标志（如 `hasFireCastAhead`），未真实前瞻下一发要出的 GCD 是否确实需要读条（`CastTimeMs > 0`）。
- **修复范式**：
  - `hasReadyInstantForMovement`（及所有在 oGCD 窗口探查下一发 GCD 可用性的判断）必须显式传入 `forecast: true`（调用 `Ready(frame, action, native, forecast: true)`，通过 `ActionReadyQuery.TryReadyByResolved(..., GcdRemainingMs, ...)` 前瞻 GCD 转好时刻的可用性）。
  - 释放 `Swiftcast` / `Triplecast` 前，通过 `PickGcd(frame, target, hits, forecast: true, context: context)`（或等效零分配候选前瞻）核验下一发真实候选动作确实满足 `CastTimeMs > 0` 且非自带瞬发触发，若下一发本身为瞬发 GCD 则跳过瞬发增益。
- **适用职业**：`BlackMage`、`Summoner`、`RedMage`、`Pictomancer` 及四治疗等在 oGCD 窗口施放即刻/三连等瞬发转化能力技的职业。
- **回归测试要点**：构造 `GcdRemainingMs > 0`（GCD 复唱中）且下一发瞬发 `Paradox` / `Xenoglossy` 就绪的移动帧，断言不交 `Swiftcast`/`Triplecast`；构造站定且下一发真实 GCD 为瞬发技能的帧，断言 oGCD 跳过 `Swiftcast`/`Triplecast`。

#### P-14 阶段中间层门控缺口导致永久 `NoDecision`，以及战斗内失目标切态缺防抖
- **症状与日志特征**：
  1. 处于灵极冰中间层（`UmbralIceStacks` 为 1 或 2）却已持有 3 灵极心和满 MP（如接战预热或特殊转阶段后），例程持续返回 `NoDecision` 卡死不出招。
  2. 战斗中目标因机制短暂不可选中、瞬时超距或单帧视线遮挡时，星极火阶段当帧立即提交 `Transpose` 切冰，直接炸毁星极火与高价值层数（如 4 层 `AstralSoulStacks`）。
- **根因模式**：
  1. 离冰条件 `iceReadyToLeave` 要求 `UmbralIceStacks >= ElementStackCap`，而 `!iceReadyToLeave` 分支仅考虑了缺心或缺蓝时打 `BlizzardIV`/`Freeze`，遗漏了「心蓝已满但 `UmbralIceStacks < ElementStackCap`」的升层出口。
  2. `PickOgcd` 的 `!TryAttackTarget` 分支混同了脱战跑图与战斗内失目标，未对战斗中单帧闪烁做持续时间防抖。
- **修复范式**：
  - 对所有多阶段/多层数状态机的 `!readyToLeave` 分支补全穷举出口：当心蓝已满但 `UmbralIceStacks < ElementStackCap` 时，58–100 级显式释放 `BlizzardIII`（低级兜底 `Blizzard`）升层，杜绝永久 `NoDecision`。
  - 在 `Observe` 中零分配维护 `_targetLostSinceMs`：仅当 `InCombat == true` 且 `!TryAttackTarget` 时起始计时，重新锁定合法目标即复位为 `long.MaxValue` 并在 `Reset()` 清零；`PickOgcd` 战斗内失目标切态转冰须满足 `nowMs - _targetLostSinceMs >= 1_500`，明确区分「脱战 `PickPull` 即时回冰」与「战斗内瞬时闪烁」。
- **适用职业**：`BlackMage`（冰层数出口与战斗内失目标转冰）、`Monk`、`Samurai`、`Reaper`、`Dancer` 等含阶段升层或战斗内失目标切态的职业。
- **回归测试要点**：构造 58–100 级 UI1/UI2 且 3 灵极心、满 MP 帧，断言 `PickGcd` 返回 `BlizzardIII` 而非 `NoDecision`；构造战斗中星极火持 4 层 `AstralSoulStacks` 单帧失目标断言不切冰，连续失目标 `>= 1_500ms` 后才放行 `Transpose`。

#### P-15 无属性低蓝/跑位开怪门控缺失，及冰态补雷上限与极残血长冷却浪费
- **症状与日志特征**：
  1. 战斗中被战复起身（无属性、低 MP 如 2,000）仍强行硬读 `FireIII`，进火即空蓝被迫切冰。
  2. 无属性移动跟随坦克开怪时连打低威力 `Scathe`，未交可用 `Swiftcast` 进火；或接战预战斗分支在群体满冰满心时与战斗内 `Transpose → Flare` 策略不一致。
  3. 冰态移动兜底在目标雷 DoT 仍有 20 秒时吞掉 `Thunderhead`；或无时间轴 4 人本 Boss 降至极残血（`<= 5%`）仍交出 `LeyLines` 与爆发用途 `Triplecast`。
- **根因模式**：无属性起手未校验进火安全 MP 下限与移动开怪时的瞬发能力技联动；冰态移动兜底遗漏与火态一致的 DoT 余量上限；无时间轴 4 人本 Boss 缺极残血长冷却保留阈值。
- **修复范式**：
  - **战复低蓝门控**：无属性进火前校验最低安全 MP 门控（低于足以支撑进火与后续火系循环的阈值时，直接走 `BlizzardIII` → `BlizzardIV` 进冰回蓝流程）。
  - **无属性移动开怪**：`PickOgcd` 允许在无属性移动接战时优先交出 `Swiftcast`（次选 `Triplecast`）配合 `FireIII` / `HighFireII` 进火；`PickPrecombatGcd` 禁用 `Scathe` 无脑连打（仅无瞬发增益且无法读条时兜底），并将群体满冰切火与 `PickGcd` 的 `Transpose → Flare` 对齐。
  - **补雷上限与极残血保留**：冰态移动兜底仅在 `dotRemainingMs <= 12_000` 时消耗 `Thunderhead`；无副本时间轴 4 人本 Boss 战（`IsDungeon == true && _timeline.FightRemainingMs(...) == long.MaxValue`）当 `targetHpPercent <= 5` 时保留 `LeyLines` 与爆发用途 `Triplecast`。
- **适用职业**：`BlackMage` 及所有含无属性进态、战复低蓝起手、触发 DoT 与无轴 Boss 收尾资源管理的职业（`Summoner`、`RedMage`、`Pictomancer`、`Bard` 等）。
- **回归测试要点**：构造无属性 `MP = 2_000` 战复帧断言走 `BlizzardIII`；构造无属性移动开怪且 `Swiftcast` 可用帧断言优先 `Swiftcast`+进火技而非连打 `Scathe`；构造冰态移动且雷 DoT 剩 `20_000ms` 断言跳过补雷；构造无轴 4 人本 Boss `<= 5%` HP 帧断言保留 `LeyLines` 与爆发 `Triplecast`。

---

## 二、ACR 双维度体检清单（巡检其他职业用）

在对任意现有或新增 ACR 进行实战日志复盘与代码审查时，逐项核对以下清单：

1. **脱战与接战**
   - [ ] 是否有需要跨波次维护的状态/量谱/画作/召唤物？如有，是否已注册 `ResolverLane.Pull` 且能力技设置了 `AllowIdleOgcd = true`？
   - [ ] 脱战逻辑是否拦截了 `DutyState.Complete`、`Countdown`、`IsBetweenAreas` 与 `IsDead`？
   - [ ] `PickPrecombatGcd` 是否按 `CircleHits` 区分群怪/单体，且在已持资源态下不发呆、不重复读已完成的起手技？
2. **4 人本小怪与 Boss 差异化**
   - [ ] 无时间轴时（`FightRemainingMs == long.MaxValue`），是否用 `IsDungeon && !InBossBattle && !target.IsBoss && !target.IsDummy` 识别小怪战（且高难/木桩不受影响）？
   - [ ] 残血收尾小怪是否保留长 CD 大招、资源补充技能与长跳 DoT？
   - [ ] 阵地/站桩爆发是否有静止时间窗（如 `_stationarySinceMs`）与资源可用性校验，双充能技能是否给 Boss 留层？
   - [ ] 是否提供玩家可关闭的小怪保留开关与脱战准备开关？
3. **射程、资源、移动与等级边界**
   - [ ] 射程与原生可达性是否统一走 `TargetQuery.CanReach`（不得用 `||` 短路覆盖原生 `false`），短于入口射程的技能是否单独门控，且严格区分自身中心圆 `AoeCircle` 与目标中心圆 `TargetQuery.CountHostileInCircle`？
   - [ ] 计时/充能防溢出是否同时检查了 `RemainingMs` / `NextChargeRemainingMs`，而非仅判断 `stacks >= max`？
   - [ ] 移动中交 `Triplecast` / `Swiftcast` 前是否先排除了已有可用瞬发 GCD，且单发走位优先轻量瞬发？
   - [ ] 移动兜底是否保护了阶段前置完整性（不会缺资源提前退阶段或空资源烧掉跨循环触发）？
   - [ ] 所有低阶非替换技能是否具备显式上限等级守卫？
   - [ ] 切态 oGCD（如 `Transpose` / `Manafont`）是否具备基于冷却起转的回包宽限与量谱翻转提前解除，避免次帧抢发旧态 GCD？
   - [ ] oGCD 探查下一发可用瞬发 GCD 或释放 `Swiftcast`/`Triplecast` 前是否传入 `forecast: true` 并核验下一发确实需读条？
   - [ ] 多阶段中间层数（如 UI1/UI2 满心满蓝）是否具备完备升层出口，战斗内失目标切态是否具备 `>= 1,500ms` 防抖，且无属性战复低蓝/跑位开怪/极残血 Boss 门控齐全？
4. **工程质量与测试**
   - [ ] 热路径是否保持零堆分配（无 LINQ / 集合分配），且所有帧间记忆字段均在 `Reset()` 重置？
   - [ ] UI 开关读取是否通过 `TryGetSetting` 安全回退，且无 `.cs` 中文字符串字面量（遵守 `AEAS0001`）？
   - [ ] 所有声明 `AllowIdleOgcd = true` 的意图是否已确认 `*PackageEntry` 注册了 `ResolverLane.Always`（空闲 oGCD 入口），避免在移动停手 GCD 空闲时成为死代码？
   - [ ] 是否包含对应的脱战、小怪残血、移动边界、低级防退化单测与长程木桩/高难基准验证？

---

## 三、新增错题登记模板

后续巡检其他职业发现新共性问题时，按以下固定结构追加至本文档：

```markdown
#### P-XX <简明问题标题>
- **症状与日志特征**：<实战现象、Heartbeat / TimedOut / RequestNotAccepted / 技能序列异常>
- **根因模式**：<调度器/契约/状态机/阈值上的共通设计缺陷>
- **修复范式**：<可复用的零分配实现模式与符号引用，不写行号>
- **适用职业**：<受影响或可受益的职业清单>
- **回归测试要点**：<最小可复现单测输入与断言口径>
```
