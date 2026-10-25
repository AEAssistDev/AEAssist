# combat-routine-bard-parity Specification

## Purpose


规定生产版诗人的行为对齐、由宿主管控的序列与控制、确定性的验收覆盖，以及可维护的实现质量。它回答的是"哪些行为必须与真实循环一致、哪些交给宿主做主、这些结论又靠什么钉住"。
## Requirements

### Requirement: 生产版诗人保持 Wotou 的战斗行为
Demo 诗人 rotation SHALL 经由只由 Contracts 提供的状态，复现 Wotou 诗人那些可观察的决策域：单体与范围 rotation、DoT 的施加与经 `Iron Jaws` 的刷新、歌曲顺序与切换、`Repertoire` 与 proc 的使用、`Soul Voice` 的消耗、爆发对齐、爆发药使用、utility、起手序列执行，以及被打断之后的恢复。它确定的 resolver 顺序 SHALL 把安全与活跃 plan 的工作放在强制请求、utility、爆发与歌曲决策、DoT 维持、proc 与资源消耗动作、填充动作之前，而 AoE 动作只在计入 hitbox 的目标数达到配置阈值时才被选中。

#### Scenario: 两枚 DoT 都临近刷新
- **WHEN** 一个合法的敌对目标身上两枚诗人 DoT 都落在配置的刷新窗口内，且 `Iron Jaws` 可用
- **THEN** 诗人在填充动作与普通 proc 消耗之前先选 `Iron Jaws`

#### Scenario: AoE 阈值达成
- **WHEN** 配置数量的合法敌对 hitbox 与声明的 AoE 几何相交
- **THEN** 诗人选择符合条件的 AoE 分支，同时保留一个锁定的执行目标

#### Scenario: `Soul Voice` 达到阈值
- **WHEN** `Apex Arrow` 可用、`Soul Voice` 达到配置阈值，且没有优先级更高的安全、plan、歌曲、DoT 或爆发规则适用
- **THEN** 诗人选择 `Soul Voice` 的消耗动作，且该次 Update 不再另外提交填充动作

### Requirement: 诗人经宿主事实支撑歌曲、爆发、爆发药与 utility
诗人 SHALL 把歌曲时机、`Repertoire`、`Soul Voice` 与 `Coda` 的决策建立在可获得的带版本量谱上；把状态的归属与持续时间建立在区分施加者的状态事实上；把冷却与充能决策建立在 catalog 的动作状态上；把爆发与爆发药的时机建立在 encounter、倒计时、执行窗口、plan 以及已提交/已确认历史之上。必需事实缺失 SHALL 抑制依赖该事实的动作，并产出一条诊断性的决策理由，而不是把缺失值当成"已就绪"或 false。Utility 与爆发药 SHALL 在 action catalog 中以 `ActionCatalogKey` 声明、按其 `ActionLane` 派发，并经 `ActionTarget` 解析，走与其他所有动作相同的 scheduler 提交路径。

#### Scenario: 量谱不可用
- **WHEN** 一条歌曲切换规则需要诗人的量谱事实，但量谱分区不可用
- **THEN** 该歌曲动作不被选中，事实齐全的无关决策则可以照常继续

#### Scenario: 爆发药已提交但未确认
- **WHEN** 已提交历史里有本次爆发药请求，却没有兼容的确认
- **THEN** 在宿主的 reservation 或 attempt 仍然有效期间，诗人不提交第二瓶爆发药

### Requirement: 诗人的起手序列与恢复是由宿主管控的序列
诗人 SHALL 把具名起手定义——含可配置的自定义起手动作列表——作为动态的、由宿主管控的 Plan 发布，并带稳定的激活身份与步骤身份。相对倒计时的步骤、截止时间、重试、跳过、中止与恢复 SHALL 使用 Plan 结果与当前帧；强制打断 SHALL 把控制权交回 Plan 的 scheduler 做显式重新求值。诗人 SHALL NOT 保留动作队列、仅凭请求被接受就推进步骤，或直接调用动作 API。

#### Scenario: 倒计时走到起手的某个偏移
- **WHEN** 选中的起手有一个合格的相对倒计时步骤，且它的执行窗口打开
- **THEN** Plan 经唯一的 scheduler 提交门发出该步骤，并只在收到兼容的确认之后才推进

#### Scenario: 强制 utility 打断起手
- **WHEN** 宿主策略允许一条强制 utility 请求打断活跃的起手
- **THEN** 该起手保留自己的激活身份，并在重试、跳过或中止之前，用一份新帧重新求值当前步骤

### Requirement: 诗人的作者面控制项稳定且完整
该 rotation SHALL 为以下各项声明稳定的强类型设置：mode/QT 依赖、歌曲顺序与时长、目标数与资源阈值、DoT 策略、爆发与爆发药策略、起手选择、有界的自定义起手步骤，以及热键。改动 SHALL 经不可变的设置快照在 Update 边界变得可见。该 package SHALL NOT 暴露任意 ImGui 回调，或复制 Wotou 的全局变量、`Core.Me`、战斗数据单例、可变槽位与队列、service locator、Dalamud 对象、反射触发器与直接施法方法。

#### Scenario: 用户关掉父级 QT
- **WHEN** 某个父级诗人 QT 被关掉
- **THEN** 按已发布的依赖规则，它声明为依赖的那些控制项在下一帧失效，且不改动无关设置

#### Scenario: 歌曲顺序被改动
- **WHEN** 用户提交了一份合法且不重复的有序歌曲列表
- **THEN** 下一份设置快照含完整的新顺序，且当前 resolver 状态不保留对编辑中列表的可变引用

### Requirement: 诗人的行为对齐有一张确定性的验收矩阵
自动化测试 SHALL 针对诗人每一个受支持的域，驱动生产 loader、帧发布器、scheduler、动作执行与 Simulator 夹具。矩阵 SHALL 覆盖 ST/AoE 边界、自己施加与他人施加以及缺失的状态、`Iron Jaws` 时机、每一首歌与每一次切换、`Repertoire` 与 proc、`Soul Voice` 阈值、爆发与爆发药窗口、utility、倒计时起手时机、重试/跳过/中止、打断后的恢复、QT 与 mode 改动、热键、时间轴变更、不可用的来源、目标消失、请求被拒、确认超时、重载，以及可回收 ALC 的卸载。

#### Scenario: 生产对齐套件跑起来
- **WHEN** 完整的诗人验收矩阵在确定性夹具上执行
- **THEN** 每个预期的动作、不动作的理由、锁定目标、attempt 迁移与序列迁移，都经生产边界断言，而不是经只属于 package 的 mock scheduler

#### Scenario: 战斗中发生 package 重载
- **WHEN** 一个带着活跃 plan 与在途 priority request 的诗人会话被替换
- **THEN** 旧工作被取消、旧 callback 与旧目标都不执行、新会话从自己的设置与帧状态起步，且旧 ALC 可回收

### Requirement: 生产版诗人的实现简洁、优雅、可读
生产版诗人代码 SHALL 使用内聚且按域切分的文件，并在合适处使用表驱动的有序 resolver，使战斗优先级一目了然。它 SHALL 使用实际可行的最少类型与层数、为重复出现的战斗 predicate 提供共享的纯函数助手，以及能表达意图的命名。它 SHALL NOT 采用"一个动作一个类"的机械移植或投机性的泛型抽象。注释 SHALL 稀疏，只解释不显然的战斗策略；package 入口 SHALL 用一条直白的流畅序列把 rotation 组合出来。

#### Scenario: 复核者追踪一条战斗决策
- **WHEN** 复核者追踪为什么某个合格的诗人动作胜过了另一个
- **THEN** 所属域的文件直接给出那条有序规则、它表达意图的 predicate 以及任何不显然的策略，不需要穿过"一个动作一个类"或泛型间接层

#### Scenario: 开发者新增或修改一条规则
- **WHEN** 开发者新增或修改一条诗人战斗规则
- **THEN** 实现上只需要对所属那张有序 resolver 表做局部修改；若某个 predicate 跨域重复，再加一个共享纯函数助手与针对性的测试
