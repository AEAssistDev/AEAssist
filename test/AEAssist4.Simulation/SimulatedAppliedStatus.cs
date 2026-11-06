using AEAssist4.CombatRoutine.Ai;

namespace AEAssist4.Simulation;

// 一条施加的状态挂到谁身上。**不是**"这个动作打谁"：武器技能打敌人，但它 proc 出来的鹰眼/纷乱箭
// 是挂在**自己**身上的。以前所有状态都挂到解析出来的目标上，于是"打敌人的 Burst Shot"会把鹰眼挂到
// 木桩身上——ACR 的 `HasOwnedStatus` 读不到，整个 proc 环在模拟器里等于不存在，而且没有任何东西会红。
public enum SimulatedStatusSide : byte
{
    /// <summary>动作解析出来的目标（DoT 与目标 debuff 都是这一档，也是默认值）。</summary>
    Target,
    /// <summary>自己（武器技能 proc 的鹰眼、纷乱箭、Blast Arrow Ready、爆发 buff）。</summary>
    Self,
}

// 这条状态属于哪一种**脚本化 proc**：有脚本时由 `SimulatedProcScript` 决定"这次该不该给"，
// 没脚本（或脚本没声明对应接缝）时按 `ProcPermille` 采样。
//
// 路由标签放在这里而不是世界里：状态 id（鹰眼 3861）是**职业内容**，`SimulatedCombatWorld` 不认它；
// 技能表声明"这条是鹰眼"，世界只按类别查脚本。加第二种脚本化 proc 时在这里加一名 + 世界里多一个分支。
public enum SimulatedProcKind : byte
{
    /// <summary>不是脚本化 proc：不掷骰，`ProcPermille` 与它无关。</summary>
    None = 0,

    /// <summary>鹰眼：有脚本时查 `SimulatedProcScript.HawksEyeAfterWeaponUse`，否则按 `ProcPermille` 采样。</summary>
    HawksEye = 1
}

/// <summary>一条"动作成功之后挂到目标身上的状态"。<paramref name="Condition"/> 为 null 表示无条件。</summary>
///
/// 条件是**声明**：世界只问"现在成立吗"，不解释为什么。判定走世界那唯一的条件纯函数
/// （与可用性前提、量谱效果的条件同一份），不另写一遍。
public readonly record struct SimulatedAppliedStatus(
    // 状态 id。
    uint StatusId,
    // 持续时间毫秒。
    long DurationMs,
    // 层数。
    byte Stacks = 1,
    // 是否可驱散。
    bool CanDispel = false,
    // 这条状态自己的施加条件；null = 无条件。判据与技能表前提共用 `SimulatedSkillCondition` 那份词汇。
    SimulatedSkillCondition? Condition = null,
    // DoT 每跳威力；0 = 这条状态不跳伤害（纯 buff/debuff）。快照在施加那一刻拍下（锁面板）。
    float Potency = 0,
    // DoT 跳伤害间隔毫秒；只有 `Potency > 0` 时生效。
    long TickIntervalMs = BardJobFacts.DotTickMs,
    // proc 概率的**采样率**：0 = 这条不参与采样；1000 = 每次必挂；350 = 35%。
    //
    // 真机口径是百分比（鹰眼 35%、诗心 80%）。R1.2 之前这里是一个"每第 N 次"的确定性节拍
    // （`EveryNthUse`，35 % 近似成每 3 次、20 % 近似成每 5 次）：长期频率对得上，但方差、
    // 连击长度与相邻相关全错，而那三样正是策略要应对的东西。现在改成真概率采样
    // （`SimulatedProcSampler`，键 = 接缝 + 绝对时刻 + 序号），`EveryNthUse` 那一档随之删掉。
    //
    // 计数的是**这个动作自己的提交序号**（`_usedActionCounts`），不是全局命中数——真机上
    // 每个技能各有一条独立的 proc 判定，混用一个全局序号会让"多打一发别的技能"改变这一发的运气。
    int ProcPermille = 0,
    // 挂到谁身上。默认是解析出来的目标（DoT 的既有语义）；自身 buff 必须显式写 `Self`。
    SimulatedStatusSide Side = SimulatedStatusSide.Target,
    // 层数从**动作落下之前**的量谱字段取（`None` = 用上面的 `Stacks`）。
    // 光明神的最终乐章用它把"尾声种类数"写进 2964/3863 的层数：之后伤害倍率与返场余音威力都按层数读。
    SimulatedGaugeField StacksFromGauge = default,
    // 只在**该状态已经挂着**时才施加/刷新（= 真机的 Iron Jaws：只续已有的狂风蚀箭/烈毒咬箭，没有的那条不铺）。
    // 以前没有这一档，Iron Jaws 在模拟器里会无条件下两条 45 秒 DoT——训练出来的策略把它当起手，
    // 真机上那一发什么都不铺（设计文档 §29.5）。判据与容量预检共用同一个 `ShouldApplyStatus`。
    bool RefreshOnly = false,
    // 这条状态属于哪一种脚本化 proc（见 `SimulatedProcKind`）。`None` = 不参与脚本，也不采样。
    SimulatedProcKind Proc = SimulatedProcKind.None);
