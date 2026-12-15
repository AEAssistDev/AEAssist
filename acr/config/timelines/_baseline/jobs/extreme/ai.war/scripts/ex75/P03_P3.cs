using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex75.Warrior;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.AllowBurstWindow("p3", 0, 8125);
        plan.AllowBurstWindow("p3", 53125, 61125);
        plan.AllowBurstWindow("p3", 113125, 128125);
        plan.AllowBurstWindow("p3", 173125, 181125);

        plan.OnMechanic("p3_49937_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("后半开场平A (TankBuster/Low) - 原初的血气减伤")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_49972_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("至高无上 (Raidwide/High) - 雪仇团队减伤")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_49937_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("攻击二连 (TankBuster/Low) - 原初的血气自保")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_49937_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击六连 (TankBuster/Low) - 铁壁长窗口减伤")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_50046_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("暗影神圣 (Raidwide/High) - 摆脱团队护盾")
            .UseCommand("mit.party.shake_it_off")
            .Confirm("shake-it-off", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_49984_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("回归重波动 (Raidwide/Lethal) - 雪仇团队减伤")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_49937_6", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("零次元后攻击 (TankBuster/Medium) - 原初的血气回血减伤")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_49937_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("核心熔毁期间攻击 (TankBuster/Low) - 戮罪40%减伤反伤")
            .UseCommand("mit.self.vengeance")
            .Confirm("vengeance", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_50007_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("第一发强爆炸 (TankBuster/Medium) - 原初的血气减伤")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_50007_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("第二发强爆炸 (TankBuster/Medium) - 铁壁大减")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_50006_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("爆炸四连分摊 (MultiHit/High) - 雪仇团队减伤")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_49972_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("至高无上 (Raidwide/High) - 摆脱团队护盾")
            .UseCommand("mit.party.shake_it_off")
            .Confirm("shake-it-off", timeoutMs: 4000, phaseBound: true);
    }
}
