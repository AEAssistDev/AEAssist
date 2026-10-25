## MODIFIED Requirements

### Requirement: Demo 是可读的作者示例
Demo SHALL 只发布一个 Standard rotation，稳定 identity 为 package `AEAssist.ACR.Demo`、rotation `demo.bard`，并通过 v5 `Rotation.Create()` delegate-first builder 组合。Toggle `use_burst=true`、Bard player、可用 gauge、非零 hostile target 与声明 action 可提交时 resolver SHALL 输出该具名 Bard action；否则输出 NoAction。`demo.command.toggle` SHALL 改变下一 frame 决策标量，`demo.plan.utility` SHALL 执行 Sprint。execution-event callback SHALL 仅保存同一 attempt 的 Submitted 和 terminal identity/state 标量。所有动作 key SHALL 以 `static readonly ActionCatalogKey` 常量声明并被跨文件引用；歌曲短名映射 SHALL 收敛到单一静态 helper 而非在多处重复。**Demo SHALL NOT 声明任何爆发药物品 id**：爆发药只声明一个 catalog key，物品 id 由宿主按玩家职业与用户设置解析。**Demo 的 AoE 收益判定 SHALL 按技能各自的真实形状进行**，形状常量与形状工厂 SHALL 集中在一处并注明来源与版本复核条件，SHALL NOT 让同一职业的多个 AoE 技能共用一组参数。Demo SHALL NOT 包含未声明 handler 的 command、字符串哨兵 step action、`"custom."` 前缀解析或裸整数热键 VK 码。从未被 resolver 或 plan 引用的 catalog 项 SHALL 被删除或在源码注释中给出保留理由。每个 resolver 决策方法、状态转换与约定 SHALL 附带简短简体中文注释。

#### Scenario: Standard 作者值改变决策
- **WHEN** 测试修改 Demo Toggle 并推进到下一 frame
- **THEN** resolver 从新 authoring publication 读取值并产生可观察的不同决策

#### Scenario: Plan 收到动作结果
- **WHEN** Demo Plan 提交动作并收到匹配确认事件
- **THEN** Demo 观察同一 attempt 的 Submitted 与 Confirmed，Plan 随后推进

#### Scenario: Author renames a catalog key
- **WHEN** an author renames the `static readonly ActionCatalogKey IronJawsKey` field
- **THEN** every resolver, plan, request, and timeline reference updates via the constant and no bare `"iron-jaws"` literal can drift out of sync

#### Scenario: 作者侧看不到爆发药物品 id
- **WHEN** 检查 Demo 的 catalog 与全部 resolver/plan/request 源码
- **THEN** 唯一与爆发药相关的声明是一个 `CanonicalId == 0` 的 Potion 条目与其 key，没有任何 Gemdraught 物品 id

#### Scenario: 起手序列里的药水步不携带物品
- **WHEN** Demo 的起手 plan 排入一步吃药
- **THEN** 该 step 引用作者自己的 potion key，实际物品在提交时由宿主解析

#### Scenario: 同职业不同 AoE 技能各按自己的形状判定
- **WHEN** 把敌人全部放在玩家背后、但聚在目标周围
- **THEN** Demo 的"目标中心圆"技能（如 Shadowbite）判成 AoE，"玩家面前锥形"技能（如 Ladonsbite）退回单体
