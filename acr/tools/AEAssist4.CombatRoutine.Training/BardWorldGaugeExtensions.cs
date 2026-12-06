using AEAssist4.JobPack;
using AEAssist4.Simulation;

namespace AEAssist4.CombatRoutine.Training;

/// <summary>
/// 诗人量谱标量读数的 ACR 侧扩展方法：经中立的 <see cref="SimulatedCombatWorld.TryReadGaugeField"/> 读取，
/// 保持宿主模拟世界不包含任何职业专属转发属性。
/// </summary>
public static class BardWorldGaugeExtensions
{
    /// <summary>当前灵魂之声；读不到时报 0。</summary>
    public static byte ReadSoulVoice(this SimulatedCombatWorld world) =>
        world.TryReadGaugeField(SimulatedGaugeFieldId.SoulVoice, out var value) ? (byte)Math.Clamp(value, 0, 255) : (byte)0;

    /// <summary>当前诗心层数；读不到时报 0。</summary>
    public static byte ReadRepertoire(this SimulatedCombatWorld world) =>
        world.TryReadGaugeField(SimulatedGaugeFieldId.Repertoire, out var value) ? (byte)Math.Clamp(value, 0, 255) : (byte)0;

    /// <summary>当前战歌生效以来「每 3 秒一次」的资源判定次数；读不到时报 0。</summary>
    public static int ReadSongProcCount(this SimulatedCombatWorld world) =>
        world.TryReadGaugeField(SimulatedGaugeFieldId.SongProcCount, out var value) ? Math.Max(0, value) : 0;

    /// <summary>Army's Muse 层数（0..4）；读不到时报 0。</summary>
    public static byte ReadMuseStacks(this SimulatedCombatWorld world) =>
        world.TryReadGaugeField(SimulatedGaugeFieldId.MuseStacks, out var value) ? (byte)Math.Clamp(value, 0, 255) : (byte)0;

    /// <summary>Army's Muse 剩余毫秒（0 = 没有）；读不到时报 0。</summary>
    public static long ReadMuseRemainingMs(this SimulatedCombatWorld world) =>
        world.TryReadGaugeField(SimulatedGaugeFieldId.MuseRemainingMs, out var value) ? Math.Max(0, value) : 0L;

    /// <summary>Army's Ethos 存储层数（0..4）；读不到时报 0。</summary>
    public static byte ReadEthosStacks(this SimulatedCombatWorld world) =>
        world.TryReadGaugeField(SimulatedGaugeFieldId.EthosStacks, out var value) ? (byte)Math.Clamp(value, 0, 255) : (byte)0;

    /// <summary>Army's Ethos 剩余毫秒（0 = 没有）；读不到时报 0。</summary>
    public static long ReadEthosRemainingMs(this SimulatedCombatWorld world) =>
        world.TryReadGaugeField(SimulatedGaugeFieldId.EthosRemainingMs, out var value) ? Math.Max(0, value) : 0L;
}
