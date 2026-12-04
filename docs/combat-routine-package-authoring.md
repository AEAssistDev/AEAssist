# ACR Package 作者指南

> **要看能跑的代码**：`acr/src/AEAssist.ACR.BardAI` 是加载、作者 UI 与「候选展开 + 策略选择」决策面的完整参考；`acr/src/AEAssist.ACR.MachinistAI` 是支持等级同步的单体手写策略参考。
> **要往 `loc/*.json` 里填技能名**：先看 [FF14 国服术语核对](ffxiv-cn-terminology-sources.md)——译名得用国服官方那个，测试不会替你发现写错。

## 边界

**契约只做加法**：`AEAssist4.CombatRoutine.Contracts` 由宿主共享唯一类型身份，所以按旧契约编译好的包在更新后的宿主上照常加载；删改公开签名才会破坏，那种改动按主版本升版。作者可以放心按当前契约编译，规则与两张清单见 `src/AEAssist4.CombatRoutine.Contracts/AGENTS.md`。

ACR 是仓库和发布流程控制的同进程受信任内部 DLL，不是外部插件格式或安全沙箱。项目只引用 `AEAssist4.CombatRoutine.Contracts`，不得引用 Core。CustomUi tab 可引用 `Dalamud.Bindings.ImGui`；路线 B 下可引用 `Dalamud.dll`/`Lumina*.dll` 并通过 `ICombatRoutineHostAbilities.Services.Get<T>()` 获取宿主服务。DLL 必须包含唯一 `IRoutinePackage`；宿主只加载 `ACR/{目录名}/{目录名}.dll`，Contracts 与宿主共享的 Dalamud/Lumina 程序集复用宿主加载上下文，其他依赖从 package 目录私有解析。宿主不做 manifest、hash、签名、capability、程序集黑名单或敌意代码审查。

`CombatFrame`、其中的借用集合和 callback context 只在直接 callback 返回前有效。需要跨帧数据时只复制必要标量，不能保存 frame、memory、context、delegate 或宿主对象。

### 可选的AoE选敌建议

用 `rotation.AoeTargeting((frame, context, targets) => decision)` 接入框架目标选择器。回调按借用的 `targets.Candidates` 比较主目标，`targets.Enemies` 是可计入伤害的敌人，`targets.ExcludedEnemies` 用于排除会碰到受保护或未进战敌人的范围。候选已通过通用检查与最高副本优先级过滤，包不得重新引入其他主目标。有效的 `AoeTargetingDecision` 通过 `ICombatFrame.AoeTargeting` 回传给循环，用于指定对应技能的主目标。硬目标独立按通用及副本排序选择。

`AoeTargetingQuery.Score` 支持现有圆形、扇形、直线等 `IAoeShape`，并计入主次目标威力及可选的自身 DoT 续时增量；`IsBetter` 按收益、当前目标、用户优先级、实体 ID 稳定决胜。框架只在目标选择器开启、活动 ACR 正常运行的副本战斗中调用，活动序列期间不调用。回调只能读取设置与本帧数据，不提交动作、不推进循环记忆；必要的临时视图必须在出口清空借用引用。调用经过现有包会话的异常隔离与卸载清理。机工的 `MachinistTargeting` 是完整接入示例，用户行为见[目标选择器](target-selector.md)。

### 自动AoE减伤

用 `rotation.Mitigation((frame, context, request) => action)` 注册可选回调。开启「自动减伤」后，框架按 [AoeActions.json](https://github.com/aeassist-acr/Resource/blob/main/AoeActions.json) 识别副本战斗中的敌方读条，也按 [AEAssistDev/Resources](https://github.com/AEAssistDev/Resources) 识别普通分摊、连续分摊和分散特效。名单在插件启动后后台刷新，成功后每 6 小时检查一次，失败后每 15 分钟重试并继续使用上一份有效数据。标记路径和同步状态可在「在线数据中心 → 伤害标记」查看。

`MitigationRequest.MarkerKind` 为 `MultiHitStack` 时可选择适合连续分摊的能力技。`MarkerTargetObjectId` 是特效附着的对象。`ImpactAtMs` 使用战斗帧的单调时钟，可减去 `SampledAtMs` 算剩余时间。仅观察到标记时，施法者和动作 ID 为 0，框架用观察时刻加 3 秒估算命中并在可用插槽内尽快响应。标记名单不含实际命中时间和连击次数。

白魔法师开启自动治疗和自动减伤时，会在连续分摊前优先放置可用的礼仪之铃，优先落在可触及的被标记队友脚下，位置不可用时落在自己脚下。

回调可以返回 `new MitigationAction(key, ActionTarget.Self)` 指定团队减伤。仅在 `CasterObjectId` 已知且敌方目标可用时，才用 `ActionTarget.ForObjectId(request.CasterObjectId)` 指定敌方减伤。动作键必须是当前目录里已声明的 oGCD。若技能没转好、同类减伤已覆盖或目标不可用，返回 `null`。宿主可能在下一帧重新调用，回调只选择动作。提交沿用正常插槽、目标准入和实时校验。同一读条或同批标记已成功提交时会去重。

「在线数据中心 → 本地记录」可选择记录未收录的敌方技能。采集需观察到副本内的敌方读条，同一笔结算对至少四人的小队全员有伤害结果才会保存。记录在插件配置目录的 `OnlineData/RecordedAoeActions.json`，也可在页面复制 ID 数组。自动减伤的名单由在线资源维护。

ACR 启用并处于运行或手动暂停时，框架按 [NoCastingStatus.json](https://github.com/aeassist-acr/Resource/blob/main/NoCastingStatus.json) 检查玩家自身状态。命中时暂停提交动作和派发时间轴动作，取消当前读条、原生队列中的动作和自动攻击。名单内的状态全部消失后，动作调度继续遵循用户设置的暂停和停止状态。各职业包共用此行为，名单与同步情况可在「在线数据中心 → 状态 → 停手状态」查看。

### 自动死刑减伤

开启宿主的「自动减伤」后，坦克循环通过 `rotation.TankBusterMitigation(callback)` 接收宿主识别的死刑。宿主在副本战斗中匹配 `TankDeathSentence.json` 的读条或 `TankBusterVfx.json` 的特效，并通过 `MitigationRequest.TargetObjectId` 提供确认的目标。声明 `rotation.TankBusterMitigation(callback, includePartyTargets: true)` 还可接收指向其他存活小队成员的死刑。自身死刑和团伤先走原有调度顺序，随后才处理队友死刑。

职业循环内按血量或状态自动触发的防护也读取同一个宿主开关，通过 `ICombatFrame.AutoMitigationEnabled` 取得本帧的设置值。

### 框架共通技能

「共通技能 → 恢复」提供内丹血量阈值和醒梦 MP 阈值。醒梦默认在战斗中 MP 不超过 80% 且未满时使用，设为 0 时关闭。框架按职业、等级、技能就绪状态及现有醒梦效果判断，战斗调度开启时即可使用。ACR 无需在动作目录或循环中声明醒梦。

「共通技能 → 打断」可分别开启远程物理的自动伤头和坦克的自动插言，两项默认关闭。战斗调度开启时，框架在 PvE 战斗中检查当前目标和敌对列表，优先打断射程内、视线可达且最先结束的可打断读条。施放时保留当前目标，无需选择 ACR。

### 框架自动复活

在「共通技能」页的「复活」分区设置自动复活、复活范围和读条许可。范围默认仅小队，也可扩展到小队和团队，或所有符合游戏施法条件的倒地玩家。在所选范围内优先复活治疗，其次坦克，最后其他职能。同职能优先小队，其次团队和其他玩家。

开启战斗调度后，框架在 PvE 战斗内外都能按职业选择复活法术，无需选中 ACR 或敌人。白魔优先用无中生有和即刻咏唱，赤魔可用连续咏唱。框架跳过超出射程、视线被挡或已收到复活邀请的玩家。自动复活默认开启，读条许可默认关闭。

## 加载

```mermaid
sequenceDiagram
    participant Host as RotationManager
    participant ALC as 可回收 ALC
    participant Entry as PackageEntry
    participant Session as RotationSession
    Host->>Session: 拒新回调，drain，投递 Exit
    Host->>Host: 移出 registry，注销翻译表与聊天指令
    Host->>ALC: 释放 package root 后 Unload
    Host->>ALC: 以 stream 加载 目录名.dll
    ALC->>Entry: 校验 package id 后创建唯一入口
    Entry-->>Host: RotationInfo 与 fluent Rotation
    Host->>Session: Freeze 并校验 callback、UI、binding、动作目录
    Host->>Host: 原子发布完整 snapshot
```

两段顺序不可交换，这就是严格 break-before-make：先把旧加载彻底关掉，再从磁盘读新 DLL。完整的关闭顺序、为什么反过来会抹掉新包的资源、失败时要撤掉哪些东西，见 `src/AEAssist4/Modules/CombatRoutine/AGENTS.md`；行为契约见 `openspec/specs/combat-routine-rotation-loading/spec.md`。入口 DLL 用 `File.OpenRead` + `ALC.LoadFromStream` 读，不锁定 DLL 文件——作者可以在插件运行期间覆盖或删除自己刚编译出来的 ACR DLL。同目录同名的 `.pdb` 存在就一起读进去（同样走流，不占句柄），包内代码抛异常时栈帧能报到行号。但符号不是加载的前提：pdb 打不开、或者跟 dll 对不上（例如上次编译失败留下的旧 pdb）时退回无符号加载并记一条 Warning；pdb 压根不存在时是**静默**退回——发布不带符号本就是常态，为它刷日志没有意义。三种情况包都照常可用。

目录是原子事务边界：候选任一 rotation、callback、schema、action catalog 或固定容量无效时整目录失败，失败时撤掉该候选产生的全部东西（ALC、翻译表、命令 handler、registry 单元、UI session），不留半成品；失败的目录这轮就是缺席，不保留旧加载。`ReloadAll` 一次原子替换整个 snapshot，读者可能看到完整旧 snapshot、空、或完整新 snapshot 三种，中间的空窗口（这段时间没有 ACR）是预期行为不是缺陷。这一条的行为契约以 `openspec/specs/combat-routine-rotation-loading/spec.md` 为准。

重载入口只有一条：游戏内 ImGui 的"重载全部 ACR"/"重载指定 ACR"按钮，由用户点。**没有**作者在 ACR 代码里请求重载的 API，启动时也不会自动加载。重载指定目录时只认那个目录——它坏了就是没有当前 ACR，不会悄悄换到别的目录；恢复选序是 preferred 命中 → 持久化选择 key 命中 →（允许时才）第一个。

关闭时先阻止 request/lease，再取消 request、Plan 和 attempt，解绑 timeline/hotkey/authoring/sampler，清除 publication view，投递允许的 `Exit` 并 drain，最后释放 callback/declaration/entry root 和卸载 ALC。

## Update

一帧之内的阶段顺序、暂停/窗口关闭/没有当前 ACR 时往哪走，见[单帧逻辑时序图](diagrams/combat-routine-frame.svg)（图源 `docs/diagrams/combat-routine-frame.mmd`）。作者只需要记住两条：**每帧至多一次游戏动作提交**，且**动作 request 被接受只表示 `Submitted`**。后续同一 attempt 恰好一次进入 `Confirmed`、`Rejected`、`TimedOut` 或 `Cancelled`。解析、最终验证或 request 失败会终止本帧新动作路径，不 fallback、不自动重试。

**规则触发序列（Plan Trigger）**：resolver 规则可返回 `ResolverResult.RequestPlan(planRequest)` 请求激活 plan——"某优先级条件下接下来执行固定一段技能（ogcd1+gcd1+gcd2…）"由此表达，序列本体就是普通 plan 声明。宿主按既有 `RequestPlan` 语义处理：Accepted → 本帧不出动作，**序列从下一帧接管**（plan 推进优先于全部规则与优先请求之外的一切）；`Busy`（已有 plan）或 `UnknownPlan` → 结构化拒绝，按 NoDecision 继续后续规则。激活经诊断 `Plan:{key}:{结果}` 可见。触发条件必须能被序列自身解除（如"无歌且放浪神的小步舞曲可唱 → 重建歌循环"，序列第一步确认后条件即不成立），否则会造成重触发循环。外来提交（强制请求/宿主 utility/普通规则动作）不会推进或失败激活中的 plan——只有 plan 自己的提交反馈给步进状态机。

**key 与 id 的分工**：`ActionCatalogKey` 不是技能 id 的冗余包装，而是"声明的身份"（id 只是目录条目的一个属性）：① replacement/等级同步——`RequiresReplacementResolution` 条目按等级经 `GetAdjustedActionId` 解析（如 windbite 113 ⇄ stormbite 7407），一份声明覆盖 1-100 同步区间；② 多对一 id——heavy-shot 与 burst-shot 高等级解析为同一 id，但它们是不同规则、各自防重，只有按声明 key 记录的 `ExecutionHistory.ActionKey` 能区分；③ 药水/物品是 Item 表 id，提交走 `ActionType.Item`，裸 uint 跨 Kind 有歧义；④ 用户持久化的自定义 opener、i18n label key、外部 timeline JSON、诊断日志都依赖跨补丁稳定的字符串。裸 id 保留在"游戏是权威"的位置：事件关联、`ActualId`、live validation、`UseAction`、状态 id。

**宿主运行前提**：回调运行时宿主已保证——激活 rotation 的 `SupportedJobs`（Contracts `JobId` 枚举）含当前职业（切职后 `RotationManager` 自动 `Exit`；手动选择与恢复/回退按职业过滤，职业未知时跳过匹配）、玩家存活（死亡/过图时 `enabled` gate 关闭）、战斗相关性 gate 已过滤：**这道 gate 只管 resolver 与 Plan 推进**——玩家自身或当前目标进战即可运行普通 resolver，当前目标战斗状态由 `FrameQuery.IsCurrentTargetInCombat` 查询，缺失或未知不构成进战信号；玩家战斗状态未知时沿用原有放行语义。倒计时内也会调用 resolver，但只接受显式声明 `PrePull` 的动作；倒计时末尾的开怪窗口允许正常起手，已激活的 Plan 可以继续完成序列。玩家或当前目标已进战时，残留倒计时不再限制为预拉动作。它管不到的：Forced 请求与宿主 utility（冲刺/药水/物品）在 gate 之前就返回了（显式发起，战斗外不拦），High 请求也排在 gate 之前，`OnUpdate` 与 timeline 同理不受它约束。作者的常规优先级判定逻辑不应检查职业/死亡/战斗状态等自身异常，只处理帧内真正可能缺失的事实（目标、量谱载荷等；缺失时规则静默不适用）。

**执行窗口（ExecutionWindow）**：帧内的 GCD/插槽可用性由宿主从真实 GCD 时间轴推导，容量与资格不是固定配置值：

- **插槽容量是时间推导的**：每插消耗一份动画锁预算（`WeaveLockBudgetMs`，约 0.6s 填一个 oGCD），`WeavesThatFit = ⌊(GcdRemaining − AnimationLock − Latency − SafetyMargin) / 预算⌋`；宿主策略上限（`AllowedWeaves`，两插或三插）只封顶。因此 1.5/2.0/2.5/3.0s GCD 窗口分别约容 1/2/2~3/3 插，剩余容量（`RemainingWeaveCapacity`）按当前 GCD 周期统计已确认与进行中预留。
- **oGCD 与 GCD 排队段不重叠**：容量 ≥ 1 已蕴含"该插的锁 + 延迟 + 余量放得下"，所以 GCD 剩余时间进入排队窗口（≤500ms）后 oGCD 队列关闭（`CanSubmitOgcd` 转 false），oGCD 不会顶迟已排队的下一 GCD。
- **插槽时机（`WeaveTiming`）只有两个值**：`Asap`（默认，有位置就放）与 `SecondHalf`（等本 GCD 后半段）。后半段是本 GCD 插槽序列的**分界点**，相位在 `GcdRemaining ≤ (GcdDuration − 后摇估计)/2` 后开启（2.5s GCD 即剩 ~1.0s 时）；一旦进入后半段，本 GCD 剩下的插槽都按 `Asap` 处理，所以只有排在段首的动作需要标 `SecondHalf`，紧跟其后的动作保持默认即可——语义就是"等它放完立刻放"。未到相位是正常等待（不报错、不提交，resolver 下一帧重新决策）。
- **第三插分两条路**：常规决策（规则/优先级请求/宿主 utility）按宿主配置（`CombatRoutineSettings.AllowTripleWeave`，默认关）封顶；plan 步骤不受这个配置限制——**序列布局本身就是容量声明**，一个 GCD 步后面连续排三个 O 步，就是这一拍要占三个插槽，只要物理塞得下就放行。所以作者在任何地方都不需要（也没有地方）写"允许第三插"。
- **GCD 周期是真实校准的**：`GcdCycle` 由宿主按 GCD 结束时刻的跳变检测递增，排队裁剪与采样抖动不换周期；`ConfirmedWeaveCount` 等周期统计随之自动归位，作者无需（也不能）手工复位任何计数器。
- **GCD 步骤会关掉本周期剩下的窗口**：plan 的 GCD 步骤在自己的意图上带 `HoldGcdCycle`，宿主要求先把本 GCD 周期关闸（`ClosedForCycle`）——本周期剩下的时间 GCD、插槽、优先级请求、utility 一个都不提交，等 GCD 转好（进入排队窗口）或周期翻页才放行。这就是"这一拍打完不插东西，等下个 GCD"。每个步骤只关一次。

**帧能给你什么**：每帧的 `CombatFrame` 是唯一的输入面（回调参数 `ICombatFrame`）。跟决策最相关的是这几组：

- **玩家**：身份、职业与等级、**角色**（`Role`，游戏 `ClassJob.Role`）、位置/朝向/hitbox、HP/MP、读条（含剩余毫秒）、移动、死亡、战斗状态、当前目标。
- **小队**：每个成员的槽位（**从 1 数起，1..8**）、ObjectId、职业与**角色**、等级、HP/MP、位置/朝向/hitbox、读条、可选中、死亡。**角色由帧给出，不要在包里维护"职业 → 角色"的表**——那张表会在新职业加进来时静默落进兜底分支（不报错，但挑错人）。"先照顾坦克还是先照顾治疗"是 ACR 的策略，写在 ACR 里。
- **实体**（敌对/友好/任意可交互）：位置/朝向/hitbox、读条、可选中、敌对、死亡、HP/MP、该实体当前的目标、训练假人、**是否按 Boss 处理**、护盾百分比。
- **状态**：挂载者、状态 id、施加者、剩余毫秒、层数、**是否可驱散**。按 `(挂载者, 状态 id)` 查走 `FrameQuery.Status`（帧内索引，索引为空时自动回退线扫）。
- **动作状态**：解析后的实际 id、是否解锁、是否可用、冷却是"还要多久能按"、充能、复唱组、咏唱时长、射程、目标兼容性。
  当名义射程会排除某个候选时，可用 `frame.IsActionTargetReachable(actionKey, targetObjectId)` 查询游戏对该动作和目标的射程与视线判定。宿主只查已声明且已解锁的对象目标动作，结果在当前帧内复用。返回 null 时可继续用原有距离筛选，动作提交前仍会实时复核。
- **遭遇**：战斗、**战斗已持续毫秒**、倒计时、区域与内容、副本状态、天气、PvP、高难、**等级同步与同步后等级**、Boss 战/副本任务/深层迷宫、**是否在读图过渡**（宿主自己用它 gate 整条执行链，有了它你才能解释"这帧为什么没动作"）。
- **职业量谱**（`frame.JobGauge`）：除青魔外的**每个战斗职业**都有一份，宿主读的是你当前职业那唯一一份。按种类取，写法是 `frame.JobGauge?.Dancer is { } gauge`（种类对不上就是 `null`，"缺事实"按规则不适用处理）。量谱给的是游戏原始事实——层数、计时、连击段、就绪标志；"够不够开爆发""该不该留"是 ACR 的决策，量谱里没有。
  - **数量类**走 helper，不要自己数一遍：`FrameQuery.CodaCount`（尾声数）。雪月花印数与兽形查克拉数没有 helper，直接在对应量谱的具名槽上数。
  - 来源里的数组已经摊平成定长槽（武僧三个查克拉槽、占星三张卡槽、诗人三个尾声槽），所以"缺"就是 `None`，不是空集合。
  - **青魔没有量谱**：游戏侧就没有这个分区（不是"还没做"），它的技能槽是另一套 API。需要青魔状态就单开一条。

**派生量走 helper，不要自己再算一遍**：`FrameQuery` 上是所有 ACR 共用的同一份实现——`HpPercent` / `MpPercent`（player / party member / entity 三组）、`HitboxDistanceYalms`（水平中心距扣掉双方 hitbox 半径，下限 0，与 `Geometry/` 的形状判定同口径）、`TryPartyEntity`（队友快照 → 实体快照）、`HasDispellableDebuff`（该对象身上有没有可被驱散的状态，不需要维护"每个副本要挡哪些状态 id"的表）、`CodaCount`（尾声种数）。百分比在最大值缺失或 ≤ 0 时报 `null` 而不是 `0`——`0` 会被读成"濒死"。

**当前拿不到的**（契约在这些字段上写明"来源不提供"，别为它们写永远进不去的分支；需要就先扩契约，加法是安全的）：

| 拿不到 | 原因 |
|---|---|
| 逐实体的"移动中" | 游戏只给玩家级的移动标志，逐实体没有可信读法；字段恒 `null`。角色的 `InCombat` 则由游戏 `StatusFlags.InCombat` 填写，非角色为 `null` |
| 青魔法师的量谱 | 游戏侧没有这个分区（宿主读的 Dalamud 与 FFXIVClientStructs 都没有对应结构），不是"还没做" |
| 骑士的忏悔连击段、枪刃的连击计时上限、舞者的完整舞步序列 | 宿主读的那层 API 没给：骑士只暴露忠义值，枪刃那个计时字段来源没标单位，舞者的舞步数组在两层 API 里的宽度对不上（不猜）。舞者真正要的五个事实（是否起舞、已完成步数、下一步、灵光、羽翼）都给了 |
| 诗人之外那些量谱的**时间轴条件** | 帧里都有了，但时间轴的条件类型目前只有 `bardGauge` 一个（诗人专用）。要在时间轴里判断别的职业的量谱，得先扩那一面 |
| 条件位集（受控/骑乘/剧情/过场） | 只发了"是否读图过渡"；`ConditionFlag` 的常用清单还没定，沉默/眩晕这类是状态不是条件，走状态表 |
| 互动物件的种类（宝箱/采集点/事件物） | 只有敌对/小队/友好三分类 |
| 仇恨 / enmity | 宿主当前也取不到 |
| 地面 AoE 的落点、已放置的地面效果 | 没有来源 |

## 作者交互

Standard 是唯一作者 UI。package 通过 `RotationUi` 发布 `UiControl`、`SettingValue`、有界 ordered-unique/structured list 和热键的纯值 schema；callback 通过 `context.ReadBool/ReadInt/ReadFloat/ReadString/ReadOption/ReadStringList/ReadSteps` 这组 typed reader 读本帧不可变的设置视图（`using AEAssist4.CombatRoutine.Contracts.Authoring;`，无 fallback 参数）。**方法名决定类型，严格一对一**：`ReadString` 只收 Text 控件，Select 控件必须用 `ReadOption`。mutation 在下一 Update publication 才可见。

按钮、热键和 timeline 都只能**分发一个绑定**，绑定按"要不要读帧算"分三档：

| 档 | 谁做决定 | 目标/行为 | 例子 |
|---|---|---|---|
| `PriorityRequest` | 声明 | 纯值模板，目标在声明时就定死 | 对当前目标打 Iron Jaws |
| `Mutation` | 声明 | 写一个已声明的设置值（偏好），ACR 下一帧读设置后自己决定 | 一键关掉 DoT 维持 |
| `Command` | 代码 | 回调拿到帧：返回 `Execute(intent)` 提交动作、`Completed`（已处理但故意不产生动作，如只打日志）、`Rejected`（不消费该次按键）或 `RequestPlan`（请求自己声明的序列） | 挑出最该保护的队友再施放 |

**plan 没有对外绑定名**：它只能由 ACR 自己的代码按 plan key 请求（resolver 的 `RequestPlan` 或命令回调）。外部数据（timeline JSON）与外部绑定名都写不进 plan key——plan 的步骤顺序与时机是 ACR 的决策结果，让外部按名字直接请求它等于绕过 resolver 的优先级判断；外部想影响激活，只能写偏好。

`Command` 是唯一能提交动作的档，但它的意图**由宿主包装成 forced 请求**，走与声明式模板完全相同的目标解析与锁定、execution window、reservation 与 live validation——Forced 只是调度优先级，不是第二条提交路径。

热键另有两条宿主侧规则：**同一热键两次成功派发之间不小于 1 秒**（宿主兜底，作者声明的 `RepeatDelayMs`/`RepeatIntervalMs` 只能把这个间隔拉长，不能缩短）；`CombatOnly`（默认 `true`）为 `false` 的热键在战斗外也能按——那种热键在 freeze 期被限制成只能绑 `Command`/`Mutation`，所以战斗外永远不会提交动作。图标以**标识**声明，纹理由宿主解析，解析顺序是 `IconFile` → `IconId` → `IconActionId` → `PriorityRequest` 绑定动作的 `CanonicalId`：`IconId`（游戏图标 id）、具名 `init` 的 `IconFile`（宿主 `Resources/` 下的相对路径，用于起手/药水这类没有单一技能 id 的热键）、具名 `init` 的 `IconActionId`（游戏动作 id，给绑 `Mutation`/`Command` 的热键用——它们没有 `PriorityRequest` 可反查）；都没有时宿主从 `PriorityRequest` 绑定的动作 `CanonicalId` 推技能图标，再取不到就画文本。作者不传纹理引用，绝对路径、URI 与 `..` 会被 `CreateSession` 拒绝。

键位在界面上是**角标**（缩写形态，`Ctrl+B` 画成 `C+B`），全称与操作提示走悬停 tooltip；角标与 `hotkey gate:` 诊断日志用同一个格式化函数，所以日志里读到的字符串与界面上看到的一致。

**声明一条设置读取，就必须同步在 `RotationUi` 里声明该 key**，否则调用时会抛。

```csharp
using AEAssist4.CombatRoutine.Contracts.Authoring;   // typed reader 扩展方法在这里

if (context.ReadBool(BardSettings.UseSongs)) { ... }
var mode = context.ReadOption(BardSettings.Mode);        // Select 控件
var targets = context.ReadInt(BardSettings.AoeTargets);  // Integer 控件
foreach (var step in context.ReadSteps(BardSettings.CustomOpener)) { ... }
```

**读错会抛 `SettingAccessException`**，两种情况：key 从没声明过，或 reader 与控件类型对不上（公开 `Key`/`Expected`/`Actual` 三个属性，消息是英文技术诊断）。宿主对每个声明过的 key 都保证有值——建 session 时按控件声明的 `DefaultValue` 补齐，配置文件缺失/损坏/类型不符也回落到它，所以这两种错只可能是作者写错，应该立刻炸出来而不是悄悄给个看着正常的默认值。

抛了之后**该 rotation 被停用**（`PackageResultReason.SettingFault`）：宿主打 Error + 聊天栏报错（`combat.acr_setting_fault`），退出到"没有当前 rotation"，之后每个回调入口直接短路。不覆盖持久化的 `SelectedRotationKey`，跟切职退出保持一致；已 faulted 的 rotation 也选不回来。粒度是**该 rotation**——同包其他 rotation、session 和 package 都不受影响。**要重载才能恢复。**

Rotation 先声明全部可执行动作的 `ActionCatalog`（每个动作以 `static readonly ActionCatalogKey` 常量声明并被跨文件引用），再用 **delegate-first** builder 组合：`Rotation.Create()` 无参，resolver/plan/command 逐声明注册携带各自 handler：

```csharp
var rotation = Rotation.Create();
ResolverSetup.Register(rotation);                       // Always 守卫 + 逐 .Resolver(lane, 规则名, handler) 注册优先级规则表，声明序即优先级
return rotation
    .ActionCatalog(catalog)
    .Ui(ui)
    .Plans(BardPlans.BuildDefinitions())                // 每个 plan 自带 .WithCallback(...)；plan 只能由 ACR 自己的代码按 key 请求
    .Command(commands.WardensPaean)                     // 逐 .Command(handler)：热键绑定的"代码档"行为
    .Command(commands.StartOpener)
    .Command((_, _) => ...)
    .OnExit(lifecycle.OnExit)                           // 生命周期通知：退出时清状态（不挂 OnEnter 也行，三个时机互相独立）
    .OnUpdate(lifecycle.OnUpdate)                       // 生命周期每帧回调：同步状态并发布事实
    .Events(state.OnExecutionEvent);
```

```mermaid
sequenceDiagram
    participant User as 用户
    participant UI as Standard 页面
    participant Store as 作者值 publication
    participant Flow as Named flow dispatcher
    participant Rotation as 当前 rotation
    User->>UI: 修改 Toggle 或点击按钮
    UI->>Store: 提交封闭 mutation
    Note over Store: 当前帧仍读取旧 publication
    Store-->>Rotation: 下一 Update 发布新 typed snapshot
    UI->>Flow: 分发 Command / Mutation / PriorityRequest 绑定
    Flow->>Rotation: 按当前 rotation identity 调用
    Rotation-->>UI: Accepted、Rejected 或 Unavailable
```

诗人 package `AEAssist.ACR.BardAI`、rotation `ai.bard` 是 `完整作者面参考`。机工士 package `AEAssist.ACR.MachinistAI`、rotation `ai.mch` 提供 `单体手写基线`。**时间轴数据不在包里**，由主工程从插件的 `Timelines/` 配置目录加载。ACR 对外注册 mutation、命令、热键或变量；外部影响 plan 激活要靠写偏好。字段和取值见 [外部时间轴 JSON 格式](combat-routine-timeline-format.md)。

容量必须在 candidate prepare 时满足宿主 profile；运行期采样不连贯（溢出/来源故障/generation 变了）时宿主整帧跳过，本帧回调不执行。已发布帧完全可信：集合为空即确实为空，未知事实用 nullable 表示。详见 [容量与溢出策略](combat-routine-capacity-and-overflow.md)。

## 验证

包用 `ProjectReference` 依赖宿主工程（`Private=false`，不复制宿主 DLL 进包目录），所以先构建宿主、再构建 ACR 半边；抽仓时同一批引用换成对宿主编译产物的引用：

```powershell
dotnet build AEAssist4.sln -c Release -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Release -p:Platform=x64
```

包成品的唯一发布位置与目录约束见 [发布与客户端基线](combat-routine-release-baseline.md)。
