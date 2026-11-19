using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack.Bard;

// 诗人量谱效果的具名写法：内容那一侧（技能表、累积规则）用它们声明"这个技能怎么改诗人量谱"。
//
// 它们就是 `SimulatedGaugeEffect.Set` / `Add` 套上诗人字段的结果——留着是因为技能表读起来更直白
//（`SetSong(WanderersMinuet, 45_000)` 比 `Set(ActiveSong, 3, 45_000)` 更像一句话）。加新职业时照这个
// 形状给那个职业写一组具名工厂即可；`SimulatedGaugeEffect` 本身不认识任何职业。
public static class BardGaugeEffects
{
    /// <summary>设置活动歌与其时长。诗心归零、歌计时起转——真机上换歌就是这个后果。</summary>
    public static SimulatedGaugeEffect SetSong(BardSong song, long durationMs) =>
        SimulatedGaugeEffect.Set(SimulatedGaugeField.ActiveSong, (int)song, durationMs);

    /// <summary>按增量改灵魂之声。施加时钳到已知内容上界。</summary>
    public static SimulatedGaugeEffect AddSoulVoice(int delta) =>
        SimulatedGaugeEffect.Add(SimulatedGaugeField.SoulVoice, delta);

    /// <summary>按增量改诗心。施加时钳到已知内容上界。</summary>
    public static SimulatedGaugeEffect AddRepertoire(int delta) =>
        SimulatedGaugeEffect.Add(SimulatedGaugeField.Repertoire, delta);

    /// <summary>消耗全部尾声（光明神的最终乐章）。伤害加成与返场余音的威力都按"消耗了几种"决定。</summary>
    public static SimulatedGaugeEffect ClearCodas() => SimulatedGaugeEffect.ClearCodas();
}
