using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.Bard;

// 诗人量谱效果的具名写法（`SimulatedGaugeEffect.Set` / `Add` 套上诗人字段），技能表读起来更直白。
// `SimulatedGaugeEffect` 本身不认识任何职业；新职业照这个形状写一组具名工厂即可。
public static class BardGaugeEffects
{
    /// <summary>设置活动歌与其时长：诗心归零、歌计时起转（真机换歌即此后果）。</summary>
    public static SimulatedGaugeEffect SetSong(BardSong song, long durationMs) =>
        SimulatedGaugeEffect.Set(SimulatedGaugeField.ActiveSong, (int)song, durationMs);

    /// <summary>灵魂之声按增量改，施加时钳到已知内容上界。</summary>
    public static SimulatedGaugeEffect AddSoulVoice(int delta) =>
        SimulatedGaugeEffect.Add(SimulatedGaugeField.SoulVoice, delta);

    /// <summary>诗心按增量改，施加时钳到已知内容上界。</summary>
    public static SimulatedGaugeEffect AddRepertoire(int delta) =>
        SimulatedGaugeEffect.Add(SimulatedGaugeField.Repertoire, delta);

    /// <summary>消耗全部尾声。伤害加成与返场余音的威力都按消耗了几种决定。</summary>
    public static SimulatedGaugeEffect ClearCodas() => SimulatedGaugeEffect.ClearCodas();
}
