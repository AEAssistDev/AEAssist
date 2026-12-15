using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex74.Warrior;

public sealed class P05_P5Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5");

        plan.AllowBurstWindow("p5", 16718, 31718);
        plan.AllowBurstWindow("p5", 74333, 82333);
        plan.AllowBurstWindow("p5", 136718, 151718);

        plan.OnMechanic("p5_45706_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("脱轨捶打三连段 (TankBuster/Lethal) - 死斗无敌硬吃")
            .UseCommand("mit.self.holmgang");
        plan.OnMechanic("p5_45707_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("脱轨捶打终结击 (TankBuster/Lethal) - 战栗抬血保收尾")
            .UseCommand("mit.self.thrill")
            .Confirm("thrill-of-battle", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_45716_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("终盘平A三连击 (TankBuster/Low) - 原初的血气回血")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_45669_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("掉落 (Raidwide/High) - 雪仇团队减伤")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_45715_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("雷电爆发 (TankBuster/Lethal) - 戮罪40%减伤")
            .UseCommand("mit.self.vengeance")
            .Confirm("vengeance", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_45706_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("脱轨捶打四连段 (TankBuster/High) - 原初的血气减伤")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_45707_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("脱轨捶打终结击 (TankBuster/Lethal) - 铁壁大减兜底")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_45716_11", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("终盘平A二连击 (TankBuster/Low, 慢速分支) - 原初的血气减伤")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_45681_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("雷转质射线 (TankBuster/High, 慢速分支) - 原初的血气减伤")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_45666_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("雷光一闪 (TankBuster/High, 慢速分支) - 战栗抬升血线")
            .UseCommand("mit.self.thrill")
            .Confirm("thrill-of-battle", timeoutMs: 4000, phaseBound: true);
    }
}
