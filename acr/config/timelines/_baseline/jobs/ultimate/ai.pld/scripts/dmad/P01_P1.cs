using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.Paladin;

/// <summary>妖星乱舞绝境战 P1 凯夫卡：物理顺劈与死刑减伤分配。</summary>
public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 20000);
        plan.AllowBurstWindow("p1", 65000, 73000);
        plan.AllowBurstWindow("p1", 125000, 140000);
        plan.AllowBurstWindow("p1", 185000, 193000);

        plan.OnMechanic("p1_49746_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("开场物理重击：壁垒替代缺忠义值圣盾阵")
            .UseCommand("mit.self.bulwark")
            .Confirm("bulwark", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_50179_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("恶狠狠毁荡：极致防御应对致命魔法死刑")
            .UseCommand("mit.self.sentinel")
            .Confirm("sentinel", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_50179_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("恶狠狠毁荡：圣盾阵叠加自减")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_49746_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：干预支援副坦")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p1_50401_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("恶狠狠毁荡：铁壁应对魔法死刑")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_49746_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_49746_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_47786_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("爆炸多段致命：圣光幕帘提供团盾")
            .UseCommand("mit.party.divine_veil")
            .Confirm("divine-veil", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_47786_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("爆炸多段致命：武装戍卫覆盖全队")
            .UseCommand("mit.party.passage_of_arms")
            .Confirm("passage-of-arms", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_49746_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_49746_6", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_50722_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("制裁之光：雪仇覆盖全屏 AOE")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_49746_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：干预支援副坦")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p1_49739_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("超驱动：神圣领域无敌吃死刑")
            .UseCommand("mit.self.hallowed_ground");
        plan.OnMechanic("p1_49739_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("超驱动：圣盾阵兜底（接后续物理顺劈）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_49746_8", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理重击：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_49746_9", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理重击：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_50179_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("恶狠狠毁荡：干预支援副坦")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p1_50179_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("恶狠狠毁荡：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_49746_10", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理重击：壁垒吃高伤物理死刑")
            .UseCommand("mit.self.bulwark")
            .Confirm("bulwark", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_49746_11", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理重击：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_47791_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("强重力：干预支援副坦")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p1_49746_12", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_50722_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("制裁之光：雪仇覆盖全屏 AOE")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_49746_13", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：干预支援副坦")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p1_49739_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("超驱动：极致防御覆盖致命魔法死刑及后续顺劈")
            .UseCommand("mit.self.sentinel");
        plan.OnMechanic("p1_49739_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("超驱动：圣盾阵叠加自减")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_49746_15", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_49746_16", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_49746_17", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_49746_18", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：干预支援副坦")
            .UseCommand("mit.ally.intervention");
    }
}
