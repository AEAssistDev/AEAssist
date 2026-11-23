namespace AEAssist4.JobPack;

// 职业中立，数据由职业包声明。

/// <summary>
/// 一条量谱累积规则：在某个条件成立的前提下，每提交一个指定类别的动作，量谱按声明的量变一次。
/// </summary>
///
/// 真机上"歌生效期间每打一个武器技能攒灵魂之声"是一条规则，不是某个技能的属性——所以它不能塞进
/// <see cref="SimulatedActionSpec"/>（那是"这一个技能干了什么"），得单独声明。
///
/// 数值全部来自 <paramref name="Effect"/>：世界的代码里不出现任何具体增量。条件走世界那唯一的
/// 条件纯函数，与技能表前提、状态施加、量谱效果共用同一份。
///
/// 只在 setup 阶段声明（<see cref="SimulatedCombatWorld.DeclareGaugeRules"/>），与 `DeclareRange`
/// 同一时机与同一条理由：运行中改声明是可复现性的敌人。
public readonly record struct SimulatedGaugeRule(
    // 生效条件（本变更用的是"活动歌非空"）。
    SimulatedActionCondition Condition,
    // 哪一类动作触发。比的是声明里的类别（`SimulatedActionSpec.Kind`），不是提交时传的那一位。
    SimulatedActionKind TriggerKind,
    // 累积成什么样。增量与钳制上限都由它带进来，世界不写死任何数。
    SimulatedGaugeEffect Effect);
