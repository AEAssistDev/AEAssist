using AEAssist4.BardAI.Trainer;

namespace AEAssist4.CombatRoutine.Tests;

// 合成 parse：40 秒、每 2.5 秒一发 GCD，前半段填充、后半段带 DoT 与爆发。
//
// 目的是让两侧的伤害在时间上分布不同——前缀比值才有机会与整场比值分道扬镳。
// 只用技能表里真有的 id（表外动作会被重放拒绝，读数就变成「什么都没发生」）。
// 两处以上要用的场景读数共用这一份：`ScenarioWindowRulerTests` 与 `DeviationMetricTests`。
public static class SyntheticBardParse
{
    /// <summary>合成 parse 的时长（毫秒）。</summary>
    public const long DurationMs = 40_000;

    /// <summary>一个真正切在副本中段的前缀窗口（毫秒）。</summary>
    public const long ActiveWindowMs = 12_000;

    /// <summary>起手两发填充 + 双 DoT：与离线对照臂 `3g100` 的起手同形（生产默认 `--opener=none`），让两条 DoT 在前缀里就开始跳。</summary>
    public static FflogsReferenceSequence Sequence()
    {
        var actions = new List<FflogsReferenceSequence.ActionRow>();
        void Gcd(long atMs, long id) => actions.Add(Row(atMs, id, "gcd"));
        void Ogcd(long atMs, long id) => actions.Add(Row(atMs, id, "ogcd"));

        Gcd(2_500, 16495);   // burst-shot
        Gcd(5_000, 7406);    // caustic-bite
        Gcd(7_500, 7407);    // stormbite
        Ogcd(8_000, 107);    // barrage
        Gcd(10_000, 7409);   // refulgent-arrow
        Gcd(12_500, 16495);
        Gcd(15_000, 3560);   // iron-jaws（续 DoT）
        Ogcd(15_500, 7404);  // pitch-perfect
        Gcd(17_500, 16495);
        Gcd(20_000, 16496);  // apex-arrow
        Gcd(22_500, 16495);
        Gcd(25_000, 7406);
        Gcd(27_500, 7407);
        Ogcd(28_000, 107);
        Gcd(30_000, 7409);
        Gcd(32_500, 16495);
        Gcd(35_000, 3560);
        Gcd(37_500, 16496);

        return new FflogsReferenceSequence
        {
            Rank = 1,
            Player = "Synthetic",
            Server = "TestServer",
            Patch = 7.5,
            ReportId = "SYNTHWINDOW",
            FightId = 1,
            BardActorId = 1,
            BossActorId = 7,
            ADps = 0d,
            RDps = 0d,
            DurationMs = DurationMs,
            Kill = true,
            Actions = actions,
        };
    }

    private static FflogsReferenceSequence.ActionRow Row(long atMs, long id, string kind) => new()
    {
        T = atMs,
        Id = id,
        Name = string.Empty,
        Kind = kind,
        Mapped = true,
        Target = kind == "gcd" ? "boss" : "self",
    };
}
