using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dsr.Paladin;

public sealed class P08_P7Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p7");

        plan.HoldBurstWindow("p7", 29754, 84086);
        plan.AllowBurstWindow("p7", 84086, 99086);
        plan.AllowBurstWindow("p7", 143550, 151550);
        plan.AllowBurstWindow("p7", 204086, 219086);
        plan.AllowBurstWindow("p7", 263550, 271550);

        plan.OnMechanic("p7_28063_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（第一轮第一刀死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p7_28064_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（第一轮第一刀死刑开警戒）")
            .UseCommand("mit.self.sentinel")
            .Confirm("sentinel", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p7_28063_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（第一轮第二刀死刑开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p7_28064_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（第一轮第二刀支援搭档交干预）")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p7_28065_2", TimelineAnchor.Impact, leadMs: 1500, windowMs: 2000)
            .Note("P7 三剑一体（第一轮第二刀物理顺劈开壁垒）")
            .UseCommand("mit.self.bulwark")
            .Confirm("bulwark", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p7_29454_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 死亡轮回剑（第一轮分摊死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p7_28055_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 死亡轮回剑（第一轮末尾支援搭档交干预）")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p7_28063_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（第二轮第一刀死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p7_28064_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（第二轮救场掩护队友）")
            .UseCommand("mit.ally.cover");
        plan.OnMechanic("p7_28065_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（第二轮第二刀支援搭档交干预）")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p7_28058_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 十亿核爆剑（第一轮致命AOE开神圣幕帘）")
            .UseCommand("mit.party.divine_veil")
            .Confirm("divine-veil", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p7_28114_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 十亿核爆剑（第一轮致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p7_28063_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（第三轮第一刀死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p7_28064_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（第三轮第一刀支援搭档交干预）")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p7_28063_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（第四轮第一刀死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p7_28064_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（第四轮第一刀支援搭档交干预）")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p7_29452_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 死亡轮回剑（第二轮分摊支援搭档交干预）")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p7_29454_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 死亡轮回剑（第二轮分摊死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p7_28054_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 死亡轮回剑（第二轮全团多段连击开武装戍卫）")
            .UseCommand("mit.party.passage_of_arms")
            .Confirm("passage-of-arms", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p7_28063_9", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（第五轮第一刀死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p7_28064_9", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（第五轮第一刀支援搭档交干预）")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p7_28058_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 十亿核爆剑（第二轮致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p7_28063_11", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（第六轮第一刀支援搭档交干预）")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p7_28065_11", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（第六轮第一刀死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p7_28115_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 十亿核爆剑（第二轮尾段高伤AOE开神圣幕帘）")
            .UseCommand("mit.party.divine_veil")
            .Confirm("divine-veil", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p7_28063_13", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（第七轮第一刀死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p7_28064_13", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（第七轮第一刀支援搭档交干预）")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p7_28063_14", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（第七轮救场掩护队友）")
            .UseCommand("mit.ally.cover");
        plan.OnMechanic("p7_29452_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 死亡轮回剑（第三轮分摊支援搭档交干预）")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p7_28055_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 死亡轮回剑（第三轮末尾致命死刑开警戒）")
            .UseCommand("mit.self.sentinel")
            .Confirm("sentinel", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p7_28055_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 死亡轮回剑（第三轮末尾致命死刑叠圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p7_28064_15", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（狂暴前第一刀致命死刑开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p7_28064_15", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（狂暴前第一刀致命死刑叠圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p7_28065_15", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（狂暴前第一刀支援搭档交干预）")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p7_28064_16", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（狂暴前第二刀致命死刑开神圣领域无敌吃）")
            .UseCommand("mit.self.hallowed_ground");
        plan.OnMechanic("p7_28065_16", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三剑一体（狂暴前第二刀物理顺劈开壁垒）")
            .UseCommand("mit.self.bulwark")
            .Confirm("bulwark", timeoutMs: 4000, phaseBound: true);
    }
}
