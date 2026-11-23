# FF14 诗人（Bard / BRD）PvE 资料

- 整理与访问日期：2026-10-19。
- 范围：7.x 技能体系、100 级 PvE，主要为单体输出；AoE 仅列关键替换，不声称完整覆盖。
- 用户区服与实际补丁：未确认。
- 数值基线：官方 Job Guide 访问时 tooltip；正文当前版本没有独立确证，仅有 7.5 变更链接，不能据此声称整页已经确认为 7.5。
- 策略基线：The Balance Basic Guide / Skills Overview 标注 Patch 7.4。
- 通用时序：`战斗系统资料`。

> 本文区分"技能事实""社区策略""待验证"。数值在实际客户端补丁确定后需要复核；不是已经证明最优的循环规范。
> **本文是资料整理，不等于真机结论**：技能数值、判定点、触发源与机制都以真机实测（`WORLD` 探针，
> 见 ``world-probe.md``）为准；资料与真机冲突时，以真机为准修正资料。

## 1. 职业核心

诗人的输出由以下互相影响的机制组成：

1. 三首歌的定时 Repertoire proc。
2. Pitch Perfect、Heartbreak 充能、Soul Voice 的上限管理。
3. AP 与 Army's Muse 的 haste。
4. 双 DoT 的维持和 Iron Jaws 快照刷新。
5. 120s 爆发，与 Ready buff 解锁的 GCD。
6. Hawk's Eye 随机 proc 改变填充 GCD。

当前歌曲 proc **不是由 DoT 跳伤/暴击驱动**；MB **不是旧版直接重置 Bloodletter**。[B1、B2、B3]

## 2. 主要技能表

以下是本文覆盖的输出核心，不包括所有职业/职能防御与辅助动作。GCD 分类以官方类别/recast和当前诗人机制核对，不能仅凭名字推断。[B1]

| 技能 | 类别 | recast/充能 | 主要效果与条件 |
|---|---|---|---|
| Burst Shot | GCD Weaponskill | 2.5s 基础 | 220；35% Hawk's Eye |
| Refulgent Arrow | GCD Weaponskill | 2.5s 基础 | 280；需 Hawk's Eye 或 Barrage |
| Caustic Bite | GCD Weaponskill | 2.5s 基础 | 初始150；DoT20/跳，45s；35% Hawk's Eye |
| Stormbite | GCD Weaponskill | 2.5s 基础 | 初始100；DoT25/跳，45s；35% Hawk's Eye |
| Iron Jaws | GCD Weaponskill | 2.5s 基础 | 100；刷新已有的自身双 DoT；35% Hawk's Eye |
| Apex Arrow | GCD Weaponskill | 2.5s 基础 | 消耗全部 Soul Voice，最低20；potency140至最高700 |
| Blast Arrow | GCD Weaponskill | 2.5s 基础 | 700；需 Blast Arrow Ready |
| Resonant Arrow | **GCD Weaponskill** | **2.5s 基础** | 640；需 Resonant Arrow Ready |
| Radiant Encore | **GCD Weaponskill** | **2.5s 基础** | 700/800/1100，按前次 RF 消耗1/2/3种 Coda |
| Empyreal Arrow | oGCD Ability | 15s | 260；唱歌期间保证触发 Repertoire |
| Pitch Perfect | oGCD Ability | 1s | WM内需至少1层；100/220/360，消耗当前层数 |
| Bloodletter | oGCD Ability | 15s，3 charges | 130；低等级动作，Lv92升级为 Heartbreak Shot |
| Heartbreak Shot | oGCD Ability | 15s，3 charges | 180；与 Rain of Death 共享 recast |
| Sidewinder | oGCD Ability | 60s | 独立伤害动作；本表不复用未再次核对的 potency |
| 三首歌 | oGCD Ability | 各120s | 各持续45s，战斗内使用，赋予对应 Coda |
| Raging Strikes | oGCD Ability | 120s | 自身伤害+15%，20s |
| Battle Voice | oGCD Ability | 120s | 自己及附近队友直击率+20%，20s |
| Radiant Finale | oGCD Ability | **110s** | 自己及附近队友伤害+2/4/6%，20s；消耗 Coda |
| Barrage | oGCD Ability | 120s | Barrage10s；授予 Resonant Ready30s |

速度/haste 会改变相关 GCD 的实际 recast；2.5s 是基础值，不是当前战斗永远固定值。

### AoE 覆盖

- Ladonsbite / Shadowbite 替代主要单体填充链；Rain of Death 与 Heartbreak 共用充能。
- Apex/Blast 为线形范围攻击；PP、Resonant、Encore 等存在范围伤害。
- 当前官方部分条目写其他目标50%衰减；早期补丁笔记的衰减表述存在整理冲突，未作为已完全解决的版本差异。
- 不据本文给出"多少目标一定换 AoE"的极限阈值，需要版本化 potency、命中目标数和 DoT 持续价值计算。

## 3. 三首歌与 Repertoire

### 3.1 歌曲机制

| 歌曲 | 基础增益（包括自己） | Repertoire 效果 | Coda |
|---|---|---|---|
| The Wanderer's Minuet（WM） | 暴击率+2% | PP层数+1，最多3 | Wanderer's |
| Mage's Ballad（MB） | 伤害+1% | Heartbreak/Rain of Death recast -7.5s | Mage's |
| Army's Paeon（AP） | 直击率+3% | 每层cast/recast/自动攻击间隔减少4%，最多4 | Army's |

三首均45s持续、独立120s recast、战斗内使用，基础歌曲增益包括自己和50y内队友。[B1]

歌曲期间每3s一次80% Repertoire判定。The Balance FAQ指出判定在剩42、39、36……3s，不在45/0s，所以完整45s歌曲有**14次自然判定，期望11.2次**，不计 EA 的保证 proc。[B3]

每个 Repertoire 额外+5 Soul Voice（相关等级 trait 解锁后）。

### 3.2 社区歌曲循环

The Balance推荐：`WM → MB → AP → WM`。[B2]

- WM/MB：约42–43s，剩3–2s切。
- AP：约34s，剩12–10s切，以对齐下一120s窗口。
- 43/43/34是近似骨架，不是每次输入必须卡死的精确数值。
- 切出WM前处理PP；不把PP状态带到其他歌曲继续使用。

### 3.3 Army's Muse / Ethos

Enhanced Army's Paeon：AP生效且至少1层时切到WM/MB，获得Army's Muse10s；AP及层数自然结束且未切歌则获得Ethos30s，随后唱WM/MB仍可获得Muse。[B1]

Muse按AP层数1/2/3/4提供1%/2%/4%/12% haste。AP满层是16%时间缩减，Muse满层是12%，不能混用。

这使两分钟爆发开始时的GCD并不一定与无haste状态相同；AP满层也不应默认稳定双插。[B2]

## 4. 资源与动作联动

```text
歌曲自然 proc / Empyreal Arrow 保证 proc
  → Repertoire
    → WM: PP层数
    → MB: Heartbreak/Rain of Death recast减少
    → AP: haste层数
    → Soul Voice +5

Soul Voice → Apex消耗全部
  → 消耗时≥80 → Blast Ready10s → Blast（GCD）

唱歌 → 对应Coda
  → Radiant Finale消耗 → 2/4/6%团队增伤
  → Encore Ready30s，保存这次消耗的Coda数 → Encore（GCD）

Barrage → 独立允许强化Refulgent/Shadowbite，Barrage10s
  → Resonant Ready30s → Resonant（GCD）

Burst/DoT施加/Iron Jaws等35% proc
  → Hawk's Eye30s → Refulgent/Shadowbite可用

自身已有双DoT → Iron Jaws
  → 刷新到期时间 + 当前buff/debuff重新快照
```

### 4.1 上限与期限

| 状态 | 上限/期限 | 主要风险 |
|---|---|---|
| Soul Voice | 100 | 满后后续+5浪费；但提前使用也可能丢爆发对齐价值 |
| PP | 3层，且要求WM | 满层后proc浪费；切歌失去可用条件 |
| Heartbreak | 3charges | 顶满时充能停止；MB缩减可能浪费 |
| Hawk's Eye | 30s | 未消费即到期；与Barrage/其他关键GCD竞争 |
| Blast Ready | 10s | Apex之后需在期限内安排Blast |
| Resonant Ready | 30s | 与buff窗口及其他GCD竞争 |
| Encore Ready | 30s | 最好在团辅内使用，但不要等到失效 |
| Barrage | 10s | 强化Refulgent/Shadowbite需及时消费 |
| Army's Muse | 10s | 改变短期GCD/自动攻击节奏 |
| Army's Ethos | 30s | 军神**自然到期**才给：本身不带速度，只把到期那一刻的层数存下来，之后唱MB/WM时换一次Muse（一次换歌一次） |

### 4.2 Empyreal Arrow 不只是直接伤害

EA 15s recast，唱歌期间保证proc。延迟EA可能损失直接伤害、PP/charge/haste与Soul Voice收益。PP满层时，应评估先PP再EA以避免溢出；但不是一律为了PP把EA推迟。[B1、B2]

## 5. 双 DoT 与 Iron Jaws

### 5.1 基础规则

Caustic/Stormbite均45s，DoT约每3s结算。45s约15跳是粗略完整时长估算，具体边界受相位和目标状态影响，不能用来声称任何施加必定15跳。[B1、B4]

官方IJ描述：如果目标已有你施加的Caustic或Stormbite，就重置其计时。[B1]

- 两个都在：一个GCD刷新两个。
- 只剩一个：只刷新现存那个，不补齐缺失状态。
- 两个都没了：不能凭IJ重新挂双DoT。
- 来源必须是自己，不是另一诗人的DoT。

### 5.2 快照

The Balance Skills Overview明确IJ相当于新施加一对DoT，包含"snapshotting any buff or debuff values"。[B4]

因此刷新可更新伤害参数，不是永远保存最早的快照。后续buff不会追溯修改已有DoT。

"保存概率参数"和"每跳roll结果"是不同层次；本文未完整核实crit/DH细节，不硬编码为已知。

### 5.3 刷新策略

- 普通循环：DoT将到期时刷新；Basic Guide在**非爆发段**给出剩4–7s可提前刷新的舒适建议。[B2]
- 爆发：IJ是关键GCD之一，尽量在相关buff生效期间重新快照；不要求只有剩4–7s才允许刷新。
- 强快照继续保留、提前刷新、目标即将离场、额外GCD机会成本，都可能改变最优时点。
- 重挂缺失DoT与IJ刷新必须是不同候选动作。
- **落地延迟（owner 2026-11-23 确认，S1 换代已建模）**：技能 `use` 后添加的 buff / 效果要经「正常网络延迟 + 服务器固定 **0.3 s**」才落地；因此「在相关 buff 生效期间重新快照」不能贴着团辅那一拍的交出时刻算，快照时刻必须落在效果真正生效之后。真机 `WORLD status` 按 `intervalMs=1000` 采样，`use → 首现` 散布 78~1408 ms 主要来自采样而非延迟本身在变。**2026-11-23 S1 换代**：模拟世界已把固定 0.3 s 建成 `WorldEventKind.StatusLand` 因果落地（`SimulatedCombatWorld.StatusLandDelayMs = 300`，逐发 cast 资格 use 时刻捕获、落地那刻挂状态/拍快照/起算 45 秒），同包删除了 `RefreshOnlyGraceMs = 1_900` 过渡补丁；观察层 `TryCopyStatuses` 直读世界状态表，落地窗口内自然看不到。见 `docs/combat-routine-simulator-fixtures.md`、`docs/ffxiv-pve-combat-timing.md` 与 `acr/docs/ai-acr/negative-results.md`「S7 状态落地换代」。`WORLD` 探针读的是 `character.StatusList`、本就只看得到已落地状态，所以这次补的是**模拟侧保真**，不是真机侧观测。取固定 300 ms 是为了可复现，网络抖动属不确定量、不进模拟世界。

本文没有可证明当前版本全局最优的固定刷新阈值；6.2 高级指南中的精确阈值不能直接搬到当前版本。

## 6. 两分钟爆发与Coda

### 6.1 buff性质

| 技能 | 作用 | 注意 |
|---|---|---|
| RS | 自身伤害+15% | 不是团队buff |
| BV | 自己/队友直击率+20% | **不是直接伤害+20%** |
| RF | 自己/队友伤害+2/4/6% | 取决于不同Coda数量 |
| WM | 自己/队友暴击率+2% | 与PP生成关联 |

RF110s转好，社区策略通常持有至120s团辅窗口，不能写成RF本身120s CD。[B1、B3]

### 6.2 起手与后续不同

开战后第一首歌只提供一种Coda，常见起手RF因此是2%，对应Encore700。之后经历三首歌，通常可在下一窗口拥有三种Coda，RF6%，Encore1100。

这依赖实际歌曲与RF消费历史，不应直接写"第二轮必定3Coda"；暂停、异常切歌等会改变状态。

### 6.3 六个关键GCD

The Balance列出以下六个动作，指出精确顺序可以灵活调整，满Soul时应尽快Apex。[B2]

- Apex。
- Blast。
- Barrage强化Refulgent。
- Resonant。
- Encore。
- Iron Jaws。

**不是固定六步连播脚本**，主要约束为：

1. Apex≥80后才能解锁Blast，Blast10s到期。
2. Barrage在强化Refulgent前，10s内消费；Resonant另占GCD。
3. RF在Encore前，Encore威力绑定此次Coda消费。
4. 相关伤害snapshot时buff已经生效。
5. IJ不要为等快照而让已有DoT不值得地断掉。
6. oGCD的lock/确认不能造成不值得的GCD延误。

爆发间隙安排RS/BV/RF/Barrage、EA、PP、Heartbreak、Sidewinder等。药水若纳入范围，需要独立确认道具时序；不是所有药都能像普通Ability一样插入。

### 6.4 起手资料缺口

The Balance Openers页面有图片序列，本文未读取并逐动作转写图片，因此不给出精确opener。[B5]

## 7. 持续输出策略基线

以下为社区启发式，不是无条件最高优先级列表：[B2、B3]

- 保持合理歌曲循环。
- Hawk's Eye可用时通常用Refulgent替代Burst，但关键GCD、到期与爆发约束可能优先。
- 维持双DoT；缺失时用对应施加技能补，不只用IJ。
- EA尽量少延后；Basic Guide允许入门时尽量不空转超过一两秒，不代表极限标准允许任意延迟。
- Heartbreak避免长时间顶满，爆发前适当保留。
- PP通常三层用，切出WM前清空；低层消费要比较继续等待收益、溢出与期限，buff即将结束不意味着任何低层都必然该打。
- Apex大体按约60s资源动作规划：MB期间100Soul时或最迟Sidewinder前用，其他情况倾向保留到两分钟buff。[B3]
- Soul溢出损失与buff持有收益需要比较，不能写成"100时任何情况必须立即消费"。

## 8. 对在线routine的含义（工程建议）

### 8.1 必要状态

歌曲/剩余时间/下次proc、PP层数、Soul、Coda、Heartbreak充能进度、AP层数/Muse/Ethos、Hawk's Eye/Barrage/Ready、双DoT存在性/来源/到期/快照、GCD/lock、buff、pending动作及当前外部指定目标。

### 8.2 决策应为状态到动作的策略

未来proc不可预知。固定120s脚本适合作baseline/回归样例，不足以代表在线最优。

推荐分离：长周期歌曲与buff计划、短期GCD/oGCD候选、真实执行时序和动作确认。未确认动作不能立即当作其Ready/资源已稳定产生。

### 8.3 最优性边界

个人伤害与团队贡献目标不同。缺乏队友信息时只应声称个人期望伤害优化和标准团辅对齐，不声称团队全局最优。

用模拟器比较随机seed、击杀时间、haste、延迟、暂停与爆发hold；衡量溢出、技能使用次数、快照、Ready到期和GCD延误。未来RNG属于环境，不向策略泄漏。

## 9. 版本变化与冲突

| 内容 | 已整理证据 | 处理 |
|---|---|---|
| 旧版DoT驱动歌曲proc | 与当前官方定时80%机制不同 | 单列旧机制，不混用 |
| 旧版MB重置Bloodletter | 当前为recast -7.5s | 用当前机制 |
| 7.3 Resonant/Encore增强 | 子研究读取官方7.3笔记：Resonant600→640；Encore500/600/900→600/700/1000 | 当前tooltip数值已核实；补丁记录仍需按实际客户端复核 |
| 7.4 Apex/Blast/Encore增强 | 子研究读取7.4笔记：Apex120–600→140–700，Blast600→700，Encore600/700/1000→700/800/1100 | 当前数值已核实；补丁记录与来源分开 |
| 7.2副目标衰减及Shadowbite | 子研究转述与当前tooltip存在口径冲突 | 未解决，不猜后续补丁原因；以对应客户端tooltip/trait及原笔记重查 |
| 官方页面"Patch7.5" | 导航有变更链接，正文版本未确认 | 不当作版本证明 |
| 7.55/7.56/7.57 | 未逐条核实完整笔记 | 不断言完全没有诗人变化 |
| Advanced Guide | 2022-09-13，Patch6.2 | 仅作旧版本思路参考，精确数值不适用于当前版本 |

## 10. 待验证与覆盖缺口

1. 用户区服、补丁、同步等级。
2. ~~当前补丁各动作实际lock、buff生效/application delay。~~ **2026-11-23 真机复核 + S1 换代收口**：134 发 / 19 个动作，`WORLD lock` 峰值全域 589~593 ms、逐动作均值 590.13~592.57，看不出逐动作差异（见 `docs/combat-routine-release-baseline.md:100-110`）；`DefaultAnimationLockMs = 600` 是 0.6 s 建模档位，不是逐动作实测值。效果落地 = 正常网络延迟 + 服务器固定 **0.3 s**（owner 确认），`use → WORLD status 首现` 实测 `caustic-bite 1408 / stormbite 1370 / raging-strikes 596 / battle-voice 663 / radiant-finale 702 / barrage 78 ms`，散布来自 1 s 探针采样。**这项已不再是缺口**：S1 换代把固定 0.3 s 建成 `StatusLand` 因果落地、同包删掉 `RefreshOnlyGraceMs = 1_900` 过渡补丁并重取全部基线（见 `docs/combat-routine-simulator-fixtures.md` 与 `acr/docs/ai-acr/negative-results.md`「S7 状态落地换代」）；剩下的只是「网络抖动未建模」与「逐发 cast 因果链在生产观察层的投影」，两条都是刻意保留、不是待验证项。
3. DoT crit/DH参数快照、roll与tick相位/刷新行为。
4. Hawk's Eye与Barrage同时存在时的精确消费/覆盖边界。
5. MB cooldown reduction跨充能边界的细节与满充能时行为校准。
6. AoE完整技能数值、falloff、目标数量阈值。
7. opener图片逐动作核对。
8. 输出外的辅助、防御、打断等技能；尚未完整收集。
9. 7.2衰减与Shadowbite冲突及后续补丁完整追溯。

## 11. 来源记录

所有"已读"访问日期为2026-10-19；直接核实与子研究读取分开注明。

| ID | 标题与URL | 明确版本/更新时间 | 访问与支持内容 |
|---|---|---|---|
| B1 | [官方Bard Job Guide](https://na.finalfantasyxiv.com/jobguide/bard/) | 正文当前版本未确认；导航有7.5链接 | 主线程直接读取：分类、potency、受益者、Barrage/Ready、Muse/Ethos、IJ条件 |
| B2 | [The Balance Basic Guide](https://www.thebalanceffxiv.com/jobs/ranged/bard/basic-guide/) | Patch7.4；2025-12-27 | 主线程已读：切歌、weave、六个GCD、非爆发IJ4–7s |
| B3 | [The Balance FAQ](https://www.thebalanceffxiv.com/jobs/ranged/bard/faq/) | 本文正文提取未独立确认版本标签 | 主线程已读：42..3s判定、14次、Apex约60s策略、RF对齐 |
| B4 | [The Balance Skills Overview](https://www.thebalanceffxiv.com/jobs/ranged/bard/skills-overview/) | Patch7.4；2025-12-27 | 主线程已读：IJ重新应用、snapshot原文、DoT3s |
| B5 | [The Balance Openers](https://www.thebalanceffxiv.com/jobs/ranged/bard/openers/) | 子研究标为7.4，未独立核对图片 | 子研究读取页面；图片序列未转写 |
| B6 | [The Balance Advanced Guide](https://www.thebalanceffxiv.com/jobs/ranged/bard/advanced-guide/) | Patch6.2；2022-09-13 | 主线程已读：旧版高级优化，不能作为当前数值规范 |
| B7 | [官方7.3 Patch Notes](https://na.finalfantasyxiv.com/lodestone/topics/detail/c04405c6cbe8519a0b6c8aa5e4d88a5d447419c9/) | Patch7.3 | 子研究已读：增强记录；本文未独立逐条复核 |
| B8 | [官方7.4 Patch Notes](https://na.finalfantasyxiv.com/lodestone/topics/detail/06944d892fd98cc00b2a28ff77edbafa4f7eef54/) | Patch7.4 | 子研究已读：增强记录；当前对应数值在B1核实 |
| B9 | [官方7.2 Patch Notes](https://na.finalfantasyxiv.com/lodestone/topics/detail/3c4910f373e497acd3428c37f6358e341e4cc06d/) | Patch7.2 | 子研究已读：衰减/Shadowbite记录，存在待重查冲突 |

Icy Veins读取403，不作为支持证据。搜索工具内部错误后采用直链读取；本文不声称完成全网或全部补丁扫描。
