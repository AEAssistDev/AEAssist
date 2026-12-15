using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.Paladin;

/// <summary>妖星乱舞绝境战 P4 卡奥斯与艾克斯迪斯：双体死刑、连击团减与物理壁垒分配。</summary>
public sealed class P05_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 73898, 88898);
        plan.AllowBurstWindow("p4", 133898, 141898);
        plan.AllowBurstWindow("p4", 193898, 208898);
        plan.AllowBurstWindow("p4", 253898, 261898);

        plan.OnMechanic("p4_49744_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_49746_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：干预支援副坦")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p4_49746_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_49744_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_47858_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("全屏高伤 AOE：雪仇覆盖")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_49746_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：干预支援副坦")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p4_49746_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_47859_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("单点魔法伤害：干预支援")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p4_47884_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("第一轮致命魔法死刑：铁壁覆盖自身与后续连击")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47884_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("第一轮致命魔法死刑：圣盾阵叠加自减")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_47884_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("第一轮致命魔法死刑（副坦侧）：干预支援")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p4_49744_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_49746_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：干预支援副坦")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p4_47861_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致命魔法死刑：极致防御自减")
            .UseCommand("mit.self.sentinel")
            .Confirm("sentinel", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47861_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致命魔法死刑：圣盾阵叠加自减")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_49746_8", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_49746_9", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_47864_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("多段致命 AOE：雪仇覆盖")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_49744_6", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：干预支援副坦")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p4_49744_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_47844_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("多段高伤 AOE：武装戍卫覆盖全队")
            .UseCommand("mit.party.passage_of_arms")
            .Confirm("passage-of-arms", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47884_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("第二轮致命魔法死刑：神圣领域无敌单吃")
            .UseCommand("mit.self.hallowed_ground");
        plan.OnMechanic("p4_47884_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("第二轮致命魔法死刑：圣盾阵兜底")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_47884_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("第二轮致命魔法死刑（副坦侧）：干预支援")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p4_49744_9", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_47884_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("魔法点名死刑：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_47884_6", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("魔法点名死刑（副坦侧）：干预支援")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p4_49744_10", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_47850_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("全屏致命 AOE：圣光幕帘提供团盾")
            .UseCommand("mit.party.divine_veil")
            .Confirm("divine-veil", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_49746_15", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_49744_11", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：干预支援副坦")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p4_47868_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("魔法点名：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_49744_12", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_47884_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("第三轮致命魔法死刑：铁壁覆盖自身与后续顺劈")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47884_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("第三轮致命魔法死刑：圣盾阵叠加自减")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_47884_8", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("第三轮致命魔法死刑（副坦侧）：干预支援")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p4_49744_14", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_47868_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("多段致命 AOE：雪仇覆盖")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_49744_15", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_47884_9", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("第四轮致命魔法死刑：极致防御自减")
            .UseCommand("mit.self.sentinel")
            .Confirm("sentinel", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47884_9", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("第四轮致命魔法死刑：圣盾阵叠加自减")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_47884_10", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("第四轮致命魔法死刑（副坦侧）：干预支援")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p4_49746_19", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_47868_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("多段致命 AOE：武装戍卫覆盖全队")
            .UseCommand("mit.party.passage_of_arms")
            .Confirm("passage-of-arms", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_48486_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("点名魔法伤害：干预支援")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p4_49744_17", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_47868_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致命魔法死刑：铁壁自减")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47868_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致命魔法死刑：圣盾阵叠加自减")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_49744_18", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("物理顺劈：干预支援副坦")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p4_47875_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("阶段收尾致命 AOE：雪仇覆盖")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47856_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("阶段末魔法死刑：圣盾阵减伤")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_47856_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("阶段末魔法死刑（副坦侧）：干预支援")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p4_47856_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("阶段末致命 AOE：圣光幕帘提供团盾")
            .UseCommand("mit.party.divine_veil")
            .Confirm("divine-veil", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_49744_20", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("阶段末物理重击：壁垒应对高伤物理死刑")
            .UseCommand("mit.self.bulwark")
            .Confirm("bulwark", timeoutMs: 4000, phaseBound: true);
    }
}
