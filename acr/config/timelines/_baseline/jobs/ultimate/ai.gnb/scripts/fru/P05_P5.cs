using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Fru.Gunbreaker;

public sealed class P05_P5Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5");

        plan.AllowBurstWindow("p5", 0, 8217);
        plan.AllowBurstWindow("p5", 113217, 128217);
        plan.AllowBurstWindow("p5", 143552, 151552);
        plan.AllowBurstWindow("p5", 203552, 211552);
        plan.AllowBurstWindow("p5", 233217, 248217);
        plan.AllowBurstWindow("p5", 263552, 271552);
        plan.AllowBurstWindow("p5", 323552, 331552);
        plan.AllowBurstWindow("p5", 353217, 363552);

        plan.OnMechanic("p5_40115_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 开场连击平A（刚玉之心减伤）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_40311_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 第一次死亡轮回连续分摊（光之心全队魔法减伤）")
            .UseCommand("mit.party.heart_of_light")
            .Confirm("heart-of-light", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_40315_1", TimelineAnchor.Impact, leadMs: 7000, windowMs: 2000)
            .Note("P5 光与暗的孤翼第一轮物理段（伪装提前覆盖）")
            .UseCommand("mit.self.camouflage")
            .Confirm("camouflage", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_39880_1", TimelineAnchor.Impact, leadMs: 6000, windowMs: 2000)
            .Note("P5 光与暗的孤翼第一轮魔法段（星云主减）")
            .UseCommand("mit.self.nebula")
            .Confirm("nebula", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_39880_1", TimelineAnchor.Impact, leadMs: 4000, windowMs: 2000)
            .Note("P5 光与暗的孤翼第一轮魔法段（铁壁叠加覆盖多段）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_40315_1", TimelineAnchor.Impact, leadMs: 1500, windowMs: 2000)
            .Note("P5 光与暗的孤翼第一轮（刚玉之心补强）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_40314_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 光与暗的孤翼第一轮尾段（极光回血）")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_40314_1", TimelineAnchor.Impact, leadMs: 1200, windowMs: 2000)
            .Note("P5 光与暗的孤翼第一轮尾段（超火流星无敌承伤）")
            .UseCommand("mit.self.superbolide");
        plan.OnMechanic("p5_40115_6", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 星灵之剑后连击平A（刚玉之心减伤）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_40326_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 潘多拉魔盒超大AOE（雪仇覆盖全队伤害）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_40115_8", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 第二轮光尘之剑后平A（刚玉之心减伤）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_40312_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 第二次死亡轮回连续分摊（光之心全队魔法减伤）")
            .UseCommand("mit.party.heart_of_light")
            .Confirm("heart-of-light", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_40315_2", TimelineAnchor.Impact, leadMs: 7000, windowMs: 2000)
            .Note("P5 光与暗的孤翼第二轮物理段（伪装长效物理减伤）")
            .UseCommand("mit.self.camouflage")
            .Confirm("camouflage", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_39880_2", TimelineAnchor.Impact, leadMs: 6000, windowMs: 2000)
            .Note("P5 光与暗的孤翼第二轮魔法段（铁壁减伤）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_40315_2", TimelineAnchor.Impact, leadMs: 1500, windowMs: 2000)
            .Note("P5 光与暗的孤翼第二轮（刚玉之心补强）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_39880_2", TimelineAnchor.Impact, leadMs: 4000, windowMs: 2000)
            .Note("P5 光与暗的孤翼第二轮（极光续航恢复）")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_40314_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 光与暗的孤翼第二轮尾段（星云覆盖物理与残段）")
            .UseCommand("mit.self.nebula")
            .Confirm("nebula", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_40115_11", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 星灵之剑末端物理攻击（刚玉之心减伤）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_40306_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 第三次光尘之剑AOE（雪仇群体减伤）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_40312_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 第三次死亡轮回连续分摊（光之心全队魔法减伤）")
            .UseCommand("mit.party.heart_of_light")
            .Confirm("heart-of-light", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_40115_16", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 失乐园前最终平A（刚玉之心减伤）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
    }
}
