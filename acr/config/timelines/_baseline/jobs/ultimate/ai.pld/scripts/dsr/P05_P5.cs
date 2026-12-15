using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dsr.Paladin;

public sealed class P05_P5Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5");

        plan.AllowBurstWindow("p5", 82362, 92170);

        plan.OnMechanic("p5_25531_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 攻击（至天风枪前平A交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p5_29346_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 穿天（至天风枪运动会支援搭档交干预）")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p5_27530_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 螺旋枪（至天风枪致命分摊死刑开警戒）")
            .UseCommand("mit.self.sentinel");
        plan.OnMechanic("p5_27530_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 螺旋枪（至天风枪致命分摊死刑叠圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p5_27537_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 苍天火液（火圈点名伤害交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p5_25542_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 古代爆震（全屏致命AOE开神圣幕帘）")
            .UseCommand("mit.party.divine_veil")
            .Confirm("divine-veil", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_25543_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 天踵（致命物理死刑开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_25543_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 天踵（致命物理死刑叠圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p5_25541_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 阿斯卡隆之威（二段致命物理死刑开壁垒）")
            .UseCommand("mit.self.bulwark")
            .Confirm("bulwark", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_25541_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 阿斯卡隆之威（二段致命物理死刑开神圣领域无敌吃）")
            .UseCommand("mit.self.hallowed_ground");
        plan.OnMechanic("p5_25553_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 龙眼之邪（死刻运动会点名伤害交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p5_25554_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 邪龙目光（死刻运动会支援搭档交干预）")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p5_25542_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 古代爆震（全屏致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_25531_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 攻击（天踵前高伤平A交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p5_25543_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 天踵（高伤物理死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p5_25541_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 阿斯卡隆之威（收尾高伤死刑支援搭档交干预）")
            .UseCommand("mit.ally.intervention");
    }
}
