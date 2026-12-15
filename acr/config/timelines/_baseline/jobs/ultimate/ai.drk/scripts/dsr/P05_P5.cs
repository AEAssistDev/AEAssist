using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dsr.DarkKnight;

public sealed class P05_P5Script : ITimelineJobScript
{
    private static readonly ActionCatalogKey TbnKey = new("the-blackest-night");

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5");

        plan.AllowBurstWindow("p5", 82362, 92170);

        plan.OnMechanic("p5_25531_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 攻击（至天前平A魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p5_27530_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 螺旋枪（风枪死刑开奉献）")
            .UseCommand("mit.self.oblation");
        plan.OnMechanic("p5_27530_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 螺旋枪（魔力充足时叠加黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p5_25542_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 古代爆震（风枪结束致命AOE交暗黑布道）")
            .UseCommand("mit.party.dark_missionary")
            .Confirm("dark-missionary", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_25543_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 天踵（物理死刑魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p5_25541_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 阿斯卡隆之威（开铁壁覆盖死刑）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_25541_1", TimelineAnchor.Impact, leadMs: 500, windowMs: 2000)
            .Note("P5 阿斯卡隆之威（叠加暗影墙减伤）")
            .UseCommand("mit.self.shadow_wall")
            .Confirm("shadow-wall", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_25553_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 龙眼之邪（死刻期魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p5_25542_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 古代爆震（死刻结束致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_25531_3", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 攻击（魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p5_25543_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 天踵（二轮死刑开奉献）")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_25531_4", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 攻击（转场前魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
    }

    private static bool TryBlackestNight(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (frame.Player.CurrentMp < 3000 || !FrameQuery.ActionReady(in frame, TbnKey))
            return false;

        ctx.InvokeCommand("mit.self.blackest_night");
        return true;
    }
}
