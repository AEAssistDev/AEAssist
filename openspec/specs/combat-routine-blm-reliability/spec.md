# combat-routine-blm-reliability Specification

## Purpose

规定黑魔法师战斗例程（ACR）在实战可靠性上的可验收行为契约，涵盖切态回包竞态宽限、灵极冰完备出口、失目标防抖、oGCD 读条前瞻、无属性与残血资源门控，以及对宿主世界提示的消费策略。

## Requirements

### Requirement: 星灵移位切态回包宽限期不抢发旧冰态 GCD
当黑魔法师在灵极冰 III 且满足离冰条件时通过 `Transpose` 切入星极火 I，在服务器回包尚未刷新客户端职业量谱的短暂宽限期内，例程 SHALL 将切态视作正在生效中，禁止在同一或紧随其后的帧里因量谱仍短暂显示灵极冰而抢发旧冰态 GCD（如 `HighFireII`、`Paradox` 或触发冰转火前的旧分支读条）。

#### Scenario: 群体星灵移位后次帧量谱尚未刷新
- **WHEN** 玩家处于灵极冰 III 且已满足 3 灵极心与满蓝条件，上一拍刚提交 `Transpose` 且冷却显示刚进入转好计时（处于切态宽限期内），当前帧量谱仍短暂报告 `InUmbralIce`
- **THEN** 例程在本帧的 GCD 决策不得回退选择 `HighFireII` 或 `FireIII` 等切态前冰阶段技能，而是等待火态量谱落地或仅在确需顺位时打出新火态目标动作

#### Scenario: 单体火苗星灵移位后次帧量谱尚未刷新
- **WHEN** 玩家持有 `Firestarter` 并在灵极冰 III 刚刚通过 `Transpose` 切态，宽限期内量谱尚未翻转为 `InAstralFire`
- **THEN** 例程不得在同一过渡窗口抢发 `Paradox` 或重新硬读 `FireIII`

### Requirement: 灵极冰阶段非满层具备完备出口
黑魔法师处于灵极冰阶段且尚未满足离冰完备条件时，若处于低层灵极冰（如 UI1 或 UI2，即 `UmbralIceStacks` 小于上限）却已提前拥有满灵极心与满魔力，例程 SHALL 提供明确的升层或常规冰系推进出口（例如补齐 `BlizzardIII` 或低级 `Blizzard`），不得在 58–100 级区间进入永久空决策死锁。

#### Scenario: UI1 或 UI2 状态持有满灵极心与满蓝
- **WHEN** 玩家等级处于 58–100 级，量谱处于灵极冰但 `UmbralIceStacks < 3`，同时已持有 3 灵极心且 MP 已满
- **THEN** 例程 SHALL 给出有效的升层或推进 GCD 决策（如 `BlizzardIII`），而不是连续返回 `NoDecision`

### Requirement: 战斗内失目标转冰具备持续防抖保护
在战斗进行中且当前帧暂时无法锁定合法攻击目标时，若玩家处于星极火阶段且仍持有高价值火阶段资源或处于星极火状态，例程 SHALL 要求连续失目标达到防抖阈值（默认不低于 1,500ms）后才通过 `Transpose` 转入灵极冰，不得因目标瞬时超距、短暂不可选中或单帧视线遮挡而立即炸毁星极火与星极魂层数。

#### Scenario: 目标短暂不可选中 1 帧
- **WHEN** 玩家处于战斗中星极火状态（如持有 4 层 `AstralSoulStacks`），某 1 帧内目标因机制短暂不可选中或瞬时超距导致无法选取攻击目标，随后在防抖阈值内恢复可选
- **THEN** 在防抖阈值到达前，例程不得提交 `Transpose` 切入灵极冰，星极火与星极魂层数得以保留

#### Scenario: 目标持续丢失超过防抖阈值
- **WHEN** 玩家处于战斗中星极火状态且连续失去可攻击目标超过 1,500ms（且不处于禁止转冰的满星极魂状态）
- **THEN** 例程允许提交 `Transpose` 切入灵极冰并随后衔接 `UmbralSoul` 维护资源

### Requirement: 瞬发转换能力技前瞻下一发真实 GCD
黑魔法师在 oGCD 窗口判定手里是否已有可用瞬发 GCD 时，SHALL 使用前瞻模式查询在当前 GCD 转好时刻即可用的瞬发技能（包含雷系 DoT、通晓、`Paradox`、100 级瞬发 `Despair`、AF1/2 火苗 `FireIII` 与小怪 `UmbralSoul`），避免仅因 GCD 正在复唱而误判无瞬发；同时在释放 `Swiftcast` 或 `Triplecast` 前，例程 SHALL 前瞻当前常规路径下一发真实要出的 GCD 是否确实需要读条（`CastTimeMs > 0`），不得在下一发本身为瞬发 GCD（如 `Paradox`、`Foul`、`Xenoglossy` 或可用雷系 DoT）前提前空交瞬发增益。

#### Scenario: 移动中 GCD 正在复唱且下发为悖论或通晓
- **WHEN** 玩家正在移动、处于 GCD 复唱期间（当前帧 `IsUsable` 为假但 GCD 转好时可用），且下一发可出的 GCD 为瞬发的 `Paradox` 或 `Xenoglossy`
- **THEN** 例程判定手里已有可用瞬发移动手段，不得在当前 oGCD 窗口抢交 `Swiftcast` 或 `Triplecast`

#### Scenario: 站定输出且下一发实际 GCD 为瞬发技能
- **WHEN** 玩家处于星极火站定输出且常规循环下一发实际决策的 GCD 无需读条（例如 `Paradox` 或 100 级瞬发 `Despair`）
- **THEN** 例程在本拍 oGCD 不得释放 `Swiftcast` 或 `Triplecast`

### Requirement: 无属性与低资源场景的开怪和战复门控
在无属性状态下：
1. 移动中接战且尚未进属性时，例程 SHALL 优先使用可用的 `Swiftcast`（次选 `Triplecast`）配合 `FireIII` 或群体 `HighFireII` 切入星极火，不得无脑连续抢发低威力 `Scathe`；同时接战预战斗分支的群体满冰切火决策 SHALL 与战斗内常规群体循环保持一致（支持 `Transpose` 切火接 `Flare`）。
2. 刚被战复起身后无属性且低魔力（如低于进火硬读 `FireIII` 并足以支撑后续火系循环的魔力门控）时，例程 SHALL 直接走 `BlizzardIII` 转 `BlizzardIV` 补蓝流程，禁止硬读 `FireIII` 后立刻空蓝切冰。

#### Scenario: 无属性移动中跟随坦克开怪
- **WHEN** 玩家无属性并在移动中接战且 `Swiftcast` 可用
- **THEN** 例程优先交出 `Swiftcast` 并接续 `FireIII`（群体场景为 `HighFireII`）进火，而不是连续打出 `Scathe`

#### Scenario: 战复起身低蓝无属性
- **WHEN** 玩家在战斗中刚被复活起身，处于无属性状态且当前 MP 为 2,000（低于无属性起火安全阈值）
- **THEN** 例程选择 `BlizzardIII` 进入灵极冰回蓝流程，而不是强行读条 `FireIII`

### Requirement: 冰态补雷上限与极残血长冷却保留
在灵极冰移动兜底路径中，仅当目标身上黑魔自身施加的雷系 DoT 剩余时间低于或等于 `12,000ms` 时才允许消耗 `Thunderhead` 补雷，禁止在 DoT 仍高余量时浪费触发；在无副本时间轴的 4 人迷宫 Boss 战中，当 Boss 生命值处于极残血收尾阈值（如 `<= 5%`）时，例程 SHALL 保留 `LeyLines` 与 `Triplecast` 等长冷却爆发资源。

#### Scenario: 冰态移动时目标雷 DoT 仍有 20 秒
- **WHEN** 玩家在灵极冰状态移动且持有 `Thunderhead`，但目标身上的雷系 DoT 剩余时间为 20,000ms（大于 12,000ms）
- **THEN** 移动兜底路径不消耗 `Thunderhead` 补雷，转而选择其他合法瞬发或 `UmbralSoul`

#### Scenario: 无时间轴 4 人本 Boss 极残血
- **WHEN** 玩家处于无时间轴的 4 人迷宫 Boss 战，Boss 当前血量降至 5% 及以下
- **THEN** 例程不交出 `LeyLines` 与爆发用途的 `Triplecast`

### Requirement: 优先消费宿主世界提示主动规避断条与提前倾泻
当 `ICombatFrame` 携带可用的只读 `WorldHints` 时：
1. 若当前帧 `MaxCastTimeMs` 存在有限上限且小于黑魔当前候选读条法术的咏唱时间，黑魔例程 SHALL 主动在自身决策层面改走可用瞬发 GCD 或在可用窗口提前织入 `Triplecast`/`Swiftcast`，而非被动等待提交门拦截导致整拍空转。
2. 在无自定义副本时间轴的遭遇中，若 `NextDowntimeInMs` 预示即将进入停手/不可选中阶段，黑魔例程 SHALL 将其作为停手倒计时依据，在临近停手前停止释放 `LeyLines` 并优先倾泻通晓与高威力瞬发/收尾资源。

#### Scenario: 世界提示限制最大读条时间
- **WHEN** `ICombatFrame.WorldHints` 有效且 `MaxCastTimeMs` 为 `800ms`，玩家需要输出而常规候选 `FireIV` 读条为 `2,000ms`
- **THEN** 黑魔在 oGCD 允许且无其他现成瞬发时提前织入瞬发增益，或在 GCD 决策中主动切换为不超时的瞬发技能，避免提交时被读条门拦停空转

#### Scenario: 无时间轴副本收到停手倒计时提示
- **WHEN** 当前遭遇没有加载外部时间轴，但 `ICombatFrame.WorldHints.NextDowntimeInMs` 报告将在 `4,000ms` 后进入机制停手阶段
- **THEN** 黑魔例程不新开 `LeyLines`，并在停手前优先倾泻已有的 `PolyglotStacks` 与高价值收尾技能
