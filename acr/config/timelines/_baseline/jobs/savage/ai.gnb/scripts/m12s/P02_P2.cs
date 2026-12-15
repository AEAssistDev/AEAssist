using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M12S.Gunbreaker;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 34849, 49849);
        plan.AllowBurstWindow("p2", 94849, 102849);
        plan.AllowBurstWindow("p2", 154849, 169849);

        plan.OnMechanic("p2_46251_1", TimelineAnchor.Impact, leadMs: 3500, windowMs: 2000)
            .Note("分裂灾变 (死刑魔法/致死) · 铁壁减伤")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_46251_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("分裂灾变 (死刑魔法/致死) · 刚玉之心")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_46295_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("补天之手 (全屏魔法/致死) · 雪仇团减")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_46237_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("极饿伸展 (全屏魔法/致死) · 光之心魔法团减")
            .UseCommand("mit.party.heart_of_light")
            .Confirm("heart-of-light", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_46230_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("致命灾变 (死刑魔法/高伤) · 极光续命")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_46232_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("致命灾变 (死刑魔法/致死) · 铁壁减伤")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_46232_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("致命灾变 (死刑魔法/致死) · 刚玉之心")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_46230_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致命灾变 (死刑魔法/高伤) · 大星云减伤")
            .UseCommand("mit.self.nebula")
            .Confirm("nebula", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_44489_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("喋血 (全屏魔法/致死) · 雪仇团减")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_44489_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("喋血 (全屏魔法/致死) · 光之心魔法团减")
            .UseCommand("mit.party.heart_of_light")
            .Confirm("heart-of-light", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47559_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("追猎重击 (击退物理/中伤) · 亲疏自行防击退")
            .UseCommand("util.anti_kb")
            .Confirm("arms-length", timeoutMs: 4000, phaseBound: true);
    }
}
