## 决策

### D1：药水的"作者声明 → 宿主解析"用 `CanonicalId == 0` 表达，不加新字段

备选是给 `ActionCatalogEntry` 加一个 `HostResolved` 标志，或让作者走 `ICombatRoutineService.RequestPotion` 那条服务调用。

后两条都不取：

- **加字段是 ABI 破坏**（record struct 布局变了要升 `AbiMajor`），而这里表达的信息用现成的 0 就能承载——"非虚拟条目必须有具体 id"这条校验本来就只是缺一个例外。
- **服务调用那条路是死的**：`RequestPotion` 合成 `host.utility.{id}` 当 ActionKey，而 `Freeze` 是按 ActionKey 在 `frame.ActionStates` 里查 `ResolvedId` 的，这个键永远查不到。它在生产代码里也零调用者。留着只会让下一个人以为有两条药水通路。

选 0 的代价是 `CanonicalId` 的语义从"规范动作 id"扩成"规范动作 id，或 0 表示由宿主解析"。这个代价记进了 Contracts 的 AGENTS.md 约定 17 与类型注释。

### D2：解析放在**每帧采样**，不放在加载期投影

`CombatRoutineService.ConfigureActions` 是 catalog → `ActionSamplerEntry` 的唯一投影点，理论上可以在那里一次性解析。没这么做，因为那是**加载期**：用户在设置里换一瓶药，得重载 ACR 才生效。旧框架的行为是立刻生效，采样期解析同样一行代码，没有理由退化。

### D3：解析不出来的落点是 `ResolvedId = null`，不是 0 或默认物品

沿用虚拟动作分支已经确立的约定：`ResolvedId` 为 null → `CombatRoutineService.Freeze` 按 ActionKey 找不到可用 id → 返回 `ActionUnavailable` → 作者侧 `FrameQuery.ActionReady` 为 false → 规则不触发。

所以"用户没配这个人属性的药"的结果是**不吃药**。这是三个可选落点里唯一安全的：回退到某个默认物品会吃错药（用户可能没库存、或版本不符）。**这不是保守估计，是唯一正确的方向。**

### D4：药水偏好是全局配置，不进 `host-preferences.json`

`host-preferences.json` 按 `(PackageId, RotationId)` 存（`RotationUiService._preferenceStore`），而"我习惯吃哪瓶敏捷药"与具体 ACR 无关。放进全局 `CombatRoutineSettings` 并**显式扩列** `combat-routine-configuration` 的准入清单——那条 requirement 原文限定 `Configuration.CombatRoutine` 只能放 enabled/rotation/reload/diagnostic/safety，本 change 把"宿主级用户偏好（爆发药选择）"加进白名单。刻意**不**放松成"什么都能放"：authoring/hotkey/timeline/StrategyControl 的禁令保留。

### D5：`PotionStat` 的枚举值取游戏 `BaseParam` RowId

`Strength = 1, Dexterity = 2, Intelligence = 4, Mind = 5`。从物品表读出属性编号后直接强转，不需要再维护一张对照表。旧框架的 `InternalPotionType2BaseParamRowId` 也是这个映射。

### D6：形状是**技能的属性**，通过泛型参数传入而不是接口变量

`IsAoe<TShape>(frame, context, TShape?) where TShape : struct, IAoeShape`。不用 `IAoeShape` 参数是因为形状是 struct，装进接口会装箱，而这条路径每帧都在跑（Contracts 约定 14）。

可空 struct 让"判不了"（读不到玩家位置/没有目标）能自然表达：`null` → 退回单体，而不是猜一个形状出来。

**已知的近似**：形状参数是 BossMod 作者按游戏数据（`Action.CastType` / `EffectRange` / `XAxisModifier`，锥的半角还要从 omen 贴图名里抠）核对后写下的值，这里是**手工抄录**。彻底的解法是宿主读游戏数据、把形状作为帧事实发布，作者完全不写常量；那需要新增 ABI 事实类型，本次不做（见"明确不做"）。

### D7：设置窗口的注册缺失是前置修复

`ConfigWindow` 从未进 `WindowSystem`。这不是"UI 还没做"，是窗口压根画不出来——不修它，本 change 新增的任何控件都无法验证。

### D8：模拟器直接调窗口内容，并为此放开 InternalsVisibleTo

模拟器绕开 `WindowSystem`（mock 下会崩），当初为了让主窗口能显示，把 `MainWindow` 的布局**复制了一份**到 `SimulatorWindow` —— 一份必然与 Core 漂移的重复代码。设置窗口不重复这个做法：直接调 `ConfigWindow.Draw()` 的内容，窗口壳由模拟器自己起。

代价是 `ConfigWindow` 是 `internal sealed`（Windows 目录约定 2 要求），所以给 Core 加了一行 `InternalsVisibleTo("AEAssist4.Simulator")`。选择加可见性而不是把窗口改成 public：后者违反既有约定，而模拟器与测试工程同属同一解决方案内的第一方宿主，信任级别一致。**没有顺手修 `MainWindow` 的复制**——那是独立的一笔账，不该混进本 change。

## 明确不做

- **接游戏数据推导形状**（`Action.CastType` 等）。根治，但要新增 ABI 事实类型，且锥的半角需从 omen 贴图名抠字符串，工作量明显更大。建议作为下一次单独变更。
- **旧框架的两个开关**（野外不吃爆发药 / 非高难不吃爆发药）。新架构下"什么时候吃"由 ACR 的 `UsePotion` 与规则条件决定，宿主再插一层环境判断会与作者意图打架；真要"副本外不自动吃药"，应当做成宿主级 safety permission 另议。
- **修 `RequestSprint`**。它与药水走同一条 `RequestUtility` 路径，而 `host.utility.{id}` 同样不在 catalog 里——**它也是坏的**，点"测试插入疾跑"必然 `ActionUnavailable`。本次按批准范围只删药水/物品两条，保留它。它是一个标注为"测试"的宿主 UI 按钮，正确修法（改为 catalog 条目，或删除这个调试入口）需要单独决策。

## 验证边界

**离线验证过的**：

- `dotnet build AEAssist4.sln -c Release` 通过，0 警告 0 错误。
- `dotnet test test/AEAssist4.CombatRoutine.Tests -c Release`：307 通过 / 0 失败（改前 290）。净增 17 条：药水解析 15 条（职业映射、基础职业回退、未配置、配 0、无属性职业）、形状差异 2 条。
- 形状差异测试是**有鉴别力的**：把敌人全放在玩家背后，目标中心圆（Shadowbite / RainOfDeath）判成 AoE，锥形（Ladonsbite）退回单体。改回单一锥形这两条会失败。

**离线测不了、必须上线确认的**：

1. **`IMemApiData.GetPotionItems()` 的过滤规则**是否筛出正确的爆发药。谓词（`FilterGroup` 5/6、`ItemAction.Data[0] == 49`、`Data[2] ∈ {15,30}`、`ItemFood.Params[1].BaseParam.RowId == 0`）是照旧框架实测用法移植的，**未在 7.3 客户端上核验**，尤其 7.3 新药是否被覆盖。筛错了先查这里。
2. **形状数值**仍是游戏数据的近似抄录，等级同步或版本变化需复核。只影响 AoE 收益判定，不影响动作能否放出。
3. **真实快照源的药水解析路径没有直接单测**：`MemApiCombatFrameSnapshotSource` 需要 Dalamud 服务，测试里构造不了。单测覆盖的是决策逻辑（`PotionItemResolverTests`）与规则行为（`BardCoreRotationTests`），**接线本身靠代码审查**。
4. 设置窗口的下拉在真实物品表下的观感（列表长度、图标加载）只能在模拟器/游戏里看。
