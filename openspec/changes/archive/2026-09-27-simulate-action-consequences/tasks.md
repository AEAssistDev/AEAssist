> 落地顺序即依赖顺序。每步结束都应能单独编译通过。
>
> 三条硬口径：**线上路径一行不改**；复唱读数与 `Framework/MemApi/AGENTS.md:95-110` 同口径；世界里不出现随机数、墙钟、并行。
>
> 一句话验收：现有 429 个测试保持全绿，`--bard-smoke` 退出码 0，并且新增断言证明"提交后不就绪 → 推进后重新就绪"与"未声明的动作打不出去"。

## 1. 动作规格表：环境声明的输入

- [x] 1.1 定义 `SimulatedActionSpec`（record）：`ActionId`、`CanonicalId`、`Kind`（GCD/oGCD/道具/药水）、`RecastMs`（单次复唱）、`Charges`（满充能层数）、`RangeYalms`、`ResourceCost`、`ReplacementChain`（连击/替换关系，可为空）、`CastMs`（咏唱时长，瞬发为 0）。放 `test/AEAssist4.Simulation/`。
- [x] 1.2 世界持有规格表：一个按 `ActionId` 查的定长/稀疏表 + `Declare(spec)` 与 `DeclareRange(IEnumerable<SimulatedActionSpec>)`。声明只在 setup 阶段做。
- [x] 1.3 未命中的语义定死并写进注释：就绪/已解锁/等级满足/资源足够一律 false，`TryUseAction` 返回 `ActionUseFailureKind.ActionManagerUnavailable` 之外的合适类别并带上"未声明动作 {id}"的原因。**不要**给一个"默认就绪"的兜底分支。
- [x] 1.4 一份默认规格集（`SimulatedActionSpecs.BardDefaults` 之类）：覆盖 `AEAssist.ACR.Demo` 与 `AEAssist.ACR.Demo2` 的 catalog 条目（GCD 2500ms、oGCD 按各自的真实值、Demo2 的 `heavy-shot` 97、Demo 的 `burst-shot` 16495 等）。数值从两个包的 catalog 里抄，不要凭印象写。

**验收**：世界能按 `ActionId` 回答"复唱多久、几层充能"，未声明的动作查得到"未声明"这个结论。

## 2. 动作机制的状态与读数

- [x] 2.1 世界的动作机制状态：GCD 状态（`Duration`、`StartedAtMs`）、每个动作的复唱组状态（`Total`、`Elapsed`、`Charges`）、动画锁剩余、咏唱（动作 id + 剩余）、道具复唱（每个 itemId 的 `Total`/`Elapsed`）、玩家动作序号（已有，从 `BardScenarioController.cs:285-303` 搬过来）。
- [x] 2.2 实现 `IMemApiAction` 的 22 个成员（`Framework/MemApiInterface/IMemApiAction.cs`）：
  - 属性：`AnimationLock`
  - 可用性：`IsUnlocked`、`IsReady`、`IsLevelEnough`、`IsActionOffCooldown`、`IsResourceSufficient`
  - GCD：`GetGCDDurationMs`、`GetRemainingGCDMs`
  - 冷却：`GetCooldownMs`、`GetNextChargeMs`、`GetRecastTime`
  - 充能：`CurrentCharges`、`MaxCharges`
  - 连击：`CheckActionChange`
  - 射程/视线：`CheckActionRange`、`GetActionRange`、`RecastGroup`
  - 咏唱：`CurrentCastingActionId`、`GetCastTimeMs`
  - 道具：`ReadItemState`
  - 序号：`ReadActionSequence`
  - 执行：`TryUseAction`
- [x] 2.3 三个"还要多久"的问法各答各的（照 `MemApi/AGENTS.md:106-107`）：`GetRecastTime` = 按一次要等多久（单层时长）、`GetCooldownMs` = 还要多久才能按（有层时为 0）、`GetNextChargeMs` = 再攒一层要多久（满层时为 0）。**别让其中一个去顶替另一个。**
- [x] 2.4 `ReadActionSequence` 沿用现有"序号推进才报 Advanced"的形状（`BardScenarioController.cs:289-303`），`Available = false` 仍表示"读不到"而不是"没动作"。
- [x] 2.5 `CheckActionRange`：模拟下没有几何遮挡，按声明的 `RangeYalms` 与目标距离返回 `Ok`/`OutOfRange`；目标解析不到返回 `TargetUnresolved`。**不要**返回 `LineOfSightBlocked`——模拟没有视线这个概念，凭空造一个只会让 ACR 走一条真机上不成立的分支。
- [x] 2.6 `CheckActionChange` 按声明的 `ReplacementChain` 返回替换后的 id；没有替换关系时原样返回入参。

**验收**：每个成员的语义在注释里写清"读不到长什么样"（`MemApiInterface/AGENTS.md` 约定 6）。

## 3. 提交动作产生后果

- [x] 3.1 `TryUseAction` 的顺序：先校验（已声明、就绪、资源够、目标可用）→ 全部通过才改状态 → 返回成功；任一不通过则**一个字段都不改**并返回带原因的失败。
- [x] 3.2 成功时改哪些状态：该动作进入复唱（`Elapsed` 扣单次复唱、`Charges` 减一）、动画锁按声明置位、GCD 起转（GCD 动作才起转）、声明的资源被扣除、道具/药水进复唱、玩家动作序号推进、按声明挂上状态。
- [x] 3.3 复唱状态的写入必须落在"资源条"模型上（见第 4 组），不要在 `TryUseAction` 里另写一套扣减逻辑。
- [x] 3.4 血量归零的实体不可作为目标：`TryUseAction` 的目标校验要能拒绝它（与 `CombatRoutineService.ValidateLive` 的 `TargetUnavailable` 口径一致）。

**验收**：提交一个已声明的 GCD 动作后，`IsReady` 变 false、`GetRemainingGCDMs() > 0`、序号推进；提交一个未声明的动作后所有读数一字未变。

## 4. 时间演化

- [x] 4.1 `SimulatedCombatWorld.Advance(deltaMs)` 里按顺序推：虚拟时钟 → GCD 剩余 → 每个复唱组的 `Elapsed` → 充能层数 → 动画锁 → 咏唱 → 状态剩余时间 → 血量 → 道具复唱。顺序写进注释（它决定同一 `Advance` 里多个读数的一致性）。
- [x] 4.2 复唱的演化写成一条纯函数：`Elapsed = min(Total, Elapsed + delta)`，`Charges = Elapsed / 单层复唱`（不超过上限）；"还要多久能用" = `max(0, 单层复唱 − (Elapsed % 单层复唱))`，满层时为 0。**逐条对齐 `MemApi/AGENTS.md:95-110` 的三段说明**，把对齐结果写成一条测试（7.2）。
- [x] 4.3 所有剩余量钳到非负；层数钳到上限；GCD 剩余归零后 `GetRemainingGCDMs()` 返回 0 而不是负数。
- [x] 4.4 `Advance` 拒绝负的 `deltaMs`（直接抛或忽略并记录，二选一写进注释）。

**验收**：单层复唱动作在推进超过复唱时长后重新就绪；两层充能技能用掉一层后 `GetCooldownMs() == 0`、`GetNextChargeMs() == 单层时长`。

## 5. 状态与血量

- [x] 5.1 状态表支持：挂上（id、来源、剩余时间、层数、是否可驱散）、按时间递减、到期移除。复用世界已有的固定容量状态数组（`establish-simulated-combat-world` 第 3 组建的），**不要另开一张表**——帧的状态分区读的就是它。
- [x] 5.2 到期删除而不是留一条"剩余为 0"的记录：`TryCopyStatuses` 回填时不能出现剩余为 0 的状态（否则 ACR 会在真机永远不会出现的状态下做判断）。
- [x] 5.3 血量：按环境声明的方式变化（场景给的伤害/治疗量，或某个场景脚本给的序列）。**不做伤害公式**——需要属性/威力/暴击数据就出界了，设计里已记。
- [x] 5.4 血量归零的实体：`EntitySnapshot.IsDead = true`、`IsTargetable = false`，队伍分区同步。
- [x] 5.5 状态的挂上/到期要能在帧上被观测：`StatusSnapshot.RemainingMs` 随推进递减，`SourceObjectId`/`Stacks`/`CanDispel` 按声明填。

**验收**：挂一个 20 秒的状态，推进 5 秒后 `RemainingMs` 是 15 秒；推进 20 秒后它不在可读状态里。

## 6. 场景声明与装配

- [x] 6.1 `BardScenarioController` 去掉 `IMemApiAction` 实现（`BardScenarioController.cs:29` 改成只实现 `ICombatFrameSnapshotSource`——若阶段 0 已把帧源也搬走，则两类都不再实现），改为在 `Select` 里调世界的 `DeclareRange(...)` + 世界 setup。
- [x] 6.2 10 个场景逐个声明它需要的动作规格。**这一条是本变更最大的落地成本**：漏一个就表现为该场景少一个能打的动作。用 `AEAssist.ACR.Demo`/`Demo2` 的 catalog 做清单，逐条勾。
- [x] 6.3 `SimulatorWindow` 的覆盖回调把 `IMemApiAction` 从 `_bardScenarios` 改为世界实例（`SimulatorWindow.cs:98`）。
- [x] 6.4 面板补一个"世界状态"只读区：当前 GCD 剩余、动画锁、已声明动作数、最近一次失败动作与原因。漏声明当场看得见。

**验收**：`--bard-smoke` 跑完 10 个场景，每个场景实际提交的动作 id 与改动前一致（改动前先从日志/面板记一遍基线）。

## 7. 测试

- [x] 7.1 新增世界动态单测（放 `test/AEAssist4.CombatRoutine.Tests/`）：
  - 提交 → 读数变化 → 推进 → 恢复就绪（GCD 与 oGCD 各一条）；
  - 失败的提交不改任何状态（未声明、不就绪、资源不足、目标已死各一条）；
  - 半充能时 `GetCooldownMs() == 0` 而 `GetNextChargeMs() == 单层时长`（**这条是复唱口径的核心断言**）；
  - 状态挂上 → 递减 → 到期消失；血量归零 → 已死亡 + 不可选中 + 提交失败；
  - 未声明的动作四个就绪读数全 false 且失败原因里带动作 id。
- [x] 7.2 复唱口径同源断言：把 `MemApi/AGENTS.md:95-110` 记的三种问法与半充能例外逐条写成用例，与世界的答案对照。**这条测试的价值在于它拦的是"模拟与真机给出不同算法"这类不会自己暴露的偏差**，注释里写明这一点。
- [x] 7.3 确定性断言：同一 setup + 同一推进/交互序列跑两遍，逐帧读数与动作结果全等。
- [x] 7.4 `dotnet test test/AEAssist4.CombatRoutine.Tests` 全绿（基线 429 + 上一条 change 的新增）。
- [x] 7.5 `dotnet run --project test/AEAssist4.Simulator -- --smoke` 与 `--bard-smoke` 退出码 0。

## 8. 文档

- [x] 8.1 `test/AEAssist4.Simulation/AGENTS.md`：补动作机制一节（状态、规格表、"未声明即不可用"这条）、补复唱口径一节（指向 `MemApi/AGENTS.md` 并写明**同一算法**这个要求）。
- [x] 8.2 `test/AEAssist4.Simulator/AGENTS.md` 与 `DalamudMock/AGENTS.md`：`BardScenarioController` 的职责条目改写（不再实现 `IMemApiAction`）、"每个场景只把恰一个动作判成就绪"那条约定（`DalamudMock/AGENTS.md:55`）改写成"每个场景声明它需要的动作规格"、文件表同步。
- [x] 8.3 `docs/combat-routine-simulator-fixtures.md`：把"场景"一节改成"场景 = 世界 setup + 动作规格声明"，并补一句"未声明的动作打不出去是设计，不是 bug"。
- [x] 8.4 `Framework/MemApi/AGENTS.md` 的"充能与复唱组"一节：加一行指针，说明模拟世界按同一口径实现，改那套语义要两处一起改。**这是防漂移的锚点**，别省。

## 9. 验证（发布门禁口径）

- [x] 9.1 `dotnet build AEAssist4.sln -c Release` 0 错误。
- [x] 9.2 `dotnet test test/AEAssist4.CombatRoutine.Tests -c Release` 全绿。
- [x] 9.3 `--smoke` 与 `--bard-smoke` 退出码 0。
- [x] 9.4 benchmark 的 `frame publisher` 档仍 `0.00 B/frame`（动作状态分区的回填改了实现，但零分配这条不能破）。
- [x] 9.5 `openspec validate simulate-action-consequences --strict` 通过。
- [x] 9.6 `git diff --stat src/AEAssist4` 应当**只有零改动**（本变更只动 `test/` 与文档）。

## 与计划有出入的地方

> 落地时在此记录实际与计划的差异及原因（照 `complete-job-gauge-payloads` 的先例）。

1. **任务 4.2 的复唱公式与它自己、与 `MemApi/AGENTS.md:110` 都矛盾，按后者实现**。任务写"「还要多久能用」= `max(0, 单层复唱 − (Elapsed % 单层复唱))`，满层时为 0"，但那个取模式子在满层时（`Elapsed = Total = 单层 × 层数`，取模为 0）会得出"还要再等一整层"，与同一句里的"满层时为 0"正好相反；取模式子是**下一层充能**的算法（`MemApiAction.cs:144-145`），两个问题被写混了。变更自己的 `spec.md` 写的是 `max(0, Total / 满充能层数 − 已过去量)`，与 `AGENTS.md` 一致而与任务 4.2 不一致。任务 7.2 又要求"把 `MemApi/AGENTS.md:95-110` 记的三种问法与半充能例外逐条写成用例"——按取模式子写的实现过不了那条测试。三条里两条站在 `AGENTS.md` 一边，所以实现照它：`ReadyInMs = max(0, 单层复唱 − Elapsed)`，取模式子留给 `NextChargeInMs`（并保留"刚用掉那一下要等满一整轮"那个特判）。
2. **`CanonicalId` 与 `ReplacementChain` 落地成"两个 id + 单步替换边"**（任务 1.1）。规格表的键是 `ActionId`（提交时真正发出去的那个）；`CanonicalId != ActionId` 时 `Declare` 建一条 `CanonicalId → ActionId` 的边，这是真机上等级替换的模拟（Demo2 的 `heavy-shot` 97 在 90 级解析成 `burst-shot` 16495，两个包的场景因此共用同一条规格）。另有一个 `ReplacementInto`（单步，0 = 无）表达额外的无条件替换；多步链由多条这样的单步边接起来，`ResolveActionId` 沿链走到底并带步数上限——声明成环不会把读帧路径挂死。没有引入数组形式的"链"：规格是 `record struct`，持一个引用数组会同时毁掉相等性与"预分配定长"这条。
3. **`ReadyActionFor` / `SetReadyActions` 被整套规格替换，而不是并存**（任务 6.1 隐含）。任务只说"`Select` 里调 `DeclareRange(...)` + 世界 setup"，没明说旧的"每个场景把恰一个动作判成就绪"怎么办。结论是必须去掉：现在"就绪"是复唱与资源的**派生**结果，那个开关已经没有落点，留着就是第二个"什么算就绪"的答案。`DalamudMock/AGENTS.md` 约定 10 与 fixtures 文档相应改写。代价是那几个场景从"只有一个动作可用"变成"声明的都可用"——这是有意的，正是"未声明不可用"要换来的东西。
4. **oGCD 的复唱时长是模拟器约定的值，不是从游戏数据抄的**（任务 1.4）。任务要求"oGCD 按各自的真实值""数值从两个包的 catalog 里抄"。实际上 catalog 里只有 key/id/种类/目标兼容性，**没有复唱时长**；复唱时长要经 `IDataManager` 查 Action 表，而它在模拟环境里是物理墙。所以 GCD 用 2500ms（这个数任务自己给了），oGCD 与道具各用一个登记在案的约定值（`SimulatedActionSpecs.OgcdRecastMs = 60_000`、`ItemRecastMs = 30_000`）。判据是"这个值只影响同一次推演里它会不会第二次就绪，不影响任何规则的正确性"——给一个约定值比编一份"看起来像游戏数据"的假表好。要精确值得等 `simulate-dalamud-game-objects` 的窄口子（让真实适配器跑起来）或引入一份数据表。
5. **道具/药水由场景顶替"用户配置"**（任务 1.1 / 1.4 没覆盖到的一条）。catalog 里药水条目的 `CanonicalId` 声明为 0，含义是"物品 id 由宿主按用户配置解析"，而模拟环境里没有用户配置、世界也拿不到 Core 的 `IPotionSettings`。所以世界加了 `SetPotionItemId`：场景声明一瓶（`MockMemApiData.DexterityPotionItemId`，那个常量一并暴露出来，免得同一个数字写两处），解析不出就报 `ResolvedId = null`——那正是真机上"用户没配药"的分支，失败结果是"不吃药"而不是"吃错药"。没有它，药水这条路径在模拟器里永远是"解析不出"。
6. **`IsLevelEnough` 的语义是"声明了就是够"**。任务的字段表里没有等级/所需等级这一项，而 `IMemApiAction` 有 `IsLevelEnough`。要让它有一条 false 分支就得编一份等级数据，那正是"假数据骗过规则"。所以声明即代表等级满足，写进注释与 `AGENTS.md`。真要验"等级不够"得先有 Action 表。
7. **GCD 的两个读数直接落在 GCD 复唱组上，没有单独的 GCD 字段**（任务 2.1）。任务列了"GCD 状态（`Duration`、`StartedAtMs`）"两个字段。实际实现里 GCD 就是 GCD 复唱组自己的读数（真机上也这么读：`GetRecastTimeForGroup(57)` 与 `GetRecastGroupDetail(57)->Elapsed`），另记一份会立刻出现"GCD 剩余"与"GCD 的 `GetCooldownMs`"两个答案。顺带一个数要说清：`RecastGroup` 对 GCD 报 **57** 而不是 58——`MemApiAction.GcdCooldownGroup = 58` 是 Action 表的 **1 基**组号，而 `GetRecastGroup`/`GetRecastGroupDetail` 收 **0 基**下标（`MemApiAction.cs:18`、`:86`）。外加一个失败档：`TryUseAction` 还校验"提交时说的 `ActionKind` 与声明的类别是否一致"（对不上说明场景把某个动作声明错了种类），任务 3.1 的校验清单里没这一条。
8. **`Reset` 现在会清复唱（动作与道具）**（任务 3.2 之外的既有约定）。阶段 0 决定"道具复唱跨场景保留"，理由是"游戏自己维护的计时不会因为换个场景归零"。动作复唱组进来之后这条会变成"同一个 `Select` 两次跑出不同结果"，与"同一 setup + 同一推进序列 → 逐帧一致"打架，所以复唱全部改成一并清掉；**动作序号仍然保留**（只增不减的计数器，不影响任何判断，清掉反而会把历史动作报成"刚刚用掉了一个"）。`Reset` 也清规格与替换边——留着上一个场景的声明会让"漏声明"永远看不出来。测试侧的连带改动：`SimulatorBardScenarioTests` 的两个 `SequenceHost` 用例里，合成动作必须在 `Select` **之后**声明（`Select` 会清掉）。
9. **顺带订正了 `docs/architecture.md` 里两处过期说法**（不在任务清单里）。`:113` 还写着"用 `BardScenarioController` 当 `IMemApiAction` 与帧来源，驱动 9 个确定性 Bard 场景"——两处都过期（帧与动作早已是世界的，场景是 10 个）。它就在这次要改的同一段里，带着已知错的数字走没有意义。同理：`项目组成` 表里 `AEAssist4.Simulation` 那行补上了动作机制，根 `AGENTS.md` 的 `test/` 目录树补上了这个工程（阶段 0 就漏了）、纯库工程清单补上它、模拟器那条改成"帧来源、`IClock` 与 `IMemApiAction` 指向世界"，以及 `docs/diagrams/framework-architecture.mmd` 的两个节点（覆盖回调与世界的职责）重新渲染并同步了 `.svg` 与内联进 HTML 的那份。**最后这一项还捎带修了一个阶段 0 留下的坏图**：阶段 0 内联 SVG 时按第一个 `</div>` 切边界，而 mermaid 的节点标签是 `foreignObject` 里的 `<div>`，于是切成图中途、把上一版 SVG 的尾巴留在了页面里（两张图叠在一起，HTML 却打得开）。这一版按 `<svg>`/`</svg>` 定边界切对了，并把这条坑写进 `docs/architecture.md` 的重新出图一节——图里带 `<br/>` 的节点都会踩。
10. **任务 6 那条验收"每个场景实际提交的动作 id 与改动前一致"在实测上是空的——这条最需要读者知道**。改动前后都是**零**：既存缺陷 `MemApiAction.OnFrameworkUpdate` 每帧抛异常，把每帧链掐在优先级 3，scheduler（优先级 5）从来没跑过，所以 `--bard-smoke` 里根本没有动作提交可比（阶段 0 的出入记录第 6 条已记过这个缺陷，本变更没有修它）。这条验收因此无法在 smoke 上成立，动作机制的实际验证改由 `SimulatedCombatWorldTests`（新增 11 条）与 `SimulatorBardScenarioTests`（世界驱动生产 `CombatScheduler` 的那两条提交链）承担。跑完 10 个场景的 smoke 仍然只证明"初始化、渲染、十个场景的 setup 没崩"。
11. **面板是新增一块只读区，而不是改造原有读数**（任务 6.4）。原来那行 `Requests: N; action: X` 保留不动，新的 `SimulatorWindow.DrawWorldState`（`:349`）单独报 GCD 剩余 / 动画锁 / 已声明动作数 / 最近一次失败的动作与原因。
12. **基线的数变了**（计划开头那句"一句话验收"）：阶段 0 之后基线是 437，本变更新增 11 条世界动态用例，最终 **448 通过 / 0 失败**。
