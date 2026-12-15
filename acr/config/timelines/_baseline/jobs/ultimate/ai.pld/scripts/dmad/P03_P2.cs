using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.Paladin;

/// <summary>妖星乱舞绝境战 P2 终末双腕凯夫卡：双腕、驱动/波动与制裁之光减伤。</summary>
public sealed class P03_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 46417, 61417);
        plan.AllowBurstWindow("p2", 106417, 114417);
        plan.AllowBurstWindow("p2", 166417, 168746);

        plan.OnMechanic("p2_49740_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("终末双腕：铁壁应对转阶段致命死刑")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_49740_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("终末双腕：圣盾阵叠加自减")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_49746_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理重击：干预支援副坦")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p2_47804_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("遗弃末世：圣光幕帘提供团盾")
            .UseCommand("mit.party.divine_veil")
            .Confirm("divine-veil", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_49746_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理重击：壁垒单吃高伤物理死刑")
            .UseCommand("mit.self.bulwark")
            .Confirm("bulwark", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47806_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("光之波动：干预支援副坦")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p2_47809_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("咏唱危机·散碎：圣盾阵覆盖后续波动高伤魔法死刑")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_47831_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("过去终结：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_47810_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("咏唱危机·波动：干预支援副坦")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p2_47809_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("咏唱危机·散碎：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_47810_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("咏唱危机·波动：干预支援副坦")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p2_47832_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("未来终结：雪仇覆盖多段高伤")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47809_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("咏唱危机·散碎：干预支援副坦")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p2_47810_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("咏唱危机·波动：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_47808_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("咏唱危机·驱动：武装戍卫覆盖全队")
            .UseCommand("mit.party.passage_of_arms")
            .Confirm("passage-of-arms", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47809_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("咏唱危机·散碎：干预支援副坦")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p2_47810_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("咏唱危机·波动：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_47809_6", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("咏唱危机·散碎：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_47810_6", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("咏唱危机·波动：干预支援副坦")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p2_47809_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("咏唱危机·散碎：干预支援副坦")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p2_47810_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("咏唱危机·波动：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_47806_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("光之波动：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_47810_8", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("咏唱危机·波动：干预支援副坦")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p2_49746_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_47805_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("制裁之光：雪仇覆盖全屏 AOE")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_49746_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理重击：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_49746_6", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_49746_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_47823_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("破坏之翼：极致防御覆盖致命魔法死刑")
            .UseCommand("mit.self.sentinel")
            .Confirm("sentinel", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47823_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("破坏之翼：圣盾阵叠加自减")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_49740_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("终末双腕：铁壁应对第二轮致命死刑")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_49740_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("终末双腕：圣盾阵叠加自减")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_49746_8", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：壁垒吃尾段物理伤害")
            .UseCommand("mit.self.bulwark")
            .Confirm("bulwark", timeoutMs: 4000, phaseBound: true);
    }
}
