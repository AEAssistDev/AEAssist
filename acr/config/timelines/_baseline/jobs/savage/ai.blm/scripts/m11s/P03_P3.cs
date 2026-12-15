using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M11S.BlackMage;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.AllowBurstWindow("p3", 19312, 39312);
        plan.AllowBurstWindow("p3", 139312, 159312);
        plan.AllowBurstWindow("p3", 259312, 279312);
        plan.AllowBurstWindow("p3", 379312, 396312);

        plan.OnMechanic("p3_46124_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("火焰流：高伤魔法点名判定，开启魔罩吸收伤害保住火阶段节奏")
            .UseCommand("mit.self.manaward");
        plan.OnMechanic("p3_46138_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("大火：连环魔法 AOE 致命段，挂昏乱覆盖 15s 减轻连续团血压力")
            .UseCommand("mit.party.addle");
        plan.OnMechanic("p3_46153_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("重陨石：致命魔法多段砸地，挂昏乱配合团减稳血")
            .UseCommand("mit.party.addle");
        plan.OnMechanic("p3_46124_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("火焰流：二轮高伤魔法判定，开启魔罩自保避免减员")
            .UseCommand("mit.self.manaward");
        plan.OnMechanic("p3_46163_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("遮天陨石：高伤魔法全屏 AOE，交昏乱覆盖终盘魔法压力点")
            .UseCommand("mit.party.addle");
        plan.OnMechanic("p3_46174_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("碎心踢：终盘高伤魔法判定，交完最后一次魔罩稳住收尾")
            .UseCommand("mit.self.manaward");
    }
}
